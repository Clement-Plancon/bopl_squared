using System.Collections.Generic;
using Bopl2.Audio;
using Bopl2.Bridge;
using Bopl2.Sim;
using Bopl2.Sim.Powers;
using UnityEngine;

namespace Bopl2.Fx.Presenters
{
    /// <summary>
    /// Fatum: a gong shows the pulse's real reach; every marked enemy gets a translucent ghost at the spot fate
    /// predicted for it, joined by the dashed path it was expected to follow. A diaphragm closes around each ghost
    /// for the whole delay (it freezes and trembles while Soleil's Eye holds fate), down to the exact strike circle.
    /// </summary>
    internal sealed class FatumPresenter : Presenter
    {
        public override PowerKind Kind => PowerKind.Fatum;

        private const int Blades = 6;
        private readonly List<Vector2> path = new List<Vector2>(16);

        public override void OnCue(in FxEvent e, FxContext ctx)
        {
            var a = V.Of(e.A);
            var b = V.Of(e.B);
            float v = V.Of(e.Value);
            switch (e.Cue)
            {
                case FatumMark.CueGong: Gong(ctx, a, v, false); break;
                case FatumMark.CueFizzle: Gong(ctx, a, v, true); break;
                case FatumMark.CueMark: Mark(ctx, a, b); break;
                case FatumMark.CueToll: Sfx.Play("fatum_toll", a.x); break;
                case FatumMark.CueStrike: Strike(ctx, a, b, e.PlayerId); break;
                case FatumMark.CueEscape: Escape(ctx, a); break;
            }
        }

        private static void Gong(FxContext ctx, Vector2 at, float radius, bool fizzle)
        {
            Sfx.Play(fizzle ? "fatum_fizzle" : "fatum_gong", at.x);
            float alpha = fizzle ? 0.4f : 0.95f;
            // The ring stops exactly at the pulse's reach: the range is shown, not suggested.
            ref var ring = ref ctx.Rings.Spawn(FxLayer.Back, at, 0.4f, radius, fizzle ? 0.35f : 0.5f,
                Pal.A(Pal.FatumLight, alpha), Pal.A(Pal.Fatum, 0f), 0.16f, 0.04f);
            ring.AlphaCurve = FxCurve.InCubic;
            if (!fizzle)
            {
                ref var echo = ref ctx.Rings.Spawn(FxLayer.Back, at, radius * 0.92f, radius, 0.6f,
                    Pal.A(Pal.Fatum, 0.55f), Pal.A(Pal.FatumDeep, 0f), 0.05f, 0.02f);
                echo.Delay = 0.32f; echo.Dashes = 24; echo.Spin = 0.25f;
                GameBridge.Shake(0.06f);
            }
            ref var bell = ref ctx.Particles.Spawn(FxLayer.Front, FxShape.Spark, at);
            bell.Life = 0.35f; bell.Size0 = fizzle ? 0.8f : 1.6f; bell.Size1 = 0.2f; bell.SizeCurve = FxCurve.OutCubic;
            bell.C0 = Pal.A(Pal.Bronze, fizzle ? 0.5f : 1f); bell.C1 = Pal.A(Pal.Bronze, 0f);
        }

        private static void Mark(FxContext ctx, Vector2 ghost, Vector2 body)
        {
            Sfx.Play("fatum_mark", ghost.x, 1f, ctx.Rng.Range(0.96f, 1.06f));
            // A wisp leaves the body and flies to its destiny.
            var d = ghost - body;
            ref var wisp = ref ctx.Particles.Spawn(FxLayer.Front, FxShape.Streak, body);
            wisp.Vel = d / 0.22f; wisp.Life = 0.22f; wisp.AlignToVelocity = true; wisp.Stretch = 0.02f; wisp.Aspect = 2f;
            wisp.Size0 = 0.45f; wisp.Size1 = 0.25f;
            wisp.C0 = Pal.A(Pal.FatumLight, 0.9f); wisp.C1 = Pal.A(Pal.Fatum, 0.2f);
        }

        private static void Strike(FxContext ctx, Vector2 ghost, Vector2 body, int caster)
        {
            Sfx.Play("fatum_strike", body.x);
            GameBridge.Shake(0.22f);
            ctx.HitPause(2);
            var P = ctx.Particles;
            ref var flash = ref P.Spawn(FxLayer.Front, FxShape.Soft, body);
            flash.Life = 0.18f; flash.Size0 = 3.2f; flash.Size1 = 1.2f; flash.SizeCurve = FxCurve.OutCubic;
            flash.C0 = Pal.A(Color.white, ctx.Flash(0.85f)); flash.C1 = Pal.A(Pal.Fatum, 0f);
            // The ghost snaps onto the body: a blob that shrinks into it.
            ref var snap = ref P.Spawn(FxLayer.Front, FxShape.BlobLine, ghost);
            snap.Vel = (body - ghost) / 0.08f; snap.Keep = 0.0001f;
            snap.Life = 0.2f; snap.Size0 = 2.6f; snap.Size1 = 1.4f; snap.SizeCurve = FxCurve.OutCubic;
            snap.C0 = Pal.A(Pal.FatumLight, 1f); snap.C1 = Pal.A(Pal.Fatum, 0f);
            // A cross of shards: the "clac" of fate.
            for (int i = 0; i < 4; i++)
            {
                float ang = Mathf.PI * 0.25f + i * Mathf.PI * 0.5f;
                var dir = new Vector2(Mathf.Cos(ang), Mathf.Sin(ang));
                ref var s = ref P.Spawn(FxLayer.Front, FxShape.Shard, body + dir * 0.3f);
                s.Vel = dir * 15f; s.Keep = 0.02f; s.Life = 0.32f;
                s.Angle = ang - Mathf.PI * 0.5f; s.Aspect = 0.45f;
                s.Size0 = 1.1f; s.Size1 = 0.3f; s.SizeCurve = FxCurve.InCubic;
                s.C0 = Pal.FatumLight; s.C1 = Pal.A(Pal.FatumDeep, 0f);
            }
            ref var ring = ref ctx.Rings.Spawn(FxLayer.Front, body, 0.5f, 2.6f, 0.35f, Pal.A(Pal.FatumLight, 1f), Pal.A(Pal.Fatum, 0f), 0.18f, 0.03f);
            int motes = ctx.Count(10);
            for (int i = 0; i < motes; i++)
            {
                ref var m = ref P.Spawn(FxLayer.Front, FxShape.Dot, body);
                m.Vel = ctx.Rng.OnCircle() * ctx.Rng.Range(4f, 11f); m.Keep = 0.05f;
                m.Life = ctx.Rng.Range(0.3f, 0.55f); m.Size0 = ctx.Rng.Range(0.1f, 0.2f); m.Size1 = 0.02f;
                m.C0 = (i & 1) == 0 ? Pal.Fatum : Pal.Bronze; m.C1 = Pal.A(Pal.FatumDeep, 0f);
            }
        }

        private static void Escape(FxContext ctx, Vector2 ghost)
        {
            Sfx.Play("fatum_escape", ghost.x);
            var P = ctx.Particles;
            ref var shell = ref P.Spawn(FxLayer.Front, FxShape.Blob, ghost);
            shell.Life = 0.4f; shell.Size0 = 1.7f; shell.Size1 = 2.6f; shell.SizeCurve = FxCurve.OutCubic;
            shell.C0 = Pal.A(Pal.FatumLight, 0.4f); shell.C1 = Pal.A(Pal.Fatum, 0f);
            int puffs = ctx.Count(9);
            for (int i = 0; i < puffs; i++)
            {
                ref var p = ref P.Spawn(FxLayer.Front, FxShape.Soft, ghost + ctx.Rng.InCircle() * 0.6f);
                p.Vel = new Vector2(ctx.Rng.Range(-1.5f, 1.5f), ctx.Rng.Range(1.5f, 4f)); p.Keep = 0.2f;
                p.Life = ctx.Rng.Range(0.6f, 0.95f); p.Size0 = ctx.Rng.Range(0.5f, 0.8f); p.Size1 = ctx.Rng.Range(1.4f, 2f);
                p.SizeCurve = FxCurve.OutCubic;
                p.C0 = Pal.A(i % 3 == 0 ? Pal.FatumLight : Pal.Fatum, 0.42f); p.C1 = Pal.A(Pal.FatumDeep, 0f);
            }
        }

        public override void Draw(Effect effect, FxContext ctx)
        {
            var m = (FatumMark)effect;
            float t = V.Of(m.Progress);
            float age = V.Of(m.Age);
            bool held = m.Held;
            var b = ctx.Batch;
            float pop = Ease.OutBack(age / 0.22f);
            float tremble = held ? 1f : 0f;

            for (int i = 0; i < m.Count; i++)
            {
                if (m.State(i) != FateState.Pending) continue;
                var g = V.Of(m.Ghost(i));
                float r = Mathf.Max(0.3f, V.Of(m.TargetRadius(i)));
                var shake = held ? new Vector2(Mathf.Sin(ctx.Time * 53f + i), Mathf.Cos(ctx.Time * 47f + i * 2f)) * 0.05f : Vector2.zero;
                var gc = g + shake;
                bool hasBody = FxSlimes.Position(m.TargetHandle(i), out var body);

                // The predicted path, dashes marching toward the ghost.
                path.Clear();
                int pc = m.PathCount(i);
                if (hasBody) path.Add(body);
                for (int k = 0; k < pc; k++)
                {
                    var p = V.Of(m.PathPoint(i, k));
                    if (path.Count > 0 && (p - path[path.Count - 1]).sqrMagnitude < 0.04f) continue;
                    path.Add(p);
                }
                path.Add(g);
                if (path.Count >= 2)
                    FxDraw.Dashed(b, FxLayer.Back, path, 0.32f, 0.26f, held ? 0f : -ctx.Time * 2.4f, 0.09f, Pal.A(Pal.Fatum, 0.6f * pop));

                // Strike zone (exact): the target's centre must be outside this circle when the bell tolls.
                b.Quad(FxLayer.Back, FxShape.Dot, gc, (2f * r / 0.92f) * pop, 0f, Pal.A(Pal.Fatum, 0.13f));
                FxDraw.Circle(b, FxLayer.Back, gc, r * pop, 0.045f, Pal.A(Pal.FatumLight, 0.55f), 28);

                // The ghost, looking at its living self.
                float gs = 2.22f * r * pop * (1f + 0.03f * Mathf.Sin(ctx.Time * 5f + i));
                b.Quad(FxLayer.Front, FxShape.Blob, gc, gs, 0f, Pal.A(Pal.FatumLight, 0.32f));
                b.Quad(FxLayer.Front, FxShape.BlobLine, gc, gs, 0f, Pal.A(Pal.Fatum, 0.9f));
                var look = hasBody ? Vector2.ClampMagnitude((body - g) * 0.08f, 0.08f * r) : Vector2.zero;
                for (int side = -1; side <= 1; side += 2)
                    b.Quad(FxLayer.Front, FxShape.Dot, gc + new Vector2(side * 0.3f * r, 0.12f * r) + look, 0.22f * r * pop, 0f, Pal.A(Pal.Ink, 0.75f));

                // The diaphragm closes from three radii to the strike circle, faster and faster.
                var ringCol = held ? Color.Lerp(Pal.FatumLight, Pal.Soleil, 0.35f) : Pal.Fatum;
                float ra = r + 2f * r * Mathf.Pow(1f - t, 1.4f);
                ra *= pop;
                FxDraw.Circle(b, FxLayer.Front, gc, ra, 0.07f + 0.04f * t, Pal.A(ringCol, 0.9f), 40);
                float spin = t * 2.1f;
                float inner = Mathf.Max(r, ra * 0.62f);
                for (int k = 0; k < Blades; k++)
                {
                    float ang = spin + k * (Mathf.PI * 2f / Blades);
                    var p0 = gc + new Vector2(Mathf.Cos(ang), Mathf.Sin(ang)) * ra;
                    var p1 = gc + new Vector2(Mathf.Cos(ang + 0.95f), Mathf.Sin(ang + 0.95f)) * inner;
                    b.Line(FxLayer.Front, p0, p1, 0.06f, Pal.A(Pal.FatumDeep, 0.75f));
                }
                // Remaining time as a bronze arc around the diaphragm.
                float remain = 1f - t;
                if (remain > 0.002f)
                    FxDraw.Arc(b, FxLayer.Front, gc, ra + 0.2f, Mathf.PI * 0.5f, Mathf.PI * 0.5f + Mathf.PI * 2f * remain, 0.07f, Pal.A(Pal.Bronze, 0.9f), 40);
                if (tremble > 0f)
                    b.Quad(FxLayer.Front, FxShape.RingSoft, gc, ra / 0.39f, 0f, Pal.A(Pal.SoleilLight, 0.25f + 0.1f * Mathf.Sin(ctx.Time * 20f)));
            }

            float pitch = held ? 0.8f : 1f + 0.35f * t;
            Sfx.Loop(LoopKey(m.Id), "fatum_pulse", V.Of(m.Center.X), held ? 0.5f : 0.75f, pitch);
        }

        public override void OnGone(int effectId, FxContext ctx) => StopLoop(effectId, 0.15f);
    }
}
