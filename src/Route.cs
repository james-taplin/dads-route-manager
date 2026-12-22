using System;
using System.Collections.Generic;
using DV;
using DV.Logic.Job;

namespace DadsRouteManager
{
    // One planned track and everything a check reads about it. Resolved once when the route is
    // planned, so a check over many kilometres looks nothing up and allocates nothing.
    internal struct Section
    {
        internal RailTrack Track;
        internal bool Forward;
        internal double Length;
        internal double ToEntry; // from the start of this track to the destination entrance
        internal HashSet<Bogie> Wheels; // the game's own live record of what stands on the track
        internal List<Mast> Masts; // DV Signals facing the train
        internal Junction Points; // at the far end
        internal Leg[] Legs; // of those points, single end first. Null for a plain joint
        internal byte Branch; // the setting the route needs
        internal int Earlier; // the previous section through the same points, or -1
        internal int NextPoints; // this or the next section that ends at points, or -1
    }

    // One of the tracks that meet at a set of points.
    internal readonly struct Leg
    {
        internal readonly RailTrack Track;
        internal readonly HashSet<Bogie> Wheels;
        private readonly bool first;

        internal Leg(Junction.Branch branch)
        {
            Track = branch?.track;
            Wheels = Track == null ? null : Track.BogiesOnTrack();
            first = branch != null && branch.first;
        }

        internal bool Is(Junction.Branch branch) =>
            branch == null ? Track is null : ReferenceEquals(branch.track, Track) && branch.first == first;
    }

    internal sealed class Route
    {
        private const string Occupied = "Occupied track";
        private const string Stop = "DV Signals stop";
        private const double Margin = 35;
        // A train standing at a DV Signals branch signal is usually close to its points.
        private const double StandingMargin = 10;

        private readonly TrainCar loco;
        private readonly bool reverse;
        private readonly Section[] sections;
        private Protection protection;
        private double span;
        // The latest outcome. The text is only put together when something reads it.
        private string format = "Planning", detail, text;
        private double metres;

        internal string Destination { get; }
        internal int Cursor { get; private set; }
        internal double MetresToEntry { get; private set; }
        internal double Length => sections[0].ToEntry; // from the start of the first track
        internal int Count => sections.Length;
        internal bool Arrived => Cursor == sections.Length - 1;

        internal double? NextPoints
        {
            get
            {
                int next = sections[Cursor].NextPoints;
                return next < 0 ? (double?)null : Math.Max(0, MetresToEntry - sections[next + 1].ToEntry);
            }
        }

        internal string Guidance => Arrived ? "At track" : Distance(MetresToEntry) + " to track" +
            (NextPoints is double points ? " / Points " + Distance(points) : "");

        internal string Status => text ??
            (text = string.Format(format, metres, detail, Cursor + 1, Count, Distance(metres)));

        internal IEnumerable<(RailTrack, bool)> Remaining
        {
            get
            {
                for (int i = Cursor; i < sections.Length; i++) yield return (sections[i].Track, sections[i].Forward);
            }
        }

        internal Route(string target, bool reverse, Track jobTrack = null, RailTrack rail = null)
        {
            if (target.Length == 0) throw new InvalidOperationException("Enter a track ID");
            Destination = target;
            loco = PlayerManager.LastLoco;
            this.reverse = reverse;
            var start = Position();
            var goal = jobTrack != null ? jobTrack.RailTrack() : Named(target, rail);
            if (goal == null) throw new InvalidOperationException("Destination unavailable");
            var path = Planner.Find(start, goal) ?? throw new InvalidOperationException("No through route in this direction");
            sections = new Section[path.Count];
            var passed = new Dictionary<Junction, int>();
            int points = -1;
            for (int i = path.Count - 1; i >= 0; i--)
            {
                ref var section = ref sections[i];
                section.Track = path[i].Track;
                section.Forward = path[i].Forward;
                section.Length = Planner.Length(section.Track);
                section.Wheels = section.Track.BogiesOnTrack();
                section.Earlier = -1;
                if (i < path.Count - 1)
                {
                    section.ToEntry = sections[i + 1].ToEntry + section.Length;
                    section.Points = section.Forward ? section.Track.outJunction : section.Track.inJunction;
                    if (section.Points != null)
                    {
                        Resolve(ref section, path[i + 1]);
                        if (passed.TryGetValue(section.Points, out int later)) sections[later].Earlier = i;
                        passed[section.Points] = points = i;
                    }
                }
                section.NextPoints = points;
            }
            MeasureProgress();
        }

        internal static string Distance(double metres) => metres < 1000 ? $"{metres:F0} m" : $"{metres / 1000:F1} km";

        internal bool IsFor(TrainCar car) => loco != null && car != null &&
            (car == loco || loco.trainset != null && car.trainset == loco.trainset);

        private static RailTrack Named(string target, RailTrack selected)
        {
            RailTrack match = null;
            foreach (var track in RailTrackRegistryBase.RailTracks)
            {
                if (track == null || !(selected is null) && track != selected) continue;
                // Composing every full ID is slow, so rule out the other yards first.
                var id = track.LogicTrack()?.ID;
                if (id?.yardId == null || !target.StartsWith(id.yardId, StringComparison.OrdinalIgnoreCase) ||
                    !string.Equals(id.FullID, target, StringComparison.OrdinalIgnoreCase)) continue;
                if (match != null) throw new InvalidOperationException("Multiple tracks. Select by radio");
                match = track;
            }
            return match;
        }

        private static void Resolve(ref Section section, Step next)
        {
            var points = section.Points;
            var outs = points.outBranches;
            section.Legs = new Leg[outs.Count + 1];
            section.Legs[0] = new Leg(points.inBranch);
            for (int i = 0; i < outs.Count; i++) section.Legs[i + 1] = new Leg(outs[i]);
            // The setting that matters is the leg away from the single end.
            var side = Planner.Joins(points.inBranch, section.Track, !section.Forward)
                ? next : new Step(section.Track, !section.Forward);
            int branch = Planner.IndexOf(outs, side.Track, side.Forward);
            if (branch < 0 || branch > byte.MaxValue) throw new InvalidOperationException("Branch unavailable");
            section.Branch = (byte)branch;
        }

        // Any bogie of the locomotive can be the leading one on the track.
        private Step Position()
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
            if (!(span >= 0 && span <= Planner.Length(bogie.track))) throw new InvalidOperationException("Invalid track position");
            return new Step(bogie.track, forward);
        }

        private double Travelled => sections[Cursor].Forward ? span : sections[Cursor].Length - span;

        private void MeasureProgress() => MetresToEntry = Arrived ? 0 : Math.Max(0, sections[Cursor].ToEntry - Travelled);

        // The planned path at a distance before the destination entrance, even where points are
        // held or set for another train. Callers work towards the destination, carrying the section.
        internal RailTrack Locate(double toEntry, ref int section, out double at)
        {
            while (section < sections.Length - 2 && sections[section + 1].ToEntry >= toEntry) section++;
            ref var found = ref sections[section];
            double travelled = Math.Max(0, Math.Min(found.Length, found.ToEntry - toEntry));
            at = found.Forward ? travelled : found.Length - travelled;
            return found.Track;
        }

        private void Report(string format, double metres = 0, string detail = null)
        {
            this.format = format;
            this.metres = metres;
            this.detail = detail;
            text = null;
        }

        // Follows the train, then the route ahead of it, and changes at most one set of points.
        internal void Check(bool write, double range = double.PositiveInfinity)
        {
            var here = Position();
            while (Cursor < sections.Length &&
                !(ReferenceEquals(sections[Cursor].Track, here.Track) && sections[Cursor].Forward == here.Forward)) Cursor++;
            if (Cursor == sections.Length) throw new InvalidOperationException("Off route. Start again");
            MeasureProgress();
            float speed = loco.GetForwardSpeed();
            if (Arrived) Report("Destination track reached");
            else if ((reverse ? -speed : speed) < -0.2f) Report("Holding — moving away from route");
            else
            {
                if (protection == null || !protection.IsCurrent()) protection = new Protection(sections);
                LookAhead(write, range, Math.Abs(speed) < 0.5f ? StandingMargin : Margin);
            }
        }

        private void LookAhead(bool write, double range, double margin)
        {
            double ahead = 0;
            bool stop = false, limited = false;
            string hold = Inspect(null, sections[Cursor].Track, sections[Cursor].Wheels);
            for (int i = Cursor; i < sections.Length - 1; i++)
            {
                limited = ahead >= range;
                if (limited) break;
                ref var step = ref sections[i];
                ref var next = ref sections[i + 1];
                // DV Signals shows red at a trailing branch, or before points further on, until
                // those points are set. Keep aligning clear points up to the next signal on the
                // route, then report the stop if it is still shown.
                if (step.Masts != null && protection.Stops(step.Masts, i == Cursor ? Travelled : 0))
                {
                    if (stop)
                    {
                        Report(Stop);
                        return;
                    }
                    stop = true;
                }
                ahead = MetresToEntry - next.ToEntry;
                var points = step.Forward ? step.Track.outJunction : step.Track.inJunction;
                if (!ReferenceEquals(points, step.Points)) throw LayoutChanged();
                if (step.Legs == null)
                {
                    if (!Planner.Joins(step.Forward ? step.Track.outBranch : step.Track.inBranch, next.Track, next.Forward))
                        throw LayoutChanged();
                    hold = Inspect(hold, next.Track, next.Wheels);
                    continue;
                }
                // Points beyond the managed distance, and the tracks past them, wait for a later check.
                limited = ahead > range;
                if (limited) break;
                var outs = points.outBranches;
                if (outs.Count != step.Legs.Length - 1) throw LayoutChanged();
                for (int k = 0; k < step.Legs.Length; k++)
                {
                    ref var leg = ref step.Legs[k];
                    if (!leg.Is(k == 0 ? points.inBranch : outs[k - 1])) throw LayoutChanged();
                    if (!ReferenceEquals(leg.Track, step.Track)) hold = Inspect(hold, leg.Track, leg.Wheels);
                }
                if (step.Earlier >= Cursor)
                {
                    Report("Waiting for first traversal of repeated junction");
                    return;
                }
                hold = hold ?? protection.Hold(points);
                if (hold == null && points.selectedBranch == step.Branch) continue;
                if (hold != null) Report("Holding at {0:F0} m — {1}", ahead, hold);
                else if (ahead < margin) Report(stop ? Stop : "Holding — too close to change points");
                else if (!write) Report(stop ? "Points need alignment at {0:F0} m — " + Stop : "Points need alignment at {0:F0} m", ahead);
                else if (points == null) throw LayoutChanged(); // removed from the world since planning
                else
                {
                    points.Switch(Junction.SwitchMode.REGULAR, step.Branch);
                    Report(points.selectedBranch == step.Branch ? "Aligned points at {0:F0} m" : "Switch declined", ahead);
                }
                return;
            }
            if (hold != null || stop) Report("{1}", detail: hold ?? Stop);
            else if (limited) Report("Monitoring {4} ahead — section {2}/{3}", range);
            else Report("Monitoring towards {1} — section {2}/{3}", detail: Destination);
        }

        private static Exception LayoutChanged() => new InvalidOperationException("Track layout changed");

        // Keeps the first reason found since the last points, except that traffic outranks the rest.
        private string Inspect(string hold, RailTrack track, HashSet<Bogie> wheels) =>
            ReferenceEquals(hold, Occupied) || wheels != null && wheels.Count > 0 && HasTraffic(track, wheels)
                ? Occupied : hold ?? protection.Hold(track);

        // Only our own wheels behind the leading ones are expected, on the track we are leaving.
        private bool HasTraffic(RailTrack track, HashSet<Bogie> wheels)
        {
            ref var here = ref sections[Cursor];
            foreach (var bogie in wheels)
            {
                if (bogie == null || bogie.track != track) continue;
                bool ours = ReferenceEquals(track, here.Track) && bogie.traveller != null && bogie.Car?.trainset == loco.trainset;
                if (!ours || (here.Forward ? bogie.traveller.Span > span : bogie.traveller.Span < span)) return true;
            }
            return false;
        }
    }
}
