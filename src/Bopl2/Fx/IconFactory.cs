using System;
using System.IO;
using UnityEngine;

namespace Bopl2.Fx
{
    /// <summary>
    /// Builds the in-game sprite of a power icon. The artwork (assets/icons/&lt;id&gt;.png, square, drawn on a
    /// transparent background) is centred into a texture with the exact pixel size and pixels-per-unit of a
    /// native ability icon, so the ability grid, the between-round picker and the cooldown ring above the
    /// slime treat it exactly like a native icon.
    /// </summary>
    internal static class IconFactory
    {
        public static Sprite Build(string id, Sprite nativeTemplate)
        {
            Texture2D art = Embedded.Texture("Bopl2.Icons." + id + ".png");
            int w = 256, h = 256;
            float ppu = 100f;
            if (nativeTemplate != null)
            {
                w = Mathf.Max(32, Mathf.RoundToInt(nativeTemplate.rect.width));
                h = Mathf.Max(32, Mathf.RoundToInt(nativeTemplate.rect.height));
                ppu = nativeTemplate.pixelsPerUnit;
            }
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { name = "Bopl2Icon_" + id, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            var clear = new Color32[w * h];
            tex.SetPixels32(clear);
            if (art != null) BlitCentered(art, tex, 1f);
            tex.Apply(false, false);
            var sprite = Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f), ppu, 0, SpriteMeshType.FullRect);
            sprite.name = id;
            UnityEngine.Object.DontDestroyOnLoad(tex);
            UnityEngine.Object.DontDestroyOnLoad(sprite);
            return sprite;
        }

        /// <summary>Bilinear resample of <paramref name="src"/> into the centre square of <paramref name="dst"/>.</summary>
        private static void BlitCentered(Texture2D src, Texture2D dst, float fill)
        {
            int size = Mathf.RoundToInt(Mathf.Min(dst.width, dst.height) * fill);
            int ox = (dst.width - size) / 2, oy = (dst.height - size) / 2;
            for (int y = 0; y < size; y++)
            {
                float v = (y + 0.5f) / size;
                for (int x = 0; x < size; x++)
                {
                    float u = (x + 0.5f) / size;
                    dst.SetPixel(ox + x, oy + y, src.GetPixelBilinear(u, v));
                }
            }
        }
    }

    /// <summary>Embedded-resource loaders with a small cache.</summary>
    internal static class Embedded
    {
        private static readonly System.Collections.Generic.Dictionary<string, Texture2D> cache = new System.Collections.Generic.Dictionary<string, Texture2D>();

        public static byte[] Bytes(string resource)
        {
            using (var s = typeof(Embedded).Assembly.GetManifestResourceStream(resource))
            {
                if (s == null) return null;
                using (var ms = new MemoryStream()) { s.CopyTo(ms); return ms.ToArray(); }
            }
        }

        public static Texture2D Texture(string resource)
        {
            if (cache.TryGetValue(resource, out var t) && t != null) return t;
            var bytes = Bytes(resource);
            if (bytes == null) { Plugin.Log.LogWarning("Bopl²: missing resource " + resource); return null; }
            t = new Texture2D(2, 2, TextureFormat.RGBA32, false) { name = resource, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            if (!ImageConversion.LoadImage(t, bytes, false)) return null;
            UnityEngine.Object.DontDestroyOnLoad(t);
            cache[resource] = t;
            return t;
        }
    }
}
