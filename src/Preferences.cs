using UnityModManagerNet;

namespace DadsRouteManager
{
    public sealed class Settings : UnityModManager.ModSettings
    {
        // 0 means Max: follow the route to the first hold or required change.
        public int ManagedMetres = (int)Main.DefaultRange;

        public override void Save(UnityModManager.ModEntry entry) => Save(this, entry);
    }

    // Persisted through UMM's own Settings.xml in the mod folder.
    internal static class Preferences
    {
        private static Settings settings;
        private static UnityModManager.ModEntry mod;

        internal static double Load(UnityModManager.ModEntry entry)
        {
            mod = entry;
            settings = UnityModManager.ModSettings.Load<Settings>(entry) ?? new Settings();
            entry.OnSaveGUI = settings.Save;
            return settings.ManagedMetres > 0 ? settings.ManagedMetres : double.PositiveInfinity;
        }

        internal static void Save(double range)
        {
            if (settings == null || mod == null) return;
            settings.ManagedMetres = double.IsInfinity(range) ? 0 : (int)range;
            settings.Save(mod);
        }
    }
}
