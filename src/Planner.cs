using System;
using System.Collections.Generic;

namespace DadsRouteManager
{
    // A track and the direction of travel along it.
    internal readonly struct Step : IEquatable<Step>
    {
        internal readonly RailTrack Track;
        internal readonly bool Forward;

        internal Step(RailTrack track, bool forward)
        {
            Track = track;
            Forward = forward;
        }

        public bool Equals(Step other) => Forward == other.Forward && ReferenceEquals(Track, other.Track);
        public override bool Equals(object obj) => obj is Step other && Equals(other);
        public override int GetHashCode() => Track.GetHashCode() * 2 + (Forward ? 1 : 0);
    }

    // Finds the shortest route by track length over the game's own connections. A track reached
    // from its other end is a separate step, because different exits are legal.
    internal static class Planner
    {
        internal static List<Step> Find(Step start, RailTrack goal)
        {
            var steps = new List<Step> { start };
            var costs = new List<double> { 0 };
            var parents = new List<int> { -1 };
            var known = new Dictionary<Step, int> { [start] = 0 };
            var queue = new List<(double cost, int step)> { (0, 0) };
            while (queue.Count > 0)
            {
                var (cost, current) = Pop(queue);
                if (cost > costs[current]) continue; // a shorter way was found since
                var track = steps[current].Track;
                bool forward = steps[current].Forward;
                if (track == goal)
                {
                    var path = new List<Step>();
                    for (int i = current; i >= 0; i = parents[i]) path.Add(steps[i]);
                    path.Reverse();
                    return path;
                }
                var points = forward ? track.outJunction : track.inJunction;
                if (points == null) Reach(forward ? track.outBranch : track.inBranch);
                else if (Joins(points.inBranch, track, !forward))
                    foreach (var branch in points.outBranches) Reach(branch);
                else if (IndexOf(points.outBranches, track, !forward) >= 0) Reach(points.inBranch);

                void Reach(Junction.Branch branch)
                {
                    if (branch == null || branch.track == null) return;
                    var next = new Step(branch.track, branch.first);
                    double total = cost + Length(next.Track);
                    if (known.TryGetValue(next, out int index))
                    {
                        if (costs[index] <= total) return;
                        costs[index] = total;
                        parents[index] = current;
                    }
                    else
                    {
                        if (!Usable(next.Track)) return;
                        known[next] = index = steps.Count;
                        steps.Add(next);
                        costs.Add(total);
                        parents.Add(current);
                    }
                    Push(queue, (total, index));
                }
            }
            return null;
        }

        internal static double Length(RailTrack track) => track.GetKinkedPointSet().span;

        internal static bool Joins(Junction.Branch branch, RailTrack track, bool first) =>
            branch != null && branch.first == first && ReferenceEquals(branch.track, track);

        internal static int IndexOf(List<Junction.Branch> branches, RailTrack track, bool first)
        {
            for (int i = 0; i < branches.Count; i++)
                if (Joins(branches[i], track, first)) return i;
            return -1;
        }

        // Turntables move, and Double Track leaves disused and derailing tracks connected.
        private static bool Usable(RailTrack track)
        {
            double length = Length(track);
            if (!(length > 0) || double.IsInfinity(length) || track.GetComponent<TurntableRailTrack>() != null) return false;
            // Exact spelling: ignoring case is about 50 times slower on the game's runtime.
            string name = track.name;
            return !name.Contains("Abandoned") && !name.Contains("Derail-");
        }

        // A binary heap. SortedSet allocates an object per entry and is several times slower on Mono.
        private static bool Before((double cost, int step) a, (double cost, int step) b) =>
            a.cost < b.cost || a.cost == b.cost && a.step < b.step;

        private static void Push(List<(double cost, int step)> heap, (double cost, int step) item)
        {
            int i = heap.Count;
            heap.Add(item);
            for (int parent; i > 0 && Before(item, heap[parent = (i - 1) / 2]); i = parent) heap[i] = heap[parent];
            heap[i] = item;
        }

        private static (double cost, int step) Pop(List<(double cost, int step)> heap)
        {
            var top = heap[0];
            int count = heap.Count - 1;
            var item = heap[count];
            heap.RemoveAt(count);
            if (count == 0) return top;
            int i = 0;
            for (int child; (child = i * 2 + 1) < count; i = child)
            {
                if (child + 1 < count && Before(heap[child + 1], heap[child])) child++;
                if (!Before(heap[child], item)) break;
                heap[i] = heap[child];
            }
            heap[i] = item;
            return top;
        }
    }
}
