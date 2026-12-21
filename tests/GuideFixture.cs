using UnityModManagerNet;

namespace DadsRouteManager
{
    internal static class WorldMapGuide
    {
        internal static bool Enabled { get; private set; } = true;
        internal static void Toggle() => Enabled = !Enabled;
        internal static void Clear() { }
        internal static void Refresh(Route route, UnityModManager.ModEntry entry) { }
    }
    // UMM settings persistence is not modelled offline.
    internal static class Preferences
    {
        internal static double Saved = Main.DefaultRange;
        internal static double Load(UnityModManager.ModEntry entry) => Saved;
        internal static void Save(double range) => Saved = range;
    }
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
