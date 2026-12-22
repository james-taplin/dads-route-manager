using System;
using System.Collections.Generic;
using System.Linq;
using DV.Logic.Job;
using DV.ThingTypes;

namespace DadsRouteManager
{
    // A task of an active job that the train can be routed to now.
    internal sealed class JobLeg
    {
        internal readonly Job Job;
        internal readonly Track Track;
        private readonly Task[] chain; // the task, after the groups it belongs to
        internal string Id => Track.ID.FullID;

        private JobLeg(Job job, Task[] chain, Track track)
        {
            Job = job;
            this.chain = chain;
            Track = track;
        }

        internal static IEnumerable<JobLeg> Choices() => JobsManager.Instance.currentJobs
            .Where(job => job.State == JobState.InProgress).SelectMany(Current);

        private static IEnumerable<JobLeg> Current(Job job)
        {
            var seen = new HashSet<Track>();
            return job.tasks.SelectMany(task => Visit(job, new Task[0], task)).Where(leg => seen.Add(leg.Track));
        }

        private static IEnumerable<JobLeg> Visit(Job job, Task[] groups, Task task)
        {
            if (task.state != TaskState.InProgress) yield break;
            var data = task.GetTaskData();
            var chain = groups.Append(task).ToArray();
            if (data.nestedTasks == null || data.nestedTasks.Count == 0)
            {
                // Passenger Jobs supplies custom task types with native destinations.
                if (data.destinationTrack?.ID != null) yield return new JobLeg(job, chain, data.destinationTrack);
                yield break;
            }
            foreach (var child in data.nestedTasks)
            {
                if (child.state == TaskState.Done) continue;
                foreach (var leg in Visit(job, chain, child)) yield return leg;
                // Even future children start with state InProgress in DV.
                if (data.type == TaskType.Sequential) yield break;
            }
        }

        // This leg while it is still current, otherwise the one that follows it.
        internal JobLeg Resolve(bool selecting)
        {
            if (Job.State != JobState.InProgress || !JobsManager.Instance.currentJobs.Contains(Job))
                throw new InvalidOperationException("Job no longer active");
            // DV copies the task tree to read it, so only do that once something has finished.
            if (!selecting && Array.TrueForAll(chain, task => task.state == TaskState.InProgress)) return this;
            var choices = Current(Job).ToList();
            if (choices.Any(choice => choice.chain.Last() == chain.Last() && choice.Track == Track)) return this;
            if (selecting) throw new InvalidOperationException("Job changed. Reselect");
            if (choices.Count == 0) throw new InvalidOperationException("No remaining job stop");
            if (choices.Count != 1) throw new InvalidOperationException("Select next job track");
            return choices[0];
        }
    }
}
