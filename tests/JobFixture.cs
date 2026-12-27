using System;
using System.Collections.Generic;
using DV;
using DV.Logic.Job;
using DV.ThingTypes;

namespace DV
{
    public enum ButtonBehaviourType { Regular, Override }
}
namespace DV.ThingTypes
{
    public enum JobState { InProgress, Completed, Abandoned }
}
namespace DV.Logic.Job
{
    public abstract class Track
    {
        public Track ID => this;
        public abstract string FullID { get; }
        public string yardId => FullID.Split('-')[0];
        public bool IsGeneric() => false;
    }
    public class Car { }
    public enum TaskState { Done, InProgress, Failed }
    public enum TaskType { Transport, Warehouse, Sequential, Parallel }
    public class Task
    {
        public TaskState state = TaskState.InProgress;
        public TaskType type;
        public List<Task> nestedTasks;
        public Track destinationTrack;
        public List<Car> cars;
        public static int Reads;
        public Task GetTaskData()
        {
            Reads++;
            return this;
        }
    }
    public class Job
    {
        public string ID;
        public JobState State;
        public List<Task> tasks = new List<Task>();
    }
}
public class TrainCarRegistry
{
    public static TrainCarRegistry Instance = new TrainCarRegistry();
    public Dictionary<Car, TrainCar> logicCarToTrainCar = new Dictionary<Car, TrainCar>();
}
public class JobsManager
{
    public static JobsManager Instance = new JobsManager();
    public List<Job> currentJobs = new List<Job>();
}
namespace CommsRadioAPI
{
    public class CommsRadioUtility { }
    public enum InputAction { Activate, Up, Down }
    public class CommsRadioState
    {
        public readonly string lcdTitle, lcdContent, lcdAction;
        public readonly ButtonBehaviourType behaviour;
        public CommsRadioState(string title, string body, string action, ButtonBehaviourType buttonBehaviour)
        {
            lcdTitle = title;
            lcdContent = body;
            lcdAction = action;
            behaviour = buttonBehaviour;
        }
    }
    public abstract class AStateBehaviour
    {
        public readonly CommsRadioState state;
        protected AStateBehaviour(CommsRadioState state) { this.state = state; }
        public abstract AStateBehaviour OnAction(CommsRadioUtility utility, InputAction action);
        public virtual AStateBehaviour OnUpdate(CommsRadioUtility utility) => this;
    }
    public static class ControllerAPI { public static Action Ready; }
    public class CommsRadioMode
    {
        public static AStateBehaviour Start;
        public static int Count;
        public static CommsRadioMode Create(AStateBehaviour state)
        {
            if (state.state.behaviour != ButtonBehaviourType.Regular) throw new ArgumentException();
            Count++;
            Start = state;
            return new CommsRadioMode();
        }
    }
}
