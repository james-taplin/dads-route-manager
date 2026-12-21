using System;
using System.Collections.Generic;

namespace DadsRouteManager
{
    internal readonly struct Step<T> : IEquatable<Step<T>>
    {
        internal readonly T Track;
        internal readonly bool Forward;

        internal Step(T track, bool forward)
        {
            Track = track;
            Forward = forward;
        }

        public bool Equals(Step<T> other) => Forward == other.Forward &&
            EqualityComparer<T>.Default.Equals(Track, other.Track);
        public override bool Equals(object obj) => obj is Step<T> other && Equals(other);
        public override int GetHashCode() => EqualityComparer<T>.Default.GetHashCode(Track) * 31 + (Forward ? 1 : 0);
    }

    internal static class Planner
    {
        // A track reached from opposite ends has different legal exits.
        internal static List<Step<T>> Find<T>(Step<T> start, T destination,
            Func<Step<T>, IEnumerable<Step<T>>> exits, Func<T, double> length)
        {
            var queue = new SortedSet<(double cost, int serial)>();
            var nodes = new List<Step<T>> { start };
            var costs = new Dictionary<Step<T>, double> { [start] = 0 };
            var previous = new Dictionary<Step<T>, Step<T>>();
            queue.Add((0, 0));
            while (queue.Count > 0)
            {
                var item = queue.Min;
                queue.Remove(item);
                var current = nodes[item.serial];
                if (item.cost != costs[current]) continue;
                if (EqualityComparer<T>.Default.Equals(current.Track, destination))
                {
                    var path = new List<Step<T>> { current };
                    while (previous.TryGetValue(current, out var parent))
                    {
                        path.Add(parent);
                        current = parent;
                    }
                    path.Reverse();
                    return path;
                }
                foreach (var next in exits(current))
                {
                    double metres = length(next.Track);
                    if (!(metres > 0) || double.IsInfinity(metres)) continue;
                    double cost = item.cost + metres;
                    if (costs.TryGetValue(next, out double old) && old <= cost) continue;
                    previous[next] = current;
                    costs[next] = cost;
                    queue.Add((cost, nodes.Count));
                    nodes.Add(next);
                }
            }
            return null;
        }

        // Concrete collection types keep the enumerators unboxed on the half-second path.
        internal static string Guard<T>(HashSet<T> area, List<Func<T, string>> readers)
        {
            foreach (var track in area)
            {
                foreach (var read in readers)
                {
                    string reason = read(track);
                    if (reason != null) return reason;
                }
            }
            return null;
        }
    }
}
