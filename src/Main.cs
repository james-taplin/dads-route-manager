using System;
using System.Collections.Generic;
using System.Linq;
using DV;
using DV.Logic.Job;
using UnityEngine;
using UnityModManagerNet;

namespace DadsRouteManager
{
    public static class Main
    {
        private static string target = "";
        private static string status = "Enter a full destination track ID.";
        private static bool reverse;
        private static bool pending;
        private static bool armed;
        private static float nextUpdate;
        private static Route route;
        private static Protection protection;
        private static JobLeg leg;
        private static RailTrack selectedRail;
        private static TrainCar jobLoco;
        // Managed distance choices. Max follows the route to the first hold or required change.
        // 1.5 km matches the radius within which DV Signals keeps aspects current.
        internal const double DefaultRange = 1500;
        internal static readonly double[] RangeChoices = { 500, 1000, 1500, 2000, double.PositiveInfinity };
        internal static double ManagedRange { get; private set; } = DefaultRange;
        internal static string RangeLabel => double.IsInfinity(ManagedRange) ? "Max" : Route.Distance(ManagedRange);
        internal static string JobId => leg?.Job.ID;
        internal static bool Pending => pending;
        internal static Route CurrentRoute => route;
        internal static bool WorldReady => WorldStreamingInit.IsLoaded && AStartGameData.carsAndJobsLoadingFinished;
        public static string Destination => route?.Destination;
        public static string Status => status;
        public static bool IsArmed => armed;
        public static double? RemainingMetres => route?.MetresToEntry;
        public static double? NextJunctionMetres => route?.NextPoints;
        public static string GetHudText(TrainCar car)
        {
            if (route == null || !route.IsFor(car)) return "";
            string job = JobId == null ? "" : JobId + "  ·  ";
            string mode = armed ? "Active" : "Paused";
            return $"{mode}  ·  {job}{Destination}  ·  {route.Guidance}\n{status}";
        }
        public static IEnumerable<(RailTrack track, bool forward)> RemainingRoute =>
            route?.Remaining ?? Enumerable.Empty<(RailTrack, bool)>();

        // An optional traffic mod can veto a change without taking ownership of the points.
        public static event Func<RailTrack, string> TrackRestriction;

        internal static string ExternalHold(RailTrack track)
        {
            var checks = TrackRestriction;
            if (checks == null) return null;
            foreach (Func<RailTrack, string> check in checks.GetInvocationList())
            {
                string reason = check(track);
                if (reason != null) return reason;
            }
            return null;
        }

        public static bool Load(UnityModManager.ModEntry entry)
        {
            ManagedRange = Snap(Preferences.Load(entry));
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
            armed = true;
            target = id;
            reverse = rear;
            leg = selected;
            selectedRail = rail;
            if (leg != null) jobLoco = PlayerManager.LastLoco;
            pending = true;
        }

        private static double Snap(double range) =>
            Array.IndexOf(RangeChoices, range) >= 0 ? range : DefaultRange;

        internal static void CycleRange()
        {
            int index = Array.IndexOf(RangeChoices, ManagedRange);
            ManagedRange = RangeChoices[(index + 1) % RangeChoices.Length];
            Preferences.Save(ManagedRange);
        }

        internal static void ToggleSwitching()
        {
            if (route != null) armed = !armed;
        }

        internal static void Clear(string message)
        {
            RailGuide.Hide();
            WorldMapGuide.Clear();
            leg = null;
            selectedRail = null;
            jobLoco = null;
            route = null;
            protection = null;
            pending = armed = false;
            status = message;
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
            GUILayout.Label(status);
            if (route != null) GUILayout.Label(route.Guidance);
        }

        private static void Update(UnityModManager.ModEntry entry, float delta)
        {
            if (!entry.Active) return;
            if (WorldReady) Radio.EnsureRegistered();
            if (!pending && route == null) return;
            if (!WorldReady)
            {
                Clear("World unavailable");
                return;
            }
            RailGuide.FollowOrigin();
            if (!pending && Time.unscaledTime < nextUpdate) return;
            nextUpdate = Time.unscaledTime + 0.5f;
            try
            {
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
                    RailGuide.Hide();
                    WorldMapGuide.Clear();
                    status = "Waiting for job task";
                    return;
                }
                if (protection == null || !protection.IsCurrent()) protection = new Protection();
                status = route.Tick(protection, armed && Time.timeScale > 0, ManagedRange);
                RailGuide.Refresh(route, entry);
                WorldMapGuide.Refresh(route, entry);
                if (route.Arrived && leg == null) Clear(status);
            }
            catch (Exception ex)
            {
                string message = ex.GetBaseException().Message;
                entry.Logger.Warning("Route stopped. " + message);
                Clear(message);
            }
        }
    }

    internal sealed class Route
    {
        private const double Margin = 35;
        // A train standing at a DV Signals branch signal is usually close to its points.
        private const double StandingMargin = 10;
        private readonly TrainCar loco;
        private readonly bool reverse;
        private readonly List<Step<RailTrack>> steps;
        private readonly HashSet<RailTrack> occupied = new HashSet<RailTrack>();
        private readonly HashSet<RailTrack> area = new HashSet<RailTrack>();
        private readonly HashSet<Junction> inspected = new HashSet<Junction>();
        private int cursor;
        private readonly double[] metresFromEntry;
        private readonly int[] nextJunction;
        // Fixed by the plan, so each half-second check reads them without allocating.
        private readonly double[] lengths;
        private readonly Junction[] junctions;
        private readonly byte[] required;
        private readonly Junction.Branch[] diverging;
        private double currentSpan;
        internal double MetresToEntry { get; private set; }
        internal double? NextPoints { get; private set; }
        internal string Guidance { get; private set; } = "";
        internal string Destination { get; }
        internal int Count => steps.Count;
        internal bool IsFor(TrainCar car) => loco != null && car != null &&
            (car == loco || (loco.trainset != null && car.trainset == loco.trainset));
        internal bool Arrived => cursor == steps.Count - 1;
        internal IEnumerable<(RailTrack, bool)> Remaining => steps.Skip(cursor).Select(s => (s.Track, s.Forward));

        internal Route(string target, bool reverse, Track jobTrack = null, RailTrack rail = null)
        {
            if (target.Length == 0) throw new InvalidOperationException("Enter a track ID");
            loco = PlayerManager.LastLoco;
            this.reverse = reverse;
            var start = Position(out currentSpan);
            var matches = RailTrackRegistryBase.RailTracks
                .Where(t => t != null && (ReferenceEquals(rail, null) || t == rail))
                .Where(t => jobTrack != null ? ReferenceEquals(t.LogicTrack(), jobTrack)
                    : string.Equals(t.LogicTrack()?.ID?.FullID, target, StringComparison.OrdinalIgnoreCase))
                .Take(2).ToArray();
            if (matches.Length == 0) throw new InvalidOperationException("Destination unavailable");
            if (matches.Length > 1) throw new InvalidOperationException("Multiple tracks. Select by radio");
            Destination = target;
            steps = Planner.Find(start, matches[0], Exits, Length)
                ?? throw new InvalidOperationException("No through route in this direction");
            metresFromEntry = new double[Count];
            nextJunction = new int[Count];
            lengths = new double[Count];
            junctions = new Junction[Count];
            required = new byte[Count];
            diverging = new Junction.Branch[Count];
            nextJunction[Count - 1] = -1;
            lengths[Count - 1] = Length(steps[Count - 1].Track);
            for (int i = Count - 2; i >= 0; i--)
            {
                var step = steps[i];
                lengths[i] = Length(step.Track);
                metresFromEntry[i] = metresFromEntry[i + 1] + lengths[i];
                var junction = step.Forward ? step.Track.outJunction : step.Track.inJunction;
                nextJunction[i] = junction != null ? i : nextJunction[i + 1];
                if (junction == null) continue;
                junctions[i] = junction;
                required[i] = RequiredBranch(junction, step, steps[i + 1], out diverging[i]);
            }
            UpdateGuidance(currentSpan);
        }

        internal static string Distance(double metres) => metres < 1000 ? $"{metres:F0} m" : $"{metres / 1000:F1} km";

        private void UpdateGuidance(double span)
        {
            currentSpan = span;
            var step = steps[cursor];
            double travelled = step.Forward ? span : lengths[cursor] - span;
            MetresToEntry = Arrived ? 0 : Math.Max(0, metresFromEntry[cursor] - travelled);
            int junction = nextJunction[cursor];
            NextPoints = junction < 0 ? (double?)null : Math.Max(0, MetresToEntry - metresFromEntry[junction + 1]);
            Guidance = Arrived ? "At track" : Distance(MetresToEntry) + " to track";
            if (NextPoints.HasValue) Guidance += " / Points " + Distance(NextPoints.Value);
        }

        // Stop at the destination entrance. Each segment follows the planned branch
        // even when the switch is still protected or aligned for another train.
        internal IEnumerable<(RailTrack track, double from, double to)> GuideSegments(double range)
        {
            for (int i = cursor; i < Count - 1 && range > 0; i++)
            {
                var step = steps[i];
                double length = lengths[i];
                double from = i == cursor ? currentSpan : step.Forward ? 0 : length;
                double take = Math.Min(range, step.Forward ? length - from : from);
                if (take <= 0) continue;
                yield return (step.Track, from, step.Forward ? from + take : from - take);
                range -= take;
            }
        }

        private Step<RailTrack> Position(out double span)
        {
            if (loco == null || loco != PlayerManager.LastLoco || loco.derailed || loco.trainset == null)
                throw new InvalidOperationException("Select a locomotive on the rails");
            var bogie = reverse ? loco.RearBogie : loco.FrontBogie;
            if (bogie == null || bogie.track == null || bogie.traveller == null || bogie.TrackDirectionSign == 0)
                throw new InvalidOperationException("Locomotive position unavailable");
            span = bogie.traveller.Span;
            bool forward = (bogie.TrackDirectionSign > 0) != reverse;
            foreach (var other in loco.Bogies)
            {
                if (other?.track != bogie.track || other.traveller == null) continue;
                span = forward ? Math.Max(span, other.traveller.Span) : Math.Min(span, other.traveller.Span);
            }
            if (!(span >= 0 && span <= Length(bogie.track))) throw new InvalidOperationException("Invalid track position");
            return new Step<RailTrack>(bogie.track, forward);
        }

        private static double Length(RailTrack track) => track.GetKinkedPointSet().span;

        private static IEnumerable<Step<RailTrack>> Exits(Step<RailTrack> step)
        {
            var track = step.Track;
            if (step.Forward ? !track.outIsConnected : !track.inIsConnected) yield break;
            var branches = step.Forward ? track.GetAllOutBranches() : track.GetAllInBranches();
            if (branches == null) yield break;
            foreach (var branch in branches)
            {
                if (branch?.track == null || branch.track.GetComponent<TurntableRailTrack>() != null) continue;
                string name = branch.track.name;
                if (name.IndexOf("Abandoned", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    name.IndexOf("Derail-", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                yield return new Step<RailTrack>(branch.track, branch.first);
            }
        }

        private static byte RequiredBranch(Junction junction, Step<RailTrack> from, Step<RailTrack> to,
            out Junction.Branch diverging)
        {
            var arrival = new Junction.Branch(from.Track, !from.Forward);
            var departure = new Junction.Branch(to.Track, to.Forward);
            var side = junction.HasInBranch(arrival) ? departure : arrival;
            diverging = side;
            int index = junction.outBranches.FindIndex(branch => branch != null && branch.EqualsFields(side));
            if (index < 0 || index > byte.MaxValue) throw new InvalidOperationException("Branch unavailable");
            return (byte)index;
        }

        private static bool Leads(Junction.Branch branch, Step<RailTrack> next) =>
            branch != null && branch.first == next.Forward && branch.track == next.Track;

        // Same connection test as GetAllOut/InBranches, read from the fields so that
        // walking a long route allocates no branch lists.
        private static bool Connects(Step<RailTrack> step, Step<RailTrack> next)
        {
            var track = step.Track;
            if (step.Forward ? !track.outIsConnected : !track.inIsConnected) return false;
            var junction = step.Forward ? track.outJunction : track.inJunction;
            if (junction == null) return Leads(step.Forward ? track.outBranch : track.inBranch, next);
            bool first = !step.Forward;
            var entry = junction.inBranch;
            bool fromEntry = entry != null && entry.first == first && entry.track == track;
            foreach (var branch in junction.outBranches)
            {
                if (fromEntry ? Leads(branch, next) :
                    branch != null && branch.first == first && branch.track == track && Leads(entry, next))
                    return true;
            }
            return false;
        }

        private void SampleCars(Step<RailTrack> current, double span)
        {
            occupied.Clear();
            foreach (var car in CarSpawner.Instance.AllCars)
            {
                if (car == null || car.Bogies == null) continue;
                foreach (var bogie in car.Bogies)
                {
                    if (bogie == null || bogie.track == null) continue;
                    // Only exempt our own wheels behind the reference point on the approach.
                    if (car.trainset == loco.trainset && bogie.track == current.Track && bogie.traveller != null &&
                        (current.Forward ? bogie.traveller.Span <= span : bogie.traveller.Span >= span)) continue;
                    occupied.Add(bogie.track);
                }
            }
        }

        internal string Tick(Protection protection, bool write, double range = double.PositiveInfinity)
        {
            var current = Position(out double span);
            while (cursor < steps.Count && !steps[cursor].Equals(current)) cursor++;
            if (cursor == steps.Count) throw new InvalidOperationException("Off route. Start again");
            UpdateGuidance(span);
            if (cursor == steps.Count - 1) return "Destination track reached";
            if ((reverse ? -1 : 1) * loco.GetForwardSpeed() < -0.2f) return "Holding — moving away from route";
            SampleCars(current, span);
            double distance = 0;
            bool standing = Math.Abs(loco.GetForwardSpeed()) < 0.5f;
            // DV Signals shows red at a trailing branch, or before points further on,
            // until those points are set. Keep aligning clear points up to the next
            // signal on the route, then report the stop if it is still shown.
            string stop = null;
            bool limited = false;
            area.Clear();
            inspected.Clear();
            for (int i = cursor; i < steps.Count - 1; i++)
            {
                if (distance >= range)
                {
                    limited = true;
                    break;
                }
                var step = steps[i];
                var next = steps[i + 1];
                double length = lengths[i];
                double origin = i == cursor ? span : step.Forward ? 0 : length;
                string signal = protection.CheckSignal(step, origin);
                if (signal != null)
                {
                    if (stop != null) return stop;
                    stop = signal;
                }
                distance += step.Forward ? length - origin : origin;
                area.Add(step.Track);
                var junction = step.Forward ? step.Track.outJunction : step.Track.inJunction;
                if (junction != junctions[i] || !Connects(step, next))
                    throw new InvalidOperationException("Track layout changed");
                // Points beyond the managed distance, and the tracks past them, wait for a later check.
                if (junction != null && distance > range)
                {
                    limited = true;
                    break;
                }
                area.Add(next.Track);
                if (junction == null) continue;
                if (!inspected.Add(junction)) return "Waiting for first traversal of repeated junction";
                byte branch = required[i];
                var outs = junction.outBranches;
                if (branch >= outs.Count || outs[branch] == null || !outs[branch].EqualsFields(diverging[i]))
                    throw new InvalidOperationException("Track layout changed");
                area.Add(junction.inBranch.track);
                foreach (var other in outs) area.Add(other.track);
                string reason = protection.CheckArea(junction, area, occupied);
                if (reason != null) return $"Holding at {distance:F0} m — {reason}";
                if (junction.selectedBranch == branch)
                {
                    area.Clear();
                    continue;
                }
                if (distance < (standing ? StandingMargin : Margin)) return stop ?? "Holding — too close to change points";
                if (!write) return $"Points need alignment at {distance:F0} m" + (stop == null ? "" : " — " + stop);
                junction.Switch(Junction.SwitchMode.REGULAR, branch);
                return junction.selectedBranch == branch ? $"Aligned points at {distance:F0} m" : "Switch declined";
            }
            string hold = protection.CheckArea(null, area, occupied);
            if (hold != null || stop != null) return hold ?? stop;
            return limited ? $"Monitoring {Distance(range)} ahead — section {cursor + 1}/{Count}"
                : $"Monitoring towards {Destination} — section {cursor + 1}/{Count}";
        }
    }
}
