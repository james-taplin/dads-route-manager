using System;
using System.Collections.Generic;

namespace DadsRouteManager
{
    internal enum Choice { Fastest, Easiest }

    // What planning needs to know about one track.
    internal sealed class Line
    {
        // Running on the left where two lines lie side by side counts this many times over, so it
        // is only worth it to reach the destination or to avoid a very long way round.
        private const double WrongSide = 5;

        internal readonly double Length;
        internal readonly bool Usable;
        internal double Seconds; // at the speed its curves allow
        internal double Rise, Fall; // the extra effort of its climbs, running forward and back
        internal double SteepestRise, SteepestFall; // in percent
        internal int Right; // 1 when running forward is on the right of a double line, -1 when running back is

        internal Line(double length, bool usable)
        {
            Length = length;
            Usable = usable;
            Seconds = length / Survey.TopSpeed;
        }

        internal bool OnLeft(bool forward) => Right != 0 && forward != Right > 0;

        internal double Steepest(bool forward) => forward ? SteepestRise : SteepestFall;

        internal double Cost(bool forward, Choice choice) =>
            (Seconds + (choice == Choice.Easiest ? forward ? Rise : Fall : 0)) * (OnLeft(forward) ? WrongSide : 1);
    }

    // Reads speed, climbs and double lines once per loaded world, from the points the game lays its
    // tracks along. The game itself works out its speed and gradient signs from the same curves.
    internal static class Survey
    {
        internal const double TopSpeed = 120 / 3.6;
        private const double YardSpeed = 50 / 3.6;
        private const double Diverging = 15; // seconds lost to slowing for the curved leg of points
        private const double Spacing = 15; // between samples
        private const int Stretch = 20; // samples that share a speed, about as far as between signs
        private const int Slope = 6; // samples that a gradient is taken over
        private const double ShortestDouble = 80;
        private const double Cell = 16;

        private struct Sample
        {
            internal double X, Y, Z;
        }

        private static RailTrack[] surveyed;
        private static Dictionary<RailTrack, Line> lines;

        // Before planning. Only the first plan in a world has anything to do.
        internal static void Refresh()
        {
            var tracks = RailTrackRegistryBase.RailTracks;
            if (ReferenceEquals(tracks, surveyed)) return;
            lines = Measure(tracks);
            surveyed = tracks;
        }

        // The game's points for a whole world are large, so do not keep an unloaded one alive.
        internal static void Forget()
        {
            surveyed = null;
            lines = null;
        }

        internal static Line Of(RailTrack track)
        {
            if (!lines.TryGetValue(track, out var line)) lines[track] = line = Measure(track, out _);
            return line;
        }

        private static Dictionary<RailTrack, Line> Measure(RailTrack[] tracks)
        {
            var found = new Dictionary<RailTrack, Line>(tracks.Length);
            var running = new List<(Line line, Sample[] samples)>();
            foreach (var track in tracks)
            {
                if (track == null || found.ContainsKey(track)) continue;
                var line = found[track] = Measure(track, out var samples);
                // Tracks side by side in a yard or its throat are not a double line.
                if (line.Usable && samples != null && line.Length > ShortestDouble && !IsYard(track.name)) running.Add((line, samples));
            }
            FindDoubleLines(running);
            return found;
        }

        // Turntables move, and Double Track leaves disused and derailing tracks connected.
        // Exact spelling: ignoring case is about 50 times slower on the game's runtime.
        private static bool IsUsable(RailTrack track, string name, double length) =>
            length > 0 && !double.IsInfinity(length) && track.GetComponent<TurntableRailTrack>() == null &&
            !name.Contains("Abandoned") && !name.Contains("Derail-");

        private static bool IsYard(string name) => name.Contains("[Y]");

        private static Line Measure(RailTrack track, out Sample[] samples)
        {
            var set = track.GetKinkedPointSet();
            string name = track.name;
            double length = set == null ? 0 : set.span;
            var line = new Line(length, IsUsable(track, name, length));
            samples = null;
            if (!line.Usable) return line;
            var points = set.points;
            if (points != null && points.Length > 1)
            {
                // The game's points are evenly spaced.
                samples = new Sample[Math.Max(2, Math.Min(points.Length, (int)Math.Round(set.span / Spacing) + 1))];
                for (int i = 0; i < samples.Length; i++)
                {
                    ref var point = ref points[(int)((long)i * (points.Length - 1) / (samples.Length - 1))];
                    samples[i].X = point.position.x;
                    samples[i].Y = point.position.y;
                    samples[i].Z = point.position.z;
                }
                line.Seconds = Time(samples, line.Length);
            }
            if (IsYard(name)) line.Seconds = Math.Max(line.Seconds, line.Length / YardSpeed);
            if (name.StartsWith("[track diverging]", StringComparison.Ordinal)) line.Seconds += Diverging;
            if (samples != null) Climbs(line, samples);
            return line;
        }

        private static double Time(Sample[] samples, double length)
        {
            double each = length / (samples.Length - 1), seconds = 0;
            for (int from = 0; from < samples.Length - 1; from += Stretch)
            {
                int to = Math.Min(from + Stretch, samples.Length - 1);
                double radius = double.PositiveInfinity;
                for (int i = Math.Max(1, from); i < samples.Length - 1 && i <= to; i++)
                    radius = Math.Min(radius, Radius(ref samples[i - 1], ref samples[i], ref samples[i + 1]));
                seconds += (to - from) * each / Speed(radius);
            }
            return seconds;
        }

        // Of the circle through three points on the ground.
        private static double Radius(ref Sample a, ref Sample b, ref Sample c)
        {
            double abX = b.X - a.X, abZ = b.Z - a.Z, bcX = c.X - b.X, bcZ = c.Z - b.Z, acX = c.X - a.X, acZ = c.Z - a.Z;
            double twiceArea = Math.Abs(abX * bcZ - abZ * bcX);
            return twiceArea < 1e-6 ? double.PositiveInfinity
                : Math.Sqrt((abX * abX + abZ * abZ) * (bcX * bcX + bcZ * bcZ) * (acX * acX + acZ * acZ)) / (2 * twiceArea);
        }

        // The table behind the game's own speed signs, in metres per second.
        private static double Speed(double radius) => (radius < 50 ? 10 : radius < 70 ? 20 : radius < 95 ? 30 : radius < 130 ? 40
            : radius < 170 ? 50 : radius < 230 ? 60 : radius < 360 ? 70 : radius < 700 ? 80 : radius < 900 ? 90 : radius < 1200 ? 100 : 120) / 3.6;

        // A climb of 1.5% doubles the cost of a track, 2% makes it 4 times and 3% 17 times as much.
        private static void Climbs(Line line, Sample[] samples)
        {
            int last = samples.Length - 1, over = Math.Min(Slope, last);
            double each = line.Length / last;
            // Each sample starts a stretch, so that a short steep climb is not averaged away.
            for (int from = 0; from <= last - over; from++)
            {
                double percent = (samples[from + over].Y - samples[from].Y) / (over * each) * 100;
                double steepness = percent * percent / (1.5 * 1.5);
                double effort = line.Seconds / (last - over + 1) * steepness * steepness;
                if (percent > 0)
                {
                    line.Rise += effort;
                    line.SteepestRise = Math.Max(line.SteepestRise, percent);
                }
                else
                {
                    line.Fall += effort;
                    line.SteepestFall = Math.Max(line.SteepestFall, -percent);
                }
            }
        }

        private static void FindDoubleLines(List<(Line line, Sample[] samples)> running)
        {
            var cells = new Dictionary<long, List<(int line, int sample)>>();
            for (int l = 0; l < running.Count; l++)
            {
                var samples = running[l].samples;
                for (int i = 0; i < samples.Length; i++)
                {
                    long cell = At(samples[i].X, samples[i].Z, 0, 0);
                    if (!cells.TryGetValue(cell, out var here)) cells[cell] = here = new List<(int, int)>(4);
                    here.Add((l, i));
                }
            }
            for (int l = 0; l < running.Count; l++)
            {
                var samples = running[l].samples;
                int left = 0, right = 0;
                for (int i = 0; i < samples.Length; i++)
                {
                    Beside(running, cells, l, i, out bool onLeft, out bool onRight);
                    if (onLeft) left++;
                    if (onRight) right++;
                }
                // The middle one of three has company on both sides and may be used either way.
                if (left * 2 > samples.Length && right * 3 < samples.Length) running[l].line.Right = 1;
                else if (right * 2 > samples.Length && left * 3 < samples.Length) running[l].line.Right = -1;
            }
        }

        private static long At(double x, double z, int across, int along) =>
            ((long)Math.Floor(x / Cell) + across) * 0x100000 + (long)Math.Floor(z / Cell) + along;

        // Whether another line runs level with this one, 3 to 8 m to either side.
        private static void Beside(List<(Line line, Sample[] samples)> running, Dictionary<long, List<(int line, int sample)>> cells,
            int l, int i, out bool left, out bool right)
        {
            left = right = false;
            var samples = running[l].samples;
            ref var here = ref samples[i];
            Heading(samples, i, out double x, out double z);
            for (int across = -1; across <= 1; across++)
                for (int along = -1; along <= 1; along++)
                {
                    if (!cells.TryGetValue(At(here.X, here.Z, across, along), out var near)) continue;
                    foreach (var (other, sample) in near)
                    {
                        if (other == l) continue;
                        ref var there = ref running[other].samples[sample];
                        double dx = there.X - here.X, dz = there.Z - here.Z;
                        double side = dx * z - dz * x;
                        if (Math.Abs(side) < 3 || Math.Abs(side) > 8 || Math.Abs(dx * x + dz * z) > Spacing * 0.6 ||
                            Math.Abs(there.Y - here.Y) > 1.5) continue;
                        Heading(running[other].samples, sample, out double otherX, out double otherZ);
                        if (Math.Abs(x * otherX + z * otherZ) < 0.985) continue;
                        if (side > 0) right = true;
                        else left = true;
                    }
                }
        }

        private static void Heading(Sample[] samples, int i, out double x, out double z)
        {
            ref var from = ref samples[Math.Max(0, i - 1)];
            ref var to = ref samples[Math.Min(samples.Length - 1, i + 1)];
            x = to.X - from.X;
            z = to.Z - from.Z;
            double length = Math.Sqrt(x * x + z * z);
            if (length > 0)
            {
                x /= length;
                z /= length;
            }
        }
    }
}
