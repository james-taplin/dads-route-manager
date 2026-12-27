using System;
using System.Collections.Generic;
using DV;
using UnityEngine;

namespace DadsRouteManager
{
    // One end of a standing train, to couple to.
    internal sealed class Waiting
    {
        private static readonly string[] Winds = { "north", "north-east", "east", "south-east", "south", "south-west", "west", "north-west" };

        internal readonly TrainCar Car; // the last vehicle at this end
        internal readonly Step Approach; // the track its last wheels stand on, in the direction towards it
        internal readonly string Side; // the way out from this end, by the compass
        private readonly bool rear; // which end of the vehicle

        internal Waiting(Trainset train, bool last)
        {
            Car = train.firstCar;
            rear = last;
            if (train.cars.Count > 1) Car = Route.End(Car, ref rear);
            var outward = Route.Position(Car, rear, out double span);
            Approach = new Step(outward.Track, !outward.Forward);
            Side = Winds[Wind(outward, span)];
        }

        // Of its last wheels, along the approach.
        internal double At
        {
            get
            {
                if (Car == null || Car.derailed) throw new InvalidOperationException("Waiting train derailed");
                var outward = Route.Position(Car, rear, out double span);
                if (!ReferenceEquals(outward.Track, Approach.Track)) throw new InvalidOperationException("Waiting train moved. Start again");
                return Shunting.Along(Approach, span);
            }
        }

        // Whether nothing else stands in front of it on its own track.
        internal bool IsFree(Trainset driver)
        {
            double at = At;
            foreach (var bogie in Approach.Track.BogiesOnTrack())
                if (bogie != null && bogie.track == Approach.Track && bogie.Car?.trainset != Car.trainset && bogie.Car?.trainset != driver &&
                    (bogie.traveller == null || Shunting.Along(Approach, bogie.traveller.Span) < at)) return false;
            return true;
        }

        // From the last wheels to the coupler.
        internal double Overhang => Beyond(Car, rear);

        internal static double Beyond(TrainCar car, bool rear) => Vector3.Distance(
            (rear ? car.RearCouplerAnchor : car.FrontCouplerAnchor).position, (rear ? car.RearBogie : car.FrontBogie).transform.position);

        private static int Wind(Step way, double span)
        {
            var set = way.Track.GetKinkedPointSet();
            var points = set.points;
            if (points == null || points.Length < 2) return 0;
            int i = Math.Max(0, Math.Min(points.Length - 2, (int)(span / set.span * (points.Length - 1))));
            double x = points[i + 1].position.x - points[i].position.x, z = points[i + 1].position.z - points[i].position.z;
            if (!way.Forward)
            {
                x = -x;
                z = -z;
            }
            return ((int)Math.Round(Math.Atan2(x, z) / (Math.PI / 4)) + 8) % 8;
        }

        // Trains that stand about, apart from the driver's own.
        internal static IEnumerable<Trainset> Trains()
        {
            var own = PlayerManager.LastLoco == null ? null : PlayerManager.LastLoco.trainset;
            foreach (var train in Trainset.allSets)
                if (train != own && train.cars.Count > 0 && train.firstCar != null && Math.Abs(train.firstCar.GetForwardSpeed()) < 0.2f &&
                    train.cars.TrueForAll(car => car != null && !car.derailed && car.RearBogie.track != null && car.FrontBogie.track != null))
                    yield return train;
        }

        // The first signposted track under a train, or null on the open line.
        internal static (string yard, string id)? Place(Trainset train)
        {
            foreach (var car in train.cars)
                foreach (var bogie in car.Bogies)
                {
                    var id = bogie.track == null ? null : bogie.track.LogicTrack()?.ID;
                    if (id != null && !id.IsGeneric() && !string.IsNullOrWhiteSpace(id.yardId)) return (id.yardId, id.FullID);
                }
            return null;
        }
    }
}
