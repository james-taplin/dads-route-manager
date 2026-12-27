using System;
using System.Linq;
using AITraffic.Navigation;
using DadsRouteManager;
using Signals.Game;
using Signals.Game.Railway;
using UnityModManagerNet;

internal static partial class Checks
{
    private static int passed;
    private static RailTrack[] original;
    private static void Check(bool ok, string name)
    {
        if (!ok) throw new Exception(name);
        Console.WriteLine("PASS " + name);
        passed++;
    }

    private static string Tick(Route route, bool write, double range = double.PositiveInfinity)
    {
        route.Check(write, range);
        return route.Status;
    }

    private static bool Stops(Route route, string reason)
    {
        try { route.Check(true); }
        catch (Exception ex) { return ex.GetBaseException().Message.Contains(reason); }
        return false;
    }

    public static void Main()
    {
        var approach = new RailTrack { name = "A" };
        var shortWay = new RailTrack { name = "B" };
        var longWay = new RailTrack { name = "C", span = 350 };
        var goal = new RailTrack { name = "D" };
        original = new[] { approach, shortWay, longWay, goal };
        RailTrackRegistryBase.RailTracks = original;
        var points = new Junction { inBranch = new Junction.Branch(approach, false) };
        approach.outJunction = points;
        points.outBranches.Add(new Junction.Branch(longWay, true));
        points.outBranches.Add(new Junction.Branch(shortWay, true));
        approach.output = points.outBranches;
        shortWay.inJunction = longWay.inJunction = points;
        shortWay.input.Add(points.inBranch);
        longWay.input.Add(points.inBranch);
        shortWay.output.Add(new Junction.Branch(goal, true));
        longWay.output.Add(new Junction.Branch(goal, true));
        var loco = new TrainCar();
        var bogie = loco.Bogies[0];
        bogie.track = approach;
        DV.PlayerManager.LastLoco = loco;
        var head = new Head { Track = approach };
        Singleton._instance.AllControllers.Add(head);
        foreach (string id in new[] { "AITraffic", "DVDispatchATC", "DVSignals" })
            UnityModManager.modEntries.Add(new UnityModManager.ModEntry { Id = id });
        loco.Bogies = new[] { new Bogie { track = shortWay }, bogie };
        Check(new Route("D", false).Remaining.First().Item1 == approach, "front bogie across boundary");
        Check(new Route("A", true).Remaining.First().Item1 == shortWay, "rear bogie across boundary");
        loco.Bogies = new[] { bogie };
        var route = new Route("D", false);
        Check(route.Remaining.ElementAt(1).Item1 == shortWay, "lower distance beats first branch");
        shortWay.name = "Abandoned-0";
        Survey.Forget(); // names and lengths are read once per world
        Check(new Route("D", false).Remaining.ElementAt(1).Item1 == longWay, "DoubleTrack exclusion");
        shortWay.name = "Derail-SM";
        Survey.Forget();
        Check(new Route("D", false).Remaining.ElementAt(1).Item1 == longWay, "Double Track 2.2.0 derail siding");
        shortWay.name = "B";
        Survey.Forget();
        Check(Tick(route, false).Contains("alignment") && points.writes == 0, "preview only");
        Check(route.MetresToEntry == 200 && route.NextPoints == 100, "distance ends at destination entrance");
        bool At(Route line, double toEntry, RailTrack track, double span)
        {
            int section = line.Cursor;
            return line.Locate(toEntry, ref section, out double at) == track && at == span;
        }
        Check(At(route, 200, approach, 0) && route.Length == 200, "line starts at full distance");
        bogie.Span = 40;
        route.Check(false);
        Check(route.MetresToEntry == 160 && route.NextPoints == 60, "live distances follow bogie");
        Check(At(route, 160, approach, 40) && At(route, 101, approach, 99), "line starts at the train");
        Check(At(route, 100, shortWay, 0) && At(route, 70, shortWay, 30), "line follows the planned branch");
        Check(At(route, 0, shortWay, 100), "line stops at the destination entrance");
        bogie.Span = 0;
        void Hold(string expected)
        {
            string result = Tick(route, true);
            Check(result.Contains(expected) && points.writes == 0, expected);
        }
        RailGraph.s_instance.reserved = shortWay;
        Hold("AI Traffic reservation");
        RailGraph.s_instance.reserved = null;
        SwitchController._instance.locked = true;
        Hold("AI Traffic switch lock");
        SwitchController._instance.locked = false;
        var ctc = DVDispatchATC.Main._runner;
        ctc.reservation = 2;
        Hold("CTC reservation");
        ctc.reservation = -1;
        ctc.locked = true;
        Hold("CTC junction");
        ctc.locked = false;
        ctc.occupied = true;
        Hold("CTC traffic");
        ctc.occupied = false;
        TrackReserver.reserved = longWay;
        Check(Tick(route, false).Contains("alignment"), "own DV Signals reservation does not hold");
        MultiplayerIntegration.IsMpRunning = true;
        Hold("DV Signals reservation (multiplayer)");
        MultiplayerIntegration.IsMpRunning = false;
        Check(Tick(route, false).Contains("alignment"), "leaving multiplayer releases own reservation");
        TrackReserver.reserved = null;
        var traffic = UnityModManager.FindMod("AITraffic");
        RailGraph.s_instance.reserved = shortWay;
        traffic.Active = false;
        Check(Tick(route, false).Contains("alignment"), "disabled traffic mod no longer holds");
        traffic.Active = true;
        Hold("AI Traffic reservation");
        var graph = RailGraph.s_instance;
        RailGraph.s_instance = new RailGraph();
        Check(Tick(route, false).Contains("alignment"), "replaced traffic graph is picked up");
        RailGraph.s_instance = graph;
        graph.reserved = null;
        head.DisallowPassing = true;
        string signalled = Tick(route, true);
        Check(points.writes == 1 && points.selectedBranch == 1 && signalled.Contains("Aligned"),
            "red signal still lets clear points be set");
        Check(Tick(route, true).Contains("DV Signals stop") && points.writes == 1,
            "red remaining after alignment holds");
        bogie.Span = 21;
        Check(!Tick(route, true).Contains("DV Signals"), "signal behind the train no longer counts");
        bogie.Span = 0;
        head.Forward = false;
        Check(!Tick(new Route("D", false), true).Contains("DV Signals"), "signal facing the other way is ignored");
        head.Forward = true;
        head.Exists = false;
        Check(!Tick(new Route("D", false), true).Contains("DV Signals"), "removed signal is ignored");
        head.Exists = true;
        var added = new Head { Track = shortWay, DisallowPassing = true };
        head.DisallowPassing = false;
        Check(Tick(route, true).Contains("Monitoring towards D"), "clear route is monitored");
        Singleton._instance.AllControllers.Add(added);
        Check(Tick(route, true) == "DV Signals stop", "signal added during a route is picked up");
        Singleton._instance.AllControllers.Remove(added);
        var lost = new Head();
        Singleton._instance.AllControllers.Add(lost);
        Check(Stops(route, "placement unavailable"), "signal without a position stops control");
        Singleton._instance.AllControllers.Remove(lost);
        points.selectedBranch = 0;
        points.writes = 0;
        head.Unlit = true;
        Check(!Tick(route, false).Contains("DV Signals") && points.writes == 0, "unlit signal is out of use");
        head.Unlit = false;
        JunctionSwitcherManager.Instance.allowed = false;
        Hold("Switching restricted");
        JunctionSwitcherManager.Instance.allowed = true;
        bogie.Span = 95;
        Hold("too close");
        bogie.Span = 85;
        route.Check(true);
        Check(points.writes == 1, "standing train sets points 15 m ahead");
        points.selectedBranch = 0;
        points.writes = 0;
        DV.PlayerManager.LastLoco.speed = 5;
        Hold("too close");
        DV.PlayerManager.LastLoco.speed = 0;
        bogie.Span = 0;
        var npc = new TrainCar();
        npc.Bogies[0].track = longWay;
        Hold("Occupied track");
        npc.Bogies[0].track = approach;
        npc.Bogies[0].Span = 60;
        Hold("Occupied track");
        var other = npc.trainset;
        npc.trainset = loco.trainset;
        Hold("Occupied track");
        bogie.Span = 61;
        Check(Tick(route, false).Contains("alignment"), "own wheels behind the leading bogie do not hold");
        npc.trainset = other;
        Check(Tick(route, false).Contains("alignment"), "nor does a vehicle left standing behind");
        npc.speed = 3;
        Hold("Occupied track");
        npc.speed = 0;
        npc.Bogies[0].track = null;
        bogie.Span = 0;
        Check(Tick(route, false).Contains("alignment"), "removed train releases the track");
        Func<RailTrack, string> veto = track => track == shortWay ? "Third party" : null;
        DadsRouteManager.Main.TrackRestriction += veto;
        Hold("Third party");
        DadsRouteManager.Main.TrackRestriction -= veto;
        approach.span = 2000;
        route = new Route("D", false);
        RailGraph.s_instance.reserved = shortWay;
        Hold("AI Traffic reservation");
        RailGraph.s_instance.reserved = null;
        Check(Tick(route, true, 1500).Contains("1.5 km ahead") && points.writes == 0,
            "managed distance leaves points beyond range");
        RailGraph.s_instance.reserved = shortWay;
        Check(Tick(route, true, 1500).Contains("Monitoring") && points.writes == 0,
            "managed distance ignores holds beyond range");
        RailGraph.s_instance.reserved = null;
        route.Check(true);
        Check(points.writes == 1 && points.selectedBranch == 1 && route.NextPoints == 2000,
            "align 2 km away on first tick after release");
        approach.span = 4900;
        points.selectedBranch = 0;
        points.writes = 0;
        route = new Route("D", false);
        Check(Tick(route, true, 2000).Contains("2.0 km ahead") && points.writes == 0, "2 km leaves points 4.9 km away");
        Check(Tick(route, true, 5000).Contains("Aligned points at 4900 m") && points.writes == 1, "5 km sets points 4.9 km away");
        approach.span = 100;
        route = new Route("D", false);
        route.Check(true);
        Check(points.writes == 1, "no redundant writes");
        foreach (int leg in new[] { 1, 0 })
        {
            var planned = points.outBranches[leg];
            points.outBranches[leg] = new Junction.Branch(goal, true);
            Check(Stops(route, "layout") && points.writes == 1, "layout change on leg " + leg + " stops control");
            points.outBranches[leg] = planned;
        }
        var joint = shortWay.output[0];
        shortWay.output[0] = new Junction.Branch(longWay, true);
        Check(Stops(route, "layout"), "changed plain joint stops control");
        shortWay.output[0] = joint;
        points.selectedBranch = 0;
        bogie.track = shortWay;
        bogie.Span = 95;
        var rear = new Route("A", true);
        rear.Check(true);
        Check(At(rear, 95, shortWay, 95) && At(rear, 0, shortWay, 0) && rear.NextPoints == 95, "rearward guidance");
        Check(points.selectedBranch == 1, "trailing approach");
        // Travel around a balloon loop, re-entering the same points from the opposite leg.
        shortWay.output.Clear();
        shortWay.output.Add(new Junction.Branch(longWay, false));
        longWay.output.Clear();
        approach.input.Add(new Junction.Branch(goal, true));
        bogie.track = approach;
        bogie.Span = 0;
        var loop = new Route("D", false);
        Check(loop.Count == 5 && Tick(loop, true).Contains("first traversal") &&
            points.selectedBranch == 1, "repeated junction preserves nearer alignment");
        bogie.track = longWay;
        bogie.Span = 200;
        bogie.TrackDirectionSign = -1;
        loop.Check(true);
        Check(points.selectedBranch == 0, "second traversal uses its own branch");
        points.selectedBranch = 1;
        RailGraph.s_instance = null;
        Check(Stops(loop, "RailGraph unavailable") && points.selectedBranch == 1, "missing active provider stops control");
        RailGraph.s_instance = graph;
        LongRoute();
        SignalBlocks();
        UnityModManager.modEntries.Clear();
        points.selectedBranch = 0;
        Check(Tick(new Route("D", false), true).Contains("Aligned"), "standalone mode");
        ReversalChecks();
        RadioChecks();
        ChoiceChecks();
        CollectChecks();
        Console.WriteLine(passed + " passed");
    }

    // Trailing points 700 m ahead, set for the other line, with DV Signals red because of them.
    private static void SignalBlocks()
    {
        RailTrack approach = new RailTrack { name = "P", span = 400 }, line = new RailTrack { name = "Q", span = 300 },
            other = new RailTrack { name = "R" }, single = new RailTrack { name = "U", span = 300 }, end = new RailTrack { name = "V" };
        var points = new Junction { inBranch = new Junction.Branch(single, true), junctionData = { junctionIdLong = "S-7-GF" } };
        points.outBranches.Add(new Junction.Branch(other, false));
        points.outBranches.Add(new Junction.Branch(line, false));
        approach.output.Add(new Junction.Branch(line, true));
        line.input.Add(new Junction.Branch(approach, false));
        line.outJunction = other.outJunction = single.inJunction = points;
        line.output.Add(points.inBranch);
        other.output.Add(points.inBranch);
        single.input = points.outBranches;
        single.output.Add(new Junction.Branch(end, true));
        end.input.Add(new Junction.Branch(single, false));
        RailTrackRegistryBase.RailTracks = new[] { approach, line, other, single, end };
        Survey.Forget();
        var signals = Singleton._instance.AllControllers;
        var before = signals.ToArray();
        var bogie = DV.PlayerManager.LastLoco.Bogies[0];
        bogie.track = approach;
        bogie.Span = 0;
        Head Red(string name, SignalType type, RailTrack track, double span) =>
            new Head { Name = name, Type = type, Track = track, Span = span, DisallowPassing = true };
        Route Start(params Head[] heads)
        {
            signals.Clear();
            signals.AddRange(heads);
            points.selectedBranch = 0;
            points.writes = 0;
            bogie.Span = 0;
            return new Route("V", false);
        }
        Head exit = Red("GF 21", SignalType.Exit, approach, 250), spacing = Red("532", SignalType.Spacing, line, 20);
        foreach (var type in new[] { SignalType.Spacing, SignalType.Shunting })
        {
            spacing.Type = type;
            var route = Start(exit, spacing);
            Check(Tick(route, true) == "Aligned points at 700 m" && points.selectedBranch == 1, type + " signal in the block does not hide its points");
            Check(route.Explained == "Aligned points at 700 m (points S-7-GF at 700 m, signal GF 21 red at 250 m)", "the log names them");
            Check(Tick(route, true) == "DV Signals stop" && points.writes == 1 &&
                route.Explained == "DV Signals stop (signal GF 21 red at 250 m, no points left to set in range)", "a red that stays is reported and named");
        }
        spacing.Type = SignalType.Spacing;
        Check(Tick(Start(spacing, exit), true).Contains("Aligned"), "in whichever order they are listed");
        Check(Tick(Start(exit, Red("533", SignalType.Spacing, approach, 350), spacing), true).Contains("Aligned"), "nor do several");
        var held = Start(exit, spacing);
        RailGraph.s_instance.reserved = line;
        Check(Tick(held, true) == "Holding at 700 m — AI Traffic reservation" && points.writes == 0, "a reservation between the signals still holds");
        Check(held.Explained.EndsWith("(points S-7-GF at 700 m, signal GF 21 red at 250 m)"), "and names the points held");
        RailGraph.s_instance.reserved = null;
        var parked = new TrainCar();
        parked.Bogies[0].track = line;
        parked.Bogies[0].Span = 100;
        Check(Tick(held, true).Contains("Occupied track") && points.writes == 0, "and so does a train there");
        parked.Bogies[0].track = null;
        foreach (var type in new[] { SignalType.Mainline, SignalType.Entry, SignalType.ExitMainline, SignalType.NotSet })
        {
            var route = Start(exit, Red("GF 3", type, line, 20));
            Check(Tick(route, true) == "DV Signals stop" && points.writes == 0, "a second red " + type + " signal still ends it");
            Check(route.Explained == "DV Signals stop (signal GF 21 red at 250 m, signal GF 3 red at 420 m, points beyond it wait)", "both are named");
        }
        Check(Tick(Start(exit, spacing, Red("GF 3", SignalType.Mainline, line, 200)), true) == "DV Signals stop" && points.writes == 0,
            "a main signal beyond the spacing signal does too");
        Check(Tick(Start(exit, Red("GF 3", SignalType.Mainline, line, 200), Red("9", SignalType.Spacing, line, 100)), true) == "DV Signals stop" && points.writes == 0,
            "even on the same track");
        var near = Start(spacing);
        bogie.track = line;
        bogie.Span = 10;
        DV.PlayerManager.LastLoco.speed = 5;
        spacing.Span = 280;
        bogie.Span = 270;
        Check(Tick(near, true) == "DV Signals stop" &&
            near.Explained == "DV Signals stop (points S-7-GF at 30 m, signal 532 red at 10 m, too close to change points)", "points too close are told apart");
        DV.PlayerManager.LastLoco.speed = 0;
        spacing.Span = 20;
        bogie.track = approach;
        bogie.Span = 0;
        near = Start(exit, spacing);
        near.Check(true);
        near.Check(true);
        GC.Collect();
        long start = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++) near.Check(true);
        Check(GC.GetAllocatedBytesForCurrentThread() == start, "checking past red signals allocates nothing");
        signals.Clear();
        signals.AddRange(before);
        RailTrackRegistryBase.RailTracks = original;
        bogie.track = original[0];
        Survey.Forget();
    }

    // 60 facing and trailing points over 12 km, with every optional mod active.
    private static void LongRoute()
    {
        var rails = new System.Collections.Generic.List<RailTrack>();
        RailTrack Rail(string name, double span)
        {
            var rail = new RailTrack { name = name, span = span };
            rails.Add(rail);
            return rail;
        }
        void Join(RailTrack single, bool first, params (RailTrack track, bool first)[] legs)
        {
            var points = new Junction { inBranch = new Junction.Branch(single, first) };
            foreach (var leg in legs) points.outBranches.Add(new Junction.Branch(leg.track, leg.first));
            foreach (var end in legs.Append((single, first)))
                if (end.Item2) end.Item1.inJunction = points;
                else end.Item1.outJunction = points;
        }
        var start = Rail("L-0", 200);
        for (int i = 1; i <= 30; i++)
        {
            RailTrack through = Rail("T-" + i, 200), loop = Rail("S-" + i, 210), next = Rail("L-" + i, 200);
            Join(rails[rails.Count - 4], false, (loop, true), (through, true));
            Join(next, true, (loop, false), (through, false));
            Singleton._instance.AllControllers.Add(new Head { Track = through });
        }
        RailTrackRegistryBase.RailTracks = rails.ToArray();
        var loco = DV.PlayerManager.LastLoco;
        loco.Bogies[0].track = start;
        loco.Bogies[0].Span = 50;
        loco.Bogies[0].TrackDirectionSign = 1;
        var route = new Route("L-30", false);
        Check(route.Count == 61 && route.MetresToEntry == 11950, "long route planned");
        int checks = 1;
        while (Tick(route, true).Contains("Aligned")) checks++;
        Check(checks == 61 && route.Status.Contains("towards L-30"), "one set of points per check over 12 km");
        GC.Collect();
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++) route.Check(true);
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        Check(bytes == 0, "checking 12 km allocates nothing");
        var parked = new TrainCar();
        parked.Bogies[0].track = rails.Find(rail => rail.name == "S-29");
        Check(Tick(route, true).Contains("Holding at 11350 m — Occupied track"), "traffic 11 km away holds");
        Check(Tick(route, true, 5000).Contains("Monitoring 5.0 km ahead"), "5 km range does not see it");
        parked.Bogies[0].track = null;
        loco.Bogies[0].track = RailTrackRegistryBase.RailTracks[0];
        RailTrackRegistryBase.RailTracks = original;
        loco.Bogies[0].track = original[0];
        loco.Bogies[0].Span = 0;
    }
}
