using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityModManagerNet;

namespace DadsRouteManager
{
    // Optional integrations read existing instances only. Missing data from an active
    // mod stops the update before the only switch write in the controller.
    internal sealed class Protection
    {
        private readonly List<Func<RailTrack, string>> readers = new List<Func<RailTrack, string>>();
        private readonly List<Func<Junction, string>> locks = new List<Func<Junction, string>>();
        private readonly Dictionary<RailTrack, List<(bool forward, double span, object head)>> signals
            = new Dictionary<RailTrack, List<(bool, double, object)>>();
        private readonly List<Func<bool>> valid = new List<Func<bool>>();

        internal static UnityModManager.ModEntry Active(string id) =>
            UnityModManager.modEntries.FirstOrDefault(m => m.Active && m.Info.Id == id);

        private static object Slot(Type type, string name)
        {
            var value = type.GetField(name, BindingFlags.Static | BindingFlags.NonPublic)?.GetValue(null);
            if (value == null || value is UnityEngine.Object obj && !obj)
                throw new InvalidOperationException(type.Name + " unavailable");
            return value;
        }

        private static object Read(object instance, string name)
        {
            var type = instance.GetType();
            var property = type.GetProperty(name);
            if (property != null) return property.GetValue(instance);
            var field = type.GetField(name) ?? throw new MissingMemberException(type.Name, name);
            return field.GetValue(instance);
        }

        private object Observe(Type type, string field)
        {
            var current = Slot(type, field);
            valid.Add(() => ReferenceEquals(current, Slot(type, field)));
            return current;
        }

        internal Protection()
        {
            readers.Add(Main.ExternalHold);
            Bind("AITraffic", BindAI);
            Bind("DVDispatchATC", BindCTC);
            Bind("DVSignals", BindSignals);
        }

        private void Bind(string id, Action<Assembly> attach)
        {
            var mod = Active(id);
            valid.Add(() => Active(id) == mod);
            if (mod != null) attach(mod.Assembly);
        }

        private void BindAI(Assembly assembly)
        {
            var graph = Observe(assembly.GetType("AITraffic.Navigation.RailGraph", true), "s_instance");
            var controller = Observe(assembly.GetType("AITraffic.Navigation.SwitchController", true), "_instance");
            var reserved = graph.GetType().GetMethod("IsTrackReserved", new[] { typeof(RailTrack) });
            var locked = controller.GetType().GetMethod("IsSwitchLockedByAI", new[] { typeof(Junction) });
            readers.Add(track => (bool)reserved.Invoke(graph, new object[] { track }) ? "AI Traffic reservation" : null);
            locks.Add(junction => (bool)locked.Invoke(controller, new object[] { junction }) ? "AI Traffic switch lock" : null);
        }

        private void BindCTC(Assembly assembly)
        {
            var runner = Observe(assembly.GetType("DVDispatchATC.Main", true), "_runner");
            var graph = Read(runner, "TrackGraph");
            var manager = Read(runner, "ReservationManager");
            var monitor = Read(runner, "TrafficMonitor");
            var index = graph.GetType().GetMethod("GetTrackIndex", new[] { typeof(RailTrack) });
            var reserved = manager.GetType().GetMethod("IsTrackReservedByOther");
            var locked = manager.GetType().GetMethod("IsJunctionReservedByOther");
            var occupied = monitor.GetType().GetMethod("IsTrackOccupiedByTraffic");
            valid.Add(() => Read(runner, "TrackGraph") == graph && Read(runner, "ReservationManager") == manager
                && Read(runner, "TrafficMonitor") == monitor);
            readers.Add(track =>
            {
                int id = (int)index.Invoke(graph, new object[] { track });
                if (id < 0) return "CTC track unavailable";
                if ((bool)reserved.Invoke(manager, new object[] { id, "PLAYER" })) return "CTC reservation";
                return (bool)occupied.Invoke(monitor, new object[] { id, "PLAYER", false }) ? "CTC traffic" : null;
            });
            locks.Add(junction => (bool)locked.Invoke(manager, new object[] { junction, "PLAYER" })
                ? "CTC junction reservation" : null);
        }

        private void BindSignals(Assembly assembly)
        {
            var type = assembly.GetType("Signals.Game.SignalManager", true);
            var manager = Observe(type.BaseType, "_instance");
            var catalogue = (IList)Read(manager, "AllControllers");
            int count = catalogue.Count;
            if (count == 0) throw new InvalidOperationException("DV Signals loading");
            valid.Add(() => Read(manager, "AllControllers") == catalogue && catalogue.Count == count);
            var reserved = assembly.GetType("Signals.Game.Railway.TrackReserver", true).GetMethod("IsTrackReserved");
            readers.Add(track => (bool)reserved.Invoke(null, new object[] { track, null }) ? "DV Signals reservation" : null);
            foreach (var controller in catalogue)
            {
                if (!(bool)Read(controller, "Exists")) continue;
                var placement = Read(controller, "PlacementInfo");
                if (placement == null)
                {
                    if (controller.GetType().Name == "BufferStopSignalController") continue;
                    throw new InvalidOperationException("DV Signals placement unavailable");
                }
                var track = (RailTrack)Read(placement, "Track");
                bool forward = Convert.ToInt32(Read(placement, "Direction")) == 1;
                double span = Convert.ToDouble(Read(placement, "Span"));
                if (!signals.TryGetValue(track, out var list))
                    signals[track] = list = new List<(bool, double, object)>();
                foreach (var head in (IEnumerable)Read(controller, "Signals"))
                    list.Add((forward, span, head));
            }
        }

        internal bool IsCurrent() => valid.All(check => check());

        internal string CheckSignal(Step<RailTrack> step, double span)
        {
            if (!signals.TryGetValue(step.Track, out var heads)) return null;
            foreach (var signal in heads)
            {
                if (signal.forward != step.Forward || (step.Forward ? signal.span < span : signal.span > span)) continue;
                var aspect = Read(signal.head, "CurrentAspect");
                if (aspect == null || (bool)Read(aspect, "DisallowPassing")) return "DV Signals stop or unlit signal";
            }
            return null;
        }

        internal string CheckArea(Junction junction, HashSet<RailTrack> area, HashSet<RailTrack> occupied)
        {
            if (area.Overlaps(occupied)) return "Occupied track";
            if (area.Any(track => track == null)) return "Track unavailable";
            string restriction = Planner.Guard(area, readers);
            if (restriction != null) return restriction;
            if (junction != null)
            {
                foreach (var check in locks)
                {
                    string reason = check(junction);
                    if (reason != null) return reason;
                }
                var manager = JunctionSwitcherManager.Instance;
                if (manager == null || !manager.IsSwitchingAllowed(junction)) return "Switching restricted";
            }
            return null;
        }
    }
}
