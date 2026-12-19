#!/usr/bin/env python3
"""Bopl² — generic FX textures (deterministic; re-run to regenerate assets/fx/*.png).

All textures are white with an alpha channel: colour comes from the SpriteRenderer at run time, so one
texture serves every palette. Shapes are anti-aliased analytically (no random noise except the seeded
grain texture).
"""
import os, sys
import numpy as np
from PIL import Image

OUT = os.path.join(os.path.dirname(__file__), "..", "..", "assets", "fx")

def grid(n):
    c = (np.arange(n) + 0.5) / n * 2 - 1
    x, y = np.meshgrid(c, -c)
    return x, y, np.hypot(x, y)

def save(name, alpha, rgb=None):
    a = np.clip(alpha, 0, 1)
    n = a.shape[0]
    img = np.zeros((a.shape[0], a.shape[1], 4), np.uint8)
    if rgb is None:
        img[..., :3] = 255
    else:
        img[..., :3] = (np.clip(rgb, 0, 1) * 255).astype(np.uint8)
    img[..., 3] = (a * 255 + 0.5).astype(np.uint8)
    Image.fromarray(img, "RGBA").save(os.path.join(OUT, name + ".png"), optimize=True)

def smooth(e0, e1, v):
    t = np.clip((v - e0) / (e1 - e0), 0, 1)
    return t * t * (3 - 2 * t)

def main():
    os.makedirs(OUT, exist_ok=True)
    x, y, r = grid(128)
    px = 2.0 / 128
    save("soft", np.exp(-(r / 0.42) ** 2) * (r < 1))                          # gaussian glow
    save("dot", 1 - smooth(0.92 - px, 0.92 + px, r))                          # crisp disc
    save("ring", (1 - smooth(0.06 - px, 0.06 + px, np.abs(r - 0.86))))       # thin ring
    save("ringsoft", np.exp(-((r - 0.78) / 0.12) ** 2) * (r < 1))           # glowing ring
    save("halo", smooth(0.3, 0.95, r) * (1 - smooth(0.95, 1.0, r)))          # bubble rim gradient
    # streak: horizontal capsule fading to the left (motion trail head on the right)
    xs, ys, _ = grid(128)
    # distance to the segment y=0, x in [-1+w, 1-w]: a true capsule, then a tail fade to the left
    w = 0.3
    dx = np.maximum(np.abs(xs) - (1 - w - px * 2), 0)
    capsule = 1 - smooth(w - px, w + px, np.hypot(dx, ys))
    save("streak", capsule * smooth(-1.0, 0.75, xs) ** 1.5)
    # spark: four-point star
    star = np.maximum(np.exp(-(np.abs(x) * 9 + np.abs(y) * 1.6) ** 1.2), np.exp(-(np.abs(y) * 9 + np.abs(x) * 1.6) ** 1.2))
    save("spark", np.clip(star + np.exp(-(r / 0.18) ** 2), 0, 1))
    # shard: sharp triangle (debris)
    tri = (y > -0.6) & (y < 0.8 - 1.2 * np.abs(x) * 1.6)
    save("shard", tri.astype(float))
    # grain: seeded value noise, tileable, for "matter" overlays
    rng = np.random.default_rng(20261219)
    g = rng.random((16, 16))
    # tileable bicubic-like (smoothstep) interpolation of a 16x16 lattice up to 128x128
    t = (np.arange(128) + 0.5) / 8 - 0.5
    i0 = np.floor(t).astype(int); f = t - i0; f = f * f * (3 - 2 * f)
    i0 %= 16; i1 = (i0 + 1) % 16
    rows = g[i0][:, i0] * (1 - f)[None, :] + g[i0][:, i1] * f[None, :]
    rows2 = g[i1][:, i0] * (1 - f)[None, :] + g[i1][:, i1] * f[None, :]
    big = rows * (1 - f)[:, None] + rows2 * f[:, None]
    save("grain", 0.35 + 0.65 * (big - big.min()) / (big.max() - big.min()))
    print("fx textures written to", os.path.abspath(OUT))

if __name__ == "__main__":
    main()
