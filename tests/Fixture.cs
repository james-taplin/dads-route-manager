// In-memory DV and optional-mod contracts. The production project excludes this file.
using System;
using System.Collections.Generic;
using System.Reflection;

namespace UnityEngine
{
    public class Object { public static bool operator !(Object obj) => obj == null; }
    public static class Time { public static float unscaledTime, timeScale = 1; }
    public static class GUILayout
    {
        public static void Label(string value) { }
        public static string TextField(string value, int length) => value;
        public static bool Toggle(bool value, string label) => value;
        public static bool Button(string label) => false;
    }
}

namespace UnityModManagerNet
{
    public static class UnityModManager
    {
        public static List<ModEntry> modEntries = new List<ModEntry>();
        public static ModEntry FindMod(string id) => modEntries.Find(mod => mod.Id == id);
        public class ModEntry
        {
            public bool Active = true;
            public ModEntry Info => this;
            public ModEntry Logger => this;
            public string Id;
            public Assembly Assembly => typeof(ModEntry).Assembly;
            public Func<ModEntry, bool, bool> OnToggle;
            public Action<ModEntry> OnGUI;
            public Action<ModEntry, float> OnUpdate;
            public void Warning(string message) => Console.WriteLine(message);
        }
    }
}

namespace DV { public static class PlayerManager { public static TrainCar LastLoco; } }
public static class WorldStreamingInit { public static bool IsLoaded = true; }
public static class AStartGameData { public static bool carsAndJobsLoadingFinished = true; }
public class TurntableRailTrack { }
public static class RailTrackRegistryBase { public static RailTrack[] RailTracks; }
public static class RailTrackExtensions
{
    public static RailTrack RailTrack(this DV.Logic.Job.Track track) => Array.Find(RailTrackRegistryBase.RailTracks, rail => rail == track);
}
public class RailTrack : DV.Logic.Job.Track
{
    public string name;
    public double span = 100;
    public Junction inJunction, outJunction;
    public List<Junction.Branch> input = new List<Junction.Branch>();
    public List<Junction.Branch> output = new List<Junction.Branch>();
    public Junction.Branch inBranch => input.Count > 0 ? input[0] : null;
    public Junction.Branch outBranch => output.Count > 0 ? output[0] : null;
    // DV keeps this set current as wheels enter and leave a track.
    private readonly HashSet<Bogie> wheels = new HashSet<Bogie>();
    public HashSet<Bogie> BogiesOnTrack() => wheels;
    public T GetComponent<T>() where T : class => null;
    public RailTrack GetKinkedPointSet() => this;
    public DV.Logic.Job.Track LogicTrack() => this;
    public override string FullID => name;
}

public class Junction
{
    public enum SwitchMode { REGULAR }
    public class Branch
    {
        public RailTrack track;
        public bool first;
        public Branch(RailTrack track, bool first) { this.track = track; this.first = first; }
    }
    public Branch inBranch;
    public List<Branch> outBranches = new List<Branch>();
    public byte selectedBranch;
    public int writes;
    public void Switch(SwitchMode mode, byte branch) { selectedBranch = branch; writes++; }
}
public class JunctionSwitcherManager
{
    public static JunctionSwitcherManager Instance = new JunctionSwitcherManager();
    public bool allowed = true;
    public bool IsSwitchingAllowed(Junction junction) => allowed;
}
public class TrainCar
{
    public object trainset = new object();
    public bool derailed;
    private Bogie[] bogies;
    public TrainCar() => Bogies = new[] { new Bogie() };
    public Bogie[] Bogies
    {
        get => bogies;
        set
        {
            foreach (var old in bogies ?? new Bogie[0])
                if (Array.IndexOf(value, old) < 0) old.track = null;
            bogies = value;
            foreach (var bogie in value) bogie.Car = this;
        }
    }
    public Bogie RearBogie => Bogies[0];
    public Bogie FrontBogie => Bogies[Bogies.Length - 1];
    public float speed;
    public float GetForwardSpeed() => speed;
}
public class Bogie
{
    private RailTrack on;
    public RailTrack track
    {
        get => on;
        set
        {
            on?.BogiesOnTrack().Remove(this);
            on = value;
            on?.BogiesOnTrack().Add(this);
        }
    }
    public TrainCar Car;
    public int TrackDirectionSign = 1;
    public Bogie traveller => this;
    public double Span;
}

namespace AITraffic.Navigation
{
    public class RailGraph
    {
        internal static RailGraph s_instance = new RailGraph();
        public RailTrack reserved;
        public bool IsTrackReserved(RailTrack track) => reserved == track;
    }
    public class SwitchController
    {
        internal static SwitchController _instance = new SwitchController();
        public bool locked;
        public bool IsSwitchLockedByAI(Junction junction) => locked;
    }
}
namespace DVDispatchATC
{
    public class Main
    {
        internal static Main _runner = new Main();
        public Main TrackGraph => this;
        public Main ReservationManager => this;
        public Main TrafficMonitor => this;
        public int GetTrackIndex(RailTrack track) => Array.IndexOf(RailTrackRegistryBase.RailTracks, track);
        public int reservation = -1;
        public bool locked, occupied;
        public bool IsTrackReservedByOther(int index, string requester) => index == reservation;
        public bool IsJunctionReservedByOther(Junction j, string requester) => locked;
        public bool IsTrackOccupiedByTraffic(int index, string requester, bool ignore) => occupied;
    }
}
namespace Signals.Game
{
    public class Singleton { internal static SignalManager _instance = new SignalManager(); }
    public class SignalManager : Singleton { public List<Head> AllControllers { get; } = new List<Head>(); }
    public enum TrackDirection { Out, In }
    public struct SignalPlacementInfo { public RailTrack Track; public TrackDirection Direction; public double Span; }
    // DV Signals 1.1.3 declares Signal.CurrentAspect as the IAspect interface.
    public interface IAspect { bool DisallowPassing { get; } }
    public class Head : IAspect
    {
        public bool Exists { get; set; } = true;
        public SignalPlacementInfo? PlacementInfo => Track == null ? (SignalPlacementInfo?)null :
            new SignalPlacementInfo { Track = Track, Direction = Forward ? TrackDirection.In : TrackDirection.Out, Span = Span };
        public RailTrack Track;
        public bool Forward = true;
        public double Span = 20;
        public Head[] Signals => new[] { this };
        public IAspect CurrentAspect => Unlit ? null : this;
        public bool Unlit;
        public bool DisallowPassing { get; set; }
    }
    public static class MultiplayerIntegration { public static bool IsMpRunning { get; set; } }
    namespace Railway
    {
        public static class TrackReserver
        {
            public static RailTrack reserved;
            public static bool IsTrackReserved(RailTrack track, out Head head) { head = null; return track == reserved; }
        }
    }
}
