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
                ("Last status", () => Message(Main.Status)),
                (RangeLabel(), () =>
                {
                    Main.CycleRange();
                    return Menu(3);
                })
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
            var legs = JobLeg.Choices().OrderBy(x => x.Job.ID).ThenBy(x => x.Id).ToArray();
            if (legs.Length == 0) return Message("No active job tracks");
            return Select("Select job", legs, leg => leg.Job.ID + "\n" + leg.Id,
                leg => Heading(leg.Id, leg, Jobs), Menu);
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

        private static string summary, summaryDestination, summaryGuidance, summaryStatus;
        private static int summaryFlags = -1;

        // OnUpdate runs every frame while the monitor shows. Rebuild the text only when
        // the half-second update has produced new strings.
        private static string Summary()
        {
            string destination = Main.Destination;
            string guidance = Main.CurrentRoute?.Guidance;
            string status = Main.Status;
            int flags = (Main.Pending ? 1 : 0) | (Main.IsArmed ? 2 : 0);
            if (summary != null && flags == summaryFlags && ReferenceEquals(destination, summaryDestination) &&
                ReferenceEquals(guidance, summaryGuidance) && ReferenceEquals(status, summaryStatus))
                return summary;
            summaryFlags = flags;
            summaryDestination = destination;
            summaryGuidance = guidance;
            summaryStatus = status;
            return summary = Main.Pending ? "Planning" :
                (Main.IsArmed ? "Active" : "Paused") + " " + destination + "\n" + guidance + "\n" + status;
        }

        private static Radio Monitor() => new Radio(Main.JobId ?? Title, Summary(), "Controls", Controls, live: true);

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
                ("Clear route", () => { Main.Clear("Route cleared"); return Home(); }),
                (WorldMapGuide.Enabled ? "Hide map route" : "Show map route", () =>
                {
                    WorldMapGuide.Toggle();
                    return Monitor();
                }),
                (RailGuide.Enabled ? "Hide route line" : "Show route line", () =>
                {
                    RailGuide.Toggle();
                    return Monitor();
                }),
                (RangeLabel(), () =>
                {
                    Main.CycleRange();
                    return Controls(4);
                }),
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
            if (!Main.Pending && Main.Destination == null) return Message(Main.Status);
            if (state.lcdContent != Summary() || state.lcdTitle != (Main.JobId ?? Title)) return Monitor();
            return this;
        }
    }
}
