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
        private const string Limited = "Monitoring {4} ahead — section {2}/{3}";
        private const string Clear = "Monitoring towards {1} — section {2}/{3}";
        private const double Margin = 35;
        // A train standing at a DV Signals branch signal is usually close to its points.
        private const double StandingMargin = 10;

        // On the way to a reversal the whole train has to pass the points it will come back through.
        // The stop leaves the last wheels a little beyond the least distance that is accepted.
        private const double StopMargin = 15, ClearMargin = 12;

        private readonly TrainCar loco;
        private readonly bool reverse;
        private readonly RailTrack goal;
        private readonly int turn; // the first section beyond the points to come back through, or -1
        private readonly Move onward; // after coming back through them
        private readonly Waiting waiting; // the train to couple to at the end of it all, if any
        private readonly double overhang; // of the two couplers beyond the last wheels
        private double stop; // for the leading wheels, from the start of the last section
        private bool coupled;
        private int end; // the section the last wheels stand on once clear
        private Trainset train; // as last seen. Coupling and uncoupling replace it
        private readonly Section[] sections;
        private Protection protection;
        private double span;
        // The latest outcome. The text is only put together when something reads it.
        private string format = "Planning", detail, text;
        private double metres;
        // What it was about, for the log: the points, the nearest red signal and the one that ended the look ahead.
        private Junction about;
        private object red, second;
        private double aboutAt, redAt, secondAt;

        internal string Destination { get; }
        internal int Cursor { get; private set; }
        internal double MetresToEntry { get; private set; }
        internal double Length => sections[0].ToEntry; // from the start of the first track
        internal int Count => sections.Length;
        internal bool Arrived => coupled || waiting == null && turn < 0 && Cursor == sections.Length - 1;
        // Another move follows. This one ends at a stop beyond the points, not at the destination.
        internal bool Reversing => turn >= 0;
        internal bool Rear => reverse; // of the locomotive, whether it runs that way
        internal bool ReadyToReverse { get; private set; }
        internal double AfterReversing { get; } // from this stop to the destination, or to the waiting train
        internal int Stops { get; } // to reverse at
        internal Waiting Waiting => waiting;
        private bool Coupling => waiting != null && turn < 0;
        // A longer or shorter train needs other stops, and is no longer the one to couple with.
        internal bool TrainChanged { get; private set; }
        internal double Seconds { get; private set; } // as planned, at the speed the curves allow
        internal double Steepest { get; private set; } // climb on the way, in percent
        internal Choice Choice { get; }
        internal int Aligned { get; private set; } // sets of points changed so far

        // What the last check found, without the distance, or null when nothing is in the way.
        internal (string, string, Junction, object, object)? Outcome =>
            format == Limited || format == Clear ? ((string, string, Junction, object, object)?)null : (format, detail, about, red, second);

        // The status, with the names of the points and signals behind it.
        internal string Explained
        {
            get
            {
                var parts = new List<string>();
                if (about != null) parts.Add($"points {about.junctionData.junctionIdLong} at {aboutAt:F0} m");
                if (red != null) parts.Add($"signal {protection.Name(red)} red at {redAt:F0} m");
                if (second != null) parts.Add($"signal {protection.Name(second)} red at {secondAt:F0} m, points beyond it wait");
                else if (about != null && ReferenceEquals(format, Stop)) parts.Add("too close to change points");
                else if (ReferenceEquals(detail, Stop)) parts.Add("no points left to set in range");
                return parts.Count == 0 ? Status : Status + " (" + string.Join(", ", parts) + ")";
            }
        }

        internal double? NextPoints
        {
            get
            {
                int next = sections[Cursor].NextPoints;
                return next < 0 ? (double?)null : Math.Max(0, MetresToEntry - sections[next + 1].ToEntry);
            }
        }

        internal string Guidance => Arrived ? "At track" : Distance(MetresToEntry) +
            (Reversing ? Stops > 1 ? " to first of " + Stops + " stops" : " to stop" : Coupling ? " to train" : " to track") +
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

        // A direct route.
        internal Route(string target, bool reverse, Track jobTrack = null, RailTrack rail = null)
            : this(target, reverse, Goal(target, jobTrack, rail), Choice.Fastest) { }

        private Route(string target, bool reverse, RailTrack goal, Choice choice, Move move = null, Waiting waiting = null)
        {
            Destination = target;
            loco = PlayerManager.LastLoco;
            this.reverse = reverse;
            this.goal = goal;
            Choice = choice;
            var start = Position(reverse, out span);
            train = loco.trainset;
            var path = move?.Path ?? Planner.Find(start, goal, choice) ?? throw new NoRouteException("No through route in this direction");
            turn = move?.Turn ?? -1;
            onward = move?.Next;
            this.waiting = waiting;
            if (waiting != null)
            {
                bool end = reverse;
                var lead = train.cars.Count > 1 ? End(loco, ref end) : loco;
                overhang = Waiting.Beyond(lead, end) + waiting.Overhang;
            }
            stop = Reversing ? move.Stop : Coupling ? waiting.At - overhang : 0;
            for (var next = onward; next != null; next = next.Next)
            {
                Stops++;
                AfterReversing += next.Distance;
            }
            if (waiting != null && Reversing) AfterReversing -= overhang;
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
                section.ToEntry = stop;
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
            // A train already standing on the points starts some way along.
            if (Reversing) Follow(start);
            MeasureProgress();

            Seconds = Stops * Shunting.Stopping;
            double from = Travelled / sections[Cursor].Length;
            int first = Cursor;
            for (var each = move ?? new Move { Path = path }; each != null; each = each.Next)
            {
                int end = each.Path.Count - 1;
                double to = each.Turn < 0 ? 1 : each.Stop / Planner.Length(each.Path[end].Track);
                for (int i = first; i <= end; i++) Add(each.Path[i], (i == end ? to : 1) - (i == first ? from : 0));
                first = 0;
                from = 0;
                // Then back over the tracks beyond the points.
                for (int i = end; each.Turn >= 0 && i >= each.Turn; i--)
                    Add(new Step(each.Path[i].Track, !each.Path[i].Forward), i == end ? to : 1);
            }

            void Add(Step step, double share)
            {
                var line = Survey.Of(step.Track);
                if (!ReferenceEquals(step.Track, goal)) Seconds += line.Seconds * Math.Max(0, share);
                Steepest = Math.Max(Steepest, line.Steepest(step.Forward));
            }
        }

        // A direct route, or the first move of one with a reversal when there is no direct route
        // from either end of the train.
        internal static Route Plan(string target, bool reverse, Track jobTrack, RailTrack rail, Choice choice = Choice.Fastest)
        {
            var goal = Goal(target, jobTrack, rail);
            try
            {
                return new Route(target, reverse, goal, choice);
            }
            catch (NoRouteException)
            {
                var loco = PlayerManager.LastLoco;
                var back = Position(loco, !reverse, out _);
                if (Planner.Find(back, goal) != null)
                    throw new InvalidOperationException("No through route in this direction\nStart " + (reverse ? "forward" : "rearward"));
                var lead = Position(loco, reverse, out double span);
                var goals = new Goal[4]; // either end of the track, whichever way round the train is
                for (int i = 0; i < 4; i++) goals[i] = new Goal(new Step(goal, i < 2), i % 2 == 0);
                var origin = new Origin(lead, Shunting.Along(lead, span), back.Track, reverse);
                foreach (var (first, _) in Shunting.Find(new[] { origin }, goals, false, loco.trainset, StopMargin, choice))
                    if (first != null) return new Route(target, reverse, goal, choice, first);
                throw;
            }
        }

        // The ways to couple to a standing train, best first. At either end, with the locomotive in
        // front once the whole train leaves that way. Also the other way round if that saves a stop.
        internal static Route[] Collect(string name, Trainset target, RailTrack haul)
        {
            var loco = PlayerManager.LastLoco;
            if (loco != null && loco.trainset == target) throw new InvalidOperationException("Already coupled to this train");
            Survey.Refresh();
            var front = Position(loco, false, out double frontAt);
            var rear = Position(loco, true, out double rearAt);
            var origins = new[]
            {
                new Origin(front, Shunting.Along(front, frontAt), rear.Track, false),
                new Origin(rear, Shunting.Along(rear, rearAt), front.Track, true)
            };
            var ends = new[] { new Waiting(target, false), new Waiting(target, true) };
            var goals = new Goal[4];
            for (int i = 0; i < 4; i++)
                if (ends[i / 2].IsFree(loco.trainset)) goals[i] = new Goal(ends[i / 2].Approach, i % 2 == 0, ends[i / 2].At);
            var found = Shunting.Find(origins, goals, true, loco.trainset, StopMargin, Choice.Fastest);
            var routes = new List<(double cost, Route route)>();
            bool onward = false; // whether the train can go on to its destination from either end
            for (int end = 0; end < 2; end++)
            {
                double cost = 0;
                if (haul != null)
                {
                    var way = ends[end].Approach;
                    var path = Planner.Find(new Step(way.Track, !way.Forward), haul);
                    if (path == null) cost = double.PositiveInfinity;
                    else for (int i = 1; i < path.Count; i++) cost += Survey.Of(path[i].Track).Cost(path[i].Forward, Choice.Fastest);
                    onward |= path != null;
                }
                Route leading = null;
                for (int i = 2 * end; i < 2 * end + 2; i++)
                {
                    if (found[i].first == null) continue;
                    var route = new Route(name, found[i].first.Rear, ends[end].Approach.Track, Choice.Fastest, found[i].first, ends[end]) { Leading = i % 2 == 0 };
                    if (leading != null && route.Stops >= leading.Stops) continue;
                    leading = leading ?? route;
                    routes.Add((cost + found[i].cost, route));
                }
            }
            if (onward) routes.RemoveAll(each => double.IsInfinity(each.cost));
            if (routes.Count == 0) throw new InvalidOperationException("No clear way to either end");
            routes.Sort((a, b) => a.cost.CompareTo(b.cost));
            return routes.ConvertAll(each => each.route).ToArray();
        }

        internal bool Leading { get; private set; } // the locomotive, once it leaves with the waiting train

        // The next move, once the train has stopped clear of the points. It comes back through the
        // same points the stop was measured from, even if others nearby would be a little shorter.
        internal Route Reversed()
        {
            var path = new List<Step>();
            for (int i = end; i >= turn; i--) path.Add(new Step(sections[i].Track, !sections[i].Forward));
            int before = path.Count;
            path.AddRange(onward.Path);
            var move = new Move
            {
                Path = path, Rear = !reverse, Turn = onward.Turn < 0 ? -1 : onward.Turn + before,
                Stop = onward.Stop, Next = onward.Next
            };
            return new Route(Destination, !reverse, goal, Choice, move, waiting) { Leading = Leading };
        }

        internal RailTrack Target => goal;

        // For the log.
        internal string Train
        {
            get
            {
                double length = 0;
                foreach (var car in train.cars) length += car.InterCouplerDistance;
                bool rearward = reverse;
                var lead = train.cars.Count > 1 ? End(loco, ref rearward) : loco;
                int before = Math.Abs(lead.indexInTrainset - loco.indexInTrainset);
                return $"{train.cars.Count} vehicles, {length:F0} m, " +
                    (before == 0 ? "locomotive leading" : before + " ahead of the locomotive");
            }
        }

        private static RailTrack Goal(string target, Track jobTrack, RailTrack rail)
        {
            if (target.Length == 0) throw new InvalidOperationException("Enter a track ID");
            Survey.Refresh();
            var goal = jobTrack != null ? jobTrack.RailTrack() : Named(target, rail);
            return goal != null ? goal : throw new InvalidOperationException("Destination unavailable");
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

        private Step Position(bool rearward, out double span)
        {
            if (loco != PlayerManager.LastLoco) throw NoLocomotive();
            return Position(loco, rearward, out span);
        }

        private static Exception NoLocomotive() => new InvalidOperationException("Select a locomotive on the rails");

        // Where the train ends in the locomotive's forward or rearward direction, facing outwards.
        // Any bogie of the end vehicle can be the outermost one on the track.
        internal static Step Position(TrainCar loco, bool rearward, out double span)
        {
            if (loco == null || loco.derailed || loco.trainset == null) throw NoLocomotive();
            var car = loco;
            if (loco.trainset.cars.Count > 1) car = End(loco, ref rearward);
            var bogie = rearward ? car.RearBogie : car.FrontBogie;
            if (car.derailed || bogie == null || bogie.track == null || bogie.traveller == null || bogie.TrackDirectionSign == 0)
                throw new InvalidOperationException((car == loco ? "Locomotive" : "Train") + " position unavailable");
            span = bogie.traveller.Span;
            bool forward = (bogie.TrackDirectionSign > 0) != rearward;
            foreach (var other in car.Bogies)
            {
                if (other?.track != bogie.track || other.traveller == null) continue;
                span = forward ? Math.Max(span, other.traveller.Span) : Math.Min(span, other.traveller.Span);
            }
            if (!(span >= 0 && span <= Planner.Length(bogie.track))) throw new InvalidOperationException("Invalid track position");
            return new Step(bogie.track, forward);
        }

        // The last vehicle on one side of the locomotive, and which of its own ends faces outwards.
        internal static TrainCar End(TrainCar loco, ref bool rearward)
        {
            var next = Neighbour(loco, rearward);
            if (next == null) return loco;
            var train = loco.trainset;
            var end = next.indexInTrainset > loco.indexInTrainset ? train.lastCar : train.firstCar;
            rearward = Neighbour(end, false) != null;
            return end;
        }

        private static TrainCar Neighbour(TrainCar car, bool rearward)
        {
            var coupler = rearward ? car.rearCoupler : car.frontCoupler;
            var other = coupler == null || coupler.coupledTo == null ? null : coupler.coupledTo.train;
            return other != null && other.trainset == car.trainset ? other : null;
        }

        private double Travelled => sections[Cursor].Forward ? span : sections[Cursor].Length - span;

        private bool Follow(Step here)
        {
            while (Cursor < sections.Length &&
                !(ReferenceEquals(sections[Cursor].Track, here.Track) && sections[Cursor].Forward == here.Forward)) Cursor++;
            return Cursor < sections.Length;
        }

        private void MeasureProgress() => MetresToEntry = Arrived ? 0 : Math.Max(0, sections[Cursor].ToEntry - Travelled);

        // The planned path at a distance before the destination entrance, even where points are
        // held or set for another train. Callers work towards the destination, carrying the section.
        internal RailTrack Locate(double toEntry, ref int section, out double at)
        {
            int last = Reversing || Coupling ? sections.Length - 1 : sections.Length - 2;
            while (section < last && sections[section + 1].ToEntry >= toEntry) section++;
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
            about = null;
            red = second = null;
            if (waiting != null && loco != null && waiting.Car.trainset == loco.trainset)
            {
                coupled = true;
                MetresToEntry = 0;
                Report("Coupled to the train");
                return;
            }
            var here = Position(reverse, out span);
            if (!ReferenceEquals(loco.trainset, train))
            {
                // Uncoupling can move the leading end back to an earlier section.
                train = loco.trainset;
                Cursor = 0;
                TrainChanged = true;
            }
            if ((Reversing || Coupling) && TrainChanged)
            {
                Report("Train changed");
                return;
            }
            if (Coupling)
            {
                // Buffers touching can push it along a little.
                double moved = waiting.At - overhang - stop;
                stop += moved;
                for (int i = 0; moved != 0 && i < sections.Length; i++) sections[i].ToEntry += moved;
            }
            float speed = loco.GetForwardSpeed();
            bool following = Follow(here);
            if (Reversing && IsClear(Position(!reverse, out double back), back))
            {
                ReadyToReverse = Math.Abs(speed) < 0.2f;
                MetresToEntry = 0;
                Report(ReadyToReverse ? "Ready to reverse" : "Train clear. Stop to reverse");
                return;
            }
            if (!following) throw new InvalidOperationException("Off route. Start again");
            MeasureProgress();
            if (Arrived) Report("Destination track reached");
            else if ((reverse ? -speed : speed) < -0.2f) Report("Holding — moving away from route");
            else
            {
                if (protection == null || !protection.IsCurrent()) protection = new Protection(sections);
                LookAhead(write, range, Math.Abs(speed) < 0.5f ? StandingMargin : Margin);
            }
        }

        // Whether the end of the train that will lead after reversing is far enough past the points.
        private bool IsClear(Step last, double span)
        {
            // On a tight loop they can still stand on a section in front of the leading end.
            for (int i = turn; i < sections.Length && i <= Cursor; i++)
            {
                ref var section = ref sections[i];
                if (!ReferenceEquals(section.Track, last.Track) || section.Forward == last.Forward) continue;
                end = i;
                double travelled = section.Forward ? span : section.Length - span;
                return sections[turn].ToEntry - section.ToEntry + travelled >= ClearMargin;
            }
            return false;
        }

        private void LookAhead(bool write, double range, double margin)
        {
            double ahead = 0;
            bool stop = false, main = false, limited = false;
            string hold = Inspect(null, sections[Cursor].Track, sections[Cursor].Wheels);
            for (int i = Cursor; i < sections.Length - 1; i++)
            {
                limited = ahead >= range;
                if (limited) break;
                ref var step = ref sections[i];
                ref var next = ref sections[i + 1];
                // DV Signals shows red at a trailing branch, or before points further on, until
                // those points are set. Keep aligning clear points up to the next main signal on the
                // route, then report the stop if it is still shown. A spacing signal in between is
                // red for the same points, so it does not end this.
                if (step.Masts != null && protection.Stops(step.Masts, i == Cursor ? Travelled : 0, out var mast))
                {
                    double at = MetresToEntry - step.ToEntry + mast.At;
                    if (!stop)
                    {
                        red = mast.Controller;
                        redAt = at;
                    }
                    else if (main && !mast.Within)
                    {
                        second = mast.Controller;
                        secondAt = at;
                        Report(Stop);
                        return;
                    }
                    stop = true;
                    main |= !mast.Within;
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
                about = points;
                aboutAt = ahead;
                if (hold != null) Report("Holding at {0:F0} m — {1}", ahead, hold);
                else if (ahead < margin) Report(stop ? Stop : "Holding — too close to change points");
                else if (!write) Report(stop ? "Points need alignment at {0:F0} m — " + Stop : "Points need alignment at {0:F0} m", ahead);
                else if (points == null) throw LayoutChanged(); // removed from the world since planning
                else
                {
                    points.Switch(Junction.SwitchMode.REGULAR, step.Branch);
                    bool done = points.selectedBranch == step.Branch;
                    if (done) Aligned++;
                    Report(done ? "Aligned points at {0:F0} m" : "Switch declined", ahead);
                }
                return;
            }
            if (hold != null || stop) Report("{1}", detail: hold ?? Stop);
            else if (Coupling && Cursor == sections.Length - 1) Report("Ease up and couple");
            else if (limited) Report(Limited, range);
            else Report(Clear, detail: Reversing ? "reversing stop" : Destination);
        }

        private sealed class NoRouteException : InvalidOperationException
        {
            internal NoRouteException(string message) : base(message) { }
        }

        private static Exception LayoutChanged() => new InvalidOperationException("Track layout changed");

        // Keeps the first reason found since the last points, except that traffic outranks the rest.
        private string Inspect(string hold, RailTrack track, HashSet<Bogie> wheels) =>
            ReferenceEquals(hold, Occupied) || wheels != null && wheels.Count > 0 && HasTraffic(track, wheels)
                ? Occupied : hold ?? protection.Hold(track);

        // On the track we are leaving, our own wheels behind the leading ones are expected, and so is
        // anything left standing there. So is the train to couple to, and whatever is beyond its end.
        private bool HasTraffic(RailTrack track, HashSet<Bogie> wheels)
        {
            ref var here = ref sections[Cursor];
            ref var last = ref sections[sections.Length - 1];
            foreach (var bogie in wheels)
            {
                if (bogie == null || bogie.track != track) continue;
                if (bogie.traveller == null) return true;
                double at = bogie.traveller.Span;
                if (ReferenceEquals(track, here.Track) && (here.Forward ? at <= span : at >= span) && bogie.Car != null &&
                    (bogie.Car.trainset == loco.trainset || Math.Abs(bogie.Car.GetForwardSpeed()) < 0.2f)) continue;
                if (Coupling && ReferenceEquals(track, last.Track) && (last.Forward ? at : last.Length - at) >= stop + overhang - 0.1) continue;
                return true;
            }
            return false;
        }
    }
}
