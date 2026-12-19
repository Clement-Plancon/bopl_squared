using System.Collections.Generic;
using Bopl2.Audio;
using Bopl2.Bridge;
using Bopl2.Sim;
using Bopl2.Sim.Powers;
using UnityEngine;

namespace Bopl2.Fx.Presenters
{
    /// <summary>
    /// Contour: two green swells run around the platform's outline (they follow its real shape, walls and
    /// underside included), flinging foam; their crest erupts as a geyser on the far side.
    /// </summary>
    internal sealed class ContourPresenter : Presenter
    {
        public override PowerKind Kind => PowerKind.Contour;

        private static readonly Color Stone = Pal.Hex(0xb7aecb);
        private const float WaveHeight = 0.55f;
        private readonly List<Vector2> surface = new List<Vector2>(40);
        private readonly List<Vector2> crest = new List<Vector2>(40);
        private readonly Dictionary<int, float> foamDebt = new Dictionary<int, float>();

        public override void OnCue(in FxEvent e, FxContext ctx)
        {
            var a = V.Of(e.A);
            switch (e.Cue)
            {
                case ContourWave.CueSlam: Slam(ctx, a, V.Of(e.B)); break;
                case ContourWave.CueFling: Fling(ctx, a, V.Of(e.B), e.Value > F.Zero); break;
                case ContourWave.CueCrest: Crest(ctx, a, V.Of(e.B)); break;
                case ContourWave.CueFizzle: Fizzle(ctx, a); break;
            }
        }

        private static void Slam(FxContext ctx, Vector2 at, Vector2 normal)
        {
            Sfx.Play("contour_slam", at.x);
            GameBridge.Shake(0.16f);
            var tangent = new Vector2(normal.y, -normal.x);
            float tAng = V.Angle(tangent);
            var P = ctx.Particles;

            ref var flash = ref P.Spawn(FxLayer.Front, FxShape.Soft, at + normal * 0.2f);
            flash.Life = 0.16f; flash.Size0 = 2.2f; flash.Size1 = 0.4f; flash.SizeCurve = FxCurve.OutCubic;
            flash.C0 = Pal.A(Color.white, ctx.Flash(0.75f)); flash.C1 = Pal.A(Pal.ContourLight, 0f);

            // A shock ring squashed flat along the surface: the slam spreads sideways, not up.
            for (int i = 0; i < 2; i++)
            {
                ref var ring = ref P.Spawn(FxLayer.Front, i == 0 ? FxShape.Ring : FxShape.RingSoft, at + normal * 0.1f);
                ring.Life = 0.42f + 0.1f * i; ring.Angle = tAng; ring.Aspect = 2.6f;
                ring.Size0 = 0.5f; ring.Size1 = 2.6f + i * 0.8f; ring.SizeCurve = FxCurve.OutCubic;
                ring.C0 = Pal.A(i == 0 ? Pal.ContourLight : Pal.Contour, 0.95f); ring.C1 = Pal.A(Pal.Contour, 0f);
            }

            int dust = ctx.Count(12);
            for (int i = 0; i < dust; i++)
            {
                float side = (i & 1) == 0 ? 1f : -1f;
                ref var d = ref P.Spawn(FxLayer.Back, FxShape.Soft, at + tangent * side * ctx.Rng.Range(0f, 0.7f) + normal * 0.15f);
                d.Vel = tangent * side * ctx.Rng.Range(4f, 10f) + normal * ctx.Rng.Range(0.5f, 3f);
                d.Keep = 0.04f; d.Life = ctx.Rng.Range(0.45f, 0.8f);
                d.Size0 = ctx.Rng.Range(0.35f, 0.6f); d.Size1 = ctx.Rng.Range(1.0f, 1.5f); d.SizeCurve = FxCurve.OutCubic;
                d.C0 = Pal.A(Stone, 0.55f); d.C1 = Pal.A(Stone, 0f);
            }
            int chunks = ctx.Count(7);
            for (int i = 0; i < chunks; i++)
            {
                ref var c = ref P.Spawn(FxLayer.Front, FxShape.Dot, at + normal * 0.1f);
                c.Vel = normal * ctx.Rng.Range(6f, 12f) + tangent * ctx.Rng.Range(-5f, 5f);
                c.Gravity = 40f; c.Life = ctx.Rng.Range(0.35f, 0.55f);
                c.Size0 = ctx.Rng.Range(0.14f, 0.22f); c.Size1 = 0.05f;
                c.C0 = Pal.ContourLight; c.C1 = Pal.A(Pal.Contour, 0f); c.AlphaCurve = FxCurve.InCubic;
            }
        }

        private static void Fling(FxContext ctx, Vector2 at, Vector2 vel, bool slime)
        {
            Sfx.Play("contour_fling", at.x, slime ? 1f : 0.55f, (slime ? 1f : 1.2f) * ctx.Rng.Range(0.95f, 1.07f));
            var P = ctx.Particles;
            ref var star = ref P.Spawn(FxLayer.Front, FxShape.Spark, at);
            star.Life = 0.24f; star.Size0 = slime ? 1.6f : 1.0f; star.Size1 = 0.3f; star.SizeCurve = FxCurve.OutCubic;
            star.Angle = ctx.Rng.Range(0f, 1.5f);
            star.C0 = Pal.Foam; star.C1 = Pal.A(Pal.ContourLight, 0f);

            ref var ring = ref P.Spawn(FxLayer.Front, FxShape.Ring, at);
            ring.Life = 0.3f; ring.Size0 = 0.5f; ring.Size1 = slime ? 2.3f : 1.4f; ring.SizeCurve = FxCurve.OutCubic;
            ring.C0 = Pal.A(Pal.Contour, 0.85f); ring.C1 = Pal.A(Pal.Contour, 0f);

            if (slime)
            {
                // A streak that rides the launch arc: speed and gravity close to the slime's own.
                ref var trail = ref P.Spawn(FxLayer.Back, FxShape.Streak, at);
                trail.Vel = vel; trail.Gravity = 70f; trail.Life = 0.38f;
                trail.AlignToVelocity = true; trail.Stretch = 0.05f; trail.Aspect = 2.2f;
                trail.Size0 = 0.6f; trail.Size1 = 0.2f;
                trail.C0 = Pal.A(Pal.Contour, 0.75f); trail.C1 = Pal.A(Pal.ContourLight, 0f);
            }
            int drops = ctx.Count(slime ? 9 : 5);
            var dir = vel.sqrMagnitude > 1e-4f ? vel.normalized : Vector2.up;
            for (int i = 0; i < drops; i++)
            {
                ref var d = ref P.Spawn(FxLayer.Front, FxShape.Dot, at);
                d.Vel = V.Rot(dir, ctx.Rng.Range(-0.9f, 0.9f)) * ctx.Rng.Range(5f, 13f);
                d.Gravity = 38f; d.Life = ctx.Rng.Range(0.3f, 0.5f);
                d.Size0 = ctx.Rng.Range(0.1f, 0.2f); d.Size1 = 0.04f;
                d.C0 = (i % 3 == 0) ? Pal.Foam : Pal.ContourLight; d.C1 = Pal.A(Pal.Contour, 0f);
            }
        }

        private static void Crest(FxContext ctx, Vector2 at, Vector2 normal)
        {
            Sfx.Play("contour_crest", at.x);
            GameBridge.Shake(0.1f);
            var tangent = new Vector2(normal.y, -normal.x);
            var P = ctx.Particles;
            for (int i = 0; i < 3; i++)
            {
                ref var jet = ref P.Spawn(FxLayer.Front, FxShape.Streak, at + tangent * ((i - 1) * 0.35f));
                jet.Vel = normal * ctx.Rng.Range(16f, 22f) + tangent * ((i - 1) * 1.5f);
                jet.Gravity = 45f; jet.Keep = 0.5f; jet.Life = 0.42f;
                jet.AlignToVelocity = true; jet.Stretch = 0.06f; jet.Aspect = 1.6f;
                jet.Size0 = 0.7f; jet.Size1 = 0.25f;
                jet.C0 = Pal.A(i == 1 ? Pal.Foam : Pal.ContourLight, 0.9f); jet.C1 = Pal.A(Pal.Contour, 0f);
            }
            int drops = ctx.Count(20);
            for (int i = 0; i < drops; i++)
            {
                ref var d = ref P.Spawn(FxLayer.Front, FxShape.Dot, at + tangent * ctx.Rng.Range(-0.4f, 0.4f));
                d.Vel = normal * ctx.Rng.Range(12f, 26f) + tangent * ctx.Rng.Range(-4f, 4f);
                d.Gravity = 45f; d.Life = ctx.Rng.Range(0.6f, 0.95f);
                d.Size0 = ctx.Rng.Range(0.14f, 0.26f); d.Size1 = 0.06f;
                d.C0 = (i & 1) == 0 ? Pal.Foam : Pal.ContourLight; d.C1 = Pal.A(Pal.Contour, 0f); d.AlphaCurve = FxCurve.InCubic;
            }
            ref var splash = ref P.Spawn(FxLayer.Front, FxShape.RingSoft, at);
            splash.Life = 0.5f; splash.Angle = V.Angle(tangent); splash.Aspect = 2.2f;
            splash.Size0 = 0.6f; splash.Size1 = 2.8f; splash.SizeCurve = FxCurve.OutCubic;
            splash.C0 = Pal.A(Pal.ContourLight, 0.9f); splash.C1 = Pal.A(Pal.Contour, 0f);
        }

        private static void Fizzle(FxContext ctx, Vector2 at)
        {
            Sfx.Play("contour_fizzle", at.x, 0.8f);
            for (int i = 0; i < 4; i++)
            {
                ref var d = ref ctx.Particles.Spawn(FxLayer.Front, FxShape.Soft, at + Vector2.down * 0.5f);
                d.Vel = new Vector2(ctx.Rng.Range(-2f, 2f), ctx.Rng.Range(-3f, -1f));
                d.Keep = 0.1f; d.Life = 0.4f; d.Size0 = 0.3f; d.Size1 = 0.8f;
                d.C0 = Pal.A(Stone, 0.4f); d.C1 = Pal.A(Stone, 0f);
            }
        }

        public override void Draw(Effect effect, FxContext ctx)
        {
            var w = (ContourWave)effect;
            float per = FxGeometry.Perimeter(w.Platform);
            if (per <= 0f) return;
            float origin = V.Of(w.Origin), travel = V.Of(w.Travel);
            float age = V.Of(w.Age);
            float grow = Ease.OutBack(age / 0.12f);
            float half = per * 0.5f;
            // The swell shrinks a little as it closes in on the crest.
            float closing = Mathf.Clamp01((half - travel) / 2.5f);
            float h = WaveHeight * grow * Mathf.Lerp(0.75f, 1f, closing);

            Vector2 mid = Vector2.zero;
            for (int sgn = -1; sgn <= 1; sgn += 2)
            {
                float front = origin + sgn * travel;
                DrawSwell(ctx, w.Platform, front, sgn, h);
                mid += crest.Count > 0 ? crest[crest.Count - 1] : Vector2.zero;
                EmitFoam(ctx, w.Id * 2 + (sgn > 0 ? 1 : 0), w.Platform, front, sgn);
            }
            Sfx.Loop(LoopKey(w.Id), "contour_ripple", mid.x * 0.5f, 0.8f, 0.9f + 0.3f * Mathf.Clamp01(travel / Mathf.Max(1f, half)));
        }

        private void DrawSwell(FxContext ctx, int platform, float front, int sgn, float height)
        {
            surface.Clear();
            crest.Clear();
            // u: signed distance from the front along its direction of travel (positive ahead of it).
            for (float u = -2.6f; u <= 0.75f; u += 0.15f)
            {
                float prof = u > 0f ? Mathf.Exp(-(u / 0.32f) * (u / 0.32f)) : Mathf.Exp(-(u / 1.3f) * (u / 1.3f));
                float param = front + sgn * u;
                surface.Add(FxGeometry.Point(platform, param, 0f));
                crest.Add(FxGeometry.Point(platform, param, height * prof));
            }
            var b = ctx.Batch;
            var deep = Pal.A(Pal.ContourDeep, 0.85f);
            var body = Pal.A(Pal.Contour, 0.95f);
            for (int i = 0; i + 1 < surface.Count; i++)
                {
                b.Tri(FxLayer.Front, surface[i], crest[i], crest[i + 1], deep, body, body);
                b.Tri(FxLayer.Front, surface[i], crest[i + 1], surface[i + 1], deep, body, deep);
            }
            FxDraw.Polyline(b, FxLayer.Front, crest, 0.1f, Pal.A(Pal.ContourLight, 0.95f));
            // Soft glow over the crest.
            int peak = crest.Count - 6;
            if (peak >= 0 && peak < crest.Count) b.Quad(FxLayer.Front, FxShape.Soft, crest[peak], 1.4f, 0f, Pal.A(Pal.ContourLight, 0.35f));
        }

        private void EmitFoam(FxContext ctx, int key, int platform, float front, int sgn)
        {
            foamDebt.TryGetValue(key, out float debt);
            debt += ctx.Dt * 38f * ctx.Intensity;
            var top = FxGeometry.Point(platform, front, WaveHeight * 0.8f);
            var n = FxGeometry.Normal(platform, front);
            var t = new Vector2(n.y, -n.x) * -sgn;
            while (debt >= 1f)
            {
                debt -= 1f;
                ref var d = ref ctx.Particles.Spawn(FxLayer.Front, FxShape.Dot, top);
                d.Vel = n * ctx.Rng.Range(2f, 6f) + t * ctx.Rng.Range(3f, 9f);
                d.Gravity = 30f; d.Life = ctx.Rng.Range(0.25f, 0.4f);
                d.Size0 = ctx.Rng.Range(0.08f, 0.16f); d.Size1 = 0.03f;
                d.C0 = Pal.Foam; d.C1 = Pal.A(Pal.ContourLight, 0f);
            }
            foamDebt[key] = debt;
        }

        public override void OnGone(int effectId, FxContext ctx)
        {
            StopLoop(effectId, 0.2f);
            foamDebt.Remove(effectId * 2);
            foamDebt.Remove(effectId * 2 + 1);
        }

        public override void Clear() { foamDebt.Clear(); }
    }
}
