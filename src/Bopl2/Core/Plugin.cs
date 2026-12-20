using System;
using BepInEx;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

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
        public const string Version = "1.0.2";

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
                    // HarmonyX wraps the cause (e.g. "IL Compile Error"): the innermost message names it.
                    var inner = e;
                    while (inner.InnerException != null) inner = inner.InnerException;
                    Log.LogError($"Bopl²: hook {t.Name} could not be installed{(critical ? " (critical)" : "")}: {e.Message}" +
                                 (inner != e ? $" ({inner.GetType().Name}: {inner.Message})" : ""));
                }
            }
            bool typesLoad = Registry.PowerRegistry.CheckPowerTypes();
            if (!Healthy)
                Log.LogError($"{Name} {Version}: a critical hook is missing (game update?). Bopl² powers are disabled.");
            else if (!typesLoad)
            {
                Healthy = false;
                Log.LogError($"{Name} {Version}: the game cannot load the power components (game update?). Bopl² powers are disabled.");
            }
            else
                Log.LogInfo($"{Name} {Version} loaded: {Registry.PowerRegistry.Definitions.Count} powers, {ok} hooks; power components load.");

            // Per-frame work runs on a hidden object of Bopl²'s own, not on this component: since Bopl Battle 2.4.3
            // the game destroys BepInEx's manager object (and this plugin with it) unless BepInEx.cfg sets
            // HideManagerGameObject = true. See Runner.
            Application.quitting += () => Runner.Quitting = true;
            if (Healthy) Runner.Ensure();
        }

        private void OnDestroy()
        {
            // Deliberately no harmony.UnpatchSelf(): when the game destroys BepInEx's manager object at start-up,
            // unpatching here removes every Bopl² hook without any error (the likely cause of 1.0.1's missing powers).
            // The hooks and the runner keep working without this component.
            if (Runner.Quitting) return;
            if (Healthy)
                Log.LogWarning("Bopl²: the game destroyed BepInEx's plugin object (BepInEx.cfg HideManagerGameObject = false). " +
                               "Bopl² is not affected: its hooks stay installed and it runs from its own updater.");
            else
                Log.LogWarning("Bopl²: the game destroyed BepInEx's plugin object. Bopl² was already disabled at load (see the error above).");
        }
    }
}
