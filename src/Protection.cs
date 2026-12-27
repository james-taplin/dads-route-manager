using System;
using System.Collections.Generic;
using System.Reflection;
using UnityModManagerNet;

namespace DadsRouteManager
{
    // A DV Signals post facing the train, and how far along its section it stands.
    internal struct Mast
    {
        internal double At;
        internal object[] Heads;
        internal object Controller;
        internal bool Within; // stands inside the block of the main signal before it
    }

    // What the optional traffic and signalling mods say about the route. Only instances they
    // already have are read. Anything missing from an active mod throws, which ends the route
    // before any more points change.
    internal sealed class Protection
    {
        private delegate bool Reservation<T>(RailTrack track, out T by);

        private readonly List<Func<bool>> unchanged = new List<Func<bool>>();
        private readonly Func<RailTrack, bool> aiReserved;
        private readonly Func<Junction, bool> aiLocked;
        private readonly Func<RailTrack, int> ctcIndex;
        private readonly Func<int, string, bool> ctcReserved;
        private readonly Func<int, string, bool, bool> ctcTraffic;
        private readonly Func<Junction, string, bool> ctcLocked;
        private Func<RailTrack, bool> signalReserved;
        private Func<object, bool> stops;
        private Func<object, string> name;

        internal Protection(Section[] route)
        {
            for (int i = 0; i < route.Length; i++) route[i].Masts = null;
            if (Active("AITraffic") is Assembly ai)
            {
                aiReserved = Bind<Func<RailTrack, bool>>(Live(ai.GetType("AITraffic.Navigation.RailGraph", true), "s_instance"), "IsTrackReserved");
                aiLocked = Bind<Func<Junction, bool>>(Live(ai.GetType("AITraffic.Navigation.SwitchController", true), "_instance"), "IsSwitchLockedByAI");
            }
            if (Active("DVDispatchATC") is Assembly ctc)
            {
                var runner = Live(ctc.GetType("DVDispatchATC.Main", true), "_runner");
                var reservations = Live(runner, "ReservationManager");
                ctcIndex = Bind<Func<RailTrack, int>>(Live(runner, "TrackGraph"), "GetTrackIndex");
                ctcReserved = Bind<Func<int, string, bool>>(reservations, "IsTrackReservedByOther");
                ctcLocked = Bind<Func<Junction, string, bool>>(reservations, "IsJunctionReservedByOther");
                ctcTraffic = Bind<Func<int, string, bool, bool>>(Live(runner, "TrafficMonitor"), "IsTrackOccupiedByTraffic");
            }
            if (Active("DVSignals") is Assembly signals) BindSignals(signals, route);
        }

        // False once a mod has been toggled or has replaced one of its instances.
        internal bool IsCurrent()
        {
            foreach (var check in unchanged)
                if (!check()) return false;
            return true;
        }

        // Why a track is not free to route over, or null.
        internal string Hold(RailTrack track)
        {
            if (track == null) return "Track unavailable";
            string restriction = Main.Restriction(track);
            if (restriction != null) return restriction;
            if (aiReserved != null && aiReserved(track)) return "AI Traffic reservation";
            if (ctcIndex != null)
            {
                int index = ctcIndex(track);
                if (index < 0) return "CTC track unavailable";
                if (ctcReserved(index, "PLAYER")) return "CTC reservation";
                if (ctcTraffic(index, "PLAYER", false)) return "CTC traffic";
            }
            return signalReserved != null && signalReserved(track) ? "DV Signals reservation (multiplayer)" : null;
        }

        // Why a set of points may not be changed, or null.
        internal string Hold(Junction points)
        {
            if (aiLocked != null && aiLocked(points)) return "AI Traffic switch lock";
            if (ctcLocked != null && ctcLocked(points, "PLAYER")) return "CTC junction reservation";
            var manager = JunctionSwitcherManager.Instance;
            return manager == null || !manager.IsSwitchingAllowed(points) ? "Switching restricted" : null;
        }

        // Whether a signal from this far along the section shows a stop, and which. A main one comes first.
        internal bool Stops(List<Mast> masts, double from, out Mast red)
        {
            red = default;
            foreach (var mast in masts)
            {
                if (mast.At < from || red.Controller != null && mast.Within) continue;
                foreach (var head in mast.Heads)
                {
                    if (!stops(head)) continue;
                    red = mast;
                    if (!mast.Within) return true;
                    break;
                }
            }
            return red.Controller != null;
        }

        internal string Name(object controller) => name(controller);

        private Assembly Active(string id)
        {
            var mod = UnityModManager.FindMod(id);
            if (mod == null) return null;
            bool active = mod.Active;
            unchanged.Add(() => mod.Active == active);
            return active ? mod.Assembly ?? throw new InvalidOperationException(id + " unavailable") : null;
        }

        private object Live(Type type, string field)
        {
            var slot = type.GetField(field, BindingFlags.Static | BindingFlags.NonPublic) ?? throw new MissingFieldException(type.Name, field);
            return Live(type.Name, () => slot.GetValue(null));
        }

        private object Live(object owner, string property)
        {
            var getter = Property(owner.GetType(), property).GetGetMethod();
            return Live(property, (Func<object>)Delegate.CreateDelegate(typeof(Func<object>), owner, getter));
        }

        private object Live(string name, Func<object> read)
        {
            var bound = read();
            if (!Exists(bound)) throw new InvalidOperationException(name + " unavailable");
            unchanged.Add(() => ReferenceEquals(read(), bound) && Exists(bound));
            return bound;
        }

        private static bool Exists(object item) => item is UnityEngine.Object unity ? unity != null : item != null;

        private static T Bind<T>(object target, string method) where T : Delegate => (T)Delegate.CreateDelegate(typeof(T), target, method);

        private static T Bind<T>(MethodInfo method) where T : Delegate => (T)Delegate.CreateDelegate(typeof(T), method);

        private static Func<T, R> Getter<T, R>(string property) => Bind<Func<T, R>>(Property(typeof(T), property).GetGetMethod());

        private static PropertyInfo Property(Type type, string name) => type.GetProperty(name) ?? throw new MissingMemberException(type.Name, name);

        private static FieldInfo Field(Type type, string name) => type.GetField(name) ?? throw new MissingFieldException(type.Name, name);

        // DV Signals' types are only known once it is loaded, so its members are bound through a
        // generic method made for them.
        private void BindSignals(Assembly assembly, Section[] route)
        {
            var controllers = Live(Live(assembly.GetType("Signals.Game.SignalManager", true).BaseType, "_instance"), "AllControllers");
            var controller = controllers.GetType().GetGenericArguments()[0];
            var placement = Nullable.GetUnderlyingType(Property(controller, "PlacementInfo").PropertyType);
            var head = Property(controller, "Signals").PropertyType.GetElementType();
            var aspect = Property(head, "CurrentAspect").PropertyType;
            typeof(Protection).GetMethod(nameof(FindSignals), BindingFlags.Instance | BindingFlags.NonPublic)
                .MakeGenericMethod(controller, placement, head, aspect).Invoke(this, new[] { controllers, assembly, route });
        }

        private void FindSignals<TController, TPlacement, THead, TAspect>(List<TController> controllers, Assembly assembly, Section[] route)
            where TPlacement : struct where THead : class where TAspect : class
        {
            int count = controllers.Count;
            if (count == 0) throw new InvalidOperationException("DV Signals loading");
            // Additions go on the end, so this also notices one signal replacing another.
            object last = controllers[count - 1];
            unchanged.Add(() => controllers.Count == count && ReferenceEquals(controllers[count - 1], last));

            // No aspect means out of use: switched off, not yet updated (DV Signals only updates
            // within 1.5 km of the camera) or a broken buffer stop. Only a lit stop counts.
            var shown = Getter<THead, TAspect>("CurrentAspect");
            var disallows = Getter<TAspect, bool>("DisallowPassing");
            stops = head =>
            {
                var aspect = shown((THead)head);
                return aspect != null && disallows(aspect);
            };

            // Reservations come only from players and record no owner. Alone they are the
            // driver's own, so they hold the route only in a multiplayer session.
            var multiplayer = assembly.GetType("Signals.Game.MultiplayerIntegration")?.GetProperty("IsMpRunning")?.GetGetMethod();
            if (multiplayer != null)
            {
                var running = Bind<Func<bool>>(multiplayer);
                bool shared = running();
                unchanged.Add(() => running() == shared);
                var reserved = Bind<Reservation<THead>>(assembly.GetType("Signals.Game.Railway.TrackReserver", true).GetMethod("IsTrackReserved"));
                if (shared) signalReserved = track => reserved(track, out _);
            }

            var exists = Getter<TController, bool>("Exists");
            var placement = Getter<TController, TPlacement?>("PlacementInfo");
            var heads = Getter<TController, THead[]>("Signals");
            var named = Getter<TController, string>("Name");
            name = controller => named((TController)controller);
            var kind = Field(typeof(TController), "Type");
            FieldInfo on = Field(typeof(TPlacement), "Track"), direction = Field(typeof(TPlacement), "Direction"), span = Field(typeof(TPlacement), "Span");
            var index = new Dictionary<Step, int>(route.Length);
            for (int i = 0; i < route.Length; i++) index[new Step(route[i].Track, route[i].Forward)] = i;
            foreach (var controller in controllers)
            {
                object placed = placement(controller);
                if (placed == null)
                {
                    if (controller.GetType().Name == "BufferStopSignalController" || !exists(controller)) continue;
                    throw new InvalidOperationException("DV Signals placement unavailable");
                }
                // Most signals are elsewhere. Rule those out by track before reading anything else.
                var track = (RailTrack)on.GetValue(placed);
                bool outward = index.TryGetValue(new Step(track, true), out int there);
                bool back = index.TryGetValue(new Step(track, false), out int returning);
                if (!outward && !back) continue;
                bool forward = Convert.ToInt32(direction.GetValue(placed)) == 1;
                if (!(forward ? outward : back) || !exists(controller)) continue;
                ref var section = ref route[forward ? there : returning];
                double at = (double)span.GetValue(placed);
                if (section.Masts == null) section.Masts = new List<Mast>();
                // The block of a main signal runs on past these, so its points can lie beyond them.
                string type = kind.GetValue(controller).ToString();
                section.Masts.Add(new Mast
                {
                    At = forward ? at : section.Length - at, Heads = heads(controller),
                    Controller = controller, Within = type == "Spacing" || type == "Shunting"
                });
            }
        }
    }
}
