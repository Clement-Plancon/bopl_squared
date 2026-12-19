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
    # ---- vector-ish primitives -------------------------------------------------------------------------
    # solid: fully opaque white (filled triangles sample its centre)
    save("solid", np.ones((16, 16)))
    # bar: a line body, opaque along x, anti-aliased across y (polylines and strokes)
    save("bar", 1 - smooth(0.62, 0.98, np.abs(y)))
    # blob: slime silhouette (dome on top, flatter base), and its outline band
    def blob_field(xx, yy):
        yy = yy + 0.12
        top = (np.abs(xx / 0.9) ** 2.3 + np.abs(yy / 0.82) ** 2.3) ** (1 / 2.3)
        bot = (np.abs(xx / 0.9) ** 4.0 + np.abs(yy / 0.6) ** 4.0) ** (1 / 4.0)
        return np.where(yy >= 0, top, bot)
    f = blob_field(x, y)
    save("blob", 1 - smooth(1 - px * 1.5, 1 + px * 1.5, f))
    save("blobline", 1 - smooth(0.075 - px * 1.5, 0.075 + px * 1.5, np.abs(f - 0.93)))
    # almond: an eye-shaped lens (intersection of two circles), and its outline band
    h = 0.62
    k = (1 - h * h) / (2 * h)
    R = k + h
    sx, sy = x / 0.97, y / 0.97
    lens = np.maximum(np.hypot(sx, sy - k), np.hypot(sx, sy + k)) - R      # <0 inside
    lens = lens * 0.97
    save("almond", 1 - smooth(-px * 1.5, px * 1.5, lens))
    save("almondline", 1 - smooth(0.05 - px * 1.5, 0.05 + px * 1.5, np.abs(lens + 0.05)))
    # chalk: a hand-drawn ring with grainy, uneven coverage
    ang = np.arctan2(y, x)
    rng2 = np.random.default_rng(20261220)
    harm = sum(rng2.uniform(0.1, 0.35) * np.cos(m * ang + rng2.uniform(0, 6.283)) for m in (3, 5, 9, 17))
    wob = 0.86 + 0.012 * harm
    band = 1 - smooth(0.05 - px, 0.05 + px * 2, np.abs(r - wob))
    tex = 0.55 + 0.45 * ((big - big.min()) / (big.max() - big.min()))
    save("chalk", band * tex * (0.8 + 0.2 * np.cos(ang * 2 + 1.0)))
    # crack: a spider-web glass fracture — kinked radial lines joined by broken concentric rings
    crack = np.zeros_like(r)
    rng3 = np.random.default_rng(20261221)
    def seg_dist(ax, ay, bx, by):
        vx, vy = bx - ax, by - ay
        t = np.clip(((x - ax) * vx + (y - ay) * vy) / (vx * vx + vy * vy + 1e-9), 0, 1)
        return np.hypot(x - ax - vx * t, y - ay - vy * t)
    def line(ax, ay, bx, by, width):
        nonlocal crack
        crack = np.maximum(crack, 1 - smooth(width - px, width + px, seg_dist(ax, ay, bx, by)))
    spokes = 9
    angles = [i * 2 * np.pi / spokes + rng3.uniform(-0.22, 0.22) for i in range(spokes)]
    radii = [0.0, 0.3, 0.6, 0.92]
    pts = []
    for a in angles:
        lengths = rng3.uniform(0.7, 1.0)
        row = []
        for k, rad in enumerate(radii):
            aa = a + (rng3.uniform(-0.08, 0.08) if k else 0)
            rr = rad * (lengths if k == 3 else 1.0) * rng3.uniform(0.92, 1.06)
            row.append((np.cos(aa) * rr, np.sin(aa) * rr))
        pts.append(row)
        for k in range(3):
            line(row[k][0], row[k][1], row[k + 1][0], row[k + 1][1], 0.024 - 0.005 * k)
    for k in (1, 2):
        for i in range(spokes):
            if rng3.random() < (0.85 if k == 1 else 0.6):
                a_, b_ = pts[i][k], pts[(i + 1) % spokes][k]
                line(a_[0], a_[1], b_[0], b_[1], 0.016 if k == 1 else 0.013)
    crack = np.maximum(crack, 1 - smooth(0.07, 0.11, r))  # the impact pit
    save("crack", crack * (r < 0.98))
    print("fx textures written to", os.path.abspath(OUT))

if __name__ == "__main__":
    main()
