using UnityModManagerNet;

namespace DadsRouteManager
{
    // The offline harness has no Unity renderer. Route.GuideSegments runs in full.
    internal static class RailGuide
    {
        internal static bool Enabled { get; private set; }
        internal static void Toggle() => Enabled = !Enabled;
        internal static void Hide() { }
        internal static void FollowOrigin() { }
        internal static void Refresh(Route route, UnityModManager.ModEntry entry) { }
    }
}
