using System;
using System.Linq;
using CommsRadioAPI;
using DV.Logic.Job;
using DV.ThingTypes;
using DadsRouteManager;
using UnityModManagerNet;
using Manager = DadsRouteManager.Main;

internal static partial class Checks
{
    private static void RadioChecks()
    {
        var entry = new UnityModManager.ModEntry();
        Manager.Load(entry);
        entry.OnToggle(entry, true);
        ControllerAPI.Ready();
        ControllerAPI.Ready();
        Check(CommsRadioMode.Count == 1, "radio registered once");
        var state = CommsRadioMode.Start;
        Check(state.state.lcdTitle == "Yet Another" && state.state.lcdAction == "Route Setter", "radio displays mod name");
        void Press(InputAction action = InputAction.Activate)
        {
            var next = state.OnAction(null, action);
            if (action == InputAction.Activate && next == state) throw new Exception("Invalid radio transition");
            state = next;
        }
        void Tick()
        {
            UnityEngine.Time.unscaledTime++;
            entry.OnUpdate(entry, 1);
            state = state.OnUpdate(null);
        }
        var a = new RailTrack { name = "A-1" };
        var b = new RailTrack { name = "B-1" };
        var c = new RailTrack { name = "C-1" };
        a.output.Add(new Junction.Branch(b, true));
        b.output.Add(new Junction.Branch(c, true));
        c.output.Add(new Junction.Branch(a, true));
        RailTrackRegistryBase.RailTracks = new[] { a, b, c };
        var loco = new TrainCar();
        DV.PlayerManager.LastLoco = loco;
        loco.Bogies[0].track = a;
        loco.Bogies[0].TrackDirectionSign = 1;
        var jobs = JobsManager.Instance.currentJobs;
        Press();
        Press();
        Check(state.state.lcdContent.Contains("No active"), "empty job menu");
        Press();
        Press(InputAction.Up);
        Press();
        Press(InputAction.Up);
        Press();
        Press();
        Press();
        Tick();
        Check(Manager.Destination == "B-1" && Manager.IsArmed, "manual route starts armed");
        Check(Manager.GetHudText(loco).Contains("Active  ·  B-1") &&
            Manager.GetHudText(loco).Contains("100 m to track"), "HUD active route and distance");
        Check(Manager.GetHudText(new TrainCar()) == "", "unrelated locomotive hides guidance");
        Check(ReferenceEquals(Manager.GetHudText(loco), Manager.GetHudText(loco)), "HUD text is reused between checks");
        Press();
        Press();
        Check(!Manager.IsArmed, "radio pause");
        Press();
        Manager.ToggleSwitching();
        Press();
        Check(Manager.IsArmed, "old enable action cannot toggle off");
        Press();
        Press(InputAction.Up);
        Press(InputAction.Up);
        Press();
        Check(!Guide.Map.Enabled && Manager.IsArmed, "hide map independently");
        Press();
        Press(InputAction.Up);
        Press(InputAction.Up);
        Press(InputAction.Up);
        Press();
        Check(Guide.Rail.Enabled && Manager.IsArmed, "radio line toggle preserves switching");
        Press();
        Press(InputAction.Up);
        Press();
        Check(Manager.Destination == null, "radio clear");
        Check(Manager.GetHudText(loco) == "", "HUD clears with route");

        Task Leg(Track track, TaskType type = TaskType.Transport) => new Task { type = type, destinationTrack = track };
        Task Group(TaskType type, params Task[] children) => new Task { type = type, nestedTasks = children.ToList() };
        var board = Leg(a, (TaskType)43);
        var unload = Leg(b, (TaskType)42);
        var reload = Leg(b, (TaskType)42);
        var passenger = new Job { ID = "P-1" };
        passenger.tasks.Add(Group(TaskType.Sequential, board, unload, reload, Leg(c, (TaskType)43)));
        jobs.Add(passenger);
        Press();
        Press();
        Check(state.state.lcdContent.Contains("P-1") && JobLeg.Choices().Single().Track == a, "boarding only");
        Press();
        Press();
        Tick();
        Check(Manager.Status.Contains("Waiting"), "wait on platform");
        Check(Manager.IsArmed, "job starts armed");
        board.state = TaskState.Done;
        Tick();
        Check(Manager.Destination == "B-1" && Manager.IsArmed, "advance to rural stop");
        Task.Reads = 0;
        Tick();
        Check(Task.Reads == 0 && Manager.Destination == "B-1", "unchanged task is not walked again");
        Check(Manager.GetHudText(loco).Contains("P-1  ·  B-1"), "HUD follows passenger job");
        loco.Bogies[0].track = b;
        Tick();
        Tick();
        Check(Manager.Destination == "B-1", "track arrival alone does not advance");
        unload.state = TaskState.Done;
        Tick();
        Check(Manager.Destination == "B-1", "same platform boarding");
        reload.state = TaskState.Done;
        Tick();
        Check(Manager.Destination == "C-1", "continue to final stop");
        passenger.State = JobState.Abandoned;
        Tick();
        Check(!Manager.IsArmed && Manager.Destination == null, "abandon disarms");
        jobs.Clear();

        var haul = Leg(c);
        var unloading = Group(TaskType.Parallel, Leg(c, TaskType.Warehouse), Leg(c, TaskType.Warehouse));
        var circle = new Job { ID = "CH-1" };
        circle.tasks.Add(Group(TaskType.Sequential, haul, unloading, Leg(a)));
        jobs.Add(circle);
        var outbound = JobLeg.Choices().Single();
        Check(outbound.Track == c, "outbound hides future legs");
        haul.state = TaskState.Done;
        try { outbound.Resolve(true); throw new Exception("Stale job accepted"); }
        catch (InvalidOperationException) { Check(true, "stale selection refused"); }
        var warehouse = outbound.Resolve(false);
        Check(warehouse.Track == c && warehouse != outbound, "group parallel warehouse work");
        unloading.state = TaskState.Done;
        Check(warehouse.Resolve(false).Track == a, "return haul");
        jobs.Clear();
        var shunt = new Job { ID = "SH-1" };
        shunt.tasks.Add(Group(TaskType.Parallel, Leg(a), Leg(c)));
        jobs.Add(shunt);
        Check(JobLeg.Choices().Select(x => x.Track).SequenceEqual(new Track[] { a, c }), "parallel shunt choices");
        Manager.StartRoute("A-1", false, JobLeg.Choices().First());
        jobs.Clear();
        Tick();
        Check(Manager.Destination == null && !Manager.Pending, "removed job cancelled");
        var freight = new Job { ID = "FH-1" };
        freight.tasks.Add(Leg(c));
        jobs.Add(freight);
        Manager.StartRoute("C-1", false, JobLeg.Choices().Single());
        Tick();
        Check(Manager.Destination == "C-1", "base freight route");
        freight.State = JobState.Completed;
        Tick();
        Check(!Manager.IsArmed && Manager.Destination == null, "job completion disarms");
        var first = new RailTrack { name = "SM-H-05-S", span = 130 };
        var second = new RailTrack { name = "SM-H-05-S", span = 240 };
        loco.Bogies[0].track = a;
        // A track has one plain exit unless a junction joins it to several.
        var fork = new Junction { inBranch = new Junction.Branch(a, false) };
        fork.outBranches.Add(new Junction.Branch(first, true));
        fork.outBranches.Add(new Junction.Branch(second, true));
        a.outJunction = fork;
        a.output = fork.outBranches;
        first.inJunction = second.inJunction = fork;
        first.input.Add(fork.inBranch);
        second.input.Add(fork.inBranch);
        RailTrackRegistryBase.RailTracks = new[] { a, first, second };
        state = CommsRadioMode.Start;
        Press();
        Press(InputAction.Up);
        Press();
        Press(InputAction.Up);
        Press();
        Check(state.state.lcdContent.Contains("1/2") && state.state.lcdContent.Contains("130 m"), "first SM road");
        Press(InputAction.Up);
        Check(state.state.lcdContent.Contains("2/2") && state.state.lcdContent.Contains("240 m"), "second SM road");
        Press();
        Press();
        Tick();
        Check(Manager.RemainingRoute.Last().track == second, "radio retains selected physical track");
        Manager.StartRoute(first.name, false, rail: first);
        RailTrackRegistryBase.RailTracks = new[] { a, second };
        Tick();
        Check(Manager.Destination == null, "removed road cannot redirect to another with same ID");
        state = CommsRadioMode.Start;
        Press();
        Press(InputAction.Up);
        Press(InputAction.Up);
        Press(InputAction.Up);
        Press(InputAction.Up);
        Check(state.state.lcdContent == "Managed distance\n1.5 km", "radio shows 1.5 km default");
        Press();
        Check(state.state.lcdContent == "Managed distance\n2.0 km" && Manager.ManagedRange == 2000 &&
            Preferences.Saved == 2000, "radio cycles and saves managed distance");
        Press();
        Check(state.state.lcdContent == "Managed distance\n5.0 km" && Manager.ManagedRange == 5000, "radio offers 5 km");
        Press();
        Check(double.IsInfinity(Manager.ManagedRange) && state.state.lcdContent.EndsWith("Max"), "managed distance reaches max");
        Press();
        Check(state.state.lcdContent == "Managed distance\n500 m", "managed distance wraps to 500 m");
        Press();
        Press();
        Check(Manager.ManagedRange == 1500, "managed distance returns to default");
        entry.OnToggle(entry, false);
        Check(ControllerAPI.Ready == null, "radio unsubscribes");
    }
}
