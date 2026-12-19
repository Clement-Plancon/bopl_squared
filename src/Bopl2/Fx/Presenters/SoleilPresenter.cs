using Bopl2.Audio;
using Bopl2.Bridge;
using Bopl2.Sim;
using Bopl2.Sim.Powers;
using UnityEngine;

namespace Bopl2.Fx.Presenters
{
    /// <summary>
    /// Soleil!: a closed eye appears at the top of the screen and opens a little more at each chime ("one... two...
    /// three..."); then it opens wide in the caster's colour and a golden chalk circle is drawn under every body: step
    /// out of yours before the eye closes and you are caught.
    /// </summary>
    internal sealed class SoleilPresenter : Presenter
    {
        public override PowerKind Kind => PowerKind.Soleil;

        private const int Max = Tuning.Soleil.MaxWatched;
        private static readonly float Tolerance = Tuning.Soleil.Tolerance.ToFloat();

        // The one eye on screen (Soleil allows a single live eye at a time).
        private int eyeId = -1;
        private Color iris = Pal.Soleil;
        private float open, irisX, irisY, closing = -1f, closingFrom, blink;
        private Vector2 lastEye;
        private int lastWatched;
        private readonly Vector2[] lastCircles = new Vector2[Max];
        private readonly float[] lastRadii = new float[Max];
        private readonly bool[] lastAlive = new bool[Max];
        private readonly float[] warn = new float[Max];
        private const int Beams = 8;
        private const float BeamLife = 0.32f;
        private readonly Vector2[] beamTo = new Vector2[Beams];
        private readonly float[] beamAge = { 9f, 9f, 9f, 9f, 9f, 9f, 9f, 9f };
        private int beamNext;

        private static Vector2 EyeCentre(out float width)
        {
            var cam = Camera.main;
            if (cam == null) { width = 6f; return new Vector2(0f, 14f); }
            float h = cam.orthographic ? cam.orthographicSize * 2f : 30f;
            width = Mathf.Clamp(h * 0.15f, 3.5f, 10f);
            var p = cam.ViewportToWorldPoint(new Vector3(0.5f, 0.86f, 0f));
            return new Vector2(p.x, p.y);
        }

        public override void OnCue(in FxEvent e, FxContext ctx)
        {
            switch (e.Cue)
            {
                case SoleilEye.CueChime: Chime(ctx, Mathf.RoundToInt(V.Of(e.Value))); break;
                case SoleilEye.CueOpen: Open(ctx); break;
                case SoleilEye.CueCaught: Caught(ctx, V.Of(e.A)); break;
                case SoleilEye.CueClose: Close(ctx); break;
                case SoleilEye.CueFizzle: Fizzle(ctx, V.Of(e.A)); break;
                case SoleilEye.CueCircle:
                    if (open > 0.5f) // a body that appeared during the gaze
                    {
                        Sfx.Play("soleil_chime", V.Of(e.A).x, 0.35f, 2f);
                    }
                    break;
            }
        }

        private void Chime(FxContext ctx, int n)
        {
            float pitch = n <= 1 ? 1f : n == 2 ? 1.26f : 1.5f;
            var eye = EyeCentre(out float w);
            Sfx.Play("soleil_chime", eye.x, 1f, pitch);
            ref var ring = ref ctx.Rings.Spawn(FxLayer.Front, eye, w * 0.35f, w * (0.62f + 0.08f * n), 0.5f,
                Pal.A(Pal.SoleilLight, 0.8f), Pal.A(Pal.Soleil, 0f), 0.1f, 0.02f);
            ring.Aspect = 0.55f;
            blink = 1f;
        }

        private void Open(FxContext ctx)
        {
            var eye = EyeCentre(out float w);
            Sfx.Play("soleil_open", eye.x);
            ref var flare = ref ctx.Particles.Spawn(FxLayer.Front, FxShape.Soft, eye);
            flare.Life = 0.45f; flare.Size0 = w * 1.2f; flare.Size1 = w * 2.2f; flare.SizeCurve = FxCurve.OutCubic;
            flare.C0 = Pal.A(Pal.SoleilLight, ctx.Flash(0.6f)); flare.C1 = Pal.A(Pal.Soleil, 0f);
            ref var ring = ref ctx.Rings.Spawn(FxLayer.Front, eye, w * 0.5f, w * 1.3f, 0.55f, Pal.A(Pal.Soleil, 0.9f), Pal.A(Pal.SoleilDeep, 0f), 0.16f, 0.03f);
            ring.Aspect = 0.6f;
        }

        private void Caught(FxContext ctx, Vector2 body)
        {
            Sfx.Play("soleil_caught", body.x);
            GameBridge.Shake(0.14f);
            var eye = EyeCentre(out float w);
            var P = ctx.Particles;
            // A beam from the eye to the body, thick then thinning out (drawn in Update).
            beamTo[beamNext] = body; beamAge[beamNext] = 0f; beamNext = (beamNext + 1) % Beams;
            ref var flash = ref P.Spawn(FxLayer.Front, FxShape.Soft, body);
            flash.Life = 0.16f; flash.Size0 = 3.4f; flash.Size1 = 1f; flash.SizeCurve = FxCurve.OutCubic;
            flash.C0 = Pal.A(Color.white, ctx.Flash(0.9f)); flash.C1 = Pal.A(Pal.SoleilLight, 0f);
            // The shutter: a ring that snaps shut on the body.
            ref var shutter = ref ctx.Rings.Spawn(FxLayer.Front, body, 2.2f, 0.2f, 0.16f, Pal.A(Pal.Ink, 0.85f), Pal.A(Pal.Ink, 0.2f), 0.3f, 0.12f);
            shutter.RadiusCurve = FxCurve.InCubic;
            ref var halo = ref ctx.Rings.Spawn(FxLayer.Front, body, 0.6f, 2.8f, 0.4f, Pal.A(Pal.Soleil, 1f), Pal.A(Pal.SoleilDeep, 0f), 0.14f, 0.02f);
            halo.Delay = 0.12f;
            int rays = ctx.Count(8);
            for (int i = 0; i < rays; i++)
            {
                float ang = i * Mathf.PI * 2f / rays + ctx.Rng.Range(-0.1f, 0.1f);
                var dir = new Vector2(Mathf.Cos(ang), Mathf.Sin(ang));
                ref var r = ref P.Spawn(FxLayer.Front, FxShape.Streak, body + dir * 0.5f);
                r.Vel = dir * 14f; r.Keep = 0.01f; r.Life = 0.3f; r.AlignToVelocity = true; r.Aspect = 2.5f; r.Stretch = 0.03f;
                r.Size0 = 0.35f; r.Size1 = 0.1f; r.C0 = Pal.SoleilLight; r.C1 = Pal.A(Pal.Soleil, 0f);
            }
            blink = 1f;
        }

        private void Close(FxContext ctx)
        {
            var eye = EyeCentre(out _);
            Sfx.Play("soleil_close", eye.x);
            closing = 0f;
            closingFrom = open;
            // The chalk circles crumble into dust.
            for (int i = 0; i < lastWatched; i++)
            {
                if (!lastAlive[i]) continue;
                int n = ctx.Count(10);
                for (int k = 0; k < n; k++)
                {
                    var dir = ctx.Rng.OnCircle();
                    ref var d = ref ctx.Particles.Spawn(FxLayer.Back, FxShape.Dot, lastCircles[i] + dir * lastRadii[i]);
                    d.Vel = dir * ctx.Rng.Range(0.3f, 1.2f) + Vector2.down * 0.5f; d.Gravity = 3f;
                    d.Life = ctx.Rng.Range(0.4f, 0.8f); d.Size0 = ctx.Rng.Range(0.07f, 0.13f); d.Size1 = 0.02f;
                    d.C0 = Pal.A(Pal.SoleilLight, 0.85f); d.C1 = Pal.A(Pal.Soleil, 0f);
                }
            }
        }

        private static void Fizzle(FxContext ctx, Vector2 at)
        {
            Sfx.Play("soleil_fizzle", at.x, 0.8f);
            ref var lid = ref ctx.Particles.Spawn(FxLayer.Front, FxShape.AlmondLine, at + Vector2.up * 2.2f);
            lid.Life = 0.5f; lid.Size0 = 1.6f; lid.Size1 = 1.1f; lid.Aspect = 2.2f; lid.SizeCurve = FxCurve.OutCubic;
            lid.C0 = Pal.A(Pal.IvoryDeep, 0.7f); lid.C1 = Pal.A(Pal.IvoryDeep, 0f);
        }

        public override void Update(FxContext ctx)
        {
            blink = Mathf.Max(0f, blink - ctx.Dt * 4f);
            DrawBeams(ctx);
            if (closing < 0f) return;
            // The lid falls after the eye's effect has ended.
            closing += ctx.Dt;
            float t = closing / 0.35f;
            if (t >= 1f) { closing = -1f; open = 0f; eyeId = -1; return; }
            float o = closingFrom * (1f - Ease.InCubic(t));
            var eye = EyeCentre(out float w);
            DrawEye(ctx, eye, w, o, 0, false, 1f - t);
        }

        private void DrawBeams(FxContext ctx)
        {
            Vector2 eye = default;
            float w = 0f;
            bool have = false;
            for (int i = 0; i < Beams; i++)
            {
                if (beamAge[i] >= BeamLife) continue;
                if (ctx.HitPauseFrames == 0) beamAge[i] += ctx.Dt;
                if (!have) { eye = EyeCentre(out w); have = true; }
                float t = Mathf.Clamp01(beamAge[i] / BeamLife);
                float width = Mathf.Lerp(w * 0.12f, 0.02f, Ease.OutCubic(t));
                var a = Pal.A(Pal.SoleilLight, 0.95f * (1f - Ease.InCubic(t)));
                ctx.Batch.Line(FxLayer.Front, eye, beamTo[i], width * 2.2f, Pal.A(Pal.Soleil, a.a * 0.35f));
                ctx.Batch.Line(FxLayer.Front, eye, beamTo[i], width, a);
            }
        }

        public override void Draw(Effect effect, FxContext ctx)
        {
            var e = (SoleilEye)effect;
            if (e.Id != eyeId)
            {
                eyeId = e.Id;
                iris = GameBridge.PlayerColor(e.OwnerId);
                open = 0f; irisX = 0f; irisY = 0f; closing = -1f;
                for (int i = 0; i < Max; i++) warn[i] = 0f;
            }
            var eye = EyeCentre(out float w);
            lastEye = eye;
            float pt = V.Of(e.PhaseProgress);
            var b = ctx.Batch;
            float appear = Ease.OutBack(V.Of(e.Age) / 0.3f);

            if (e.Phase == SoleilPhase.Count)
            {
                int chimes = Mathf.Clamp(1 + Mathf.FloorToInt(pt * 3f), 1, 3);
                float target = 0.06f + 0.07f * chimes;
                open = Ease.Damp(open, target, 14f, ctx.Dt);
                DrawEye(ctx, eye, w * appear, open, chimes, false, 1f);
                return;
            }

            // Gaze: wide open (OutBack), watching whoever is closest to leaving their circle.
            float gt = V.Of(e.PhaseTime);
            open = Mathf.Max(open, 0f);
            float o = Mathf.Lerp(0.2f, 1f, Ease.OutBack(gt / 0.22f, 2.4f));
            open = o;
            float worst = -1f;
            Vector2 look = Vector2.zero;
            int n = Mathf.Min(e.WatchedCount, Max);
            float draw = Ease.OutCubic(gt / 0.3f);
            for (int i = 0; i < n; i++)
            {
                lastAlive[i] = false;
                if (e.IsCaught(i)) continue;
                var c = V.Of(e.Circle(i));
                int handle = e.WatchedHandle(i);
                bool live = FxSlimes.Position(handle, out var body);
                if (!live) body = V.Of(e.Body(i));
                float r = FxSlimes.Radius(handle, 0.76f);
                float R = r + Tolerance;
                float drift = (body - c).magnitude / Tolerance;
                warn[i] = Ease.Damp(warn[i], Mathf.Clamp01((drift - 0.35f) / 0.65f), 18f, ctx.Dt);
                if (live && drift > worst) { worst = drift; look = body; }
                lastCircles[i] = c; lastRadii[i] = R; lastAlive[i] = true;
                DrawCircle(ctx, c, R, draw, warn[i], i);
            }
            lastWatched = n;
            if (worst >= 0f)
            {
                var d = look - eye;
                var dir = d.sqrMagnitude > 1e-4f ? d.normalized : Vector2.down;
                irisX = Ease.Damp(irisX, dir.x, 6f, ctx.Dt);
                irisY = Ease.Damp(irisY, dir.y, 6f, ctx.Dt);
            }
            DrawEye(ctx, eye, w, o, 3, true, 1f);
            Sfx.Loop(LoopKey(e.Id), "soleil_gaze", eye.x, 0.7f, 1f);
        }

        private static void DrawCircle(FxContext ctx, Vector2 c, float R, float draw, float warn, int i)
        {
            var b = ctx.Batch;
            float flicker = warn > 0.01f ? 0.5f + 0.5f * Mathf.Sin(ctx.Time * (14f + 16f * warn)) : 1f;
            var col = Color.Lerp(Pal.Soleil, Pal.CueRed, warn * 0.85f);
            float a0 = Mathf.PI * 0.5f + i * 0.7f;
            float sweep = Mathf.PI * 2f * draw;
            // Chalk texture fades in under the precise stroke that is drawn around the circle.
            b.Quad(FxLayer.Front, FxShape.Chalk, c, R / 0.43f, i * 1.3f, Pal.A(Pal.SoleilLight, 0.55f * draw));
            FxDraw.Arc(b, FxLayer.Front, c, R, a0, a0 + sweep, 0.075f + 0.04f * warn, Pal.A(col, Mathf.Lerp(0.95f, 0.6f + 0.4f * flicker, warn)), 36);
            if (draw < 1f)
            {
                // The chalk's tip.
                var tip = c + new Vector2(Mathf.Cos(a0 + sweep), Mathf.Sin(a0 + sweep)) * R;
                b.Quad(FxLayer.Front, FxShape.Soft, tip, 0.55f, 0f, Pal.A(Pal.SoleilLight, 0.9f));
                if ((ctx.Rng.Next() & 3) == 0)
                {
                    ref var dust = ref ctx.Particles.Spawn(FxLayer.Back, FxShape.Dot, tip);
                    dust.Vel = new Vector2(ctx.Rng.Range(-0.6f, 0.6f), ctx.Rng.Range(-1f, 0.2f)); dust.Gravity = 2f;
                    dust.Life = 0.4f; dust.Size0 = 0.08f; dust.Size1 = 0.02f;
                    dust.C0 = Pal.SoleilLight; dust.C1 = Pal.A(Pal.Soleil, 0f);
                }
            }
        }

        /// <summary>The almond eye: lid outline, white, iris in the caster's colour, pupil, sun rays as lashes.</summary>
        private void DrawEye(FxContext ctx, Vector2 c, float w, float openness, int rays, bool gazing, float alpha)
        {
            var b = ctx.Batch;
            float h = Mathf.Max(0.04f, openness);
            // Shadow and white.
            b.Quad(FxLayer.Front, FxShape.Soft, c, new Vector2(w * 1.5f, w * 0.9f * Mathf.Max(0.35f, h)), 0f, Pal.A(Pal.SoleilDeep, 0.25f * alpha));
            if (h > 0.08f)
            {
                b.Quad(FxLayer.Front, FxShape.Almond, c, new Vector2(w, w * h), 0f, Pal.A(Pal.Ivory, 0.95f * alpha));
                // Iris and pupil, clamped inside the opening.
                float ir = w * 0.2f * Mathf.Clamp01(h * 1.6f);
                var off = new Vector2(irisX * w * 0.22f, irisY * w * 0.12f * h);
                b.Quad(FxLayer.Front, FxShape.Dot, c + off, ir * 2f / 0.92f, 0f, Pal.A(iris, alpha));
                b.Quad(FxLayer.Front, FxShape.Ring, c + off, ir * 2f / 0.86f * 1.0f, 0f, Pal.A(Pal.Ink, 0.6f * alpha));
                b.Quad(FxLayer.Front, FxShape.Dot, c + off, ir * 0.95f / 0.92f, 0f, Pal.A(Pal.Ink, alpha));
                b.Quad(FxLayer.Front, FxShape.Dot, c + off + new Vector2(-ir * 0.35f, ir * 0.35f), ir * 0.45f, 0f, Pal.A(Color.white, 0.9f * alpha));
            }
            b.Quad(FxLayer.Front, FxShape.AlmondLine, c, new Vector2(w, w * h), 0f, Pal.A(Pal.Ink, 0.9f * alpha));
            if (h <= 0.08f)
                b.Line(FxLayer.Front, c + new Vector2(-w * 0.48f, 0f), c + new Vector2(w * 0.48f, 0f), w * 0.035f, Pal.A(Pal.Ink, 0.9f * alpha));

            // Rays: one more per chime while counting; a slowly turning crown while gazing.
            int count = gazing ? 9 : rays;
            float baseR = w * 0.5f * Mathf.Max(0.35f, h) + w * 0.08f;
            for (int k = 0; k < count; k++)
            {
                float ang;
                if (gazing) ang = Mathf.PI * 0.5f + (k - (count - 1) * 0.5f) * 0.32f + Mathf.Sin(ctx.Time * 1.3f) * 0.04f;
                else ang = Mathf.PI * 0.5f + (k - (count - 1) * 0.5f) * 0.45f;
                var dir = new Vector2(Mathf.Cos(ang), Mathf.Sin(ang) * 0.85f).normalized;
                float len = w * (gazing ? 0.16f + 0.04f * Mathf.Sin(ctx.Time * 6f + k) : 0.14f) * (1f + 0.4f * blink);
                var p0 = c + dir * baseR;
                b.Line(FxLayer.Front, p0, p0 + dir * len, w * 0.045f, Pal.A(Pal.Soleil, alpha));
                b.Quad(FxLayer.Front, FxShape.Dot, p0 + dir * len, w * 0.05f, 0f, Pal.A(Pal.SoleilLight, alpha));
            }
            if (blink > 0f)
                b.Quad(FxLayer.Front, FxShape.RingSoft, c, new Vector2(w * 1.3f, w * 0.75f), 0f, Pal.A(Pal.SoleilLight, 0.35f * blink * alpha));
        }

        public override void OnGone(int effectId, FxContext ctx)
        {
            StopLoop(effectId, 0.3f);
            // If the eye vanished without closing (round reset, cancelled), let the lid fall anyway.
            if (effectId == eyeId && closing < 0f && open > 0f) { closing = 0f; closingFrom = open; }
        }

        public override void Clear()
        {
            eyeId = -1; open = 0f; closing = -1f; lastWatched = 0; blink = 0f;
            for (int i = 0; i < Beams; i++) beamAge[i] = 9f;
        }
    }
}
