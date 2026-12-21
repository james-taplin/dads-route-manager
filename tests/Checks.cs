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
    private static void Check(bool ok, string name)
    {
        if (!ok) throw new Exception(name);
        Console.WriteLine("PASS " + name);
        passed++;
    }

    public static void Main()
    {
        var approach = new RailTrack { name = "A" };
        var shortWay = new RailTrack { name = "B" };
        var longWay = new RailTrack { name = "C", span = 350 };
        var goal = new RailTrack { name = "D" };
        var rails = new[] { approach, shortWay, longWay, goal };
        RailTrackRegistryBase.RailTracks = rails;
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
        CarSpawner.Instance.AllCars.Add(loco);
        var head = new Head { Track = approach };
        Singleton._instance.AllControllers.Add(head);
        foreach (string id in new[] { "AITraffic", "DVDispatchATC", "DVSignals" })
            UnityModManager.modEntries.Add(new UnityModManager.ModEntry { Id = id });
        var safety = new Protection();
        loco.Bogies = new[] { new Bogie { track = shortWay }, bogie };
        Check(new Route("D", false).Remaining.First().Item1 == approach, "front bogie across boundary");
        Check(new Route("A", true).Remaining.First().Item1 == shortWay, "rear bogie across boundary");
        loco.Bogies = new[] { bogie };
        var route = new Route("D", false);
        Check(route.Remaining.ElementAt(1).Item1 == shortWay, "lower distance beats first branch");
        shortWay.name = "Abandoned-0";
        Check(new Route("D", false).Remaining.ElementAt(1).Item1 == longWay, "DoubleTrack exclusion");
        shortWay.name = "Derail-SM";
        Check(new Route("D", false).Remaining.ElementAt(1).Item1 == longWay, "Double Track 2.2.0 derail siding");
        shortWay.name = "B";
        Check(route.Tick(safety, false).Contains("alignment") && points.writes == 0, "preview only");
        Check(route.MetresToEntry == 200 && route.NextPoints == 100, "distance ends at destination entrance");
        var mapDistances = new System.Collections.Generic.List<double> { 0, 15, 30, 45 };
        Check(MapProgress.Endpoint(mapDistances, 45) == 3 && MapProgress.Endpoint(mapDistances, 46) == 3,
            "map starts at full distance");
        Check(MapProgress.Endpoint(mapDistances, 19) == 2 && MapProgress.Endpoint(mapDistances, 15) == 1,
            "map trims behind train");
        Check(MapProgress.Endpoint(mapDistances, 0) == 0, "map reaches destination");
        bogie.Span = 40;
        route.Tick(safety, false);
        var path = route.GuideSegments(90).ToArray();
        Check(route.MetresToEntry == 160 && route.NextPoints == 60, "live distances follow bogie");
        Check(path.Length == 2 && path[0].from == 40 && path[0].to == 100 &&
            path[1].track == shortWay && path[1].to == 30, "guidance clips planned branch to range");
        bogie.Span = 0;
        void Hold(string expected)
        {
            string result = route.Tick(safety, true);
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
        Check(route.Tick(safety, false).Contains("alignment"), "own DV Signals reservation does not hold");
        MultiplayerIntegration.IsMpRunning = true;
        Hold("DV Signals reservation (multiplayer)");
        MultiplayerIntegration.IsMpRunning = false;
        TrackReserver.reserved = null;
        head.DisallowPassing = true;
        string signalled = route.Tick(safety, true);
        Check(points.writes == 1 && points.selectedBranch == 1 && signalled.Contains("Aligned"),
            "red signal still lets clear points be set");
        Check(route.Tick(safety, true).Contains("DV Signals stop") && points.writes == 1,
            "red remaining after alignment holds");
        head.DisallowPassing = false;
        points.selectedBranch = 0;
        points.writes = 0;
        head.Unlit = true;
        Check(!route.Tick(safety, false).Contains("DV Signals") && points.writes == 0, "unlit signal is out of use");
        head.Unlit = false;
        JunctionSwitcherManager.Instance.allowed = false;
        Hold("Switching restricted");
        JunctionSwitcherManager.Instance.allowed = true;
        bogie.Span = 95;
        Hold("too close");
        bogie.Span = 85;
        route.Tick(safety, true);
        Check(points.writes == 1, "standing train sets points 15 m ahead");
        points.selectedBranch = 0;
        points.writes = 0;
        DV.PlayerManager.LastLoco.speed = 5;
        Hold("too close");
        DV.PlayerManager.LastLoco.speed = 0;
        bogie.Span = 0;
        var npc = new TrainCar();
        npc.Bogies[0].track = longWay;
        CarSpawner.Instance.AllCars.Add(npc);
        Hold("Occupied track");
        CarSpawner.Instance.AllCars.Remove(npc);
        Func<RailTrack, string> veto = track => track == shortWay ? "Third party" : null;
        DadsRouteManager.Main.TrackRestriction += veto;
        Hold("Third party");
        DadsRouteManager.Main.TrackRestriction -= veto;
        approach.span = 2000;
        route = new Route("D", false);
        RailGraph.s_instance.reserved = shortWay;
        Hold("AI Traffic reservation");
        RailGraph.s_instance.reserved = null;
        Check(route.Tick(safety, true, 1500).Contains("1.5 km ahead") && points.writes == 0,
            "managed distance leaves points beyond range");
        RailGraph.s_instance.reserved = shortWay;
        Check(route.Tick(safety, true, 1500).Contains("Monitoring") && points.writes == 0,
            "managed distance ignores holds beyond range");
        RailGraph.s_instance.reserved = null;
        route.Tick(safety, true);
        Check(points.writes == 1 && points.selectedBranch == 1 && route.NextPoints == 2000,
            "align 2 km away on first tick after release");
        approach.span = 100;
        route.Tick(safety, true);
        Check(points.writes == 1, "no redundant writes");
        var planned = points.outBranches[1];
        points.outBranches[1] = new Junction.Branch(goal, true);
        try { route.Tick(safety, true); throw new Exception("Changed layout accepted"); }
        catch (InvalidOperationException ex) when (ex.Message.Contains("layout"))
        { Check(points.writes == 1, "layout change stops control"); }
        points.outBranches[1] = planned;
        points.selectedBranch = 0;
        bogie.track = shortWay;
        bogie.Span = 95;
        var rear = new Route("A", true);
        rear.Tick(safety, true);
        var segment = rear.GuideSegments(500).Single();
        Check(segment.from == 95 && segment.to == 0 && rear.NextPoints == 95, "rearward guidance");
        Check(points.selectedBranch == 1, "trailing approach");
        // Travel around a balloon loop, re-entering the same points from the opposite leg.
        shortWay.output.Clear();
        shortWay.output.Add(new Junction.Branch(longWay, false));
        longWay.output.Clear();
        approach.input.Add(new Junction.Branch(goal, true));
        bogie.track = approach;
        bogie.Span = 0;
        var loop = new Route("D", false);
        Check(loop.Count == 5 && loop.Tick(safety, true).Contains("first traversal") &&
            points.selectedBranch == 1, "repeated junction preserves nearer alignment");
        bogie.track = longWay;
        bogie.Span = 200;
        bogie.TrackDirectionSign = -1;
        loop.Tick(safety, true);
        Check(points.selectedBranch == 0, "second traversal uses its own branch");
        RailGraph.s_instance = null;
        try { safety.IsCurrent(); throw new Exception("Missing graph accepted"); }
        catch (InvalidOperationException) { Check(true, "missing active provider stops control"); }
        UnityModManager.modEntries.Clear();
        Check(new Protection().IsCurrent(), "standalone mode");
        RadioChecks();
        Console.WriteLine(passed + " passed");
    }
}
