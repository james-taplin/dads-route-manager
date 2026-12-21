using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityModManagerNet;

namespace DadsRouteManager
{
    // Optional integrations read existing instances only. Missing data from an active
    // mod stops the update before the only switch write in the controller.
    // Members are bound to delegates once per Protection, so the half-second checks
    // along a long route make no reflection lookups, argument arrays or boxed results.
    internal sealed class Protection
    {
        private delegate bool Reservation<T>(RailTrack track, out T by);

        private readonly List<Func<RailTrack, string>> readers = new List<Func<RailTrack, string>>();
        private readonly List<Func<Junction, string>> locks = new List<Func<Junction, string>>();
        private readonly Dictionary<RailTrack, List<(bool forward, double span, object head, Func<object, bool> stops)>> signals
            = new Dictionary<RailTrack, List<(bool, double, object, Func<object, bool>)>>();
        private readonly List<Func<bool>> valid = new List<Func<bool>>();

        internal static UnityModManager.ModEntry Active(string id)
        {
            foreach (var mod in UnityModManager.modEntries)
                if (mod.Active && mod.Info.Id == id) return mod;
            return null;
        }

        private static object Slot(Type type, FieldInfo field)
        {
            var value = field?.GetValue(null);
            if (value == null || value is UnityEngine.Object obj && !obj)
                throw new InvalidOperationException(type.Name + " unavailable");
            return value;
        }

        private static object Read(object instance, string name) => Getter(instance, name)();

        private static Func<object> Getter(object instance, string name)
        {
            var type = instance.GetType();
            var getter = type.GetProperty(name)?.GetGetMethod();
            if (getter != null)
                return (Func<object>)Delegate.CreateDelegate(typeof(Func<object>), instance, getter, false)
                    ?? (() => getter.Invoke(instance, null));
            var field = type.GetField(name) ?? throw new MissingMemberException(type.Name, name);
            return () => field.GetValue(instance);
        }

        private static MethodInfo Method(object instance, string name, params Type[] parameters)
        {
            var type = instance.GetType();
            return (parameters.Length == 0 ? type.GetMethod(name) : type.GetMethod(name, parameters))
                ?? throw new MissingMethodException(type.Name, name);
        }

        // Typed delegates where the signature matches, reflection otherwise.
        private static Func<A, R> Call<A, R>(object target, MethodInfo method) =>
            (Func<A, R>)Delegate.CreateDelegate(typeof(Func<A, R>), target, method, false)
            ?? (a => (R)method.Invoke(target, new object[] { a }));

        private static Func<A, B, R> Call<A, B, R>(object target, MethodInfo method) =>
            (Func<A, B, R>)Delegate.CreateDelegate(typeof(Func<A, B, R>), target, method, false)
            ?? ((a, b) => (R)method.Invoke(target, new object[] { a, b }));

        private static Func<A, B, C, R> Call<A, B, C, R>(object target, MethodInfo method) =>
            (Func<A, B, C, R>)Delegate.CreateDelegate(typeof(Func<A, B, C, R>), target, method, false)
            ?? ((a, b, c) => (R)method.Invoke(target, new object[] { a, b, c }));

        private object Observe(Type type, string name)
        {
            var field = type.GetField(name, BindingFlags.Static | BindingFlags.NonPublic);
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
            var reserved = Call<RailTrack, bool>(graph, Method(graph, "IsTrackReserved", typeof(RailTrack)));
            var locked = Call<Junction, bool>(controller, Method(controller, "IsSwitchLockedByAI", typeof(Junction)));
            readers.Add(track => reserved(track) ? "AI Traffic reservation" : null);
            locks.Add(junction => locked(junction) ? "AI Traffic switch lock" : null);
        }

        private void BindCTC(Assembly assembly)
        {
            var runner = Observe(assembly.GetType("DVDispatchATC.Main", true), "_runner");
            var graphNow = Getter(runner, "TrackGraph");
            var managerNow = Getter(runner, "ReservationManager");
            var monitorNow = Getter(runner, "TrafficMonitor");
            var graph = graphNow();
            var manager = managerNow();
            var monitor = monitorNow();
            var index = Call<RailTrack, int>(graph, Method(graph, "GetTrackIndex", typeof(RailTrack)));
            var reserved = Call<int, string, bool>(manager, Method(manager, "IsTrackReservedByOther"));
            var locked = Call<Junction, string, bool>(manager, Method(manager, "IsJunctionReservedByOther"));
            var occupied = Call<int, string, bool, bool>(monitor, Method(monitor, "IsTrackOccupiedByTraffic"));
            valid.Add(() => graphNow() == graph && managerNow() == manager && monitorNow() == monitor);
            readers.Add(track =>
            {
                int id = index(track);
                if (id < 0) return "CTC track unavailable";
                if (reserved(id, "PLAYER")) return "CTC reservation";
                return occupied(id, "PLAYER", false) ? "CTC traffic" : null;
            });
            locks.Add(junction => locked(junction, "PLAYER") ? "CTC junction reservation" : null);
        }

        private void BindSignals(Assembly assembly)
        {
            var type = assembly.GetType("Signals.Game.SignalManager", true);
            var manager = Observe(type.BaseType, "_instance");
            var controllers = Getter(manager, "AllControllers");
            var catalogue = (IList)controllers();
            int count = catalogue.Count;
            if (count == 0) throw new InvalidOperationException("DV Signals loading");
            valid.Add(() => controllers() == catalogue && catalogue.Count == count);
            var reserved = Reserved(assembly.GetType("Signals.Game.Railway.TrackReserver", true).GetMethod("IsTrackReserved"));
            // DV Signals 1.1.3 reservations come only from players: the radio reserver, signal
            // buttons and the console. Alone they are the driver's own, so they do not hold.
            // In a multiplayer session they record no owner, so any reservation still holds.
            var multiplayer = Flag(assembly.GetType("Signals.Game.MultiplayerIntegration"), "IsMpRunning");
            readers.Add(track => multiplayer() && reserved(track) ? "DV Signals reservation (multiplayer)" : null);
            var stops = new Dictionary<Type, Func<object, bool>>();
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
                    signals[track] = list = new List<(bool, double, object, Func<object, bool>)>();
                foreach (var head in (IEnumerable)Read(controller, "Signals"))
                {
                    var headType = head.GetType();
                    if (!stops.TryGetValue(headType, out var stop)) stops[headType] = stop = Stops(headType);
                    list.Add((forward, span, head, stop));
                }
            }
        }

        private static Func<bool> Flag(Type type, string name)
        {
            var getter = type?.GetProperty(name, BindingFlags.Static | BindingFlags.Public)?.GetGetMethod();
            if (getter == null || getter.ReturnType != typeof(bool)) return () => false;
            return (Func<bool>)Delegate.CreateDelegate(typeof(Func<bool>), getter, false)
                ?? (() => (bool)getter.Invoke(null, null));
        }

        // TrackReserver.IsTrackReserved(RailTrack, out Signal) in DV Signals 1.1.3.
        private static Func<RailTrack, bool> Reserved(MethodInfo method)
        {
            if (method == null) throw new MissingMethodException("TrackReserver", "IsTrackReserved");
            var parameters = method.GetParameters();
            if (parameters.Length == 2 && parameters[1].ParameterType.IsByRef)
            {
                var bind = typeof(Protection).GetMethod(nameof(ReservedBy), BindingFlags.Static | BindingFlags.NonPublic)
                    .MakeGenericMethod(parameters[1].ParameterType.GetElementType());
                if (bind.Invoke(null, new object[] { method }) is Func<RailTrack, bool> fast) return fast;
            }
            var args = new object[parameters.Length];
            return track =>
            {
                args[0] = track;
                for (int i = 1; i < args.Length; i++) args[i] = null;
                return (bool)method.Invoke(null, args);
            };
        }

        private static Func<RailTrack, bool> ReservedBy<T>(MethodInfo method)
        {
            var call = (Reservation<T>)Delegate.CreateDelegate(typeof(Reservation<T>), method, false);
            if (call == null) return null;
            return track => call(track, out _);
        }

        // Signal.CurrentAspect (IAspect) and IAspect.DisallowPassing in DV Signals 1.1.3.
        // No aspect means out of use: switched off, never updated since load (DV Signals
        // only updates controllers within 1.5 km of the camera) or a broken buffer stop.
        // Only a lit aspect that disallows passing counts as a stop.
        private static Func<object, bool> Stops(Type headType)
        {
            var aspect = headType.GetProperty("CurrentAspect") ?? throw new MissingMemberException(headType.Name, "CurrentAspect");
            var disallow = aspect.PropertyType.GetProperty("DisallowPassing");
            if (!headType.IsValueType && !aspect.PropertyType.IsValueType && disallow?.PropertyType == typeof(bool))
            {
                var bind = typeof(Protection).GetMethod(nameof(StopsVia), BindingFlags.Static | BindingFlags.NonPublic)
                    .MakeGenericMethod(headType, aspect.PropertyType);
                if (bind.Invoke(null, new object[] { aspect.GetGetMethod(), disallow.GetGetMethod() }) is Func<object, bool> fast)
                    return fast;
            }
            return head =>
            {
                var shown = aspect.GetValue(head);
                return shown != null && (bool)Read(shown, "DisallowPassing");
            };
        }

        private static Func<object, bool> StopsVia<THead, TAspect>(MethodInfo aspect, MethodInfo disallow)
            where THead : class where TAspect : class
        {
            var current = (Func<THead, TAspect>)Delegate.CreateDelegate(typeof(Func<THead, TAspect>), aspect, false);
            var blocks = (Func<TAspect, bool>)Delegate.CreateDelegate(typeof(Func<TAspect, bool>), disallow, false);
            if (current == null || blocks == null) return null;
            return head =>
            {
                var shown = current((THead)head);
                return shown != null && blocks(shown);
            };
        }

        internal bool IsCurrent()
        {
            foreach (var check in valid)
                if (!check()) return false;
            return true;
        }

        internal string CheckSignal(Step<RailTrack> step, double span)
        {
            if (!signals.TryGetValue(step.Track, out var heads)) return null;
            foreach (var signal in heads)
            {
                if (signal.forward != step.Forward || (step.Forward ? signal.span < span : signal.span > span)) continue;
                if (signal.stops(signal.head)) return "DV Signals stop";
            }
            return null;
        }

        internal string CheckArea(Junction junction, HashSet<RailTrack> area, HashSet<RailTrack> occupied)
        {
            // Typed loops: HashSet.Overlaps and LINQ would box an enumerator per call.
            foreach (var track in area)
                if (occupied.Contains(track)) return "Occupied track";
            foreach (var track in area)
                if (track == null) return "Track unavailable";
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
