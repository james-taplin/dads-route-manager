using System;
using System.Linq;
using CommsRadioAPI;
using DV;
using UnityEngine;
using UnityModManagerNet;

namespace DadsRouteManager
{
    internal sealed class Radio : AStateBehaviour
    {
        private const string Title = "Yet Another\nRoute Setter";
        private static CommsRadioMode mode;
        private static UnityModManager.ModEntry mod;
        private static float retryAfter;
        private static string registrationError;

        private readonly Func<Radio> activate;
        private readonly Func<int, Radio> scroll;
        private readonly bool live;

        internal static void SetEnabled(bool enabled, UnityModManager.ModEntry entry)
        {
            ControllerAPI.Ready -= Register;
            mod = enabled ? entry : null;
            retryAfter = 0;
            if (enabled) ControllerAPI.Ready += Register;
        }

        internal static void EnsureRegistered()
        {
            if (mode == null && mod != null && Time.unscaledTime >= retryAfter) Register();
        }

        private static void Register()
        {
            if (mode != null || mod == null) return;
            try
            {
                mode = CommsRadioMode.Create(Home());
                registrationError = null;
            }
            catch (Exception ex)
            {
                retryAfter = Time.unscaledTime + 2;
                if (registrationError != ex.Message) mod.Logger.Warning(ex.Message);
                registrationError = ex.Message;
            }
        }

        private Radio(string title, string body, string action, Func<Radio> activate,
            Func<int, Radio> scroll = null, bool live = false)
            : base(new CommsRadioState(title, body, action, buttonBehaviour:
                scroll == null ? ButtonBehaviourType.Regular : ButtonBehaviourType.Override))
        {
            this.activate = activate;
            this.scroll = scroll;
            this.live = live;
        }

        private static Radio Home() => new Radio("Yet Another", "Routes and jobs", "Route Setter", Menu);

        private static Radio Menu() => Menu(0);

        private static Radio Menu(int index)
        {
            if (Main.Pending || Main.Destination != null) return Monitor();
            var choices = new (string label, Func<Radio> open)[]
            {
                ("Route from job", Jobs),
                ("Route to track", Stations),
                ("Collect train", Standing),
                ("Last status", () => Message(Main.Status)),
                (RangeLabel(), () => { Main.CycleRange(); return Menu(4); })
            };
            return Select(Title, choices, choice => choice.label, choice => choice.open(), Home, index);
        }

        private static string RangeLabel() => "Managed distance\n" + Main.RangeLabel;

        private static Radio Message(string message) => new Radio(Title, message, "Back", Menu);

        private static Radio Select<T>(string title, T[] items, Func<T, string> label,
            Func<T, Radio> choose, Func<Radio> back, int index = 0)
        {
            bool atBack = index == items.Length;
            string body = atBack ? "Back" : label(items[index]);
            string action = atBack ? "Return" : $"Select {index + 1}/{items.Length}";
            return new Radio(title, body, action, () => atBack ? back() : choose(items[index]),
                delta => Select(title, items, label, choose, back,
                    (index + delta + items.Length + 1) % (items.Length + 1)));
        }

        private static Radio Jobs()
        {
            var legs = JobLeg.Choices().Select(leg => (job: leg.Job.ID, last: true, label: leg.Id,
                open: (Func<Radio>)(() => Heading(leg.Id, leg, Jobs))));
            // Vehicles to fetch come before the track to take them to.
            var waiting = JobLeg.ToCollect().Select(x => (x.job, x.train, x.haul, place: Waiting.Place(x.train)?.id ?? "open line"))
                .Select(x => (job: x.job.ID, last: false, label: "Collect at " + x.place + "\n" + Vehicles(x.train),
                    open: (Func<Radio>)(() => Collect(x.place, x.train, x.haul))));
            var choices = legs.Concat(waiting).OrderBy(x => x.job).ThenBy(x => x.last).ThenBy(x => x.label).ToArray();
            if (choices.Length == 0) return Message("No active job tracks");
            return Select("Select job", choices, choice => choice.job + "\n" + choice.label, choice => choice.open(), Menu);
        }

        private static string Vehicles(Trainset train) => train.cars.Count == 1 ? "1 vehicle" : train.cars.Count + " vehicles";

        private static Radio Standing()
        {
            var yards = Waiting.Trains().Select(train => (train, place: Waiting.Place(train))).Where(x => x.place != null)
                .GroupBy(x => x.place.Value.yard, x => (x.train, x.place.Value.id)).OrderBy(group => group.Key).ToArray();
            if (yards.Length == 0) return Message("No trains waiting");
            return Select("Collect at", yards, yard => yard.Key, yard =>
                Select("Train at " + yard.Key, yard.OrderBy(x => x.id).ToArray(), x => x.id + "\n" + Vehicles(x.train),
                    x => Collect(x.id, x.train, null), Standing), Menu);
        }

        private static Radio Collect(string place, Trainset train, RailTrack haul)
        {
            if (!Main.Pending && Main.CurrentRoute == null) Main.StartCollect(place, train, haul);
            return Monitor();
        }

        private static Radio Stations()
        {
            var yards = RailTrackRegistryBase.RailTracks.Where(t => t != null)
                .Distinct().Select(t => (rail: t, id: t.LogicTrack()?.ID))
                .Where(x => x.id != null && !x.id.IsGeneric() && !string.IsNullOrWhiteSpace(x.id.yardId))
                .GroupBy(x => x.id.yardId).OrderBy(group => group.Key).ToArray();
            if (yards.Length == 0) return Message("No station tracks");
            return Select("Select station", yards, yard => yard.Key, yard =>
                Tracks(yard.Key, yard.Select(x => (x.rail, x.id.FullID))), Menu);
        }

        private static Radio Tracks(string yard, System.Collections.Generic.IEnumerable<(RailTrack rail, string id)> tracks)
        {
            // Double Track 2.2.0's SM layout can give separate roads the same sign.
            var options = tracks.GroupBy(t => t.id).OrderBy(group => group.Key)
                .SelectMany(group => group.Select((track, index) =>
                {
                    string label = group.Count() == 1 ? track.id :
                        $"{track.id}  {index + 1}/{group.Count()}\n{track.rail.GetKinkedPointSet().span:F0} m";
                    return (track.rail, track.id, label);
                })).ToArray();
            return Select("Track at " + yard, options, item => item.label,
                item => Heading(item.id, null, Stations, item.rail), Stations);
        }

        private static Radio Heading(string id, JobLeg leg, Func<Radio> back, RailTrack rail = null)
        {
            return Select(id, new[] { false, true }, rear => rear ? "Start rearward" : "Start forward",
                rear =>
                {
                    if (Main.Pending || Main.CurrentRoute != null) return Monitor();
                    Main.StartRoute(id, rear, leg, rail);
                    return Monitor();
                }, back);
        }

        private static Radio Monitor() => Main.Offered ? Offer() : new Radio(Main.JobId ?? Title, Main.RadioText, "Controls", Controls, live: true);

        // Asks which route to take, or whether to take one with a reversal.
        private static Radio Offer()
        {
            var offers = Main.Offers;
            var choices = offers.Select(offer => (label: Main.Describe(offer), offer))
                .Append((label: "Cancel route", offer: null)).ToArray();
            return Select(Main.Destination, choices, choice => choice.label, choice =>
            {
                if (offers != Main.Offers) return Monitor();
                if (choice.offer != null)
                {
                    Main.Accept(choice.offer);
                    return Monitor();
                }
                Main.Cancel();
                return Home();
            }, Home);
        }

        private static Radio Controls() => Controls(0);

        private static Radio Controls(int index)
        {
            if (Main.Pending) return Monitor();
            if (Main.Destination == null) return Message(Main.Status);
            var selected = Main.CurrentRoute;
            bool wasArmed = Main.IsArmed;
            var actions = new (string label, Func<Radio> run)[]
            {
                (wasArmed ? "Pause switching" : "Enable switching", () =>
                {
                    if (wasArmed == Main.IsArmed) Main.ToggleSwitching();
                    return Monitor();
                }),
                ("Clear route", () => { Main.Cancel(); return Home(); }),
                (Guide.Map.Enabled ? "Hide map route" : "Show map route", () => { Guide.Map.Toggle(); return Monitor(); }),
                (Guide.Rail.Enabled ? "Hide route line" : "Show route line", () => { Guide.Rail.Toggle(); return Monitor(); }),
                (RangeLabel(), () => { Main.CycleRange(); return Controls(4); }),
                ("Exit radio menu", Home)
            };
            return Select(Main.Destination, actions, choice => choice.label,
                choice => selected == Main.CurrentRoute ? choice.run() : Menu(), Monitor, index);
        }

        public override AStateBehaviour OnAction(CommsRadioUtility utility, InputAction action)
        {
            if (mod == null || !mod.Active || !Main.WorldReady) return Home();
            try
            {
                if (action == InputAction.Activate) return activate();
                return scroll == null ? this : scroll(action == InputAction.Up ? 1 : -1);
            }
            catch (Exception ex)
            {
                mod.Logger.Warning(ex.GetBaseException().Message);
                return Message("Selection unavailable");
            }
        }

        public override AStateBehaviour OnUpdate(CommsRadioUtility utility)
        {
            if (mod == null || !mod.Active || !Main.WorldReady)
                return state.behaviour == ButtonBehaviourType.Regular ? this : Home();
            if (!live) return this;
            if (Main.Offered) return Monitor();
            if (!Main.Pending && Main.Destination == null) return Message(Main.Status);
            return state.lcdContent != Main.RadioText || state.lcdTitle != (Main.JobId ?? Title) ? Monitor() : this;
        }
    }
}
