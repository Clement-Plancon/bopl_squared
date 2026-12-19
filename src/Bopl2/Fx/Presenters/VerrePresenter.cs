using System.Collections.Generic;
using Bopl2.Audio;
using Bopl2.Bridge;
using Bopl2.Sim;
using Bopl2.Sim.Powers;
using UnityEngine;

namespace Bopl2.Fx.Presenters
{
    /// <summary>
    /// Verre: a crystalline frost runs over the platform from the point aimed at; the platform then wears a cyan
    /// glass veil with slowly sliding reflections and a crystal edge. Bodies fast enough to break it glitter; cracks
    /// stay where hard landings happened; a shattering body bursts into shards of its own colour.
    /// </summary>
    internal sealed class VerrePresenter : Presenter
    {
        public override PowerKind Kind => PowerKind.Verre;

        private const int Samples = 48;
        private const float FrostTime = 0.45f;
        private const float RecedeTime = 0.4f;
        private static readonly Color Stone = Pal.Hex(0xb7aecb);

        private sealed class Pane
        {
            public int Platform;
            public float AnchorParam = -1f;
            public readonly List<Vector3> Cracks = new List<Vector3>(8); // x, y = position, z = size (angle from index)
        }

        private readonly Dictionary<int, Pane> panes = new Dictionary<int, Pane>();
        private readonly List<Vector2> poly = new List<Vector2>(Samples);
        private readonly float[] param = new float[Samples];

        // Veils that recede after the glass turned back to stone (the effect itself is gone by then).
        private struct Recede { public int Platform; public float Age; }
        private readonly Recede[] receding = new Recede[8];
        private int recedeCount;

        private Pane PaneFor(int id, int platform)
        {
            if (!panes.TryGetValue(id, out var p))
            {
                p = new Pane { Platform = platform };
                panes[id] = p;
            }
            return p;
        }

        public override void OnCue(in FxEvent e, FxContext ctx)
        {
            var a = V.Of(e.A);
            var n = V.Of(e.B);
            switch (e.Cue)
            {
                case GlassPane.CueVitrify: Sfx.Play("verre_vitrify", a.x); Sparkle(ctx, a, 10); break;
                case GlassPane.CueTouch: Touch(ctx, a, n); break;
                case GlassPane.CueCrack: Crack(ctx, e.EffectId, a, n, V.Of(e.Value)); break;
                case GlassPane.CueShatter: Shatter(ctx, e.EffectId, a, n, e.PlayerId); break;
                case GlassPane.CueRevert: Revert(ctx, e.EffectId, a); break;
                case GlassPane.CueFizzle: Fizzle(ctx, a, n, V.Of(e.Value)); break;
            }
        }

        private static Vector2 Contact(Vector2 body, Vector2 normal) => body - normal.normalized * 0.75f;

        private static void Sparkle(FxContext ctx, Vector2 at, int nominal)
        {
            int n = ctx.Count(nominal);
            for (int i = 0; i < n; i++)
            {
                ref var s = ref ctx.Particles.Spawn(FxLayer.Front, FxShape.Spark, at + ctx.Rng.InCircle() * 0.8f);
                s.Vel = ctx.Rng.OnCircle() * ctx.Rng.Range(1f, 5f); s.Keep = 0.05f;
                s.Life = ctx.Rng.Range(0.3f, 0.6f); s.Size0 = ctx.Rng.Range(0.4f, 0.8f); s.Size1 = 0.05f;
                s.SizeCurve = FxCurve.Bell; s.Spin = ctx.Rng.Range(-3f, 3f);
                s.C0 = Color.white; s.C1 = Pal.A(Pal.Verre, 0f);
            }
        }

        private static void Touch(FxContext ctx, Vector2 body, Vector2 normal)
        {
            var at = Contact(body, normal);
            Sfx.Play("verre_touch", at.x, 0.7f, ctx.Rng.Range(0.95f, 1.1f));
            ref var ring = ref ctx.Rings.Spawn(FxLayer.Front, at, 0.3f, 1.4f, 0.3f, Pal.A(Pal.VerreLight, 0.9f), Pal.A(Pal.Verre, 0f), 0.07f, 0.02f);
            ring.Aspect = 0.35f;
            ref var glint = ref ctx.Particles.Spawn(FxLayer.Front, FxShape.Spark, at);
            glint.Life = 0.2f; glint.Size0 = 0.8f; glint.Size1 = 0.1f; glint.C0 = Color.white; glint.C1 = Pal.A(Pal.VerreLight, 0f);
        }

        private void Crack(FxContext ctx, int id, Vector2 body, Vector2 normal, float severity)
        {
            var at = Contact(body, normal);
            Sfx.Play("verre_crack", at.x, Mathf.Lerp(0.7f, 1f, severity));
            GameBridge.Shake(0.05f);
            var p = PaneFor(id, -1);
            if (p.Cracks.Count < 12) p.Cracks.Add(new Vector3(at.x, at.y, Mathf.Lerp(1.4f, 2.4f, severity)));
            Sparkle(ctx, at, 5);
            ref var ring = ref ctx.Rings.Spawn(FxLayer.Front, at, 0.4f, 2f, 0.25f, Pal.A(Color.white, 0.9f), Pal.A(Pal.VerreLight, 0f), 0.08f, 0.02f);
            ring.Aspect = 0.4f;
        }

        private void Shatter(FxContext ctx, int id, Vector2 body, Vector2 normal, int victim)
        {
            Sfx.Play("verre_shatter", body.x);
            GameBridge.Shake(0.28f);
            ctx.HitPause(3);
            var at = Contact(body, normal);
            var p = PaneFor(id, -1);
            if (p.Cracks.Count < 12) p.Cracks.Add(new Vector3(at.x, at.y, 3f));
            var P = ctx.Particles;
            var colour = GameBridge.PlayerColor(victim);
            var up = normal.sqrMagnitude > 1e-4f ? normal.normalized : Vector2.up;

            ref var flash = ref P.Spawn(FxLayer.Front, FxShape.Soft, body);
            flash.Life = 0.18f; flash.Size0 = 4f; flash.Size1 = 1.5f; flash.SizeCurve = FxCurve.OutCubic;
            flash.C0 = Pal.A(Pal.VerreLight, ctx.Flash(0.85f)); flash.C1 = Pal.A(Pal.Verre, 0f);
            ref var ring = ref ctx.Rings.Spawn(FxLayer.Front, at, 0.4f, 3.4f, 0.4f, Pal.A(Color.white, 1f), Pal.A(Pal.Verre, 0f), 0.16f, 0.02f);
            ring.Aspect = 0.5f;

            // The body bursts into triangles of its own colour...
            int body_n = ctx.Count(14);
            for (int i = 0; i < body_n; i++)
            {
                var dir = V.Rot(up, ctx.Rng.Range(-1.4f, 1.4f));
                ref var s = ref P.Spawn(FxLayer.Front, FxShape.Shard, body + ctx.Rng.InCircle() * 0.5f);
                s.Vel = dir * ctx.Rng.Range(6f, 16f); s.Gravity = 35f; s.Keep = 0.5f;
                s.Life = ctx.Rng.Range(0.55f, 0.9f); s.Size0 = ctx.Rng.Range(0.35f, 0.7f); s.Size1 = 0.15f;
                s.Angle = ctx.Rng.Range(0f, 6.28f); s.Spin = ctx.Rng.Range(-14f, 14f); s.Aspect = ctx.Rng.Range(0.6f, 1.1f);
                s.C0 = colour; s.C1 = Pal.A(colour, 0f); s.AlphaCurve = FxCurve.InCubic;
            }
            // ...and the glass throws clear splinters along the surface.
            int glass = ctx.Count(16);
            var along = new Vector2(up.y, -up.x);
            for (int i = 0; i < glass; i++)
            {
                var dir = (along * ctx.Rng.Sign * ctx.Rng.Range(0.4f, 1f) + up * ctx.Rng.Range(0.2f, 1f)).normalized;
                ref var s = ref P.Spawn(FxLayer.Front, FxShape.Shard, at);
                s.Vel = dir * ctx.Rng.Range(5f, 14f); s.Gravity = 40f;
                s.Life = ctx.Rng.Range(0.45f, 0.8f); s.Size0 = ctx.Rng.Range(0.2f, 0.45f); s.Size1 = 0.08f;
                s.Angle = ctx.Rng.Range(0f, 6.28f); s.Spin = ctx.Rng.Range(-18f, 18f); s.Aspect = 0.5f;
                s.C0 = Pal.A((i & 1) == 0 ? Color.white : Pal.VerreLight, 0.95f); s.C1 = Pal.A(Pal.Verre, 0f);
            }
            Sparkle(ctx, at, 8);
        }

        private void Revert(FxContext ctx, int id, Vector2 anchor)
        {
            Sfx.Play("verre_revert", anchor.x, 0.85f);
            if (!panes.TryGetValue(id, out var p) || p.Platform < 0) return;
            if (recedeCount < receding.Length) receding[recedeCount++] = new Recede { Platform = p.Platform, Age = 0f };
            if (!FxGeometry.Outline(p.Platform, Samples, 0f, poly)) return;
            int n = ctx.Count(14);
            for (int i = 0; i < n; i++)
            {
                var q = poly[(int)(ctx.Rng.Value * (poly.Count - 1))];
                ref var d = ref ctx.Particles.Spawn(FxLayer.Back, FxShape.Soft, q);
                d.Vel = new Vector2(ctx.Rng.Range(-1f, 1f), ctx.Rng.Range(0.2f, 1.5f)); d.Keep = 0.2f;
                d.Life = ctx.Rng.Range(0.4f, 0.7f); d.Size0 = 0.3f; d.Size1 = 0.9f; d.SizeCurve = FxCurve.OutCubic;
                d.C0 = Pal.A(Stone, 0.5f); d.C1 = Pal.A(Stone, 0f);
            }
        }

        private static void Fizzle(FxContext ctx, Vector2 from, Vector2 aim, float reach)
        {
            Sfx.Play("verre_touch", from.x, 0.5f, 0.7f);
            var dir = aim.sqrMagnitude > 1e-4f ? aim.normalized : Vector2.right;
            int n = Mathf.Clamp(Mathf.RoundToInt(reach / 1.2f), 3, 14);
            for (int i = 1; i <= n; i++)
            {
                ref var d = ref ctx.Particles.Spawn(FxLayer.Front, FxShape.Dot, from + dir * (reach * i / n));
                d.Life = 0.18f + 0.025f * i; d.Size0 = 0.18f; d.Size1 = 0.04f;
                d.C0 = Pal.A(Pal.VerreLight, 0.7f); d.C1 = Pal.A(Pal.Verre, 0f);
            }
        }

        /// <summary>Arc length of the outline sample nearest to <paramref name="point"/>.</summary>
        private float NearestParam(int platform, Vector2 point)
        {
            float per = FxGeometry.Perimeter(platform);
            float best = float.MaxValue, at = 0f;
            for (int i = 0; i < Samples; i++)
            {
                float s = per * i / Samples;
                float d = (FxGeometry.Point(platform, s, 0f) - point).sqrMagnitude;
                if (d < best) { best = d; at = s; }
            }
            return at;
        }

        public override void Draw(Effect effect, FxContext ctx)
        {
            var g = (GlassPane)effect;
            var p = PaneFor(g.Id, g.Platform);
            p.Platform = g.Platform;
            float per = FxGeometry.Perimeter(g.Platform);
            if (per <= 0f) return;
            if (p.AnchorParam < 0f) p.AnchorParam = NearestParam(g.Platform, V.Of(g.Anchor));
            float age = V.Of(g.Age);
            float remain = V.Of(g.Remaining);

            poly.Clear();
            for (int i = 0; i < Samples; i++)
            {
                param[i] = per * i / Samples;
                poly.Add(FxGeometry.Point(g.Platform, param[i], 0.04f));
            }
            // Frost front: arc distance from the anchor reached so far (both ways round).
            float reach = per * 0.5f * Ease.OutCubic(age / FrostTime);
            bool flicker = remain < 1f && Mathf.Repeat(ctx.Time * 7f, 1f) < 0.45f;
            DrawVeil(ctx, p.AnchorParam, per, reach, 1f, flicker);

            // Hard-landing cracks stay until the glass turns back.
            for (int i = 0; i < p.Cracks.Count; i++)
            {
                var c = p.Cracks[i];
                ctx.Batch.Quad(FxLayer.Back, FxShape.Crack, new Vector2(c.x, c.y), c.z, i * 2.3f, Pal.A(Color.white, 0.85f));
            }

            // Bodies fast enough to break the glass glitter as they come.
            for (int i = 0; i < g.HotCount; i++)
            {
                var hp = V.Of(g.HotPosition(i));
                var hv = V.Of(g.HotVelocity(i));
                ctx.Batch.Segment(FxLayer.Front, FxShape.Streak, hp - hv * 0.05f, hp, 1.2f, Pal.A(Pal.VerreLight, 0.55f));
                if ((ctx.Rng.Next() & 1) == 0)
                {
                    ref var s = ref ctx.Particles.Spawn(FxLayer.Front, FxShape.Spark, hp + ctx.Rng.InCircle() * 0.6f);
                    s.Vel = -hv * 0.05f; s.Life = 0.3f; s.Size0 = 0.5f; s.Size1 = 0.05f; s.SizeCurve = FxCurve.Bell;
                    s.C0 = (ctx.Rng.Next() & 1) == 0 ? Color.white : Pal.Verre; s.C1 = Pal.A(Pal.VerreLight, 0f);
                }
            }
        }

        /// <summary>The glass: a translucent fill revealed up to <paramref name="reach"/>, sliding glints, crystal edge.</summary>
        private void DrawVeil(FxContext ctx, float anchorParam, float per, float reach, float shrink, bool flicker)
        {
            var b = ctx.Batch;
            int n = poly.Count;
            if (n < 3) return;
            Vector2 centre = Vector2.zero;
            for (int i = 0; i < n; i++) centre += poly[i];
            centre /= n;
            if (shrink < 1f)
                for (int i = 0; i < n; i++) poly[i] = Vector2.Lerp(centre, poly[i], shrink);

            float edgeA = flicker ? 0.45f : 1f;
            for (int i = 0; i < n; i++)
            {
                int j = (i + 1) % n;
                float ai = Frost(anchorParam, per, reach, param[i]);
                float aj = Frost(anchorParam, per, reach, param[j]);
                if (ai <= 0f && aj <= 0f) continue;
                b.Tri(FxLayer.Front, centre, poly[i], poly[j], Pal.A(Pal.Verre, 0.22f * Mathf.Min(ai, aj)), Pal.A(Pal.VerreLight, 0.42f * ai), Pal.A(Pal.VerreLight, 0.42f * aj));
                b.Line(FxLayer.Front, poly[i], poly[j], 0.1f, Pal.A(Pal.VerreLight, 0.95f * Mathf.Min(ai, aj) * edgeA));
                // The frost front itself: a bright crystalline rim where the glass is still spreading.
                if (ai > 0f && ai < 1f) b.Quad(FxLayer.Front, FxShape.Spark, poly[i], 0.9f, ctx.Time * 4f + i, Pal.A(Color.white, 0.9f));
            }
            if (reach < per * 0.5f - 0.01f) return;

            // Two diagonal reflections that slide slowly across the pane.
            float width = 0f;
            for (int i = 0; i < n; i++) width = Mathf.Max(width, Mathf.Abs(poly[i].x - centre.x));
            var dir = new Vector2(0.5f, 0.866f);
            var across = new Vector2(dir.y, -dir.x);
            for (int k = 0; k < 2; k++)
            {
                float slide = Mathf.Repeat(ctx.Time * 0.35f + k * 0.37f, 1f) * 2f - 1f;
                var o = centre + across * (slide * (width + 1f));
                if (FxDraw.ClipLine(poly, o, dir, out var a, out var c))
                {
                    float glintA = (flicker ? 0.15f : 0.45f) * (1f - Mathf.Abs(slide));
                    b.Line(FxLayer.Front, a, c, k == 0 ? 0.35f : 0.14f, Pal.A(Color.white, glintA));
                }
            }
            // Twinkles on the crystal edge.
            for (int k = 0; k < 3; k++)
            {
                int i = (int)(Mathf.Repeat(ctx.Time * 0.9f + k * 0.33f, 1f) * n) % n;
                float tw = Ease.Bell(Mathf.Repeat(ctx.Time * 2.7f + k * 0.4f, 1f));
                b.Quad(FxLayer.Front, FxShape.Spark, poly[i], 0.9f * tw, 0.3f, Pal.A(Color.white, 0.9f * tw * edgeA));
            }
        }

        private static float Frost(float anchor, float per, float reach, float s)
        {
            float d = Mathf.Abs(Mathf.Repeat(s - anchor + per * 0.5f, per) - per * 0.5f);
            return Mathf.Clamp01((reach - d) / 0.6f + 0.001f);
        }

        public override void Update(FxContext ctx)
        {
            for (int i = 0; i < recedeCount;)
            {
                ref var r = ref receding[i];
                r.Age += ctx.Dt;
                if (r.Age >= RecedeTime || !FxGeometry.Exists(r.Platform))
                {
                    receding[i] = receding[--recedeCount];
                    continue;
                }
                float per = FxGeometry.Perimeter(r.Platform);
                poly.Clear();
                for (int k = 0; k < Samples; k++) { param[k] = per * k / Samples; poly.Add(FxGeometry.Point(r.Platform, param[k], 0.04f)); }
                // The veil withdraws from the edge toward the centre.
                DrawVeil(ctx, 0f, per, per, 1f - Ease.InCubic(r.Age / RecedeTime), false);
                i++;
            }
        }

        public override void OnGone(int effectId, FxContext ctx) { panes.Remove(effectId); }

        public override void Clear() { panes.Clear(); recedeCount = 0; }
    }
}
