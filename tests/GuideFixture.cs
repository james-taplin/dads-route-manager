using UnityModManagerNet;

namespace DadsRouteManager
{
    // The offline harness has no Unity renderer. Route.Locate, which places the lines, runs in full.
    internal sealed class Guide
    {
        internal static readonly Guide Rail = new Guide();
        internal static readonly Guide Map = new Guide { Enabled = true };
        internal bool Enabled { get; private set; }
        internal void Toggle() => Enabled = !Enabled;
        internal void Hide() { }
        internal void Refresh(Route route, UnityModManager.ModEntry entry) { }
    }
    // UMM settings persistence is not modelled offline.
    internal static class Preferences
    {
        internal static double Saved = Main.DefaultRange;
        internal static double Load(UnityModManager.ModEntry entry) => Saved;
        internal static void Save(double range) => Saved = range;
    }
}
