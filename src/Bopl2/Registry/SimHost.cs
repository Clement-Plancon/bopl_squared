using System;
using Bopl2.Bridge;
using Bopl2.Sim;
using BoplFixedMath;
using HarmonyLib;

namespace Bopl2.Registry
{
    /// <summary>
    /// Owns the one <see cref="PowerWorld"/> of the session and connects it to the game's simulation clock:
    ///   * casts arrive from <see cref="PowerAbility.EnterAbility"/>, inside the game's tick;
    ///   * the world is stepped right after every game tick (postfix of <c>Updater.TickSimulation</c>, the
    ///     same hook used by many published gameplay mods);
    ///   * the world is wiped before every level load (prefix of <c>Updater.PreLevelLoad</c>): round changes,
    ///     restarts and returns to the menu leave nothing behind.
    /// </summary>
    internal static class SimHost
    {
        private static PowerWorld world;
        private static BridgeView view;
        private static int keyCounter;
        private static int errorCount;

        public static PowerWorld World
        {
            get
            {
                if (world == null)
                {
                    view = new BridgeView();
                    world = new PowerWorld(view);
                    Powers.PowerCatalog.RegisterLogic(world);
                }
                return world;
            }
        }

        /// <summary>True once a world exists (the presentation layer must not create one just by looking).</summary>
        public static bool HasWorld => world != null;

        public static int NewCasterKey() => ++keyCounter;

        public static CastResult Cast(in CastCommand cmd) => World.Cast(cmd);

        public static F CooldownFor(PowerKind kind, int casterKey) => World.CooldownOf(kind);

        /// <summary>Entry of a game tick: records its length (read by casts and steps of this very tick, even
        /// before the world exists) and opens the snapshot window.</summary>
        internal static void OpenTick(Fix dt)
        {
            GameBridge.CurrentTickDt = dt.ToF();
            if (world != null) world.SimulationOpen = true;
        }

        internal static void CloseTick() { if (world != null) world.SimulationOpen = false; }

        internal static void Step(Fix dt)
        {
            if (world == null) return;
            try { world.Step(dt.ToF()); }
            catch (Exception e)
            {
                // A failure here is a bug. It is logged (a few times, not every tick) and the faulty effects are
                // dropped, which keeps the game itself running.
                if (errorCount++ < 5) Plugin.Log.LogError("Bopl² simulation step failed: " + e);
                world.Reset();
            }
        }

        internal static void ResetRound()
        {
            if (world != null) world.Reset();
            view?.Clear();
            Fx.FxDirector.ClearAll();
            Audio.Sfx.StopAll();
        }
    }

    [HarmonyPatch(typeof(Updater), "TickSimulation")]
    internal static class Updater_TickSimulation_Patch
    {
        /// <summary>Opens the simulation window: slime snapshots may only be (re)read inside a game tick.</summary>
        [HarmonyPrefix]
        private static void Prefix(Fix __0) => SimHost.OpenTick(__0);

        [HarmonyPostfix]
        private static void Postfix(Fix __0)
        {
            SimHost.Step(__0);
            SimHost.CloseTick();
        }
    }

    [HarmonyPatch(typeof(Updater), "PreLevelLoad")]
    internal static class Updater_PreLevelLoad_Patch
    {
        [HarmonyPrefix]
        private static void Prefix()
        {
            try { SimHost.ResetRound(); }
            catch (Exception e) { Plugin.Log.LogWarning("Bopl² round cleanup: " + e.Message); }
            // Every level load: re-create the updater if the game destroyed it (effects and poll run on it).
            Runner.Ensure();
        }
    }
}
