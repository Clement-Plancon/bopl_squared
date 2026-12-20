using System;
using UnityEngine;

namespace Bopl2
{
    /// <summary>
    /// Per-frame host of Bopl²'s work outside the game's simulation hooks: the ability-list poll, the presentation
    /// (FX director) and the dev tools.
    ///
    /// Since Bopl Battle 2.4.3, the game destroys BepInEx's manager object at start-up unless BepInEx.cfg sets
    /// <c>HideManagerGameObject = true</c> (BepInExPack 5.4.2305 ships with <c>false</c>), and a plugin's own
    /// Update/LateUpdate then never run. This object is created the way BepInEx creates its hidden manager
    /// (<see cref="HideFlags.HideAndDontSave"/> + DontDestroyOnLoad), so Bopl² does not depend on that setting; the
    /// menu and level hooks re-create it if the game ever destroys it anyway.
    /// </summary>
    internal sealed class Runner : MonoBehaviour
    {
        private static Runner instance;
        private static int created;
        private static bool reportedFirstFrame;
        private static bool reportedDestroyed;
        private static bool reportedError;

        /// <summary>Set when the application quits: objects destroyed then are not re-created or reported.</summary>
        internal static bool Quitting;

        /// <summary>Creates the runner if it does not exist (any more). Cheap when it does; never throws.</summary>
        public static void Ensure()
        {
            // Also reached from the PreLevelLoad hook: never start the updater when Bopl² disabled itself at load.
            if (instance != null || Quitting || !Plugin.Healthy) return;
            try
            {
                var go = new GameObject("Bopl2.Runner");
                go.hideFlags = HideFlags.HideAndDontSave;
                DontDestroyOnLoad(go);
                instance = go.AddComponent<Runner>();
                created++;
                if (created == 1)
                    Plugin.Log.LogInfo("Bopl²: updater created (hidden object of its own, independent of BepInEx's manager object).");
                else if (created <= 5)
                    Plugin.Log.LogWarning($"Bopl²: updater re-created after the game destroyed it ({created - 1}×).");
            }
            catch (Exception e)
            {
                if (reportedError) return;
                reportedError = true;
                Plugin.Log.LogError("Bopl²: could not create the updater; visual effects and the ability-list poll are unavailable: " + e);
            }
        }

        private void Update()
        {
            if (!reportedFirstFrame)
            {
                reportedFirstFrame = true;
                Plugin.Log.LogInfo($"Bopl²: updater running (frame {Time.frameCount}).");
            }
            if (!Plugin.Healthy) return;
            Registry.PowerRegistry.Tick();
            Dev.DevTools.Tick();
        }

        private void LateUpdate()
        {
            if (!Plugin.Healthy) return;
            Fx.FxDirector.Tick();
        }

        private void OnDestroy()
        {
            if (instance == this) instance = null;
            if (Quitting || reportedDestroyed) return;
            reportedDestroyed = true;
            Plugin.Log.LogWarning("Bopl²: the game destroyed Bopl²'s updater; it is re-created by the next menu or level load.");
        }
    }
}
