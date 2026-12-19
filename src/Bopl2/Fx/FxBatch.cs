using System.Collections.Generic;
using UnityEngine;

namespace Bopl2.Fx
{
    /// <summary>Named region of the effect atlas.</summary>
    internal struct FxSprite
    {
        public Vector2 Uv0, Uv1;
        public bool Valid;
    }

    /// <summary>
    /// Packs every effect texture (assets/fx/*.png, white shapes with alpha that are tinted per vertex) into one
    /// atlas, so that all Bopl² effects of a layer render in a single draw call.
    /// </summary>
    internal static class FxAtlas
    {
        public static readonly string[] Names =
        {
            "soft", "dot", "ring", "ringsoft", "halo", "streak", "spark", "shard", "grain",
            "solid", "bar", "blob", "blobline", "almond", "almondline", "chalk", "crack",
        };
        private static FxSprite[] sprites;
        public static Texture2D Texture { get; private set; }

        public static bool Ready => Texture != null;

        public static void Build()
        {
            if (Texture != null) return;
            var textures = new Texture2D[Names.Length];
            for (int i = 0; i < Names.Length; i++)
            {
                var t = Embedded.Texture("Bopl2.Fx." + Names[i] + ".png");
                textures[i] = t != null ? t : Texture2D.whiteTexture;
            }
            var atlas = new Texture2D(16, 16, TextureFormat.RGBA32, true) { name = "Bopl2.FxAtlas" };
            Rect[] rects = atlas.PackTextures(textures, 2, 2048, false);
            atlas.wrapMode = TextureWrapMode.Clamp;
            atlas.filterMode = FilterMode.Bilinear;
            sprites = new FxSprite[Names.Length];
            for (int i = 0; i < Names.Length; i++)
            {
                var r = rects[i];
                // Half-texel inset avoids bleeding from neighbours when bilinear filtering.
                float ix = 0.5f / atlas.width, iy = 0.5f / atlas.height;
                sprites[i] = new FxSprite
                {
                    Uv0 = new Vector2(r.xMin + ix, r.yMin + iy),
                    Uv1 = new Vector2(r.xMax - ix, r.yMax - iy),
                    Valid = true,
                };
            }
            Texture = atlas;
        }

        public static FxSprite Get(FxShape shape)
        {
            if (sprites == null) return default;
            int i = (int)shape;
            return i >= 0 && i < sprites.Length ? sprites[i] : sprites[0];
        }
    }

    /// <summary>Atlas entries, same order as <see cref="FxAtlas.Names"/>.</summary>
    internal enum FxShape : byte
    {
        Soft, Dot, Ring, RingSoft, Halo, Streak, Spark, Shard, Grain,
        /// <summary>Opaque white (filled triangles).</summary>
        Solid,
        /// <summary>Line body: opaque along its length, anti-aliased across (strokes, polylines).</summary>
        Bar,
        /// <summary>Slime silhouette, filled / outline.</summary>
        Blob, BlobLine,
        /// <summary>Eye-shaped lens, filled / outline.</summary>
        Almond, AlmondLine,
        /// <summary>Hand-drawn chalk ring.</summary>
        Chalk,
        /// <summary>Spider-web glass fracture.</summary>
        Crack,
    }

    internal enum FxLayer : byte
    {
        /// <summary>Behind slimes (fields, floor markings).</summary>
        Back = 0,
        /// <summary>Above slimes and platforms (sparks, waves, flashes).</summary>
        Front = 1,
    }

    /// <summary>
    /// Immediate-mode quad batcher: presenters submit tinted, rotated, stretched quads every frame; at the end of
    /// the frame each layer is uploaded into one dynamic mesh. Vertex buffers are allocated once; nothing is
    /// allocated per frame. Past the cap, extra quads are dropped (visual only, logged once).
    /// </summary>
    internal sealed class FxBatch
    {
        private const int MaxQuads = 3072;

        private sealed class LayerData
        {
            public GameObject Go;
            public Mesh Mesh;
            public Vector3[] Verts = new Vector3[MaxQuads * 4];
            public Vector2[] Uvs = new Vector2[MaxQuads * 4];
            public Color32[] Cols = new Color32[MaxQuads * 4];
            public int[] Tris = new int[MaxQuads * 6];
            public int Count;
            public int LastUploaded = -1;  // quads in the mesh after the last upload
        }

        private readonly LayerData[] layers = new LayerData[2];
        private Material material;
        private bool warned;
        private bool failed;

        public bool Ready => !failed && material != null;

        public void Init()
        {
            if (material != null || failed) return;
            try
            {
                FxAtlas.Build();
                var shader = Shader.Find("Sprites/Default");
                if (shader == null) { failed = true; Plugin.Log.LogWarning("Bopl²: Sprites/Default shader missing, effects disabled."); return; }
                material = new Material(shader) { name = "Bopl2.Fx", mainTexture = FxAtlas.Texture };
                for (int l = 0; l < 2; l++)
                {
                    var d = new LayerData();
                    for (int q = 0; q < MaxQuads; q++)
                    {
                        int v = q * 4, t = q * 6;
                        d.Tris[t] = v; d.Tris[t + 1] = v + 1; d.Tris[t + 2] = v + 2;
                        d.Tris[t + 3] = v; d.Tris[t + 4] = v + 2; d.Tris[t + 5] = v + 3;
                    }
                    d.Go = new GameObject(l == 0 ? "Bopl2.Fx.Back" : "Bopl2.Fx.Front");
                    Object.DontDestroyOnLoad(d.Go);
                    d.Mesh = new Mesh { name = d.Go.name };
                    d.Mesh.MarkDynamic();
                    d.Mesh.bounds = WorldBounds;
                    d.Go.AddComponent<MeshFilter>().sharedMesh = d.Mesh;
                    var mr = d.Go.AddComponent<MeshRenderer>();
                    mr.sharedMaterial = material;
                    mr.sortingLayerName = l == 0 ? "Default" : "effect";
                    mr.sortingOrder = l == 0 ? 40 : 20;
                    layers[l] = d;
                }
            }
            catch (System.Exception e)
            {
                failed = true;
                Plugin.Log.LogWarning("Bopl²: effect renderer unavailable: " + e.Message);
            }
        }

        public void Begin()
        {
            if (!Ready) return;
            layers[0].Count = 0;
            layers[1].Count = 0;
        }

        /// <summary>
        /// Adds a quad centred on <paramref name="pos"/>, <paramref name="size"/> wide (x along
        /// <paramref name="angle"/>) and tall, tinted by <paramref name="color"/> (straight alpha).
        /// </summary>
        public void Quad(FxLayer layer, FxShape shape, Vector2 pos, Vector2 size, float angle, Color color)
        {
            if (!Ready || color.a <= 0.003f || size.x <= 0f || size.y <= 0f) return;
            var d = layers[(int)layer];
            if (d.Count >= MaxQuads) { Warn(); return; }
            var sp = FxAtlas.Get(shape);
            float c = Mathf.Cos(angle), s = Mathf.Sin(angle);
            float hx = size.x * 0.5f, hy = size.y * 0.5f;
            var ax = new Vector2(c * hx, s * hx);
            var ay = new Vector2(-s * hy, c * hy);
            int v = d.Count * 4;
            d.Verts[v] = pos - ax - ay;
            d.Verts[v + 1] = pos - ax + ay;
            d.Verts[v + 2] = pos + ax + ay;
            d.Verts[v + 3] = pos + ax - ay;
            d.Uvs[v] = sp.Uv0;
            d.Uvs[v + 1] = new Vector2(sp.Uv0.x, sp.Uv1.y);
            d.Uvs[v + 2] = sp.Uv1;
            d.Uvs[v + 3] = new Vector2(sp.Uv1.x, sp.Uv0.y);
            Color32 c32 = color;
            d.Cols[v] = c32; d.Cols[v + 1] = c32; d.Cols[v + 2] = c32; d.Cols[v + 3] = c32;
            d.Count++;
        }

        public void Quad(FxLayer layer, FxShape shape, Vector2 pos, float size, float angle, Color color)
            => Quad(layer, shape, pos, new Vector2(size, size), angle, color);

        /// <summary>A stretched streak between two points (capsule-shaped sprite along the segment).</summary>
        public void Segment(FxLayer layer, FxShape shape, Vector2 a, Vector2 b, float width, Color color)
        {
            var d = b - a;
            float len = d.magnitude;
            if (len < 1e-4f) return;
            Quad(layer, shape, (a + b) * 0.5f, new Vector2(len + width, width), Mathf.Atan2(d.y, d.x), color);
        }

        /// <summary>A line of exact length between two points (no caps), for strokes and polylines.</summary>
        public void Line(FxLayer layer, Vector2 a, Vector2 b, float width, Color color)
        {
            var d = b - a;
            float len = d.magnitude;
            if (len < 1e-4f) return;
            Quad(layer, FxShape.Bar, (a + b) * 0.5f, new Vector2(len, width), Mathf.Atan2(d.y, d.x), color);
        }

        /// <summary>A filled triangle with one colour per corner (for veils and fills).</summary>
        public void Tri(FxLayer layer, Vector2 a, Vector2 b, Vector2 c, Color ca, Color cb, Color cc)
        {
            if (!Ready || (ca.a <= 0.003f && cb.a <= 0.003f && cc.a <= 0.003f)) return;
            var d = layers[(int)layer];
            if (d.Count >= MaxQuads) { Warn(); return; }
            var sp = FxAtlas.Get(FxShape.Solid);
            var uv = (sp.Uv0 + sp.Uv1) * 0.5f;
            int v = d.Count * 4;
            // Second triangle of the quad (v, v+2, v+3) is degenerate.
            d.Verts[v] = a; d.Verts[v + 1] = b; d.Verts[v + 2] = c; d.Verts[v + 3] = c;
            d.Uvs[v] = uv; d.Uvs[v + 1] = uv; d.Uvs[v + 2] = uv; d.Uvs[v + 3] = uv;
            d.Cols[v] = ca; d.Cols[v + 1] = cb; d.Cols[v + 2] = cc; d.Cols[v + 3] = cc;
            d.Count++;
        }

        public void End()
        {
            if (!Ready) return;
            for (int l = 0; l < 2; l++)
            {
                var d = layers[l];
                if (d.Go == null) continue;
                bool any = d.Count > 0;
                if (d.Go.activeSelf != any) d.Go.SetActive(any);
                if (!any && d.LastUploaded == 0) continue;
                int n = d.Count * 4;
                d.Mesh.Clear(true);
                d.Mesh.SetVertices(d.Verts, 0, n);
                d.Mesh.SetUVs(0, d.Uvs, 0, n);
                d.Mesh.SetColors(d.Cols, 0, n);
                d.Mesh.SetTriangles(d.Tris, 0, d.Count * 6, 0, false);
                d.Mesh.bounds = WorldBounds;
                d.LastUploaded = d.Count;
            }
        }

        private static readonly Bounds WorldBounds = new Bounds(Vector3.zero, new Vector3(10000f, 10000f, 100f));

        private void Warn()
        {
            if (warned) return;
            warned = true;
            Plugin.Log.LogInfo("Bopl²: effect quad budget reached; extra particles are skipped this frame.");
        }
    }
}
