using System.Collections.Generic;
using Bopl2.Registry;
using Bopl2.Sim;
using UnityEngine;

namespace Bopl2.Fx
{
    /// <summary>Shared, per-frame drawing context handed to presenters.</summary>
    internal sealed class FxContext
    {
        public FxBatch Batch;
        public FxParticles Particles;
        public FxRandom Rng = new FxRandom(0xB0915EEDu);
        /// <summary>Unscaled-by-pause presentation time and delta (seconds).</summary>
        public float Time, Dt;
        /// <summary>0.25..1, from the EffectsIntensity setting: scales particle counts, never readability cues.</summary>
        public float Intensity = 1f;
        public bool ReducedFlashes;

        /// <summary>Number of particles to emit for a nominal count, scaled by intensity (at least 1).</summary>
        public int Count(int nominal) => Mathf.Max(1, Mathf.RoundToInt(nominal * Intensity));

        /// <summary>Caps flash opacity when the reduced-flashes option is on.</summary>
        public float Flash(float alpha) => ReducedFlashes ? Mathf.Min(alpha, 0.35f) : alpha;
    }

    /// <summary>
    /// Draws and voices one power. Presenters only read simulation state (effects and cues); they never change it.
    /// </summary>
    internal abstract class Presenter
    {
        public abstract PowerKind Kind { get; }
        /// <summary>A one-shot cue emitted by the simulation this tick.</summary>
        public virtual void OnCue(in FxEvent e, FxContext ctx) { }
        /// <summary>Called every rendered frame for every live effect of this power.</summary>
        public virtual void Draw(Effect e, FxContext ctx) { }
        /// <summary>Called once when an effect drawn earlier is no longer in the world (stop loops, release state).</summary>
        public virtual void OnGone(int effectId, FxContext ctx) { }
        /// <summary>Round change: forget everything.</summary>
        public virtual void Clear() { }
    }

    /// <summary>
    /// Runs the presentation layer once per rendered frame (from the plugin's LateUpdate, after the game has
    /// positioned its own sprites): drains simulation cues, draws live effects, advances particles, uploads the
    /// batched meshes.
    /// </summary>
    internal static class FxDirector
    {
        private static readonly FxBatch batch = new FxBatch();
        private static readonly FxParticles particles = new FxParticles();
        private static readonly FxContext ctx = new FxContext();
        private static readonly Presenter[] presenters = new Presenter[16];
        private static readonly Dictionary<int, PowerKind> drawnLast = new Dictionary<int, PowerKind>();
        private static readonly Dictionary<int, PowerKind> drawnNow = new Dictionary<int, PowerKind>();
        private static readonly List<int> goneScratch = new List<int>();
        private static bool initialised;

        public static void Register(Presenter p) { presenters[(int)p.Kind] = p; }

        private static Presenter For(PowerKind k)
        {
            int i = (int)k;
            return i > 0 && i < presenters.Length ? presenters[i] : null;
        }

        public static void Tick()
        {
            if (!initialised)
            {
                initialised = true;
                Powers.PowerCatalog.RegisterPresenters();
                batch.Init();
                ctx.Batch = batch;
                ctx.Particles = particles;
            }
            if (!batch.Ready) { DrainOnly(); return; }

            ctx.Dt = Mathf.Min(Time.deltaTime, 0.05f);
            ctx.Time += ctx.Dt;
            ctx.Intensity = Mathf.Clamp(Bopl2Config.EffectsIntensity.Value, 0.25f, 1f);
            ctx.ReducedFlashes = Bopl2Config.ReducedFlashes.Value;

            batch.Begin();
            if (SimHost.HasWorld)
            {
                var world = SimHost.World;
                while (world.Fx.TryPop(out var e))
                {
                    var p = For(e.Power);
                    if (p == null) continue;
                    try { p.OnCue(e, ctx); } catch (System.Exception ex) { Report(ex); }
                }
                drawnNow.Clear();
                var effects = world.Effects;
                for (int i = 0; i < effects.Count; i++)
                {
                    var eff = effects[i];
                    if (eff.Ended) continue;
                    var p = For(eff.Kind);
                    if (p == null) continue;
                    drawnNow[eff.Id] = eff.Kind;
                    try { p.Draw(eff, ctx); } catch (System.Exception ex) { Report(ex); }
                }
                goneScratch.Clear();
                foreach (var kv in drawnLast) if (!drawnNow.ContainsKey(kv.Key)) goneScratch.Add(kv.Key);
                for (int i = 0; i < goneScratch.Count; i++)
                {
                    var p = For(drawnLast[goneScratch[i]]);
                    try { p?.OnGone(goneScratch[i], ctx); } catch (System.Exception ex) { Report(ex); }
                }
                drawnLast.Clear();
                foreach (var kv in drawnNow) drawnLast[kv.Key] = kv.Value;
            }
            particles.Update(ctx.Dt);
            particles.Draw(batch);
            Dev.DevTools.DrawOverlay(batch);
            batch.End();
        }

        private static void DrainOnly()
        {
            if (!SimHost.HasWorld) return;
            var world = SimHost.World;
            while (world.Fx.TryPop(out var e))
            {
                var p = For(e.Power);
                try { p?.OnCue(e, ctx); } catch (System.Exception ex) { Report(ex); }
            }
        }

        public static void ClearAll()
        {
            particles.Clear();
            foreach (var kv in drawnLast)
            {
                var p = For(kv.Value);
                try { p?.OnGone(kv.Key, ctx); } catch { }
            }
            drawnLast.Clear();
            drawnNow.Clear();
            for (int i = 0; i < presenters.Length; i++)
            {
                try { presenters[i]?.Clear(); } catch { }
            }
            if (batch.Ready) { batch.Begin(); batch.End(); }
        }

        private static int reported;
        private static void Report(System.Exception e)
        {
            if (reported++ < 5) Plugin.Log.LogWarning("Bopl² effect drawing error: " + e);
        }
    }
}
