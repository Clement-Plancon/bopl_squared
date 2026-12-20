using System;
using Bopl2.Bridge;
using Bopl2.Fx;
using Bopl2.Registry;
using Bopl2.Sim;
using UnityEngine;

namespace Bopl2.Dev
{
    /// <summary>
    /// Developer diagnostics for local testing. Off by default (config Developer/EnableDevTools), always off in
    /// online matches and replays, and read-only: they show the simulation's exact gameplay shapes and counters
    /// but cannot cast, spawn, kill, or change anything, so they give no advantage to anyone.
    ///   F8  toggle the overlay (hit areas of every live Bopl² effect, outlined in white)
    ///   F9  write a one-line statistics report to the BepInEx log
    /// </summary>
    internal static class DevTools
    {
        private static bool overlay;
        private static bool inputUnavailable;
        private static readonly OverlaySink sink = new OverlaySink();

        public static bool Allowed
        {
            get
            {
                if (Bopl2Config.DevTools == null || !Bopl2Config.DevTools.Value) return false;
                try { return !GameLobby.isOnlineGame && !GameLobby.isPlayingAReplay; }
                catch { return false; }
            }
        }

        public static void Tick()
        {
            if (!Allowed) { overlay = false; return; }
            if (inputUnavailable) return;
            try
            {
                if (Input.GetKeyDown(KeyCode.F8)) overlay = !overlay;
                if (Input.GetKeyDown(KeyCode.F9)) Report();
            }
            catch (InvalidOperationException)
            {
                // The game may disable Unity's legacy input. The overlay then stays off; nothing else changes.
                inputUnavailable = true;
                Plugin.Log.LogInfo("Bopl² dev tools: legacy keyboard input unavailable; hotkeys disabled.");
            }
        }

        /// <summary>Called by the FX director after presenters have drawn.</summary>
        public static void DrawOverlay(FxBatch batch)
        {
            if (!overlay || !Allowed || !SimHost.HasWorld) return;
            sink.Batch = batch;
            var effects = SimHost.World.Effects;
            for (int i = 0; i < effects.Count; i++)
            {
                if (effects[i].Ended) continue;
                try { effects[i].DebugShapes(sink); } catch { }
            }
        }

        private static void Report()
        {
            int effects = SimHost.HasWorld ? SimHost.World.Effects.Count : 0;
            int dropped = SimHost.HasWorld ? SimHost.World.Fx.Dropped : 0;
            Plugin.Log.LogInfo($"Bopl² stats: tick={GameBridge.Tick()} effects={effects} fxCuesDropped={dropped} " +
                               $"injected={PowerRegistry.Injected} timeStopped={GameBridge.TimeStopped()}");
        }

        private sealed class OverlaySink : IDebugSink
        {
            public FxBatch Batch;
            private static readonly Color Col = new Color(1f, 1f, 1f, 0.55f);

            // Exact strokes (not atlas sprites, whose drawn radius is a fraction of the quad): the overlay shows the
            // gameplay shapes at their true size.
            public void Circle(FV2 center, F radius)
            {
                FxDraw.Circle(Batch, FxLayer.Front, center.ToVector2(), radius.ToFloat(), 0.05f, Col, 48);
            }

            public void Line(FV2 a, FV2 b)
            {
                Batch.Line(FxLayer.Front, a.ToVector2(), b.ToVector2(), 0.06f, Col);
            }
        }
    }
}
