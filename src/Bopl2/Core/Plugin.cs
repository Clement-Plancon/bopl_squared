using System;
using BepInEx;
using BepInEx.Logging;
using HarmonyLib;

namespace Bopl2
{
    /// <summary>
    /// Bopl² entry point. Everything the mod does is started from here and is visible in this repository:
    /// no network access, no telemetry, no remote code, no account-specific behaviour.
    /// </summary>
    [BepInPlugin(Guid, Name, Version)]
    public sealed class Plugin : BaseUnityPlugin
    {
        public const string Guid = "com.bopl2.powers";
        public const string Name = "Bopl²";
        public const string Version = "1.0.1";

        internal static ManualLogSource Log;
        internal static Plugin Instance;
        private Harmony harmony;

        /// <summary>False if a hook the powers cannot work without could not be installed: Bopl² then stays
        /// out of the ability list entirely instead of offering half-working powers.</summary>
        internal static bool Healthy { get; private set; }

        // Hooks without which a power would silently do nothing (or leak between rounds).
        private static readonly Type[] CriticalPatches =
        {
            typeof(Registry.Updater_TickSimulation_Patch),
            typeof(Registry.Updater_PreLevelLoad_Patch),
        };

        private void Awake()
        {
            Instance = this;
            Log = Logger;
            Bopl2Config.Bind(Config);
            harmony = new Harmony(Guid);
            Healthy = true;
            int ok = 0;
            // Patch class by class, so that one hook missing after a game update cannot take the others down.
            foreach (var t in AccessTools.GetTypesFromAssembly(typeof(Plugin).Assembly))
            {
                if (t.GetCustomAttributes(typeof(HarmonyPatch), false).Length == 0) continue;
                try { harmony.CreateClassProcessor(t).Patch(); ok++; }
                catch (Exception e)
                {
                    bool critical = Array.IndexOf(CriticalPatches, t) >= 0;
                    if (critical) Healthy = false;
                    Log.LogError($"Bopl²: hook {t.Name} could not be installed{(critical ? " (critical)" : "")}: {e.Message}");
                }
            }
            if (Healthy)
                Log.LogInfo($"{Name} {Version} loaded: {Registry.PowerRegistry.Definitions.Count} powers, {ok} hooks.");
            else
                Log.LogError($"{Name} {Version}: a critical hook is missing (game update?). Bopl² powers are disabled.");
        }

        private void Update()
        {
            if (!Healthy) return;
            Registry.PowerRegistry.TickInjection();
            Dev.DevTools.Tick();
        }

        private void LateUpdate()
        {
            if (!Healthy) return;
            Fx.FxDirector.Tick();
        }

        private void OnDestroy()
        {
            harmony?.UnpatchSelf();
        }
    }
}
