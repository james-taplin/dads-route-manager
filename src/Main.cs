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

        private static string target = "";
        private static bool reverse;
        private static bool pending;
        private static bool armed;
        private static float nextCheck;
        private static Route route;
        private static JobLeg leg;
        private static TrainCar jobLoco;
        private static RailTrack selectedRail;
        private static string message = "Enter a full destination track ID."; // null while the route reports
        private static string hudText, radioText; // composed when read, dropped when anything changes
        private static readonly List<Func<RailTrack, string>> restrictions = new List<Func<RailTrack, string>>();

        internal static double ManagedRange { get; private set; } = DefaultRange;
        internal static string RangeLabel => double.IsInfinity(ManagedRange) ? "Max" : Route.Distance(ManagedRange);
        internal static string JobId => leg?.Job.ID;
        internal static bool Pending => pending;
        internal static Route CurrentRoute => route;
        internal static bool WorldReady => WorldStreamingInit.IsLoaded && AStartGameData.carsAndJobsLoadingFinished;
        private static string Mode => armed ? "Active" : "Paused";

        public static string Destination => route?.Destination;
        public static string Status => message ?? route.Status;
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

        internal static void CycleRange()
        {
            ManagedRange = RangeChoices[(Array.IndexOf(RangeChoices, ManagedRange) + 1) % RangeChoices.Length];
            Preferences.Save(ManagedRange);
        }

        internal static void ToggleSwitching()
        {
            if (route != null) armed = !armed;
            hudText = radioText = null;
        }

        internal static void Clear(string reason)
        {
            Guide.Rail.Hide();
            Guide.Map.Hide();
            leg = null;
            selectedRail = null;
            jobLoco = null;
            route = null;
            pending = armed = false;
            message = reason;
            hudText = radioText = null;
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
                if (GUILayout.Button(armed ? "Pause switching" : "Enable progressive switching")) ToggleSwitching();
                if (GUILayout.Button("Clear route")) Clear("Route cleared");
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
                return;
            }
            Radio.EnsureRegistered();
            if (!pending && (route == null || Time.unscaledTime < nextCheck)) return;
            nextCheck = Time.unscaledTime + CheckInterval;
            try
            {
                Check(entry);
            }
            catch (Exception ex)
            {
                string reason = ex.GetBaseException().Message;
                entry.Logger.Warning("Route stopped. " + reason);
                Clear(reason);
            }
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
            if (pending)
            {
                pending = false;
                route = new Route(target, reverse, leg?.Track, selectedRail);
                selectedRail = null;
            }
            if (leg != null && route.Arrived)
            {
                Guide.Rail.Hide();
                Guide.Map.Hide();
                message = "Waiting for job task";
                return;
            }
            message = null;
            route.Check(armed && Time.timeScale > 0, ManagedRange);
            Guide.Rail.Refresh(route, entry);
            Guide.Map.Refresh(route, entry);
            if (route.Arrived && leg == null) Clear(Status);
        }
    }
}
