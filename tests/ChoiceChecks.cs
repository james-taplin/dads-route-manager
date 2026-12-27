using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CommsRadioAPI;
using DadsRouteManager;
using DV.Logic.Job;
using DV.ThingTypes;
using UnityModManagerNet;
using Manager = DadsRouteManager.Main;

// Which way round a route goes: speed, climbs and keeping right.
internal static partial class Checks
{
    // A straight or bent track through these points, at the game's half metre spacing.
    private static RailTrack Lay(string name, params (double x, double y, double z)[] through)
    {
        var points = new List<SetPoint>();
        double span = 0;
        for (int i = 1; i < through.Length; i++)
        {
            var (x, y, z) = through[i - 1];
            var (toX, toY, toZ) = through[i];
            double length = Math.Sqrt((toX - x) * (toX - x) + (toZ - z) * (toZ - z));
            for (double at = 0; at < length; at += 0.5)
                points.Add(At(x + (toX - x) * at / length, y + (toY - y) * at / length, z + (toZ - z) * at / length));
            span += length;
        }
        var last = through[through.Length - 1];
        points.Add(At(last.x, last.y, last.z));
        return new RailTrack { name = name, span = span, points = points.ToArray() };

        SetPoint At(double x, double y, double z) => new SetPoint { position = new Vector3d { x = x, y = y, z = z } };
    }

    // From (0, 0) to (1000, 0) in one wide curve of 600 m radius.
    private static RailTrack Arc(string name)
    {
        double half = Math.Asin(500 / 600.0);
        return Lay(name, Enumerable.Range(0, 101).Select(i => half * (i / 50.0 - 1))
            .Select(turn => (500 + 600 * Math.Sin(turn), 0.0, 600 * (Math.Cos(turn) - Math.Cos(half)))).ToArray());
    }

    private static void Plain(RailTrack from, bool fromStart, RailTrack to, bool toStart)
    {
        (fromStart ? from.input : from.output).Add(new Junction.Branch(to, toStart));
        (toStart ? to.input : to.output).Add(new Junction.Branch(from, fromStart));
    }

    private static Junction Fork((RailTrack track, bool first) single, params (RailTrack track, bool first)[] legs)
    {
        var points = new Junction { inBranch = new Junction.Branch(single.track, single.first) };
        foreach (var leg in legs) points.outBranches.Add(new Junction.Branch(leg.track, leg.first));
        foreach (var end in legs.Append(single))
            if (end.first) end.track.inJunction = points;
            else end.track.outJunction = points;
        return points;
    }

    private static string Way(RailTrack from, bool forward, RailTrack to, Choice choice = Choice.Fastest) =>
        string.Join(" ", Planner.Find(new Step(from, forward), to, choice).Select(step => step.Track.name));

    private static void Load(params RailTrack[] tracks)
    {
        RailTrackRegistryBase.RailTracks = tracks;
        Survey.Refresh();
    }

    private static void ChoiceChecks()
    {
        // West to east along x. z is north, so the south line is on the right going east. It is laid
        // the other way round and is a little longer.
        var west = Lay("West", (-300, 0, 0), (0, 0, 0));
        var east = Lay("East", (1000, 0, 0), (1300, 0, 0));
        var north = Lay("North", (0, 0, 0), (1000, 0, 0));
        var south = Lay("South", (1000, 0, -4.5), (0, 0, -4.5));
        south.span = 1010;
        Fork((west, false), (north, true), (south, false));
        Fork((east, true), (north, false), (south, true));
        Load(west, east, north, south);
        Check(Survey.Of(north).Right == -1 && Survey.Of(south).Right == -1 && Survey.Of(west).Right == 0, "double line found, whichever way it is laid");
        Check(Way(west, true, east) == "West South East" && Way(east, false, west) == "East North West", "both ways keep right");
        Check(Way(west, true, east, Choice.Easiest) == "West South East", "easiest keeps right too");
        Check(Way(west, true, north) == "West North", "left is allowed when the destination is there");
        north.name = "[Y]_[GF]_[A-01-S]";
        south.name = "[Y]_[GF]_[A-02-S]";
        Load(west, east, north, south);
        Check(Survey.Of(south).Right == 0, "yard tracks side by side are not a double line");
        north.name = "North";
        south.name = "South";
        for (int i = 0; i < south.points.Length; i++) south.points[i].position.z = -40;
        Load(west, east, north, south);
        Check(Survey.Of(south).Right == 0 && Way(west, true, east) == "West North East", "lines well apart are not a double line");
        for (int i = 0; i < south.points.Length; i++) south.points[i].position.z = -4.5;
        for (int i = 0; i < south.points.Length; i++) south.points[i].position.y = 6;
        Load(west, east, north, south);
        Check(Survey.Of(south).Right == 0, "a line on a bridge alongside is not a double line");

        // A crossover half way. Only what is needed of the wrong line is used.
        var left1 = Lay("Left1", (0, 0, 0), (1000, 0, 0));
        var left2 = Lay("Left2", (1050, 0, 0), (2000, 0, 0));
        var right1 = Lay("Right1", (0, 0, -4.5), (1000, 0, -4.5));
        var right2 = Lay("Right2", (1050, 0, -4.5), (2000, 0, -4.5));
        var on = Lay("On", (1000, 0, 0), (1050, 0, 0));
        var over = Lay("Over", (1000, 0, -4.5), (1050, 0, 0));
        var along = Lay("Along", (1000, 0, -4.5), (1050, 0, -4.5));
        var works = Lay("Works", (2000, 0, 0), (2300, 0, 40));
        west.outJunction = null;
        Fork((west, false), (left1, true), (right1, true));
        Fork((right1, false), (along, true), (over, true));
        Fork((left2, true), (on, false), (over, false));
        Plain(left1, false, on, true);
        Plain(along, false, right2, true);
        Plain(left2, false, works, true);
        Load(west, left1, left2, right1, right2, on, over, along, works);
        Check(Way(west, true, right2) == "West Right1 Along Right2", "right all the way");
        Check(Way(west, true, works) == "West Right1 Over Left2 Works", "crosses over as late as it can");

        // Curves cost time. The bends are of about 70 m radius.
        var start = Lay("Start", (-300, 0, 0), (0, 0, 0));
        var end = Lay("End", (1000, 0, 0), (1300, 0, 0));
        var bends = Enumerable.Range(0, 1001).Select(i => ((double)i, 0.0, 15 * Math.Sin(i * Math.PI / 100))).ToArray();
        var winding = Lay("Winding", bends);
        var around = Arc("Around");
        Fork((start, false), (winding, true), (around, true));
        Fork((end, true), (winding, false), (around, false));
        Load(start, end, winding, around);
        Check(winding.span < around.span && Way(start, true, end) == "Start Around End", "a longer line without curves is faster");

        Offers();
        if (RailMap.Find("doubletrack.map") is string path) MapChecks(new RailMap(path), new RailMap(RailMap.Find("vanilla.map")));
        else Console.WriteLine("SKIP the real network. It needs a track map that is not in Git");
    }

    private static void Offers()
    {
        var entry = new UnityModManager.ModEntry();
        Manager.Load(entry);
        entry.OnToggle(entry, true);
        var lines = entry.Logger.Lines;
        void Step()
        {
            UnityEngine.Time.unscaledTime++;
            entry.OnUpdate(entry, 1);
        }
        // Over a hill at 3%, or further round on the level.
        var start = Lay("H-1", (-300, 0, 0), (0, 0, 0));
        var end = Lay("H-2", (1000, 0, 0), (1300, 0, 0));
        var beyond = Lay("H-3", (1300, 0, 0), (1600, 0, 0));
        var hill = Lay("Hill", (0, 0, 0), (500, 15, 0), (1000, 0, 0));
        var level = Arc("Level");
        var fork = Fork((start, false), (hill, true), (level, true));
        Fork((end, true), (hill, false), (level, false));
        Plain(end, false, beyond, true);
        Load(start, end, beyond, hill, level);
        var loco = new TrainCar();
        Trainset.Couple(loco);
        DV.PlayerManager.LastLoco = loco;
        loco.Bogies[0].track = start;
        loco.Bogies[0].Span = 100;
        loco.Bogies[0].TrackDirectionSign = 1;

        Check(Way(start, true, end) == "H-1 Hill H-2" && Way(start, true, end, Choice.Easiest) == "H-1 Level H-2", "easiest goes round the hill");
        Manager.StartRoute("H-2", false);
        Step();
        Check(Manager.Offered && !Manager.IsArmed && Manager.Offers.Length == 2 && fork.writes == 0, "two routes wait for the driver");
        Check(Manager.Describe(Manager.Offers[0]) == "Fastest, 1 min\n1.2 km\nClimb 3.0%", "the fastest is described: " + Manager.Describe(Manager.Offers[0]).Replace('\n', '/'));
        Check(Manager.Describe(Manager.Offers[1]).StartsWith("Easiest, ") && Manager.Describe(Manager.Offers[1]).EndsWith("\n1.4 km\nClimb 0.0%"), "the easiest is described");
        Check(lines.Count == 2 && lines[0].Contains("Route planned to H-2, forward, fastest: 1.2 km") && lines[0].Contains("Train of 1 vehicles, 20 m, locomotive leading") &&
            lines[1].StartsWith("Waiting for the driver"), "the plan is logged");

        // On the radio.
        var state = CommsRadioMode.Start;
        void Press(InputAction action = InputAction.Activate) => state = state.OnAction(null, action);
        Press();
        Check(state.state.lcdContent.StartsWith("Fastest") && state.state.lcdAction == "Select 1/3", "the radio offers the fastest first");
        Press(InputAction.Up);
        Check(state.state.lcdContent.StartsWith("Easiest"), "then the easiest");
        fork.selectedBranch = 0;
        Press();
        Check(!Manager.Offered && Manager.IsArmed && Manager.RemainingRoute.Select(step => step.track).Contains(level), "the easiest starts");
        lines.Clear();
        Step();
        Check(fork.selectedBranch == 1 && lines.Count == 1 && lines[0].StartsWith("Aligned points at 200 m"), "points set are logged");
        Step();
        Check(lines.Count == 2 && lines[1].StartsWith("Aligned"), "and the next set");
        lines.RemoveAt(1);
        Step();
        Step();
        Check(lines.Count == 1, "following the route is not logged");
        var parked = new TrainCar();
        parked.Bogies[0].track = level;
        Step();
        loco.Bogies[0].Span = 110;
        Step();
        Check(lines.Count == 2 && lines[1].Contains("Occupied track"), "a hold is logged once");
        parked.Bogies[0].track = null;
        Step();
        Check(lines.Count == 3 && lines[2].StartsWith("Monitoring"), "and so is its end");
        loco.Bogies[0].track = end;
        Step();
        Check(Manager.Destination == null && lines.Last() == "Destination track reached", "arrival is logged");

        Manager.StartRoute("H-3", false);
        Step();
        Check(!Manager.Offered && Manager.IsArmed, "one way there starts at once");
        Manager.Clear("Ready");

        // The later stops of a job keep the answer.
        loco.Bogies[0].track = start;
        Task There() => new Task { type = TaskType.Transport, destinationTrack = end };
        var job = new Job { ID = "J-1" };
        Task one = There(), back = new Task { type = TaskType.Transport, destinationTrack = start }, two = There();
        job.tasks.Add(new Task { type = TaskType.Sequential, nestedTasks = new List<Task> { one, back, two } });
        JobsManager.Instance.currentJobs.Add(job);
        Manager.StartRoute("H-2", false, JobLeg.Choices().Single());
        Step();
        Check(Manager.Offered, "a job asks as well");
        Manager.Accept(Manager.Offers[1]);
        Step();
        one.state = TaskState.Done;
        back.state = TaskState.Done;
        Step();
        Check(!Manager.Offered && Manager.IsArmed && Manager.CurrentRoute.Choice == Choice.Easiest &&
            Manager.RemainingRoute.Select(step => step.track).Contains(level), "a later stop does not ask again");
        lines.Clear();
        two.state = TaskState.Done;
        Step();
        Check(lines.Single() == "Route ended. No remaining job stop", "the end of a job is not a warning");
        JobsManager.Instance.currentJobs.Clear();
        Manager.StartRoute("H-9", false);
        Step();
        Check(lines.Last() == "Warning: Route to H-9 stopped. Destination unavailable", "a stopped route is a warning");
        entry.OnToggle(entry, false);
        loco.Bogies[0].track = null;
    }

    private static void MapChecks(RailMap map, RailMap vanilla)
    {
        Load(vanilla.Tracks);
        Check(vanilla.Tracks.Sum(track => Survey.Of(track).Right == 0 ? 0 : track.span) < 2000, "the game itself has next to no double line");
        Load(map.Tracks);
        var pairs = map.Tracks.Where(track => track.name.Contains("_[doubletrack]_[")).ToArray();
        Check(pairs.Length > 40 && pairs.Count(track => Survey.Of(track).Right != 0) >= pairs.Length * 0.95, "Double Track's lines are found");

        // Both lines of a pair point opposite ways, from anywhere to anywhere.
        var yards = map.Tracks.Where(track => track.name.StartsWith("[Y]") && track.span > 80 && Survey.Of(track).Usable).ToArray();
        var random = new Random(4);
        double wrong = 0, total = 0, slower = 0;
        int routes = 0, easier = 0;
        while (routes < 400)
        {
            var from = new Step(yards[random.Next(yards.Length)], random.Next(2) == 0);
            var to = yards[random.Next(yards.Length)];
            if (from.Track == to || !(Planner.Find(from, to) is List<Step> fastest)) continue;
            routes++;
            var easiest = Planner.Find(from, to, Choice.Easiest);
            wrong += fastest.Concat(easiest).Sum(step => Survey.Of(step.Track).OnLeft(step.Forward) ? step.Track.span : 0);
            total += fastest.Concat(easiest).Sum(step => step.Track.span);
            slower = Math.Max(slower, Cost(fastest, Choice.Fastest) - Cost(easiest, Choice.Fastest));
            slower = Math.Max(slower, Cost(easiest, Choice.Easiest) - Cost(fastest, Choice.Easiest));
            if (Steepest(easiest) < Steepest(fastest) - 0.25) easier++;
        }
        Check(slower < 1e-6, "neither choice beats the other at its own game");
        Check(wrong < total * 0.01, $"left-hand running is {wrong / total * 100:F1}% of 400 real routes");
        Check(easier > 20 && easier < 150, $"{easier} of 400 real routes have an easier way");

        double Cost(List<Step> path, Choice choice) => path.Skip(1).Sum(step => Survey.Of(step.Track).Cost(step.Forward, choice));
        double Steepest(List<Step> path) => path.Max(step => Survey.Of(step.Track).Steepest(step.Forward));
    }
}
