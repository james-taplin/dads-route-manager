using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AITraffic.Navigation;
using DadsRouteManager;
using Signals.Game;
using UnityModManagerNet;

// Random layouts, trains and traffic, repeatable by seed.
//   Compare log <first> <count> <file>   what direct routes did, for diffing two versions
//   Compare time <first> <count> [file]  how long planning takes on 2,500 tracks, or on the real network
//   Compare trips <first> <count>        drives every route with a reversal and checks it is safe
//   Compare map <first> <count> <file>   drives any route on the real network, from a track map that is not in Git
//   Compare collect <first> <count> [file]   drives every way to couple to a standing train
internal static class Compare
{
    private struct End { internal RailTrack Track; internal bool In; }

    private sealed class World
    {
        internal readonly Random Random;
        internal readonly List<RailTrack> Tracks = new List<RailTrack>();
        internal readonly List<Junction> Points = new List<Junction>();
        internal readonly List<TrainCar> Others = new List<TrainCar>();
        internal readonly List<TrainCar> Cars = new List<TrainCar>();
        // Where the train stands, from the leading track back, each step facing the way it moves.
        internal List<(RailTrack track, bool forward)> Body = new List<(RailTrack, bool)>();
        internal double Lead; // travelled along the leading track
        internal bool Reverse;
        internal string Fault;

        internal World(int seed, int size = 0)
        {
            Random = new Random(seed);
            var ends = new List<End>();
            int count = size > 0 ? size : Random.Next(6, 40);
            for (int i = 0; i < count; i++)
            {
                var track = new RailTrack { name = "Z-" + i, span = Random.Next(4) == 0 ? Random.Next(15, 40) : Random.Next(40, 500) };
                if (Random.Next(40) == 0) track.name += "Abandoned";
                Tracks.Add(track);
                ends.Add(new End { Track = track, In = true });
                ends.Add(new End { Track = track, In = false });
            }
            ends = ends.OrderBy(_ => Random.Next()).ToList();
            while (ends.Count > 0)
            {
                int take = Math.Min(ends.Count, Random.Next(10) < 7 ? 3 : Random.Next(1, 3));
                var group = ends.GetRange(0, take);
                ends.RemoveRange(0, take);
                if (take == 2)
                {
                    Link(group[0], group[1]);
                    Link(group[1], group[0]);
                }
                if (take < 3) continue;
                var points = new Junction { inBranch = new Junction.Branch(group[0].Track, group[0].In), selectedBranch = (byte)Random.Next(2) };
                foreach (var leg in group.Skip(1)) points.outBranches.Add(new Junction.Branch(leg.Track, leg.In));
                foreach (var end in group)
                    if (end.In) end.Track.inJunction = points;
                    else end.Track.outJunction = points;
                Points.Add(points);
            }
            RailTrackRegistryBase.RailTracks = Tracks.ToArray();
        }

        // Another train on the same tracks.
        internal World(World other)
        {
            Random = other.Random;
            Tracks = other.Tracks;
            Points = other.Points;
        }

        // The same network every time, with other points set and another train.
        internal World(int seed, RailMap map)
        {
            Random = new Random(seed);
            Tracks.AddRange(map.Tracks);
            Points.AddRange(map.Points);
            foreach (var points in Points) points.selectedBranch = (byte)Random.Next(points.outBranches.Count);
            RailTrackRegistryBase.RailTracks = map.Tracks;
        }

        internal void Remove()
        {
            foreach (var car in Cars.Concat(Others))
                foreach (var bogie in car.Bogies) bogie.track = null;
        }

        private static void Link(End from, End to) => (from.In ? from.Track.input : from.Track.output).Add(new Junction.Branch(to.Track, to.In));

        private static Junction Exit((RailTrack track, bool forward) step) => step.forward ? step.track.outJunction : step.track.inJunction;

        // The branch the wheels would take, or null at buffers. Trailing points must be set.
        private Junction.Branch Next((RailTrack track, bool forward) step, bool choose, out bool against)
        {
            against = false;
            var points = Exit(step);
            if (points == null) return step.forward ? step.track.outBranch : step.track.inBranch;
            bool On(Junction.Branch branch) => branch.track == step.track && branch.first == !step.forward;
            if (On(points.inBranch))
            {
                if (choose) points.selectedBranch = (byte)Random.Next(points.outBranches.Count);
                return points.outBranches[points.selectedBranch];
            }
            int leg = points.outBranches.FindIndex(On);
            if (choose) points.selectedBranch = (byte)leg;
            against = points.selectedBranch != leg;
            return points.inBranch;
        }

        internal bool AddTrain(List<RailTrack> near = null)
        {
            near = near ?? Tracks;
            var track = near[Random.Next(near.Count)];
            Lead = Random.NextDouble() * track.span;
            Body.Add((track, Random.Next(2) == 0));
            Reverse = Random.Next(2) == 0;
            int wagons = Random.Next(3) == 0 ? 0 : Random.Next(1, 10);
            double behind = Lead, length = (wagons + 1) * 20;
            while (behind < length)
            {
                var last = Body[Body.Count - 1];
                var back = Next((last.track, !last.forward), true, out _);
                if (back == null || Body.Any(step => step.track == back.track)) return false;
                Body.Add((back.track, !back.first));
                behind += back.track.span;
            }
            bool outward = !Reverse; // whether the front of the vehicle faces the way the train moves
            for (int i = 0; i <= wagons; i++)
            {
                var car = new TrainCar { Bogies = new[] { new Bogie(), new Bogie() } };
                if (i > 0)
                {
                    var before = Cars[i - 1];
                    bool faced = outward;
                    outward = Random.Next(2) == 0;
                    var from = faced ? before.rearCoupler : before.frontCoupler;
                    var to = outward ? car.frontCoupler : car.rearCoupler;
                    from.coupledTo = to;
                    to.coupledTo = from;
                }
                Fronts.Add(outward);
                Cars.Add(car);
            }
            new Trainset((Random.Next(2) == 0 ? Cars : Enumerable.Reverse(Cars)).ToArray());
            DV.PlayerManager.LastLoco = Cars[0];
            Place();
            return true;
        }

        private readonly List<bool> Fronts = new List<bool>();
        private bool turned;
        internal bool Rearward => Reverse != turned; // whether it now moves towards the rear of the locomotive

        internal void Restore(List<(RailTrack, bool)> body, double lead, byte[] set)
        {
            for (int i = 0; i < set.Length; i++) Points[i].selectedBranch = set[i];
            Body = body.ToList();
            Lead = lead;
            turned = false;
            Fault = null;
            Cars[0].speed = 0;
            Place();
        }

        private void Place()
        {
            for (int i = 0; i < Cars.Count; i++)
            {
                int along = turned ? Cars.Count - 1 - i : i;
                // The end facing the way the train moves, 3 m from its coupler, and the other.
                bool front = Fronts[i] != turned;
                Put(Cars[i].Bogies[front ? 1 : 0], along * 20, front);
                Put(Cars[i].Bogies[front ? 0 : 1], along * 20 + 14, front);
            }
        }

        private void Put(Bogie bogie, double behind, bool front)
        {
            double at = Lead - behind;
            int i = 0;
            while (at < 0 && i < Body.Count - 1) at += Body[++i].track.span;
            at = Math.Max(0, at);
            bogie.track = Body[i].track;
            bogie.Span = Body[i].forward ? at : Body[i].track.span - at;
            bogie.TrackDirectionSign = Body[i].forward == front ? 1 : -1;
        }

        internal bool Move(double metres)
        {
            Lead += metres;
            while (Lead > Body[0].track.span)
            {
                var next = Next(Body[0], false, out bool against);
                if (against) Fault = "ran through points set against it";
                if (next == null || Body.Take(Body.Count).Any(step => step.track == next.track && Occupied(step.track)))
                {
                    Lead = Body[0].track.span;
                    Place();
                    return false;
                }
                Lead -= Body[0].track.span;
                Body.Insert(0, (next.track, next.first));
            }
            Trim();
            Place();
            return true;
        }

        // How far a pair of wheels is behind the leading ones, negative if in front, or null if elsewhere.
        internal double? Behind(Bogie wheels)
        {
            double length = Lead;
            for (int i = 0; i < Body.Count; i++)
            {
                var (track, forward) = Body[i];
                if (i > 0) length += track.span;
                if (wheels.track == track) return length - (forward ? wheels.Span : track.span - wheels.Span);
            }
            return null;
        }

        // Whether two trains stand in each other.
        internal bool Hits(World other, double apart = -0.5) => other.Cars.Any(car => car.Bogies.Any(wheels =>
            Behind(wheels) is double behind && behind > -apart && behind < Cars.Count * 20 - 6 + apart));

        internal bool Occupied(RailTrack track) => Cars.Any(car => car.Bogies.Any(bogie => bogie.track == track));

        private void Trim()
        {
            double behind = Lead, length = Cars.Count * 20;
            int keep = 1;
            while (keep < Body.Count && behind < length) behind += Body[keep++].track.span;
            Body.RemoveRange(keep, Body.Count - keep);
        }

        internal void Turn()
        {
            double behind = Lead - ((Cars.Count - 1) * 20 + 14);
            int i = 0;
            while (behind < 0) behind += Body[++i].track.span;
            Body.RemoveRange(i + 1, Body.Count - i - 1);
            Body.Reverse();
            Body = Body.Select(step => (step.track, !step.forward)).ToList();
            Lead = Body[0].track.span - behind;
            turned = !turned;
            Place();
        }

        // Points with wheels of the train on both sides.
        internal bool Under(Junction points) => Enumerable.Range(0, Body.Count - 1).Any(i => Exit(Body[i + 1]) == points &&
            Occupied(Body[i].track) && Occupied(Body[i + 1].track));

        internal string State => string.Concat(Points.Select(points => points.selectedBranch));
    }

    private static void Reset(params string[] mods)
    {
        UnityModManager.modEntries.Clear();
        foreach (string id in mods) UnityModManager.modEntries.Add(new UnityModManager.ModEntry { Id = id });
        Singleton._instance.AllControllers.Clear();
        RailGraph.s_instance.reserved = null;
        SwitchController._instance.locked = false;
        JunctionSwitcherManager.Instance.allowed = true;
    }

    private static void Main(string[] args)
    {
        int first = int.Parse(args[1]), count = int.Parse(args[2]);
        if (args[0] == "log")
            using (var log = new StreamWriter(args[3]))
                for (int seed = first; seed < first + count; seed++) Log(seed, log);
#if REVERSAL
        else if (args[0] == "time") Time(first, count, args.Length > 3 ? new RailMap(args[3]) : null);
        else if (args[0] == "collect") Collect(first, count, args.Length > 3 ? new RailMap(args[3]) : null);
        else if (args[0] == "map") Trips(first, count, new RailMap(args[3]));
        else Trips(first, count);
#endif
    }

    private static void Log(int seed, TextWriter log)
    {
        var world = new World(seed);
        if (!world.AddTrain()) return;
        var random = world.Random;
        Reset("AITraffic", "DVSignals");
        for (int i = random.Next(6); i >= 0; i--)
            Singleton._instance.AllControllers.Add(new Head
            {
                Track = Any(world), Forward = random.Next(2) == 0, Span = random.Next(15),
                DisallowPassing = random.Next(3) == 0, Unlit = random.Next(4) == 0
            });
        for (int i = random.Next(3); i > 0; i--) world.Others.Add(new TrainCar());
        string goal = Any(world).name;
        log.WriteLine("#" + seed + " " + goal + " " + world.Reverse + " " + world.Cars.Count);
        try
        {
            var route = new Route(goal, world.Reverse);
            for (int step = 0; step < 25; step++)
            {
                foreach (var other in world.Others)
                    if (random.Next(5) == 0)
                    {
                        other.Bogies[0].track = random.Next(3) == 0 ? null : Any(world);
                        other.Bogies[0].Span = random.Next(15);
                    }
                RailGraph.s_instance.reserved = random.Next(4) == 0 ? Any(world) : null;
                SwitchController._instance.locked = random.Next(15) == 0;
                JunctionSwitcherManager.Instance.allowed = random.Next(15) != 0;
                if (random.Next(4) == 0) Singleton._instance.AllControllers[0].DisallowPassing ^= true;
                float speed = random.Next(4) == 0 ? 0 : random.Next(20) == 0 ? -1 : 8;
                world.Cars[0].speed = world.Reverse ? -speed : speed;
                route.Check(random.Next(8) != 0, random.Next(3) == 0 ? 500 : double.PositiveInfinity);
                log.WriteLine(route.Cursor + "/" + route.Count + " " + route.MetresToEntry.ToString("F3") + " " +
                    route.NextPoints?.ToString("F3") + " " + route.Guidance + " " + route.Status + " " + world.State);
                if (route.Arrived) break;
                if (speed > 0) world.Move(random.Next(5, 80));
            }
        }
        catch (Exception ex) { log.WriteLine(ex.GetBaseException().Message + " " + world.State); }
    }

    private static RailTrack Any(World world) => world.Tracks[world.Random.Next(world.Tracks.Count)];

#if REVERSAL
    private static void Collect(int first, int count, RailMap map)
    {
        var kinds = new SortedDictionary<string, int>();
        void Count(string kind) => kinds[kind] = (kinds.TryGetValue(kind, out int n) ? n : 0) + 1;
        World world = null, waiting = null, parked = null;
        double slowest = 0;
        for (int seed = first; seed < first + count; seed++)
        {
            world?.Remove();
            waiting?.Remove();
            parked?.Remove();
            world = map == null ? new World(seed) : new World(seed, map);
            var random = world.Random;
            List<RailTrack> near = null;
            if (map != null)
            {
                // Everything within 1.5 km, so that the trains get in each other's way.
                RailTrack centre;
                do centre = Any(world);
                while (!centre.name.StartsWith("[Y]"));
                var at = centre.points[0].position;
                near = world.Tracks.Where(track => Math.Abs(track.points[0].position.x - at.x) + Math.Abs(track.points[0].position.z - at.z) < 1500).ToList();
            }
            waiting = new World(world);
            parked = new World(world);
            if (!waiting.AddTrain(near) || !parked.AddTrain(near) || !world.AddTrain(near)) continue;
            if (world.Hits(waiting, 6) || waiting.Hits(world, 6) || world.Hits(parked, 6) || parked.Hits(world, 6) || waiting.Hits(parked, 6) || parked.Hits(waiting, 6)) continue;
            Reset();
            var places = world.Body.ToList();
            double lead = world.Lead;
            var stood = world.Points.Select(points => points.selectedBranch).ToArray();
            var set = waiting.Cars[0].trainset;
            var own = world.Cars[0].trainset;
            Route[] offers;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            try { offers = Route.Collect("train", set, null); }
            catch (InvalidOperationException ex)
            {
                Count("none: " + ex.Message);
                continue;
            }
            slowest = Math.Max(slowest, watch.Elapsed.TotalMilliseconds);
            for (int each = 0; each < offers.Length; each++)
            {
                if (each > 0)
                {
                    offers = Route.Collect("train", set, null);
                    if (each >= offers.Length) break;
                }
                var route = offers[each];
                // The points are set while it stands, but not from any nearer than 10 m.
                if (route.NextPoints < 12)
                {
                    Count("skipped too near points");
                    continue;
                }
                bool leading = route.Leading;
                int stops = route.Stops;
                var end = route.Waiting;
                string plan = seed + "/" + each + " leave " + end.Side + " " + leading + " " + stops + " stops";
                if (route.Rear != world.Rearward) world.Turn();
                string was = "", result = null;
                int idle = 1;
                double left = route.MetresToEntry + route.AfterReversing;
                void Require(bool ok, string what)
                {
                    if (!ok) throw new Exception("Seed " + plan + ": " + what + "\n" + was + "\nat " + world.Lead + " train " +
                        string.Join(" ", world.Body.Select(x => x.track.name + (x.forward ? "+" : "-"))) + " of " + world.Cars.Count);
                }
                for (int step = 0; result == null; step++)
                {
                    Require(step < 30000, "never finished");
                    var before = world.Points.Select(points => points.selectedBranch).ToArray();
                    bool stopping = route.MetresToEntry < 3;
                    world.Cars[0].speed = stopping || idle > 0 ? 0 : route.Rear ? -4 : 4;
                    was = route.Status + " " + route.Guidance + " " + string.Join(" ", route.Remaining.Select(x => x.Item1.name + (x.Item2 ? "+" : "-")));
                    if (Environment.GetEnvironmentVariable("TRACE") != null) Console.WriteLine(world.Lead.ToString("F1") + " " + was);
                    try { route.Check(true); }
                    catch (InvalidOperationException ex) { Require(false, ex.Message); }
                    for (int i = 0; i < before.Length; i++)
                        Require(world.Points[i].selectedBranch == before[i] || !world.Under(world.Points[i]) && !waiting.Under(world.Points[i]) && !parked.Under(world.Points[i]),
                            "changed points under a train");
                    if (route.ReadyToReverse)
                    {
                        world.Turn();
                        double rest = route.AfterReversing;
                        try { route = route.Reversed(); }
                        catch (InvalidOperationException ex) { Require(false, ex.Message); }
                        Require(--stops >= 0 && Math.Abs(route.MetresToEntry + route.AfterReversing - rest) < 5, "the rest changed");
                        idle = 1; // checked again before it moves
                        continue;
                    }
                    double ahead = route.NextPoints ?? double.PositiveInfinity;
                    if (route.Status.StartsWith("Aligned") || route.Status.Contains("too close") ||
                        ahead < 12 && route.Status.StartsWith("Holding at " + ahead.ToString("F0") + " m"))
                    {
                        // A train longer than a loop can stand in its own way.
                        var next = route.Remaining.Select(x => x.Item2 ? x.Item1.outJunction : x.Item1.inJunction).FirstOrDefault(x => x != null);
                        if (++idle > 200) result = "held: " + (route.Status.Contains("too close") ? "too close to points" :
                            next.outBranches.Append(next.inBranch).Any(leg => leg.track != world.Body[0].track && world.Occupied(leg.track)) ? "own tail on a loop" : "occupied");
                        continue;
                    }
                    idle = 0;
                    if (!route.Reversing && route.MetresToEntry < 0.3) result = "coupled after " + route.Stops;
                    else if (!world.Move(route.MetresToEntry < 3 ? Math.Max(0.2, route.MetresToEntry) : map != null && route.MetresToEntry > 100 && !(ahead < 80) ? 20 : 2))
                    {
                        Require(route.Remaining.Skip(1).Any(x => world.Occupied(x.Item1) || world.Body.Skip(1).Any(s => s.track == x.Item1)), "ran into the end of the track");
                        result = "held: own tail on a loop";
                    }
                    Require(world.Fault == null, world.Fault);
                    Require(!world.Hits(waiting) && !world.Hits(parked), "ran into a train");
                }
                if (result.StartsWith("coupled"))
                {
                    result = "coupled after " + offers[each].Stops + " stops";
                    double gap = -waiting.Cars.SelectMany(car => car.Bogies).Select(wheels => world.Behind(wheels)).Where(x => x <= 0.5).Max().Value;
                    Require(Math.Abs(gap) < 1 && stops == 0, "stopped " + gap + " m away with " + stops + " stops to go");
                    Require(end.Car.Bogies.Any(wheels => Math.Abs(world.Behind(wheels) ?? 99) < 1), "wrong end");
                    Require(route.Rear == leading, "the locomotive faces the wrong way");
                    new Trainset(own.cars.Concat(set.cars).ToArray());
                    route.Check(true);
                    Require(route.Arrived && route.Status == "Coupled to the train", "coupling not noticed");
                }
                else Require(result != "held: occupied" , "held by a standing train");
                Count(result);
                new Trainset(own.cars.ToArray());
                own = world.Cars[0].trainset;
                new Trainset(set.cars.ToArray());
                set = waiting.Cars[0].trainset;
                world.Restore(places, lead, stood);
            }
        }
        foreach (var kind in kinds) Console.WriteLine(kind.Value + " " + kind.Key);
        Console.WriteLine("slowest plan " + slowest.ToString("F1") + " ms");
    }

    private static void Time(int first, int count, RailMap map)
    {
        if (map != null)
        {
            RailTrackRegistryBase.RailTracks = map.Tracks;
            for (int i = 0; i < 4; i++)
            {
                Survey.Forget();
                var watch = System.Diagnostics.Stopwatch.StartNew();
                Survey.Refresh();
                Console.WriteLine("survey: " + watch.Elapsed.TotalMilliseconds.ToString("F1") + " ms");
            }
        }
        World world = null;
        var direct = new List<double>();
        var reversing = new List<double>();
        var none = new List<double>();
        for (int seed = first; seed < first + count; seed++)
        {
            world?.Remove();
            world = map == null ? new World(seed, 2500) : new World(seed, map);
            if (!world.AddTrain()) continue;
            Reset();
            for (int i = 0; i < 10; i++)
            {
                var rail = Any(world);
                string goal = rail.name;
                var into = none;
                var watch = System.Diagnostics.Stopwatch.StartNew();
                try { into = Route.Plan(goal, world.Reverse, null, rail).Reversing ? reversing : direct; }
                catch (InvalidOperationException) { }
                into.Add(watch.Elapsed.TotalMilliseconds);
            }
        }
        foreach (var (name, times) in new[] { ("direct", direct), ("reversing", reversing), ("no route", none) })
            if (times.Count > 0) Console.WriteLine(name + ": " + times.Count + ", median " +
                times.OrderBy(x => x).ElementAt(times.Count / 2).ToString("F1") + " ms, worst " + times.Max().ToString("F1") + " ms");
    }

    private static void Trips(int first, int count, RailMap map = null)
    {
        int planned = 0, across = 0, arrived = 0, held = 0, wagons = 0, near = 0, looped = 0, direct = 0, reversals = 0;
        var yards = map?.Tracks.Where(track => track.name.StartsWith("[Y]") && track.span > 80).ToArray();
        World world = null;
        for (int seed = first; seed < first + count; seed++)
        {
            world?.Remove();
            world = map == null ? new World(seed) : new World(seed, map);
            if (!world.AddTrain()) continue;
            Reset();
            var random = world.Random;
            if (random.Next(3) == 0)
            {
                var other = new TrainCar();
                do other.Bogies[0].track = Any(world);
                while (world.Body.Any(step => step.track == other.Bogies[0].track));
                world.Others.Add(other);
            }
            Route route;
            var goal = map == null ? Any(world) : yards[random.Next(yards.Length)];
            try { route = Route.Plan(goal.name, world.Reverse, null, goal, (Choice)(seed % 2)); }
            catch (InvalidOperationException) { continue; }
            if (!route.Reversing && map == null) continue;
            // Points this near may need setting by hand, as on a direct route.
            if (route.NextPoints < 40)
            {
                near++;
                continue;
            }
            planned++;
            if (!route.Reversing) direct++;
            if (route.Cursor > 0) across++;
            if (world.Cars.Count > 1) wagons++;
            string was = "";
            double offered = route.AfterReversing;
            bool turned = false, blocked = false, once = !route.Reversing, more = route.Stops > 1;
            int stops = route.Stops;
            void Require(bool ok, string what)
            {
                if (!ok) throw new Exception("Seed " + seed + ": " + what + "\n" + was + "\ngoal " + route.Destination + " turned " + turned +
                    " at " + world.Lead + "\ntrain " + string.Join(" ", world.Body.Select(x => x.track.name + (x.forward ? "+" : "-"))) + " of " + world.Cars.Count);
            }
            bool tail = false;
            int idle = 0;
            for (int step = 0; ; step++)
            {
                Require(step < 20000, "never finished");
                var before = world.Points.Select(points => points.selectedBranch).ToArray();
                bool stopping = route.Reversing && route.MetresToEntry < 3;
                world.Cars[0].speed = stopping || blocked ? 0 : route.Rear ? -4 : 4;
                was = route.Status + " " + route.Guidance + " " +
                    string.Join(" ", route.Remaining.Select(x => x.Item1.name + (x.Item2 ? "+" : "-")));
                if (Environment.GetEnvironmentVariable("TRACE") != null) Console.WriteLine(world.Lead.ToString("F1") + " " + was);
                try { route.Check(true); }
                catch (InvalidOperationException ex) { Require(false, ex.Message); }
                for (int i = 0; i < before.Length; i++)
                    Require(world.Points[i].selectedBranch == before[i] || !world.Under(world.Points[i]), "changed points under the train");
                if (route.ReadyToReverse)
                {
                    Require(--stops >= 0, "reversed too often");
                    world.Turn();
                    try { route = route.Reversed(); }
                    catch (InvalidOperationException ex) { Require(false, ex.Message); }
                    Require(Math.Abs(route.MetresToEntry + route.AfterReversing - offered) < 5, "the rest is " + route.MetresToEntry + " and " + route.AfterReversing + " m, not " + offered);
                    offered = route.AfterReversing;
                    turned = true;
                    blocked = true; // the mod checks the second move at once, while the train still stands
                    continue;
                }
                if (route.Arrived) break;
                // Drive like a person: stop short of points that are not ready.
                blocked = route.NextPoints is double ahead &&
                    (ahead < 12 && route.Status.StartsWith("Holding at " + ahead.ToString("F0") + " m") || route.Status.Contains("too close"));
                if (blocked || route.Status.StartsWith("Aligned"))
                {
                    if (++idle > 200) break;
                    continue;
                }
                idle = 0;
                if (stopping) Require(world.Move(Math.Max(0.2, route.MetresToEntry)), "no room to stop");
                else if (!world.Move(map != null && route.MetresToEntry > 100 && !(route.NextPoints < 80) ? 20 : 2))
                {
                    // On a tight loop the track in front can still be under the end of the train.
                    Require(route.Remaining.Skip(1).Any(x => world.Occupied(x.Item1) || world.Body.Skip(1).Any(step => step.track == x.Item1)), "ran into the end of the track");
                    tail = true;
                    break;
                }
                Require(world.Fault == null, world.Fault);
            }
            if (route.Arrived && (turned || once))
            {
                arrived++;
                if (more) reversals++;
            }
            else if (tail) looped++;
            else if (world.Others.Count > 0) held++;
            else
            {
                // A train longer than a loop can stand on a leg of the points in front of it.
                var points = route.Remaining.Select(x => x.Item2 ? x.Item1.outJunction : x.Item1.inJunction).First(x => x != null);
                Require(points.outBranches.Append(points.inBranch).Any(leg => leg.track != world.Body[0].track &&
                    world.Occupied(leg.track)), "stuck without traffic");
                looped++;
            }
        }
        Console.WriteLine(planned + (map == null ? " reversing routes: " : " routes, " + direct + " of them direct: ") + arrived + " arrived, " + held + " held by traffic, " + looped + " held by their own tail on a loop, " + near + " skipped too near points, " +
            across + " started across points, " + wagons + " with wagons, " + reversals + " arrived after several reversals");
    }
#endif
}
