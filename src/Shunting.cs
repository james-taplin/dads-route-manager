using System;
using System.Collections.Generic;

namespace DadsRouteManager
{
    // One move of a route, in one direction. It runs to the destination, or past a set of points and
    // on far enough for the whole train to clear them, to come back through to another leg.
    internal sealed class Move
    {
        // From the train, or after a reversal from the points. When the train already stands across
        // the points of its first reversal, from beyond those, behind the leading end.
        internal List<Step> Path;
        internal bool Rear; // whether it runs towards the rear of the locomotive
        internal int Turn = -1; // the first step beyond the points to come back through, or -1
        internal double Stop; // for the leading wheels at a reversal, from the start of the last step
        internal double Distance; // driven, when it follows a reversal
        internal Move Next; // after the reversal
    }

    // Where a train stands and which way it could leave.
    internal readonly struct Origin
    {
        internal readonly Step Lead;
        internal readonly double At; // of the leading wheels, along that step
        internal readonly RailTrack Tail; // under the last wheels
        internal readonly bool Rear;

        internal Origin(Step lead, double at, RailTrack tail, bool rear)
        {
            Lead = lead;
            At = at;
            Tail = tail;
            Rear = rear;
        }
    }

    // A track to arrive on, or the end of a standing train to arrive at.
    internal readonly struct Goal
    {
        internal readonly Step Step;
        internal readonly bool Rear;
        internal readonly double At; // where to stop along that step. Zero for its entrance

        internal Goal(Step step, bool rear, double at = 0)
        {
            Step = step;
            Rear = rear;
            At = at;
        }
    }

    // Finds routes that reverse, as often as they need to. Only used when there is no direct route,
    // or to reach one end of a standing train. Keeps clear of anything else that stands about.
    internal static class Shunting
    {
        private const double BufferMargin = 10; // from the leading wheels at a stop to the end of the track
        private const double Pace = 7; // metres per second, while the train passes the points and comes back
        internal const double Stopping = 60; // seconds to stop and set off the other way
        private const double Spread = 1200; // seconds beyond the best choice at which others stop being useful

        private struct Node
        {
            internal Step Step;
            internal bool Rear;
            internal double Cost;
            internal int Parent; // for the first step after a reversal, the last one before those points. Or -1
            internal Room Turn; // on the first step after a reversal
        }

        // Track beyond a set of points that takes the whole train.
        private sealed class Room
        {
            internal List<Step> Path;
            internal double Stop;
        }

        // The fastest or easiest way to each goal, or only to the nearest one. Null where there is none.
        internal static (Move first, double cost)[] Find(Origin[] origins, Goal[] goals, bool all, Trainset train, double margin, Choice choice)
        {
            double needed = margin;
            foreach (var car in train.cars) needed += car.InterCouplerDistance;
            double turning = Stopping + 2 * needed / Pace, limit = double.PositiveInfinity;
            var nodes = new List<Node>();
            var forward = new Dictionary<Step, int>();
            var rearward = new Dictionary<Step, int>();
            var queue = new List<(double cost, int node)>();
            var exits = new List<Junction.Branch>();
            var used = new HashSet<RailTrack>();
            // Each set of points needs its room measured once.
            var rooms = new Dictionary<Junction, Room>();
            var found = new (Move first, double cost)[goals.Length];
            int left = all ? goals.Length : 1;

            // The starts are not looked up again. A loop may lead back to the same track, for the
            // other end of a train that stands on it too.
            foreach (var origin in origins)
            {
                nodes.Add(new Node { Step = origin.Lead, Rear = origin.Rear, Parent = -1 });
                Planner.Push(queue, (0, nodes.Count - 1));
            }
            // Points under the train count too. It only has to pull clear of those.
            foreach (var origin in origins)
            {
                if (Ahead(origin, train) < double.PositiveInfinity) continue;
                var under = Under(origin.Lead, origin.Tail, train, needed);
                for (int i = 1; under != null && i < under.Count; i++)
                {
                    var points = Exit(under[i]);
                    if (points == null || !IsLeg(points, under[i]) || Fouled(points, null, null, train)) continue;
                    var ahead = under.GetRange(0, i);
                    ahead.Reverse();
                    var room = Measure(ahead, points, train, needed);
                    // The leading wheels are somewhere on the last of these steps, so this is a little
                    // more than the distance driven. It only ranks the choices.
                    if (room != null) Return(points, under[i].Track, origin.Rear, turning, -1, room);
                }
            }

            while (queue.Count > 0)
            {
                var (cost, current) = Planner.Pop(queue);
                if (cost > limit) break;
                var node = nodes[current];
                if (cost > node.Cost) continue;
                var step = node.Step;
                int goal = GoalAt(step, node.Rear);
                if (current < origins.Length)
                {
                    double ahead = Ahead(origins[current], train);
                    // The goal can be right in front.
                    if (goal >= 0 && (goals[goal].At < origins[current].At || goals[goal].At > ahead)) goal = -1;
                    if (goal < 0 && ahead < double.PositiveInfinity) continue;
                }
                if (goal >= 0)
                {
                    found[goal] = (Finish(current, goals[goal].At), cost);
                    if (--left == 0) break;
                    limit = Math.Min(limit, cost + Spread);
                    continue;
                }
                var points = Exit(step);
                exits.Clear();
                Exits(step, exits);
                foreach (var exit in exits)
                    if (exit?.track != null && (points == null || !Fouled(points, step.Track, exit.track, train)))
                        Reach(new Step(exit.track, exit.first), node.Rear, cost + Survey.Of(exit.track).Cost(exit.first, choice), current, null);
                if (points == null || !IsLeg(points, step) || points.inBranch?.track == null || Fouled(points, null, null, train)) continue;
                if (!rooms.TryGetValue(points, out var beyond))
                {
                    var single = new Step(points.inBranch.track, points.inBranch.first);
                    rooms[points] = beyond = Measure(new List<Step> { single }, points, train, needed);
                }
                if (beyond != null && !Overlaps(current, beyond)) Return(points, step.Track, node.Rear, cost + turning, current, beyond);
            }
            return found;

            int GoalAt(Step step, bool rear)
            {
                for (int i = 0; i < goals.Length; i++)
                    if (goals[i].Rear == rear && goals[i].Step.Equals(step) && found[i].first == null) return i;
                return -1;
            }

            void Reach(Step next, bool rear, double cost, int parent, Room turn)
            {
                var known = rear ? rearward : forward;
                var node = new Node { Step = next, Rear = rear, Cost = cost, Parent = parent, Turn = turn };
                if (known.TryGetValue(next, out int index))
                {
                    if (nodes[index].Cost <= cost) return;
                    nodes[index] = node;
                }
                else
                {
                    if (!Planner.Usable(next.Track) || Parked(next.Track, train) && GoalAt(next, rear) < 0) return;
                    known[next] = index = nodes.Count;
                    nodes.Add(node);
                }
                Planner.Push(queue, (cost, index));
            }

            void Return(Junction points, RailTrack from, bool rear, double cost, int parent, Room room)
            {
                foreach (var leg in points.outBranches)
                    if (leg?.track != null && !ReferenceEquals(leg.track, from))
                        Reach(new Step(leg.track, leg.first), !rear, cost + Survey.Of(leg.track).Cost(leg.first, choice), parent, room);
            }

            // On a balloon loop the way on can lead back to a track already used in the same move. The
            // train's place along the route would then be ambiguous.
            bool Overlaps(int last, Room room)
            {
                used.Clear();
                foreach (var step in room.Path)
                    if (!used.Add(step.Track)) return true;
                for (int i = last; i >= 0; i = nodes[i].Parent)
                {
                    if (!used.Add(nodes[i].Step.Track)) return true;
                    if (nodes[i].Turn == null) continue;
                    foreach (var step in nodes[i].Turn.Path)
                        if (!used.Add(step.Track)) return true;
                    break;
                }
                return false;
            }

            // The moves, from the last back to the first.
            Move Finish(int last, double at)
            {
                Move next = null;
                Room room = null;
                for (int i = last; ; )
                {
                    var move = new Move { Path = new List<Step>(), Rear = nodes[i].Rear, Next = next };
                    move.Distance = margin + (room == null ? at - Planner.Length(nodes[i].Step.Track) : needed);
                    for (; ; i = nodes[i].Parent)
                    {
                        move.Path.Add(nodes[i].Step);
                        move.Distance += Planner.Length(nodes[i].Step.Track);
                        if (nodes[i].Turn != null || nodes[i].Parent < 0) break;
                    }
                    move.Path.Reverse();
                    if (room != null) Turn(move, room);
                    room = nodes[i].Turn;
                    if (room == null) return move;
                    next = move;
                    i = nodes[i].Parent;
                    if (i >= 0) continue;
                    var clear = new Move { Path = new List<Step>(), Rear = !move.Rear, Next = next };
                    Turn(clear, room);
                    return clear;
                }
            }
        }

        private static void Turn(Move move, Room room)
        {
            move.Turn = move.Path.Count;
            move.Path.AddRange(room.Path);
            move.Stop = room.Stop;
        }

        private static Junction Exit(Step step) => step.Forward ? step.Track.outJunction : step.Track.inJunction;

        private static bool IsLeg(Junction points, Step step) =>
            Planner.IndexOf(points.outBranches, step.Track, !step.Forward) >= 0;

        private static void Exits(Step step, List<Junction.Branch> into)
        {
            var points = Exit(step);
            if (points == null) into.Add(step.Forward ? step.Track.outBranch : step.Track.inBranch);
            else if (Planner.Joins(points.inBranch, step.Track, !step.Forward)) into.AddRange(points.outBranches);
            else if (IsLeg(points, step)) into.Add(points.inBranch);
        }

        // The steps from the leading end back to the last wheels, all facing the way the train
        // will leave. Null if the train cannot be followed.
        private static List<Step> Under(Step start, RailTrack tail, Trainset train, double limit)
        {
            var under = new List<Step> { start };
            var exits = new List<Junction.Branch>();
            double length = 0;
            var back = new Step(start.Track, !start.Forward);
            while (!ReferenceEquals(back.Track, tail))
            {
                if (length > limit) return null;
                exits.Clear();
                Exits(back, exits);
                bool found = false;
                foreach (var exit in exits)
                {
                    if (exit?.track == null || !Holds(exit.track, train, true)) continue;
                    back = new Step(exit.track, exit.first);
                    found = true;
                    break;
                }
                if (!found) return null;
                length += Planner.Length(back.Track);
                under.Add(new Step(back.Track, !back.Forward));
            }
            return under;
        }

        // Whether this train, or any other, has wheels on a track.
        private static bool Holds(RailTrack track, Trainset train, bool own)
        {
            foreach (var bogie in track.BogiesOnTrack())
                if (bogie != null && bogie.track == track && (bogie.Car != null && bogie.Car.trainset == train) == own) return true;
            return false;
        }

        // Whether something else stands on a track. Passing traffic will be gone by the time it matters.
        private static bool Parked(RailTrack track, Trainset train)
        {
            var wheels = track.BogiesOnTrack();
            if (wheels.Count == 0) return false;
            foreach (var bogie in wheels)
                if (bogie != null && bogie.track == track &&
                    (bogie.Car == null || bogie.Car.trainset != train && Math.Abs(bogie.Car.GetForwardSpeed()) < 0.2f)) return true;
            return false;
        }

        // Whether something stands on a track of these points, apart from the two given. They would
        // never be changed. To come back through them, every one has to be clear.
        private static bool Fouled(Junction points, RailTrack from, RailTrack to, Trainset train)
        {
            if (Other(points.inBranch)) return true;
            foreach (var leg in points.outBranches)
                if (Other(leg)) return true;
            return false;

            bool Other(Junction.Branch leg) => leg?.track != null && !ReferenceEquals(leg.track, from) &&
                !ReferenceEquals(leg.track, to) && Parked(leg.track, train);
        }

        // Where the first wheels in front of the train stand on the track it starts on.
        private static double Ahead(Origin origin, Trainset train)
        {
            double first = double.PositiveInfinity;
            foreach (var bogie in origin.Lead.Track.BogiesOnTrack())
            {
                if (bogie == null || bogie.track != origin.Lead.Track || bogie.traveller == null || bogie.Car != null && bogie.Car.trainset == train) continue;
                double at = Along(origin.Lead, bogie.traveller.Span);
                if (at >= origin.At) first = Math.Min(first, at);
            }
            return first;
        }

        internal static double Along(Step step, double span) => step.Forward ? span : Planner.Length(step.Track) - span;

        // The shortest free way on from a set of points that takes the whole train, given the steps
        // it has to begin with.
        private static Room Measure(List<Step> begin, Junction points, Trainset train, double needed)
        {
            double length = 0;
            foreach (var step in begin)
            {
                // The train has to come back over all of these.
                if (!Planner.Usable(step.Track) || Holds(step.Track, train, false)) return null;
                length += Planner.Length(step.Track);
            }
            var steps = new List<Step> { begin[begin.Count - 1] };
            var parents = new List<int> { -1 };
            var seen = new HashSet<RailTrack>();
            foreach (var step in begin) seen.Add(step.Track);
            var queue = new List<(double cost, int step)> { (length, 0) };
            var exits = new List<Junction.Branch>();
            while (queue.Count > 0)
            {
                var (reached, current) = Planner.Pop(queue);
                var step = steps[current];
                exits.Clear();
                var next = Exit(step);
                if (!ReferenceEquals(next, points)) Exits(step, exits);
                exits.RemoveAll(exit => exit?.track == null || !Planner.Usable(exit.track) || Holds(exit.track, train, false) ||
                    next != null && Fouled(next, step.Track, exit.track, train));
                // Stay back from buffers, a turntable or another train.
                if (reached >= needed + (exits.Count == 0 ? BufferMargin : 0))
                {
                    var path = new List<Step>();
                    for (int i = current; i > 0; i = parents[i]) path.Add(steps[i]);
                    path.Reverse();
                    path.InsertRange(0, begin);
                    return new Room { Path = path, Stop = Planner.Length(step.Track) - (reached - needed) };
                }
                foreach (var exit in exits)
                {
                    if (!seen.Add(exit.track)) continue;
                    parents.Add(current);
                    steps.Add(new Step(exit.track, exit.first));
                    Planner.Push(queue, (reached + Planner.Length(exit.track), steps.Count - 1));
                }
            }
            return null;
        }
    }
}
