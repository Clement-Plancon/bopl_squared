using System.Collections.Generic;
using Bopl2.Bridge;
using Bopl2.Sim;
using BoplFixedMath;
using UnityEngine;

namespace Bopl2.Fx
{
    /// <summary>Colour helpers and the Bopl² palettes (docs/design/02_art_and_audio.md).</summary>
    internal static class Pal
    {
        public static Color Hex(uint rgb, float a = 1f)
            => new Color(((rgb >> 16) & 255) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f, a);

        public static Color A(Color c, float a) { c.a = a; return c; }
        public static Color Mul(Color c, float a) { c.a *= a; return c; }

        public static readonly Color Ink = Hex(0x1d1b2c);

        public static readonly Color ContourLight = Hex(0xb8f5cf), Contour = Hex(0x3fcf86), ContourDeep = Hex(0x1b7a52), Foam = Hex(0xf4fff8);
        public static readonly Color FatumLight = Hex(0xe4dcff), Fatum = Hex(0x9b82ff), FatumDeep = Hex(0x4b33b5), Bronze = Hex(0xd9a441);
        public static readonly Color SoleilLight = Hex(0xfff1c2), Soleil = Hex(0xffc83d), SoleilDeep = Hex(0xe07a1f);
        public static readonly Color Ivory = Hex(0xfffaf0), IvoryMid = Hex(0xefe6d2), IvoryDeep = Hex(0xb9ab8c), CueRed = Hex(0xe8434f), Chalk = Hex(0x4f9fe0);
        public static readonly Color VerreLight = Hex(0xe6fbff), Verre = Hex(0x8fe3f5), VerreDeep = Hex(0x2f9fc2);
    }

    internal static class V
    {
        public static Vector2 Of(FV2 v) => new Vector2(v.X.ToFloat(), v.Y.ToFloat());
        public static float Of(F v) => v.ToFloat();
        public static Vector2 Rot(Vector2 v, float a) { float c = Mathf.Cos(a), s = Mathf.Sin(a); return new Vector2(c * v.x - s * v.y, s * v.x + c * v.y); }
        public static Vector2 Perp(Vector2 v) => new Vector2(-v.y, v.x);
        public static float Angle(Vector2 v) => Mathf.Atan2(v.y, v.x);
    }

    /// <summary>Stroke primitives built on <see cref="FxBatch"/> (all allocation-free).</summary>
    internal static class FxDraw
    {
        /// <summary>Polyline with round joins.</summary>
        public static void Polyline(FxBatch b, FxLayer layer, List<Vector2> pts, float width, Color color, bool closed = false, bool joins = true)
        {
            int n = pts.Count;
            if (n < 2) return;
            int segs = closed ? n : n - 1;
            for (int i = 0; i < segs; i++) b.Line(layer, pts[i], pts[(i + 1) % n], width, color);
            if (!joins) return;
            for (int i = closed ? 0 : 1; i < (closed ? n : n - 1); i++) b.Quad(layer, FxShape.Dot, pts[i], width * 1.04f, 0f, color);
        }

        /// <summary>Arc from <paramref name="a0"/> to <paramref name="a1"/> (radians, counter-clockwise).</summary>
        public static void Arc(FxBatch b, FxLayer layer, Vector2 c, float radius, float a0, float a1, float width, Color color, int segments = 32)
        {
            if (radius <= 0f || a1 <= a0) return;
            int n = Mathf.Max(2, Mathf.CeilToInt(segments * (a1 - a0) / (Mathf.PI * 2f)));
            Vector2 prev = c + new Vector2(Mathf.Cos(a0), Mathf.Sin(a0)) * radius;
            for (int i = 1; i <= n; i++)
            {
                float a = Mathf.Lerp(a0, a1, i / (float)n);
                var p = c + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * radius;
                b.Line(layer, prev, p, width, color);
                if (i < n) b.Quad(layer, FxShape.Dot, p, width * 1.04f, 0f, color);
                prev = p;
            }
        }

        /// <summary>Full ring of an exact stroke width.</summary>
        public static void Circle(FxBatch b, FxLayer layer, Vector2 c, float radius, float width, Color color, int segments = 40)
            => Arc(b, layer, c, radius, 0f, Mathf.PI * 2f + 0.001f, width, color, segments);

        /// <summary>Dashed polyline; <paramref name="phase"/> scrolls the dashes (marching ants).</summary>
        public static void Dashed(FxBatch b, FxLayer layer, List<Vector2> pts, float dash, float gap, float phase, float width, Color color)
        {
            float period = dash + gap;
            float s = -Mathf.Repeat(phase, period);
            for (int i = 0; i + 1 < pts.Count; i++)
            {
                var a = pts[i];
                var d = pts[i + 1] - a;
                float len = d.magnitude;
                if (len < 1e-4f) continue;
                var dir = d / len;
                float t = s;
                while (t < len)
                {
                    float t0 = Mathf.Max(t, 0f), t1 = Mathf.Min(t + dash, len);
                    if (t1 > t0) b.Quad(layer, FxShape.Dot, a + dir * ((t0 + t1) * 0.5f), new Vector2(Mathf.Max(width, t1 - t0), width), V.Angle(dir), color);
                    t += period;
                }
                s = t - len - period;
                if (s < -period) s = -period;
            }
        }

        /// <summary>A filled convex polygon (triangle fan around its centroid), each vertex coloured by <paramref name="colorAt"/>.</summary>
        public static void FillConvex(FxBatch b, FxLayer layer, List<Vector2> pts, System.Func<Vector2, Color> colorAt, Color centre)
        {
            int n = pts.Count;
            if (n < 3) return;
            Vector2 c = Vector2.zero;
            for (int i = 0; i < n; i++) c += pts[i];
            c /= n;
            for (int i = 0; i < n; i++)
            {
                var p = pts[i];
                var q = pts[(i + 1) % n];
                b.Tri(layer, c, p, q, centre, colorAt(p), colorAt(q));
            }
        }

        /// <summary>Clips the infinite line through <paramref name="p"/> along <paramref name="dir"/> to a convex polygon.</summary>
        public static bool ClipLine(List<Vector2> poly, Vector2 p, Vector2 dir, out Vector2 a, out Vector2 b)
        {
            float tMin = float.NegativeInfinity, tMax = float.PositiveInfinity;
            int n = poly.Count;
            a = b = p;
            if (n < 3) return false;
            // Orientation of the polygon (sign of its area) so that "inside" is well defined.
            float area = 0f;
            for (int i = 0; i < n; i++) { var u = poly[i]; var w = poly[(i + 1) % n]; area += u.x * w.y - w.x * u.y; }
            float sign = area >= 0f ? 1f : -1f;
            for (int i = 0; i < n; i++)
            {
                var e0 = poly[i];
                var e = poly[(i + 1) % n] - e0;
                var nrm = new Vector2(e.y, -e.x) * sign; // outward normal
                float denom = Vector2.Dot(nrm, dir);
                float num = Vector2.Dot(nrm, e0 - p);
                if (Mathf.Abs(denom) < 1e-6f) { if (num < 0f) return false; continue; }
                float t = num / denom;
                if (denom > 0f) tMax = Mathf.Min(tMax, t); else tMin = Mathf.Max(tMin, t);
                if (tMin > tMax) return false;
            }
            if (float.IsInfinity(tMin) || float.IsInfinity(tMax)) return false;
            a = p + dir * tMin;
            b = p + dir * tMax;
            return true;
        }
    }

    /// <summary>
    /// Read-only platform geometry for the presentation layer. It looks platforms up through its own per-frame
    /// table, never through the simulation's bridge, so drawing can never influence what the simulation reads.
    /// </summary>
    internal static class FxGeometry
    {
        private static readonly Dictionary<int, StickyRoundedRectangle> table = new Dictionary<int, StickyRoundedRectangle>();
        private static int tableFrame = -1;

        private static StickyRoundedRectangle Platform(int handle)
        {
            if (Time.frameCount != tableFrame || !table.TryGetValue(handle, out var p) || p == null || p.IsDestroyed)
            {
                if (Time.frameCount == tableFrame && !table.ContainsKey(handle)) return null;
                tableFrame = Time.frameCount;
                table.Clear();
                try
                {
                    var ups = Updater.updatables;
                    for (int i = 0; ups != null && i < ups.Count; i++)
                        if (ups[i] is StickyRoundedRectangle srr && !srr.IsDestroyed) table[srr.HierarchyNumber] = srr;
                }
                catch { }
                table.TryGetValue(handle, out p);
            }
            return p;
        }

        public static bool Exists(int handle) => Platform(handle) != null;

        public static float Perimeter(int handle)
        {
            var p = Platform(handle);
            if (p == null) return 0f;
            try { return (float)p.Circumference(); } catch { return 0f; }
        }

        /// <summary>
        /// The game measures a point of the outline as a fraction of the loop in [0, 1); presenters, like the
        /// simulation, speak in arc length. Same conversion as <c>SurfaceCoord</c>, in floats (presentation only).
        /// </summary>
        private static float Fraction(StickyRoundedRectangle p, float arc)
        {
            float per = (float)p.Circumference();
            if (!(per > 0f)) return 0f;
            float f = Mathf.Repeat(arc, per) / per;
            return f >= 1f ? 0f : f;
        }

        public static Vector2 Point(int handle, float param, float lift)
        {
            var p = Platform(handle);
            if (p == null) return Vector2.zero;
            try
            {
                var v = p.PositionFromLocalPlayerPos((Fix)Fraction(p, param), Fix.Zero);
                var basePt = new Vector2((float)v.x, (float)v.y);
                if (lift == 0f) return basePt;
                return basePt + Normal(handle, param) * lift;
            }
            catch { return Vector2.zero; }
        }

        /// <summary>Outward normal at an arc length (from the local tangent).</summary>
        public static Vector2 Normal(int handle, float param)
        {
            var p = Platform(handle);
            if (p == null) return Vector2.up;
            try
            {
                var a = p.PositionFromLocalPlayerPos((Fix)Fraction(p, param - 0.05f), Fix.Zero);
                var b = p.PositionFromLocalPlayerPos((Fix)Fraction(p, param + 0.05f), Fix.Zero);
                var t = new Vector2((float)(b.x - a.x), (float)(b.y - a.y));
                if (t.sqrMagnitude < 1e-8f) return Vector2.up;
                t.Normalize();
                // The outline runs counter-clockwise or clockwise depending on the platform; pick the normal that
                // points away from the platform's centre.
                var n = new Vector2(t.y, -t.x);
                var centre = Centre(handle);
                var at = new Vector2((float)a.x, (float)a.y);
                return Vector2.Dot(n, at - centre) >= 0f ? n : -n;
            }
            catch { return Vector2.up; }
        }

        public static Vector2 Centre(int handle)
        {
            var p = Platform(handle);
            if (p == null) return Vector2.zero;
            try { var pos = p.transform.position; return new Vector2(pos.x, pos.y); } catch { return Vector2.zero; }
        }

        /// <summary>Samples the outline (lifted along the normal) into <paramref name="into"/>.</summary>
        public static bool Outline(int handle, int samples, float lift, List<Vector2> into)
        {
            into.Clear();
            float per = Perimeter(handle);
            if (per <= 0f) return false;
            for (int i = 0; i < samples; i++) into.Add(Point(handle, per * i / samples, lift));
            return true;
        }
    }

    /// <summary>Live positions of slime bodies for drawing (read from the game, never from the simulation cache).</summary>
    internal static class FxSlimes
    {
        // Drawing only: a per-frame table built from the game's update list, never a simulation cache.
        private static readonly Dictionary<int, SlimeController> table = new Dictionary<int, SlimeController>();
        private static int tableFrame = -1;

        private static SlimeController Slime(int handle)
        {
            if (Time.frameCount != tableFrame)
            {
                tableFrame = Time.frameCount;
                table.Clear();
                try
                {
                    var ups = Updater.updatables;
                    for (int i = 0; ups != null && i < ups.Count; i++)
                        if (ups[i] is SlimeController s && GameBridge.IsPresent(s)) table[s.HierarchyNumber] = s;
                }
                catch { }
            }
            return table.TryGetValue(handle, out var r) && r != null && !r.IsDestroyed ? r : null;
        }

        /// <summary>Where a present slime body is drawn (its form's position while in an ability).</summary>
        public static bool Position(int handle, out Vector2 pos)
        {
            pos = default;
            try
            {
                var s = Slime(handle);
                if (s == null) return false;
                var p = GameBridge.PresentPosition(s);
                pos = new Vector2((float)p.x, (float)p.y);
                return true;
            }
            catch { return false; }
        }

        /// <summary>Collision radius of a live slime (world units), or <paramref name="fallback"/>.</summary>
        public static float Radius(int handle, float fallback)
        {
            try
            {
                var s = Slime(handle);
                if (s == null || s.playerPhysics == null) return fallback;
                return (float)s.playerPhysics.radius;
            }
            catch { return fallback; }
        }
    }

    /// <summary>One presenter-owned stroke animation: an exact ring that can outlive the effect that spawned it.</summary>
    internal struct RingAnim
    {
        public Vector2 Centre;
        public float R0, R1, W0, W1;
        public Color C0, C1;
        public float Age, Life, Delay;
        public FxCurve RadiusCurve, AlphaCurve;
        public FxLayer Layer;
        /// <summary>Squash along the vertical axis (1 = round).</summary>
        public float Aspect;
        /// <summary>0 = full ring; otherwise drawn as a dashed ring with this many dashes.</summary>
        public int Dashes;
        public float Spin;
    }

    /// <summary>Fixed pool of <see cref="RingAnim"/>, advanced and drawn by the director (frozen during hit-pause).</summary>
    internal sealed class FxRings
    {
        public const int Capacity = 96;
        private readonly RingAnim[] items = new RingAnim[Capacity];
        private int count;

        public ref RingAnim Spawn(FxLayer layer, Vector2 centre, float r0, float r1, float life, Color c0, Color c1, float w0 = 0.08f, float w1 = 0.03f)
        {
            int i = count < Capacity ? count++ : 0;
            ref var a = ref items[i];
            a = default;
            a.Layer = layer; a.Centre = centre; a.R0 = r0; a.R1 = r1; a.Life = Mathf.Max(0.01f, life);
            a.C0 = c0; a.C1 = c1; a.W0 = w0; a.W1 = w1; a.Aspect = 1f;
            a.RadiusCurve = FxCurve.OutCubic; a.AlphaCurve = FxCurve.Linear;
            return ref a;
        }

        public void Update(float dt)
        {
            int w = 0;
            for (int i = 0; i < count; i++)
            {
                ref var a = ref items[i];
                a.Age += dt;
                if (a.Age >= a.Delay + a.Life) continue;
                if (w != i) items[w] = a;
                w++;
            }
            count = w;
        }

        public void Draw(FxBatch b)
        {
            for (int i = 0; i < count; i++)
            {
                ref var a = ref items[i];
                float t = (a.Age - a.Delay) / a.Life;
                if (t < 0f) continue;
                float r = Mathf.LerpUnclamped(a.R0, a.R1, Ease.Apply(a.RadiusCurve, t));
                float w = Mathf.Lerp(a.W0, a.W1, t);
                var c = Color.LerpUnclamped(a.C0, a.C1, Ease.Apply(a.AlphaCurve, t));
                if (r <= 0f || c.a <= 0.003f) continue;
                int segs = Mathf.Clamp(Mathf.CeilToInt(r * 9f), 16, 64);
                float rot = a.Spin * a.Age;
                if (a.Dashes > 0)
                {
                    float step = Mathf.PI * 2f / a.Dashes;
                    for (int k = 0; k < a.Dashes; k++) DrawArc(b, a, r, rot + k * step, rot + k * step + step * 0.55f, w, c, segs);
                }
                else DrawArc(b, a, r, rot, rot + Mathf.PI * 2f + 0.001f, w, c, segs);
            }
        }

        private static void DrawArc(FxBatch b, in RingAnim a, float r, float a0, float a1, float w, Color c, int segs)
        {
            int n = Mathf.Max(2, Mathf.CeilToInt(segs * (a1 - a0) / (Mathf.PI * 2f)));
            Vector2 prev = a.Centre + new Vector2(Mathf.Cos(a0) * r, Mathf.Sin(a0) * r * a.Aspect);
            for (int i = 1; i <= n; i++)
            {
                float ang = Mathf.Lerp(a0, a1, i / (float)n);
                var p = a.Centre + new Vector2(Mathf.Cos(ang) * r, Mathf.Sin(ang) * r * a.Aspect);
                b.Line(a.Layer, prev, p, w, c);
                if (i < n) b.Quad(a.Layer, FxShape.Dot, p, w * 1.04f, 0f, c);
                prev = p;
            }
        }

        public void Clear() { count = 0; }
    }
}
