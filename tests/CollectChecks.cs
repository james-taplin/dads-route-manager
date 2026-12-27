using System;
using System.Collections.Generic;
using System.Linq;
using CommsRadioAPI;
using DadsRouteManager;
using DV.Logic.Job;
using DV.ThingTypes;
using Signals.Game;
using UnityModManagerNet;
using Manager = DadsRouteManager.Main;

// Coupling to standing trains, and routes that reverse more than once.
internal static partial class Checks
{
    // Main and Loop side by side between West and East, all laid west to east. Trains can run round.
    // As in the game, the points themselves are short tracks of their own, 24 m long.
    private sealed class Station
    {
        internal readonly RailTrack West = Lay("S-W-1", (-400, 0, 0), (0, 0, 0)), East = Lay("S-E-1", (500, 0, 0), (900, 0, 0)),
            Main = Lay("S-M-1", (24, 0, 0), (476, 0, 0)), Loop = Lay("S-L-1", (24, 0, 12), (476, 0, 12));
        internal readonly Junction WestPoints, EastPoints;
        internal readonly TrainCar Loco = new TrainCar();
        internal readonly TrainCar[] Wagons = Enumerable.Range(0, 5).Select(_ => new TrainCar()).ToArray();
        internal Trainset Set => Wagons[0].trainset;

        internal Station()
        {
            RailTrack westMain = Lay("S-T-1", (0, 0, 0), (24, 0, 0)), westLoop = Lay("S-T-2", (0, 0, 0), (21, 0, 12)),
                eastMain = Lay("S-T-3", (476, 0, 0), (500, 0, 0)), eastLoop = Lay("S-T-4", (479, 0, 12), (500, 0, 0));
            WestPoints = Fork((West, false), (westMain, true), (westLoop, true));
            EastPoints = Fork((East, true), (eastMain, false), (eastLoop, false));
            Plain(westMain, false, Main, true);
            Plain(westLoop, false, Loop, true);
            Plain(Main, false, eastMain, true);
            Plain(Loop, false, eastLoop, true);
            Load(West, East, Main, Loop, westMain, westLoop, eastMain, eastLoop);
            // The wagons stand on the main from x = 200 to 280. The locomotive faces west.
            Trainset.Couple(Wagons);
            for (int i = 0; i < Wagons.Length; i++) Put(Wagons[i], Main, 176 + i * 20, -1);
            Trainset.Couple(Loco);
            DV.PlayerManager.LastLoco = Loco;
            foreach (var car in Wagons.Append(Loco))
            {
                car.FrontCouplerAnchor.position.along = 3;
                car.RearCouplerAnchor.position.along = -3;
            }
            Trainset.allSets.Clear();
            Trainset.allSets.AddRange(new[] { Set, Loco.trainset });
        }

        internal static void Put(TrainCar car, RailTrack track, double at, int facing)
        {
            car.Bogies[0].track = track;
            car.Bogies[0].Span = at;
            car.Bogies[0].TrackDirectionSign = facing;
        }

        internal string Offers(RailTrack haul = null) => string.Join(", ", Route.Collect("S-M-1", Set, haul)
            .Select(route => route.Waiting.Side + (route.Leading ? " " : " in reverse ") + route.Stops));

        internal void Remove()
        {
            foreach (var car in Wagons.Append(Loco)) car.Bogies[0].track = null;
            Trainset.allSets.Clear();
        }
    }

    private static void CollectChecks()
    {
        var yard = new Station();
        Station.Put(yard.Loco, yard.West, 300, -1);
        // It can back straight on, or run round to the other end. There it would face the train.
        Check(yard.Offers() == "west 0, east in reverse 1", "each end is offered: " + yard.Offers());
        var route = Route.Collect("S-M-1", yard.Set, null)[0];
        Check(route.Rear && route.MetresToEntry == 100 + 200 - 6 && route.Guidance.StartsWith("294 m to train"), "distance is between the couplers");
        yard.WestPoints.selectedBranch = 1;
        Check(Tick(route, true).Contains("Aligned") && yard.WestPoints.selectedBranch == 0, "points are set towards the train");
        Check(Tick(route, true).Contains("Monitoring"), "the train to couple to is not traffic");
        // DV Signals shows red for the occupied track, however the points are set.
        var red = new Head { Track = yard.West, Forward = true, Span = 350, DisallowPassing = true };
        Singleton._instance.AllControllers.Add(red);
        UnityModManager.modEntries.Add(new UnityModManager.ModEntry { Id = "DVSignals" });
        route = Route.Collect("S-M-1", yard.Set, null)[0];
        yard.WestPoints.selectedBranch = 1;
        Check(Tick(route, true).Contains("Aligned") && Tick(route, true) == "DV Signals stop", "a red signal before the train is reported, with the points set");
        Station.Put(yard.Loco, yard.West, 360, -1);
        Check(Tick(route, true).Contains("Monitoring"), "and no longer once passed");
        Station.Put(yard.Loco, yard.West, 300, -1);
        Singleton._instance.AllControllers.Remove(red);
        UnityModManager.modEntries.Clear();
        route = Route.Collect("S-M-1", yard.Set, null)[0];
        int section = route.Cursor;
        Check(route.Locate(0, ref section, out double end) == yard.Main && end == 170, "the line ends at its coupler");
        Station.Put(yard.Loco, yard.Main, 156, -1);
        Check(Tick(route, true) == "Ease up and couple" && route.MetresToEntry == 14 && !route.Arrived, "it ends by coupling, not by arriving");
        for (int i = 0; i < 5; i++) yard.Wagons[i].Bogies[0].Span += 2;
        route.Check(true);
        Check(route.MetresToEntry == 16, "a train that is nudged along is followed");
        var other = new TrainCar();
        Station.Put(other, yard.Main, 171, 1);
        Check(Tick(route, true) == "Occupied track", "something in between is traffic");
        Check(Failure(() => Route.Collect("S-M-1", yard.Set, null)) == "" && yard.Offers() == "east in reverse 2", "and that end is not offered");
        Station.Put(other, yard.Loop, 200, 1);
        Station.Put(yard.Loco, yard.West, 300, -1);
        Check(yard.Offers() == "west 0", "no way round past parked wagons");
        other.speed = 5;
        Check(yard.Offers() == "west 0, east in reverse 1", "passing traffic does not count");
        other.Bogies[0].track = null;
        yard.Wagons[0].Bogies[0].track = yard.West;
        Check(Stops(route, "Waiting train moved"), "a train that leaves its track ends the route");
        yard.Wagons[0].Bogies[0].track = yard.Main;
        new Trainset(yard.Wagons.Append(yard.Loco).ToArray());
        route.Check(true);
        Check(route.Arrived && route.Status == "Coupled to the train", "coupling ends it");
        Check(Failure(() => Route.Collect("S-M-1", yard.Set, null)).Contains("Already coupled"), "own train cannot be collected");

        // Running round. The locomotive stands at the west end of the wagons it has just left.
        yard.Remove();
        yard = new Station();
        Station.Put(yard.Loco, yard.Main, 156, -1);
        route = Route.Collect("S-M-1", yard.Set, null).Single(each => each.Waiting.Side == "east");
        Check(route.Stops == 2 && !route.Rear && !route.Leading && route.MetresToEntry == 180 + 35, "it can run round its own wagons");
        Check(!Tick(route, true).Contains("Occupied"), "the wagons left behind do not hold it");
        Station.Put(yard.Loco, yard.West, 400 - 35, -1);
        route.Check(true);
        Check(route.ReadyToReverse, "clear of the points it stops");
        route = route.Reversed();
        Check(route.Reversing && route.Rear && route.Remaining.Any(step => step.Item1 == yard.Loop) && route.Stops == 1, "then passes them on the loop");
        Station.Put(yard.Loco, yard.East, 35, -1);
        route.Check(true);
        route = route.Reversed();
        Check(!route.Reversing && !route.Rear && !Tick(route, true).Contains("Occupied") && yard.EastPoints.selectedBranch == 0 &&
            route.MetresToEntry == 35 + 220 - 6, "and comes back on to their other end");
        yard.Remove();

        SeveralReversals();
        CollectControls();
        if (RailMap.Find("doubletrack.map") is string path) GoodsFactory(new RailMap(path));
    }

    private static void SeveralReversals()
    {
        // From A by way of S to B, then by way of T to C. A and C never meet.
        RailTrack a = new RailTrack { name = "R-A", span = 200 }, b = new RailTrack { name = "R-B", span = 200 }, c = new RailTrack { name = "R-C", span = 200 },
            s = new RailTrack { name = "R-S", span = 100 }, t = new RailTrack { name = "R-T", span = 100 };
        var first = Fork((s, true), (a, false), (b, false));
        var second = Fork((t, true), (b, true), (c, true));
        Load(a, b, c, s, t);
        var loco = new TrainCar();
        DV.PlayerManager.LastLoco = loco;
        Station.Put(loco, a, 100, 1);
        var route = Route.Plan("R-C", false, null, null);
        Check(route.Stops == 2 && route.MetresToEntry == 100 + 35 && route.AfterReversing == 15 + 200 + 35 + 15, "two reversals are planned");
        Check(route.Guidance.Contains("135 m to first of 2 stops"), "and announced");
        first.selectedBranch = 1;
        route.Check(true);
        Station.Put(loco, s, 35, 1);
        route.Check(true);
        route = route.Reversed();
        Check(route.Reversing && route.Rear && route.Stops == 1 && route.MetresToEntry == 35 + 200 + 35 && route.AfterReversing == 15, "the second move ends at a stop too");
        route.Check(true);
        Check(first.selectedBranch == 1 && first.writes == 2, "the first points are set back");
        Station.Put(loco, t, 35, -1);
        route.Check(true);
        route = route.Reversed();
        Check(!route.Reversing && !route.Rear && route.MetresToEntry == 35, "the third move runs to the destination");
        second.selectedBranch = 0;
        route.Check(true);
        Check(second.selectedBranch == 1, "over the other leg");
        Station.Put(loco, c, 20, 1);
        Check(Tick(route, true) == "Destination track reached", "and arrives");
        loco.Bogies[0].track = null;
    }

    private static void CollectControls()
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
        var yard = new Station();
        Station.Put(yard.Loco, yard.West, 300, -1);
        AStateBehaviour state = null;
        void Press(InputAction action = InputAction.Activate) => state = state.OnAction(null, action);
        void Open()
        {
            state = CommsRadioMode.Start;
            Press();
        }
        Open();
        Press(InputAction.Up);
        Press(InputAction.Up);
        Check(state.state.lcdContent == "Collect train", "the radio can collect a train");
        Press();
        Check(state.state.lcdContent == "S", "it lists stations with standing trains");
        Press();
        Check(state.state.lcdContent == "S-M-1\n5 vehicles" && state.state.lcdAction == "Select 1/1", "and the trains there, but not the driver's own");
        Press();
        Step();
        state = state.OnUpdate(null);
        Check(Manager.Offered && !Manager.IsArmed && state.state.lcdContent == "Leave west\nDirect, 294 m, 1 min\nStart rearward", "the way to leave is offered");
        Press(InputAction.Up);
        Check(state.state.lcdContent.StartsWith("Leave east in reverse\n1 stop, "), "and the other way");
        Press(InputAction.Down);
        Press();
        lines.Clear();
        Step();
        Check(Manager.IsArmed && Manager.GetHudText(yard.Loco).Contains("S-M-1  ·  294 m to train"), "the HUD counts down to the train");
        // Taking a wagon along changes the train.
        var extra = new TrainCar();
        Station.Put(extra, yard.West, 280, -1);
        Trainset.Couple(yard.Loco, extra);
        Step();
        Check(Manager.Offered && !Manager.IsArmed, "a changed train is planned again");
        Trainset.Couple(yard.Loco);
        extra.Bogies[0].track = null;
        Step();
        Manager.Accept(Manager.Offers[0]);
        new Trainset(yard.Wagons.Append(yard.Loco).ToArray());
        Step();
        Check(Manager.Destination == null && Manager.Status == "Coupled to the train" && lines.Last() == "Coupled to the train", "the route ends once coupled");
        Trainset.Couple(yard.Wagons);
        Trainset.Couple(yard.Loco);

        // A job knows its wagons and where they go.
        var cars = yard.Wagons.Select(_ => new Car()).ToList();
        for (int i = 0; i < cars.Count; i++) TrainCarRegistry.Instance.logicCarToTrainCar[cars[i]] = yard.Wagons[i];
        Trainset.allSets.Clear();
        Trainset.allSets.AddRange(new[] { yard.Set, yard.Loco.trainset });
        var job = new Job { ID = "S-FH-1" };
        var haul = new Task { type = TaskType.Transport, destinationTrack = yard.East, cars = cars };
        job.tasks.Add(haul);
        JobsManager.Instance.currentJobs.Add(job);
        Check(yard.Offers(yard.East) == "east in reverse 1", "only the end the job can leave from is offered");
        Open();
        Press();
        Check(state.state.lcdContent == "S-FH-1\nCollect at S-M-1\n5 vehicles", "a job offers to fetch its wagons first");
        Press(InputAction.Up);
        Check(state.state.lcdContent == "S-FH-1\nS-E-1", "then to go to its destination");
        Press(InputAction.Down);
        Press();
        Step();
        Check(Manager.Offered && Manager.Offers.Single().Waiting.Side == "east", "and leaves towards it");
        Manager.Cancel();
        foreach (var wagon in yard.Wagons) wagon.Bogies[0].track = yard.East;
        Check(!JobLeg.ToCollect().Any(), "wagons already there need no fetching");
        JobsManager.Instance.currentJobs.Clear();
        TrainCarRegistry.Instance.logicCarToTrainCar.Clear();
        yard.Remove();
        Open();
        Press(InputAction.Up);
        Press(InputAction.Up);
        Press();
        Check(state.state.lcdContent == "No trains waiting", "no trains");
        entry.OnToggle(entry, false);
    }

    // James's example. The locomotive stands on C facing south-west, and the train on D is to leave
    // south-west behind it. That takes three reversals: past the points towards B, down the diagonal
    // to the far end of D, along an empty D track to its near end, and back on to the train.
    private static void GoodsFactory(RailMap map)
    {
        Load(map.Tracks);
        RailTrack Yard(string name) => map["[Y]_[GF]_[" + name + "]"];
        var loco = new TrainCar();
        DV.PlayerManager.LastLoco = loco;
        Station.Put(loco, Yard("C-01-SP"), 90, 1);
        var wagons = Enumerable.Range(0, 12).Select(_ => new TrainCar()).ToArray();
        var set = Trainset.Couple(wagons);
        for (int i = 0; i < wagons.Length; i++) Station.Put(wagons[i], Yard("D-05-I"), 300 - i * 20, 1);
        var offers = Route.Collect("GF-D-5-I", set, null);
        var wanted = offers.Single(route => route.Leading && route.Waiting.Side == "south-west");
        Check(wanted.Stops == 3 && !wanted.Rear, "Goods Factory: three reversals, starting forward");
        Check(offers.Any(route => !route.Leading && route.Waiting.Side == "south-west" && route.Stops == 1), "one reversal round the loop leaves it facing the wrong way");
        var used = new List<string>();
        for (var route = wanted; ; route = route.Reversed())
        {
            used.AddRange(route.Remaining.Select(step => step.Item1.name));
            if (!route.Reversing) break;
            // Straight to the stop, one vehicle long.
            int section = route.Cursor;
            var track = route.Locate(0, ref section, out double at);
            Station.Put(loco, track, at, route.Remaining.Last().Item2 != route.Rear ? 1 : -1);
            route.Check(true);
            Check(route.ReadyToReverse, "it stops clear of the points");
        }
        Check(used.Any(name => name.Contains("_[B-")) && used.Any(name => name.Contains("_[D-0") && !name.Contains("D-05")) && used.Last() == Yard("D-05-I").name,
            "by way of B and an empty D track");
        foreach (var car in wagons.Append(loco)) car.Bogies[0].track = null;
    }
}
