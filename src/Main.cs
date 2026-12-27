using System;
using System.Collections.Generic;
using System.Linq;
using DV;
using UnityEngine;
using UnityModManagerNet;

namespace DadsRouteManager
{
    public static class Main
    {
        private const float CheckInterval = 0.5f;
        // Max follows the route to the first hold or required change. 1.5 km matches the radius
        // within which DV Signals keeps aspects current.
        internal const double DefaultRange = 1500;
        internal static readonly double[] RangeChoices = { 500, 1000, 1500, 2000, 5000, double.PositiveInfinity };
        private const double Easier = 0.25; // percent off the steepest climb that makes an easier route worth offering

        private static string target = "";
        private static bool reverse;
        private static bool pending;
        private static bool armed;
        // What the driver has to choose from or agree to before switching starts, or null. The first
        // of them is the current route.
        private static Route[] offers;
        private static Choice? choice; // the driver's, once asked. The later stops of a job keep to it
        private static float nextCheck;
        private static Route route;
        private static JobLeg leg;
        private static TrainCar jobLoco;
        private static RailTrack selectedRail;
        private static TrainCar collect; // of the train to couple to, instead of a destination track
        private static RailTrack haul; // where that train has to go, if known
        private const string Waiting = "Waiting for job task";
        private static string message = "Enter a full destination track ID."; // null while the route reports
        private static string hudText, radioText; // composed when read, dropped when anything changes
        private static readonly List<Func<RailTrack, string>> restrictions = new List<Func<RailTrack, string>>();
        private static UnityModManager.ModEntry.ModLogger log;
        private static (string, string, Junction, object, object)? logged; // the last outcome in the log
        private static int aligned; // sets of points in the log

        internal static double ManagedRange { get; private set; } = DefaultRange;
        internal static string RangeLabel => double.IsInfinity(ManagedRange) ? "Max" : Route.Distance(ManagedRange);
        internal static string JobId => leg?.Job.ID;
        internal static bool Pending => pending;
        internal static Route CurrentRoute => route;
        internal static bool Offered => offers != null;
        internal static Route[] Offers => offers;
        internal static bool WorldReady => WorldStreamingInit.IsLoaded && AStartGameData.carsAndJobsLoadingFinished;
        private static string Mode => armed ? "Active" : "Paused";

        public static string Destination => route?.Destination;
        public static string Status => message ?? (Offered ? "Choose on the radio to start" : route.Status);
        public static bool IsArmed => armed;
        public static double? RemainingMetres => route?.MetresToEntry;
        public static double? NextJunctionMetres => route?.NextPoints;
        public static IEnumerable<(RailTrack track, bool forward)> RemainingRoute =>
            route?.Remaining ?? Enumerable.Empty<(RailTrack, bool)>();

        // An optional traffic mod can veto a change without taking ownership of the points.
        public static event Func<RailTrack, string> TrackRestriction
        {
            add { if (value != null) restrictions.Add(value); }
            remove { restrictions.Remove(value); }
        }

        // Dad's Route HUD finds this by name.
        public static string GetHudText(TrainCar car)
        {
            if (route == null || !route.IsFor(car)) return "";
            return hudText ?? (hudText = Mode + "  ·  " + (leg == null ? "" : JobId + "  ·  ") +
                Destination + "  ·  " + route.Guidance + "\n" + Status);
        }

        internal static string RadioText => radioText ?? (radioText = pending ? "Planning"
            : Mode + " " + Destination + "\n" + route?.Guidance + "\n" + Status);

        internal static string Restriction(RailTrack track)
        {
            for (int i = 0; i < restrictions.Count; i++)
            {
                string reason = restrictions[i](track);
                if (reason != null) return reason;
            }
            return null;
        }

        public static bool Load(UnityModManager.ModEntry entry)
        {
            log = entry.Logger;
            double saved = Preferences.Load(entry);
            ManagedRange = RangeChoices.Contains(saved) ? saved : DefaultRange;
            entry.OnToggle = (_, enabled) =>
            {
                Clear("Ready");
                Radio.SetEnabled(enabled, entry);
                return true;
            };
            entry.OnGUI = Draw;
            entry.OnUpdate = Update;
            return true;
        }

        internal static string Describe(Route offer)
        {
            string distance = Route.Distance(offer.MetresToEntry) +
                (offer.Reversing ? " then " + Route.Distance(offer.AfterReversing) : "");
            if (offer.Waiting != null)
                return $"Leave {offer.Waiting.Side}{(offer.Leading ? "" : " in reverse")}\n{(offer.Stops == 0 ? "Direct" : Stops(offer))}, " +
                    $"{Route.Distance(offer.MetresToEntry + offer.AfterReversing)}, {Minutes(offer)}\nStart {(offer.Rear ? "rearward" : "forward")}";
            if (offers.Length == 1) return $"Via reversal, {Stops(offer)}\n{distance}";
            return $"{offer.Choice}, {Minutes(offer)}\n{distance}{(offer.Reversing ? ", " + Stops(offer) : "")}\nClimb {offer.Steepest:F1}%";
        }

        private static string Stops(Route planned) => planned.Stops == 1 ? "1 stop" : planned.Stops + " stops";

        private static string Minutes(Route planned) => $"{Math.Max(1, planned.Seconds / 60):F0} min";

        internal static void Accept(Route offer)
        {
            if (offers.Length > 1) choice = offer.Choice;
            route = offer;
            offers = null;
            armed = true;
            hudText = radioText = null;
            log.Log("Driver chose this route: " + Summary());
        }

        internal static void StartRoute(string id, bool rear, JobLeg selected = null, RailTrack rail = null)
        {
            Clear("Planning");
            target = id;
            reverse = rear;
            leg = selected;
            selectedRail = rail;
            jobLoco = PlayerManager.LastLoco;
            pending = armed = true;
        }

        // Couple to a standing train. The driver chooses which way to leave with it.
        internal static void StartCollect(string name, Trainset train, RailTrack haul = null)
        {
            Clear("Planning");
            target = name;
            collect = train.firstCar;
            Main.haul = haul;
            pending = armed = true;
        }

        internal static void CycleRange()
        {
            ManagedRange = RangeChoices[(Array.IndexOf(RangeChoices, ManagedRange) + 1) % RangeChoices.Length];
            Preferences.Save(ManagedRange);
        }

        internal static void ToggleSwitching()
        {
            if (route == null || Offered) return;
            armed = !armed;
            hudText = radioText = null;
            log.Log("Switching " + (armed ? "enabled" : "paused"));
        }

        internal static void Clear(string reason)
        {
            Guide.Rail.Hide();
            Guide.Map.Hide();
            leg = null;
            selectedRail = haul = null;
            collect = null;
            jobLoco = null;
            route = null;
            offers = null;
            choice = null;
            pending = armed = false;
            message = reason;
            hudText = radioText = null;
        }

        // By the driver.
        internal static void Cancel()
        {
            Clear("Route cleared");
            log.Log("Route cleared");
        }

        private static void Draw(UnityModManager.ModEntry entry)
        {
            GUILayout.Label("Destination track ID (e.g. GF-D-5-I)");
            if (pending) GUILayout.Label("Planning " + target);
            else if (route == null)
            {
                target = GUILayout.TextField(target, 64);
                reverse = GUILayout.Toggle(reverse, "Start towards the rear of the locomotive");
                if (GUILayout.Button("Start route")) StartRoute(target.Trim(), reverse);
            }
            else
            {
                GUILayout.Label(route.Destination + "  •  " + route.Count + " track sections");
                if (leg != null) GUILayout.Label(leg.Job.ID);
                if (Offered)
                {
                    foreach (var offer in offers)
                    {
                        if (!GUILayout.Button("Start: " + Describe(offer).Replace("\n", ", "))) continue;
                        Accept(offer);
                        break;
                    }
                }
                else if (GUILayout.Button(armed ? "Pause switching" : "Enable progressive switching")) ToggleSwitching();
                if (GUILayout.Button("Clear route")) Cancel();
            }
            if (GUILayout.Button("Managed distance: " + RangeLabel)) CycleRange();
            GUILayout.Label(Status);
            if (route != null) GUILayout.Label(route.Guidance);
        }

        private static void Update(UnityModManager.ModEntry entry, float delta)
        {
            if (!WorldReady)
            {
                if (pending || route != null) Clear("World unavailable");
                Survey.Forget();
                return;
            }
            Radio.EnsureRegistered();
            if (!pending && (route == null || Time.unscaledTime < nextCheck)) return;
            nextCheck = Time.unscaledTime + CheckInterval;
            try
            {
                Check(entry);
            }
            catch (JobDoneException ex)
            {
                log.Log("Route ended. " + ex.Message);
                Clear(ex.Message);
            }
            catch (Exception ex)
            {
                string reason = ex.GetBaseException().Message;
                // The reasons given here say enough. Anything else is a fault to look into.
                log.Warning($"Route to {target} stopped. " + (ex is InvalidOperationException ? reason.Replace('\n', ' ') : ex.ToString()));
                Clear(reason);
            }
        }

        private static void Plan()
        {
            pending = false;
            if (!(collect is null))
            {
                if (collect == null) throw new InvalidOperationException("Waiting train is gone");
                offers = Route.Collect(target, collect.trainset, haul);
                route = offers[0];
            }
            else
            {
                route = Route.Plan(target, reverse, leg?.Track, selectedRail, choice ?? Choice.Fastest);
                offers = route.Reversing ? new[] { route } : null;
                if (choice == null)
                {
                    var easiest = Route.Plan(target, reverse, leg?.Track, selectedRail, Choice.Easiest);
                    if (easiest.Steepest < route.Steepest - Easier) offers = new[] { route, easiest };
                }
            }
            selectedRail = null;
            logged = null;
            aligned = 0;
            log.Log("Route planned " + Summary());
            if (offers == null) return;
            armed = false;
            log.Log("Waiting for the driver: " + string.Join(" / ", offers.Select(offer => Describe(offer).Replace("\n", ", "))));
        }

        private static string Summary() => (route.Waiting == null ? "to " + Destination : $"to couple at {Destination} and leave {route.Waiting.Side}") +
            $"{(leg == null ? "" : " for " + JobId)}, {(route.Rear ? "rearward" : "forward")}, " +
            $"{route.Choice.ToString().ToLowerInvariant()}: {Route.Distance(route.MetresToEntry)}" +
            (route.Reversing ? $" to the first of {Stops(route)}, then {Route.Distance(route.AfterReversing)}" : "") +
            $", {Minutes(route)}, climb {route.Steepest:F1}%. Train of {route.Train}";

        // Each change of outcome once, and every set of points.
        private static void Record()
        {
            if (Offered) return;
            var outcome = route.Outcome;
            if (route.Aligned != aligned)
            {
                aligned = route.Aligned;
                logged = null;
            }
            else if (Nullable.Equals(outcome, logged)) return;
            else logged = outcome;
            log.Log(route.Explained);
        }

        private static void Check(UnityModManager.ModEntry entry)
        {
            hudText = radioText = null;
            if (leg != null)
            {
                if (jobLoco == null || jobLoco != PlayerManager.LastLoco || jobLoco.derailed)
                    throw new InvalidOperationException("Job locomotive changed");
                var next = leg.Resolve(pending);
                if (next != leg)
                {
                    leg = next;
                    target = leg.Id;
                    pending = true;
                }
            }
            if (pending) Plan();
            if (leg != null && route.Arrived)
            {
                Guide.Rail.Hide();
                Guide.Map.Hide();
                if (message != Waiting) log.Log(Waiting);
                message = Waiting;
                return;
            }
            message = null;
            route.Check(armed && Time.timeScale > 0, ManagedRange);
            if (route.TrainChanged && (route.Reversing || route.Waiting != null) && !route.Arrived)
            {
                // A longer or shorter train needs a different stop.
                selectedRail = route.Target;
                Plan();
                route.Check(false, ManagedRange);
            }
            else if (route.ReadyToReverse && !Offered)
            {
                var onward = route.Reversed();
                reverse = !reverse;
                route = onward;
                logged = null;
                aligned = 0;
                log.Log("Reversing. Now " + Summary());
                route.Check(armed && Time.timeScale > 0, ManagedRange);
            }
            Record();
            Guide.Rail.Refresh(route, entry);
            Guide.Map.Refresh(route, entry);
            if (route.Arrived && leg == null) Clear(Status);
        }
    }
}
