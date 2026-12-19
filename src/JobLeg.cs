using System;
using System.Collections.Generic;
using System.Linq;
using DV.Logic.Job;
using DV.ThingTypes;

namespace DadsRouteManager
{
    internal sealed class JobLeg
    {
        internal readonly Job Job;
        internal readonly Track Track;
        private readonly Task task;
        internal string Id => Track.ID.FullID;

        private JobLeg(Job job, Task task, Track track)
        {
            Job = job;
            this.task = task;
            Track = track;
        }

        internal static IEnumerable<JobLeg> Choices()
        {
            foreach (var job in JobsManager.Instance.currentJobs)
                if (job.State == JobState.InProgress)
                    foreach (var leg in Current(job)) yield return leg;
        }

        private static IEnumerable<JobLeg> Current(Job job)
        {
            var seen = new HashSet<Track>();
            foreach (var root in job.tasks)
                foreach (var leg in Visit(job, root))
                    if (seen.Add(leg.Track)) yield return leg;
        }

        private static IEnumerable<JobLeg> Visit(Job job, Task task)
        {
            if (task.state != TaskState.InProgress) yield break;
            var data = task.GetTaskData();
            if (data.nestedTasks == null || data.nestedTasks.Count == 0)
            {
                // Passenger Jobs supplies custom task types with native destinations.
                if (data.destinationTrack?.ID != null)
                    yield return new JobLeg(job, task, data.destinationTrack);
                yield break;
            }
            foreach (var child in data.nestedTasks)
            {
                if (child.state == TaskState.Done) continue;
                foreach (var leg in Visit(job, child)) yield return leg;
                // Even future children start with state InProgress in DV.
                if (data.type == TaskType.Sequential) yield break;
            }
        }

        internal JobLeg Resolve(bool selecting)
        {
            if (Job.State != JobState.InProgress || !JobsManager.Instance.currentJobs.Contains(Job))
                throw new InvalidOperationException("Job no longer active");
            var choices = Current(Job).ToList();
            if (choices.Any(choice => choice.task == task && choice.Track == Track)) return this;
            if (selecting) throw new InvalidOperationException("Job changed. Reselect");
            if (choices.Count == 0) throw new InvalidOperationException("No remaining job stop");
            if (choices.Count != 1) throw new InvalidOperationException("Select next job track");
            return choices[0];
        }
    }
}
