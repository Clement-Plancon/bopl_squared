using System.Collections.Generic;
using Bopl2.Audio;
using Bopl2.Bridge;
using Bopl2.Sim;
using Bopl2.Sim.Powers;
using UnityEngine;

namespace Bopl2.Fx.Presenters
{
    /// <summary>
    /// Carambole: the caster becomes a varnished ivory cue ball with a red band; one red dot orbits it per charge
    /// left. Collisions clack, freeze the other effects for three frames, puff blue chalk and show a short, sharp
    /// arrow for the struck body's exit direction.
    /// </summary>
    internal sealed class CarambolePresenter : Presenter
    {
        public override PowerKind Kind => PowerKind.Carambole;

        private struct Memo { public Vector2 Body; public float Radius; public int Charges; public float Spin; }
        private readonly Dictionary<int, Memo> memos = new Dictionary<int, Memo>();
        private const float OrbitSpeed = 4.2f;

        public override void OnCue(in FxEvent e, FxContext ctx)
        {
            var a = V.Of(e.A);
            switch (e.Cue)
            {
                case CueBall.CueOn: On(ctx, e.EffectId, a); break;
                case CueBall.CueClack: Clack(ctx, e.EffectId, a, V.Of(e.B), Mathf.RoundToInt(V.Of(e.Value))); break;
                case CueBall.CueOff: Off(ctx, e.EffectId, a); break;
            }
        }

        private static void On(FxContext ctx, int id, Vector2 at)
        {
            Sfx.Play("carambole_on", at.x);
            // Chalk tightens on the ball.
            ref var ring = ref ctx.Rings.Spawn(FxLayer.Front, at, 2.6f, 0.95f, 0.3f, Pal.A(Pal.Chalk, 0.2f), Pal.A(Pal.Ivory, 0.9f), 0.05f, 0.12f);
            ring.RadiusCurve = FxCurve.OutCubic;
            ref var ring2 = ref ctx.Rings.Spawn(FxLayer.Front, at, 1.1f, 1.5f, 0.3f, Pal.A(Pal.Ivory, 0.9f), Pal.A(Pal.Ivory, 0f), 0.1f, 0.02f);
            ring2.Delay = 0.28f;
            int n = ctx.Count(8);
            for (int i = 0; i < n; i++)
            {
                var dir = ctx.Rng.OnCircle();
                ref var d = ref ctx.Particles.Spawn(FxLayer.Back, FxShape.Soft, at + dir * 2.4f);
                d.Vel = -dir * 6f; d.Keep = 0.02f; d.Life = 0.3f; d.Size0 = 0.4f; d.Size1 = 0.15f;
                d.C0 = Pal.A(Pal.Chalk, 0.5f); d.C1 = Pal.A(Pal.Chalk, 0f);
            }
        }

        private void Clack(FxContext ctx, int id, Vector2 at, Vector2 outVel, int left)
        {
            float speed = outVel.magnitude;
            float k = Mathf.Clamp01(speed / 40f);
            Sfx.Play("carambole_clack", at.x, Mathf.Lerp(0.75f, 1f, k), Mathf.Lerp(1.08f, 0.92f, k) * ctx.Rng.Range(0.97f, 1.03f));
            GameBridge.Shake(0.08f + 0.1f * k);
            ctx.HitPause(3);
            var dir = speed > 1e-3f ? outVel / speed : Vector2.up;
            float ang = V.Angle(dir);
            var P = ctx.Particles;

            // Impact star squashed across the line of impact, then released.
            ref var star = ref P.Spawn(FxLayer.Front, FxShape.Spark, at);
            star.Life = 0.2f; star.Size0 = 2.2f; star.Size1 = 0.6f; star.SizeCurve = FxCurve.OutCubic;
            star.Angle = ang; star.Aspect = 0.6f;
            star.C0 = Color.white; star.C1 = Pal.A(Pal.Ivory, 0f);
            ref var flash = ref P.Spawn(FxLayer.Front, FxShape.Soft, at);
            flash.Life = 0.12f; flash.Size0 = 2.4f; flash.Size1 = 0.8f;
            flash.C0 = Pal.A(Color.white, ctx.Flash(0.7f)); flash.C1 = Pal.A(Pal.Ivory, 0f);
            ref var ring = ref ctx.Rings.Spawn(FxLayer.Front, at, 0.3f, 1.8f, 0.25f, Pal.A(Pal.Ivory, 1f), Pal.A(Pal.IvoryMid, 0f), 0.12f, 0.02f);

            // Blue chalk dust, thrown along the exit direction.
            int n = ctx.Count(12);
            for (int i = 0; i < n; i++)
            {
                ref var d = ref P.Spawn(FxLayer.Front, FxShape.Soft, at);
                d.Vel = V.Rot(dir, ctx.Rng.Range(-0.7f, 0.7f)) * ctx.Rng.Range(3f, 10f); d.Keep = 0.03f;
                d.Life = ctx.Rng.Range(0.35f, 0.6f); d.Size0 = ctx.Rng.Range(0.2f, 0.35f); d.Size1 = ctx.Rng.Range(0.6f, 0.9f);
                d.SizeCurve = FxCurve.OutCubic;
                d.C0 = Pal.A(Pal.Chalk, 0.55f); d.C1 = Pal.A(Pal.Chalk, 0f);
            }
            // The exit arrow: short, sharp, gone in a third of a second.
            const float L = 2.0f;
            var basePt = at + dir * 1.1f;
            ref var shaft = ref P.Spawn(FxLayer.Front, FxShape.Bar, basePt + dir * (L * 0.5f));
            shaft.Angle = ang; shaft.Aspect = L / 0.2f; shaft.Size0 = 0.2f; shaft.Size1 = 0.2f;
            shaft.Vel = dir * 3f; shaft.Keep = 0.05f; shaft.Life = 0.32f; shaft.AlphaCurve = FxCurve.InCubic;
            shaft.C0 = Pal.A(Pal.CueRed, 0.95f); shaft.C1 = Pal.A(Pal.CueRed, 0f);
            ref var head = ref P.Spawn(FxLayer.Front, FxShape.Shard, basePt + dir * (L + 0.2f));
            head.Angle = ang - Mathf.PI * 0.5f; head.Size0 = 0.75f; head.Size1 = 0.75f; head.Aspect = 0.9f;
            head.Vel = dir * 3f; head.Keep = 0.05f; head.Life = 0.32f; head.AlphaCurve = FxCurve.InCubic;
            head.C0 = Pal.A(Pal.CueRed, 0.95f); head.C1 = Pal.A(Pal.CueRed, 0f);

            // The spent charge flies off the orbit.
            if (memos.TryGetValue(id, out var m))
            {
                float a0 = m.Spin + left * (Mathf.PI * 2f / Tuning.Carambole.Charges);
                var p = m.Body + new Vector2(Mathf.Cos(a0), Mathf.Sin(a0)) * m.Radius * 1.55f;
                ref var spent = ref P.Spawn(FxLayer.Front, FxShape.Dot, p);
                spent.Vel = (p - m.Body).normalized * 7f + Vector2.up * 3f; spent.Gravity = 30f;
                spent.Life = 0.45f; spent.Size0 = 0.3f; spent.Size1 = 0.1f; spent.AlphaCurve = FxCurve.InCubic;
                spent.C0 = Pal.CueRed; spent.C1 = Pal.A(Pal.CueRed, 0f);
            }
        }

        private void Off(FxContext ctx, int id, Vector2 at)
        {
            Sfx.Play("carambole_off", at.x, 0.85f);
            if (!memos.TryGetValue(id, out var m)) { m.Body = at; m.Radius = 0.76f; m.Charges = 0; }
            // The remaining charges drop and go out.
            for (int k = 0; k < m.Charges; k++)
            {
                float a0 = m.Spin + k * (Mathf.PI * 2f / Tuning.Carambole.Charges);
                var p = m.Body + new Vector2(Mathf.Cos(a0), Mathf.Sin(a0)) * m.Radius * 1.55f;
                ref var d = ref ctx.Particles.Spawn(FxLayer.Front, FxShape.Dot, p);
                d.Vel = new Vector2(-Mathf.Sin(a0), Mathf.Cos(a0)) * 2f; d.Gravity = 25f;
                d.Life = 0.55f; d.Size0 = 0.3f; d.Size1 = 0.12f; d.AlphaCurve = FxCurve.InCubic;
                d.C0 = Pal.CueRed; d.C1 = Pal.A(Pal.IvoryDeep, 0f);
            }
            ref var sheen = ref ctx.Particles.Spawn(FxLayer.Front, FxShape.Halo, m.Body);
            sheen.Life = 0.35f; sheen.Size0 = m.Radius * 2.3f; sheen.Size1 = m.Radius * 2.8f; sheen.SizeCurve = FxCurve.OutCubic;
            sheen.C0 = Pal.A(Pal.Ivory, 0.5f); sheen.C1 = Pal.A(Pal.Ivory, 0f);
            memos.Remove(id);
        }

        public override void Draw(Effect effect, FxContext ctx)
        {
            var c = (CueBall)effect;
            if (!FxSlimes.Position(c.CasterSlime, out var body)) body = V.Of(c.Position);
            float r = Mathf.Max(0.3f, FxSlimes.Radius(c.CasterSlime, V.Of(c.Radius)));
            var vel = V.Of(c.Velocity);
            float age = V.Of(c.Age);
            float remain = V.Of(c.Remaining);
            float appear = Ease.OutBack(age / 0.25f);
            var b = ctx.Batch;

            // Chalk trail: its length is the real speed.
            float speed = vel.magnitude;
            if (speed > 3f)
            {
                float a = Mathf.Clamp01((speed - 3f) / 20f);
                var tail = body - vel * 0.07f;
                b.Segment(FxLayer.Back, FxShape.Streak, tail, body, r * 1.5f, Pal.A(Pal.Chalk, 0.5f * a));
                if ((ctx.Rng.Next() & 1) == 0)
                {
                    ref var mote = ref ctx.Particles.Spawn(FxLayer.Back, FxShape.Soft, body - vel.normalized * r * 0.8f + ctx.Rng.InCircle() * r * 0.4f);
                    mote.Vel = -vel * 0.08f; mote.Keep = 0.1f; mote.Life = 0.3f; mote.Size0 = 0.35f; mote.Size1 = 0.6f;
                    mote.C0 = Pal.A(Pal.Chalk, 0.35f * a); mote.C1 = Pal.A(Pal.Chalk, 0f);
                }
            }

            // Varnished ivory: rim gradient, red band, sharp highlight.
            b.Quad(FxLayer.Front, FxShape.Halo, body, r * 2.25f * appear, 0f, Pal.A(Pal.Ivory, 0.45f));
            bool blink = remain < 1f && Mathf.Repeat(ctx.Time * 8f, 1f) < 0.5f;
            FxDraw.Circle(b, FxLayer.Front, body, r * 1.12f * appear, 0.1f, Pal.A(Pal.CueRed, blink ? 0.35f : 0.95f), 36);
            b.Quad(FxLayer.Front, FxShape.Dot, body + new Vector2(-0.38f, 0.42f) * r, r * 0.34f, 0f, Pal.A(Color.white, 0.85f));
            b.Quad(FxLayer.Front, FxShape.Soft, body + new Vector2(-0.3f, 0.35f) * r, r * 0.9f, 0f, Pal.A(Pal.Ivory, 0.35f));

            // One orbiting red dot per charge left.
            float spin = ctx.Time * OrbitSpeed;
            int charges = c.Charges;
            for (int k = 0; k < charges; k++)
            {
                float a0 = spin + k * (Mathf.PI * 2f / Tuning.Carambole.Charges);
                var p = body + new Vector2(Mathf.Cos(a0), Mathf.Sin(a0)) * r * 1.55f * appear;
                b.Quad(FxLayer.Front, FxShape.Dot, p, 0.38f, 0f, Pal.A(Pal.Ink, 0.8f));
                b.Quad(FxLayer.Front, FxShape.Dot, p, 0.3f, 0f, Pal.A(Pal.CueRed, blink ? 0.4f : 1f));
                b.Quad(FxLayer.Front, FxShape.Dot, p + new Vector2(-0.05f, 0.05f), 0.1f, 0f, Pal.A(Color.white, 0.8f));
            }
            memos[c.Id] = new Memo { Body = body, Radius = r, Charges = charges, Spin = spin };
        }

        public override void OnGone(int effectId, FxContext ctx) { memos.Remove(effectId); }

        public override void Clear() { memos.Clear(); }
    }
}
