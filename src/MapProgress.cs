using System;
using System.Collections.Generic;

namespace DadsRouteManager
{
    internal static class MapProgress
    {
        internal static int Endpoint(List<double> fromDestination, double remaining)
        {
            int index = fromDestination.BinarySearch(remaining);
            return Math.Min(index >= 0 ? index : ~index, fromDestination.Count - 1);
        }
    }
}
