using System;
using System.Collections.Generic;
using System.Linq;
using DadsRouteManager;
using UnityModManagerNet;
using Manager = DadsRouteManager.Main;

// Trains with wagons, and routes that reverse once.
internal static partial class Checks
{
    // Two sidings, A and B, joined at points to a neck S, which carries on to T and buffers.
    private sealed class Yard
    {
        internal readonly RailTrack A = new RailTrack { name = "Y-A", span = 300 }, B = new RailTrack { name = "Y-B", span = 300 },
            S = new RailTrack { name = "Y-S", span = 60 }, T = new RailTrack { name = "Y-T", span = 200 },
            Far = new RailTrack { name = "Y-F", span = 100 };
        internal readonly Junction Points = new Junction();
        internal readonly TrainCar Loco = new TrainCar();
        internal TrainCar[] Train;

        internal Yard(int wagons)
        {
            // A and B run towards the points. S and T run away from them.
            Points.inBranch = new Junction.Branch(S, true);
            Points.outBranches.Add(new Junction.Branch(A, false));
            Points.outBranches.Add(new Junction.Branch(B, false));
            A.outJunction = B.outJunction = S.inJunction = Points;
            Join(S, T);
            Join(Far, B);
            RailTrackRegistryBase.RailTracks = new[] { A, B, S, T, Far };
            DV.PlayerManager.LastLoco = Loco;
            Train = new[] { Loco }.Concat(Enumerable.Range(0, wagons).Select(_ => new TrainCar())).ToArray();
            Trainset.Couple(Train);
        }

        private static void Join(RailTrack from, RailTrack to)
        {
            from.output.Add(new Junction.Branch(to, true));
            to.input.Add(new Junction.Branch(from, false));
        }

        // Puts the leading wheels this far beyond the points, with a vehicle every 20 m behind.
        internal void Place(double lead, RailTrack leg)
        {
            for (int i = 0; i < Train.Length; i++)
            {
                double at = lead - i * 20;
                var bogie = Train[i].Bogies[0];
                bogie.track = at < 0 ? leg : at < S.span ? S : T;
                bogie.Span = at < 0 ? leg.span + at : at < S.span ? at : at - S.span;
            }
        }
    }

    private static string Failure(Action act)
    {
        try { act(); }
        catch (Exception ex) { return ex.GetBaseException().Message; }
        return "";
    }

    private static void ReversalChecks()
    {
        Pushing();
        OneReversal();
        ReversalLimits();
        ReversalControls();
    }

    private static void Pushing()
    {
        var yard = new Yard(2);
        // The locomotive is at the points end, so running rearward pushes both wagons.
        yard.Place(100, yard.A);
        var push = new Route("Y-B", true);
        Check(push.NextPoints == 60 && Tick(push, true).Contains("Aligned") && yard.Points.selectedBranch == 1,
            "pushed wagons lead the route");
        yard.Place(-100, yard.B);
        Check(!Tick(push, true).Contains("Occupied") && push.MetresToEntry == 0 && push.Arrived, "pushed wagons arrive first");
        yard.Place(20, yard.B);
        Trainset.Couple(yard.Train[0]);
        Trainset.Couple(yard.Train[1], yard.Train[2]);
        push = new Route("Y-B", true);
        Check(Tick(push, true).Contains("Occupied"), "uncoupled wagons ahead are traffic");
        yard = new Yard(1);
        yard.Place(50, yard.B);
        push = new Route("Y-F", true);
        yard.Place(15, yard.B);
        push.Check(true);
        double led = push.MetresToEntry;
        Trainset.Couple(yard.Train[0]);
        Trainset.Couple(yard.Train[1]);
        push.Check(true);
        Check(led == 295 && push.MetresToEntry == 315, "uncoupling moves the leading end back along the route");
        // A wagon coupled the other way round, with its front outwards.
        yard = new Yard(1);
        yard.Train[1].frontCoupler.coupledTo = null;
        yard.Train[1].rearCoupler.coupledTo = yard.Loco.rearCoupler;
        yard.Loco.rearCoupler.coupledTo = yard.Train[1].rearCoupler;
        yard.Place(50, yard.B);
        yard.Train[1].Bogies[0].TrackDirectionSign = -1;
        Check(new Route("Y-B", true).NextPoints == 30, "a wagon facing the other way leads correctly");
    }

    private static void OneReversal()
    {
        foreach (int wagons in new[] { 0, 3, 7 })
        {
            string train = " with " + wagons + " wagons";
            var yard = new Yard(wagons);
            double length = (wagons + 1) * 20;
            yard.Place(-50, yard.A);
            Check(Failure(() => new Route("Y-B", false)).Contains("No through route"), "no direct route to the next siding" + train);
            var route = Route.Plan("Y-B", false, null, null);
            Check(route.Reversing && route.MetresToEntry == 50 + length + 15 && route.NextPoints == 50 && route.AfterReversing == 15,
                "stop leaves room for the train" + train);
            int section = route.Cursor;
            var stop = route.Locate(0, ref section, out double at);
            Check(length + 15 < 60 ? stop == yard.S && at == length + 15 : stop == yard.T && at == length + 15 - 60, "line ends at the stop" + train);
            yard.Points.selectedBranch = 1;
            Check(Tick(route, true).Contains("Aligned") && yard.Points.selectedBranch == 0, "points set for the first move" + train);
            yard.Loco.speed = 3;
            for (double lead = -40; lead < length - 20 + 12; lead += 1)
            {
                yard.Place(lead, yard.A);
                route.Check(true);
                if (route.ReadyToReverse || route.Status.Contains("clear") || yard.Points.writes != 1)
                    throw new Exception("Reversal too early" + train + " at " + lead);
            }
            Check(route.Guidance.Contains("to stop"), "points stay put until the train is clear" + train);
            yard.Place(length - 20 + 12, yard.A);
            Check(Tick(route, true).Contains("Stop to reverse") && !route.ReadyToReverse, "moving train is told to stop" + train);
            yard.Loco.speed = 0;
            Check(Tick(route, true).Contains("Ready") && route.ReadyToReverse, "standing train is ready" + train);
            var back = route.Reversed();
            Check(!back.Reversing && back.NextPoints == 12 && Tick(back, true).Contains("Aligned") && yard.Points.selectedBranch == 1,
                "points set for the second move" + train);
            yard.Place(-30, yard.B);
            Check(Tick(back, true) == "Destination track reached", "arrives after reversing" + train);
        }
    }

    private static void ReversalLimits()
    {
        var yard = new Yard(3);
        yard.Place(-50, yard.A);
        // 60 + 200 m beyond the points takes 80 m of train, the 15 m stop margin and 10 m at the buffers.
        yard.T.span = 45;
        Check(Route.Plan("Y-B", false, null, null).Reversing, "train just fits before the buffers");
        yard.T.span = 44;
        Check(Failure(() => Route.Plan("Y-B", false, null, null)) == "No through route in this direction", "too long for the track beyond");
        yard.T.span = 200;
        var other = new TrainCar();
        other.Bogies[0].track = yard.T;
        Check(Failure(() => Route.Plan("Y-B", false, null, null)).Contains("No through route"), "occupied track is not chosen for reversing");
        other.Bogies[0].track = yard.S;
        Check(Failure(() => Route.Plan("Y-B", false, null, null)).Contains("No through route"), "nor is one occupied at the points");
        other.Bogies[0].track = null;
        yard.S.name = "Abandoned-S";
        Survey.Forget();
        Check(Failure(() => Route.Plan("Y-B", false, null, null)).Contains("No through route"), "disused track is not chosen for reversing");
        yard.S.name = "Y-S";
        Survey.Forget();
        var route = Route.Plan("Y-B", false, null, null);
        other.Bogies[0].track = yard.T;
        Check(Tick(route, true).Contains("Occupied"), "traffic arriving beyond the points is reported");
        other.Bogies[0].track = null;
        // An AI train takes the other siding while the driver reverses.
        yard.Place(92, yard.A);
        route.Check(true);
        var back = route.Reversed();
        other.Bogies[0].track = yard.B;
        yard.Points.selectedBranch = 0;
        Check(Tick(back, true).Contains("Occupied") && yard.Points.selectedBranch == 0, "traffic holds the second move");
        other.Bogies[0].track = null;
        Check(Tick(back, true).Contains("Aligned") && yard.Points.selectedBranch == 1, "second move resumes once clear");

        Check(!Route.Plan("Y-S", true, null, null).Reversing, "standing on the destination is a direct route");
        yard.Place(92, yard.A);
        Check(Failure(() => Route.Plan("Y-B", false, null, null)).EndsWith("Start rearward"), "a direct route the other way is suggested");
        Check(!Route.Plan("Y-B", true, null, null).Reversing, "the suggested direction is direct");

        // Already standing across the points.
        yard.Place(30, yard.A);
        yard.Points.selectedBranch = 0;
        yard.Points.writes = 0;
        route = Route.Plan("Y-B", false, null, null);
        Check(route.Reversing && route.MetresToEntry == 80 + 15 - 30, "train across the points only pulls clear");
        Check(!Tick(route, true).Contains("Aligned") && !route.ReadyToReverse && yard.Points.writes == 0, "points under the train are left alone");
        yard.Place(72, yard.A);
        route.Check(true);
        Check(route.ReadyToReverse && Tick(route.Reversed(), true).Contains("Aligned"), "then comes back through them");

        // On a balloon loop the track beyond the points leads back to where the train started.
        yard = new Yard(0);
        yard.Place(-50, yard.A);
        yard.S.output.Clear();
        yard.S.output.Add(new Junction.Branch(yard.A, true));
        yard.A.input.Add(new Junction.Branch(yard.S, false));
        yard.S.span = 20;
        Check(Failure(() => Route.Plan("Y-B", false, null, null)).Contains("No through route"), "a loop back to the starting track is refused");

        yard = new Yard(3);
        yard.Place(30, yard.A);
        yard.S.name = "Abandoned-S";
        Survey.Forget();
        Check(Failure(() => Route.Plan("Y-B", false, null, null)).Contains("No through route"), "a train on disused track is not sent back over it");

        // Stopping on past the end of the planned track.
        yard = new Yard(0);
        yard.Place(-50, yard.A);
        route = Route.Plan("Y-B", false, null, null);
        yard.Loco.speed = 3;
        yard.Place(50, yard.A);
        Check(Tick(route, true).Contains("Stop to reverse"), "running past the stop still asks to stop");
        yard.Place(80, yard.A);
        Check(Failure(() => route.Check(true)).Contains("Off route"), "running off the planned track ends the route");
        yard.Loco.speed = 0;
    }

    private static void ReversalControls()
    {
        var entry = new UnityModManager.ModEntry();
        Manager.Load(entry);
        void Step()
        {
            UnityEngine.Time.unscaledTime++;
            entry.OnUpdate(entry, 1);
        }
        CommsRadioAPI.CommsRadioMode.Start = null;
        var yard = new Yard(1);
        yard.Place(-50, yard.A);
        yard.Points.selectedBranch = 1;
        Manager.StartRoute("Y-B", false);
        Step();
        Check(Manager.Offered && !Manager.IsArmed && yard.Points.writes == 0, "a reversal waits for the driver to agree");
        Check(Manager.Offers.Length == 1 && Manager.Describe(Manager.Offers[0]) == "Via reversal, 1 stop\n105 m then 15 m", "offer gives both distances");
        Check(Manager.GetHudText(yard.Loco).Contains("Paused") && Manager.GetHudText(yard.Loco).Contains("105 m to stop"), "HUD shows the stop");
        Manager.ToggleSwitching();
        Check(Manager.Offered && !Manager.IsArmed && Manager.Status.StartsWith("Choose"), "only an answer starts an offered route");
        Manager.Accept(Manager.Offers[0]);
        Step();
        Check(!Manager.Offered && Manager.IsArmed && yard.Points.selectedBranch == 0, "accepting starts the first move");
        yard.Place(32, yard.A);
        Step();
        Check(Manager.CurrentRoute != null && !Manager.CurrentRoute.Reversing && Manager.IsArmed && yard.Points.selectedBranch == 1,
            "stopping clear starts the second move");
        yard.Place(-30, yard.B);
        Step();
        Check(Manager.Destination == null && Manager.Status == "Destination track reached", "route with a reversal finishes");

        yard = new Yard(1);
        yard.Place(-50, yard.A);
        Manager.StartRoute("Y-B", false);
        Step();
        Manager.Accept(Manager.Offers[0]);
        Manager.ToggleSwitching();
        Check(!Manager.IsArmed && !Manager.Offered, "pausing does not ask again");
        Manager.ToggleSwitching();
        Trainset.Couple(yard.Train[0]);
        Trainset.Couple(yard.Train[1]);
        yard.Train[1].Bogies[0].track = null; // left on a leg of the points it would block the way back
        Step();
        Check(Manager.Offered && !Manager.IsArmed && Manager.RemainingMetres == 85, "a changed train is planned and offered again");
        Manager.Clear("Ready");
        yard = new Yard(0);
        yard.Place(-50, yard.A);
        Manager.StartRoute("Y-S", false);
        Step();
        Check(Manager.IsArmed && !Manager.Offered, "a direct route still starts at once");
        Manager.Clear("Ready");
    }
}
