using BepInEx.Configuration;

namespace Bopl2
{
    /// <summary>
    /// Client-side preferences only. Nothing here changes the simulation: two players with different settings
    /// stay perfectly in sync online, because every gameplay value is a compile-time constant (see
    /// Bopl2.Simulation / Tuning).
    /// </summary>
    internal static class Bopl2Config
    {
        public static ConfigEntry<float> MasterVolume;
        public static ConfigEntry<float> EffectsIntensity;
        public static ConfigEntry<bool> ScreenShake;
        public static ConfigEntry<bool> ReducedFlashes;
        public static ConfigEntry<bool> DevTools;

        public static void Bind(ConfigFile cfg)
        {
            MasterVolume = cfg.Bind("Audio", "MasterVolume", 0.8f,
                new ConfigDescription("Volume of Bopl² sounds (0-1), on top of the game's own volume.", new AcceptableValueRange<float>(0f, 1f)));
            EffectsIntensity = cfg.Bind("Visuals", "EffectsIntensity", 1f,
                new ConfigDescription("Particle density of Bopl² effects (0.25-1). Never affects gameplay.", new AcceptableValueRange<float>(0.25f, 1f)));
            ScreenShake = cfg.Bind("Visuals", "ScreenShake", true, "Let Bopl² powers shake the camera.");
            ReducedFlashes = cfg.Bind("Visuals", "ReducedFlashes", false, "Softer, slower flashes for photosensitive players.");
            DevTools = cfg.Bind("Developer", "EnableDevTools", false,
                "Local, read-only testing overlay (F8: exact hit areas) and statistics log line (F9). Always off in online matches and replays.");
        }
    }
}
