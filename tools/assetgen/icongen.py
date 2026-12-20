#!/usr/bin/env python3
"""Bopl² — the five ability icons and the Thunderstore package logo (deterministic; numpy + Pillow only).

Writes assets/icons/<id>.png (512x512 RGBA, transparent) and packaging/icon.png (256x256, opaque), following
docs/design/02_art_and_audio.md: flat cartoon glyphs, a thick ink outline (#1d1b2c), two or three flat tones per
colour plus a crisp highlight, and a soft drop shadow of the same ink at 35 % slightly below. Every glyph, its
outline and its shadow stay inside a centred circle of diameter 0.84 x size, which the game rings with the
cooldown indicator.

Each icon is ONE hero object with at most two small accents. Parts are stacked back to front like stickers; all
the ink (outer outlines, the lines between overlapping parts, inner details) is merged into a single distance
field and composited once, and every colour fill bleeds a pixel under that ink, so there are no anti-aliasing
seams between layers. Everything is drawn with the signed-distance renderer in draw.py on a 2x (icons) or 4x
(logo) supersampled canvas, then box-filtered down. No randomness, no fonts, no external files: re-running gives
identical bytes.

The script also checks every icon and prints the numbers: extent (shadow included) inside the safe circle, the
centroid of the glyph mass (it must sit ~4 px above centre, within 6 px), the share of ink in the glyph (a 40 %
design target that is reported, and a hard ceiling), hairline seams (runs of opaque non-ink pixels pinched
between ink; must be 0), enclosed transparent pockets thinner than 0.05 (must be 0), and the share of the
identity colour. It exits with status 1 if a check fails and writes a map of the problems next to the sheet.

Usage:  python3 tools/assetgen/icongen.py [--sheet-dir DIR]
A contact sheet (every icon at 512 / 128 / 64 px on a dark and a light background, plus close-up and in-game
sampling views) is written to --sheet-dir, or to $ASSETGEN_WORK, or to <tmp>/bopl2_assetgen.
"""
import argparse
import math
import os
import sys
import tempfile

import numpy as np
from PIL import Image

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from draw import Canvas, hexcol, intersect, subtract, union  # noqa: E402

ROOT = os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", ".."))
ICON_DIR = os.path.join(ROOT, "assets", "icons")
LOGO_PATH = os.path.join(ROOT, "packaging", "icon.png")

SIZE = 512          # icon size in pixels
SS = 2              # supersampling factor for icons
SAFE_R = 0.84       # glyph + outline + shadow must fit in a centred circle of diameter SAFE_R * SIZE
CENTRE_UP = 0.016   # the glyph mass sits ~4 px (at 512) above centre: the shadow falls below it

# House style (normalised canvas units: the canvas spans [-1, 1], so 0.01 = 2.56 px at 512).
INK = hexcol("#1d1b2c")
WHITE = (1.0, 1.0, 1.0)
W = 0.062           # outer ink outline (~16 px at 512, ~2 px at 64)
WI = 0.045          # inner separation lines (and the minimum for any inner ink line is 0.035)
SHADOW_OFF = (0.0, -0.05)
SHADOW_ALPHA = 0.35
SHADOW_BLUR = 7.0   # canvas pixels (at the supersampled resolution)
INK_FILLET = 0.035  # radius of the smooth minimum that joins ink lines

PAL = {
    "contour": dict(light=hexcol("#b8f5cf"), base=hexcol("#3fcf86"), deep=hexcol("#1b7a52"), foam=hexcol("#f4fff8")),
    "fatum": dict(light=hexcol("#e4dcff"), base=hexcol("#9b82ff"), deep=hexcol("#4b33b5"), bronze=hexcol("#d9a441")),
    "soleil": dict(light=hexcol("#fff1c2"), base=hexcol("#ffc83d"), deep=hexcol("#e07a1f")),
    "carambole": dict(light=hexcol("#fffaf0"), base=hexcol("#efe6d2"), deep=hexcol("#b9ab8c"),
                      red=hexcol("#e8434f"), chalk=hexcol("#4f9fe0")),
    "verre": dict(light=hexcol("#e6fbff"), base=hexcol("#8fe3f5"), deep=hexcol("#2f9fc2"), glint=WHITE),
}
# Derived tones (not in the table, kept close to it).
STONE = dict(light=hexcol("#d6d0e6"), base=hexcol("#aaa2c4"), deep=hexcol("#7c7398"))
BRONZE = dict(light=hexcol("#f6d98f"), base=hexcol("#d9a441"), deep=hexcol("#a26d26"))
RED = dict(light=hexcol("#ff8d92"), base=hexcol("#e8434f"), deep=hexcol("#a9273a"))
LID_SHADOW = hexcol("#f5d98a")
CHALK_DEEP = hexcol("#2f6fb0")


def mix(a, b, t):
    return tuple(x * (1 - t) + y * t for x, y in zip(a, b))


# ---------------------------------------------------------------------------------------------------------------
# helpers
# ---------------------------------------------------------------------------------------------------------------
class Frame:
    """A scaled / translated view of a canvas: shape methods take local coordinates and return true distances
    in canvas units, so a whole composition can be resized while outline widths stay identical on every icon."""
    SHAPES = ("circle", "ellipse", "box", "segment", "polyline", "polygon", "arc", "star", "ring", "lens",
              "tapered", "triangle", "capsules")

    def __init__(self, c, s=1.0, ox=0.0, oy=0.0):
        self.c, self.s = c, s
        self.x = (c.x - ox) / s
        self.y = (c.y - oy) / s

    def local(self, cx, cy, angle):
        x, y = self.x - cx, self.y - cy
        ca, sa = math.cos(-angle), math.sin(-angle)
        return x * ca - y * sa, x * sa + y * ca

    def __getattr__(self, name):
        attr = getattr(self.c, name)
        if name not in Frame.SHAPES:
            return attr

        def shape(*args, **kw):
            cx, cy = self.c.x, self.c.y
            self.c.x, self.c.y = self.x, self.y
            try:
                return attr(*args, **kw) * self.s
            finally:
                self.c.x, self.c.y = cx, cy
        return shape


class Glyph:
    """A sticker composition with the ink composited once.

    part(sdf, colour, w)  -- a filled part with an ink outline of width w straddling outside it; parts are stacked
                             back to front, and a part's outline is hidden under the fills of the parts in front.
    tone(z, sdf, colour)  -- a colour region clipped to part z (shading, highlights).
    ink(sdf, z)           -- a free ink shape (inner line, pupil, crack, dash) belonging to part z.
    top(sdf, colour, z)   -- a colour painted over the ink (glints on a pupil), clipped by the parts in front of z.

    Rendering: shadow of the whole silhouette, then every fill and tone (each bleeding one canvas pixel outwards so
    that nothing behind can show through the anti-aliased inner edge of the ink), then the union of all ink as
    one field, then the top glints."""

    def __init__(self, c):
        self.c = c
        self.parts = []
        self.ops = []
        self.inks = []
        self.tops = []

    def part(self, sdf, colour, w=W):
        self.parts.append((sdf, w))
        z = len(self.parts) - 1
        self.ops.append((z, sdf, colour))
        return z

    def tone(self, z, sdf, colour):
        self.ops.append((z, intersect(sdf, self.parts[z][0]), colour))

    def ink(self, sdf, z=None):
        """Add one or several (a list) free ink shapes; separate shapes are joined with a fillet."""
        for d in (sdf if isinstance(sdf, list) else [sdf]):
            self.inks.append((d, len(self.parts) - 1 if z is None else z))

    def top(self, sdf, colour, z=None):
        self.tops.append((sdf, colour, len(self.parts) - 1 if z is None else z))

    def silhouette(self):
        """Fills and (filleted) ink together: the glyph's outer shape, for the shadow and the checks."""
        return np.minimum(union(*[s for s, _ in self.parts]), self.ink_field())

    def _fronts(self):
        """fronts[z] = union of the parts in front of part z (None for the top part)."""
        fr = [None] * len(self.parts)
        acc = None
        for z in range(len(self.parts) - 1, -1, -1):
            fr[z] = acc
            s = self.parts[z][0]
            acc = s if acc is None else np.minimum(acc, s)
        return fr

    def ink_field(self):
        """The union of all visible ink. Joints are filleted (smooth minimum), the way ink pools where two lines
        meet in hand inking: it also closes the acute wedges of fill where a back part peeks out from behind a
        front part, which would otherwise end in one-pixel slivers."""
        if getattr(self, "_ink", None) is not None:
            return self._ink
        fronts = self._fronts()
        ink = []
        for z, (s, w) in enumerate(self.parts):
            if np.isscalar(w) and w <= 0:
                continue
            d = np.maximum(s - w, -s)
            if fronts[z] is not None:
                d = np.maximum(d, -fronts[z])
            ink.append(d)
        for s, z in self.inks:
            if fronts[z] is not None:
                s = np.maximum(s, -fronts[z])
            ink.append(s)
        out = smooth_union(ink, INK_FILLET)
        self._ink = out
        return out

    def render(self, shadow=True, shadow_kw=None, rim=None):
        c = self.c
        sil = self.silhouette()
        if shadow:
            kw = dict(offset=SHADOW_OFF, color=INK, alpha=SHADOW_ALPHA, blur=SHADOW_BLUR)
            kw.update(shadow_kw or {})
            c.shadow(sil - (rim[0] if rim else 0.0), **kw)
        if rim:
            c.fill(sil - rim[0], rim[1])
        bleed = c.px
        for z, s, col in sorted(self.ops, key=lambda o: o[0]):
            c.fill(s - bleed, col)
        c.fill(self.ink_field(), INK)
        fronts = self._fronts()
        for s, col, z in self.tops:
            if fronts[z] is not None:
                s = np.maximum(s, -fronts[z])
            c.fill(s, col)
        return sil


def smooth_union(ds, k):
    """Union of distance fields joined by a polynomial smooth minimum of radius k (a fillet at every joint)."""
    out = ds[0]
    for d in ds[1:]:
        h = np.clip(k - np.abs(out - d), 0, None) / k
        out = np.minimum(out, d) - h * h * k * 0.25
    return out


def rim(c, sdf, dx, dy):
    """The part of a shape that is NOT covered by the same shape moved by (dx, dy): a crescent on the far side."""
    return intersect(sdf, -c.shifted(sdf, dx, dy))


def lower_right(c, sdf, k):
    return rim(c, sdf, -k, k)


def upper_left(c, sdf, k):
    return rim(c, sdf, k, -k)


def burst(f, cx, cy, radii, r_in, rot=0.0, round_=0.01, sx=1.0, sy=1.0):
    """Impact burst: a star whose points take the radii in `radii` in turn (irregular, comic-book style),
    optionally squashed by (sx, sy)."""
    n = len(radii)
    pts = []
    for i in range(2 * n):
        rr = radii[i // 2] if i % 2 == 0 else (r_in[i // 2] if isinstance(r_in, (list, tuple)) else r_in)
        a = rot + math.pi / 2 + i * math.pi / n
        pts.append((cx + sx * rr * math.cos(a), cy + sy * rr * math.sin(a)))
    return f.polygon(pts) - round_


def rot(px, py, a):
    ca, sa = math.cos(a), math.sin(a)
    return px * ca - py * sa, px * sa + py * ca


def dash_union(c, pts, r, dash, gap, phase=0.0):
    """Round-capped dashes of radius r laid along the polyline `pts` (closed if first == last). The dash length
    is measured cap to cap."""
    seg = [math.hypot(bx - ax, by - ay) for (ax, ay), (bx, by) in zip(pts[:-1], pts[1:])]
    total = sum(seg)
    cum = np.concatenate([[0.0], np.cumsum(seg)])

    def at(s):
        s = s % total
        i = int(np.clip(np.searchsorted(cum, s, side="right") - 1, 0, len(seg) - 1))
        t = (s - cum[i]) / max(seg[i], 1e-9)
        (ax, ay), (bx, by) = pts[i], pts[i + 1]
        return ax + (bx - ax) * t, ay + (by - ay) * t

    period = dash + gap
    n = max(1, int(round(total / period)))
    period = total / n  # even spacing all around
    core = period * dash / (dash + gap) - 2 * r  # centre-line length of a dash (caps excluded)
    out = None
    for k in range(n):
        s0 = phase * period + k * period + r
        sub = [at(s0 + core * j / 8) for j in range(9)]
        d = c.polyline(sub, r)
        out = d if out is None else np.minimum(out, d)
    return out, n


def dome_points(cx, by, hw, h, foot=0.08, corner=0.06, scallops=0, depth=0.0, n=40):
    """The Bopl slime silhouette (closed polygon): a half-ellipse dome on short straight sides and a near-flat
    base with rounded bottom corners. With `scallops`, the base becomes that many shallow lobes (a ghost skirt).
    Shared by the Fatum ghost and the logo slime."""
    yb = by + foot
    pts = []
    for i in range(n + 1):  # dome, right foot to left foot
        a = math.pi * i / n
        pts.append((cx + hw * math.cos(a), yb + (h - foot) * math.sin(a)))
    for i in range(7):  # bottom-left corner
        a = math.pi + 0.5 * math.pi * i / 6
        pts.append((cx - hw + corner + corner * math.cos(a), by + corner + corner * math.sin(a)))
    m = 36
    x0, x1 = cx - hw + corner, cx + hw - corner
    for i in range(1, m):  # base, left to right
        s = i / m
        y = by
        if scallops:
            y -= depth * abs(math.sin(math.pi * (x0 + (x1 - x0) * s - (cx - hw)) / (2 * hw) * scallops)) ** 0.6
        pts.append((x0 + (x1 - x0) * s, y))
    for i in range(7):  # bottom-right corner
        a = 1.5 * math.pi + 0.5 * math.pi * i / 6
        pts.append((cx + hw - corner + corner * math.cos(a), by + corner + corner * math.sin(a)))
    return pts


def round_lens(f, cx, cy, hw, hh, rho):
    """Exact distance to an almond (vesica) with pointed ends at (+-hw, 0) and half-height hh, its two tips
    rounded with radius rho (so the fill never ends in a pinched point inside the outline)."""
    c = (hw * hw - hh * hh) / (2 * hh)
    R2 = c + hh - rho
    b = math.sqrt(R2 * R2 - c * c)
    px, py = np.abs(f.y - cy), np.abs(f.x - cx)  # across, along
    d = np.where((py - b) * c > px * b, np.hypot(px, py - b), np.hypot(px + c, py) - R2)
    return (d - rho) * f.s


def bezier(p0, p1, p2, p3, n):
    """n + 1 points along a cubic Bezier curve."""
    out = []
    for i in range(n + 1):
        t = i / n
        k0, k1, k2, k3 = (1 - t) ** 3, 3 * t * (1 - t) ** 2, 3 * t * t * (1 - t), t ** 3
        out.append((k0 * p0[0] + k1 * p1[0] + k2 * p2[0] + k3 * p3[0],
                    k0 * p0[1] + k1 * p1[1] + k2 * p2[1] + k3 * p3[1]))
    return out


def bezier_chain(p0, segs, n):
    """Points along a chain of cubic Bezier segments (c1, c2, end) starting at p0, n steps each."""
    pts = [p0]
    for c1, c2, p in segs:
        pts += bezier(pts[-1], c1, c2, p, n)[1:]
    return pts


def inward(pts, i, k):
    """Point i of a clockwise outline (y up) pushed k inwards, normal to the chord of its neighbours."""
    (x0, y0), (x1, y1) = pts[max(i - 1, 0)], pts[min(i + 1, len(pts) - 1)]
    L = math.hypot(x1 - x0, y1 - y0)
    return pts[i][0] + (y1 - y0) / L * k, pts[i][1] - (x1 - x0) / L * k


# ---------------------------------------------------------------------------------------------------------------
# Contour — a stone platform whose top surface swells into one big green wave running to the right: a long ramp
# tapering back along the top edge (the trail), a crest pitched forward with a foam cap, the lip curling over open
# air, and the shaded face pouring down over the slab's rounded end. Slab and wave are ONE part (the wave is in the
# ground, not a sticker on it); two speed lines behind it.
# ---------------------------------------------------------------------------------------------------------------
def icon_contour(g, f):
    c = g.c
    p = PAL["contour"]
    oy, hw, hh, cr = -0.3, 0.58, 0.17, 0.12     # the slab (~3.4:1), set low: the wave rises above it
    T = oy + hh                                 # its top edge

    def at(x, y):
        return x, T + y

    # Wave outline, clockwise from its base inside the slab: the trail (starting a hair below the top edge, so
    # that once rounded it runs flush into it), the back rising to the crest, the lip curling forward and down,
    # its underside running back into the curl, then the face sweeping down into the slab.
    xt = -0.46
    back = bezier_chain(at(xt, -0.015), [(at(-0.18, -0.015), at(0.0, 0.36), at(0.26, 0.53)),
                                         (at(0.46, 0.65), at(0.86, 0.55), at(0.77, 0.27))], 24)
    under = bezier_chain(back[-1], [(at(0.73, 0.13), at(0.62, 0.12), at(0.58, 0.2)),
                                    (at(0.55, 0.26), at(0.5, 0.33), at(0.42, 0.3))], 12)
    face = bezier(under[-1], at(0.34, 0.26), at(0.38, 0.04), at(0.46, -0.08), 16)
    swell = f.polygon([at(xt, -0.08)] + back + under[1:] + face[1:]) - 0.015 * f.s
    slab = f.box(0, oy, hw, hh, cr)
    body = union(slab, swell)
    above = (T - f.y) * f.s                     # the wave's colours stop at the slab's top edge

    # Foam cap: an even band inside the outline from the top of the back over the lip, tucked into the curl.
    crest = back + under[1:]
    i0 = (len(back) - 1) // 2
    foam = union(f.tapered(*inward(crest, i0, 0.02), 0.03, *inward(crest, i0 + 7, 0.05), 0.06),
                 f.polyline([inward(crest, i, 0.05) for i in range(i0 + 7, len(back) + 9)], 0.06))
    # Shade: inside the curl and down the face, then a skin wrapping the slab's rounded end, growing from nothing
    # at the bottom to the face's width at the top and cut on a diagonal (a vertical cut steps the light strip).
    curl = f.polyline(under[7:] + face[1:14], 0.09)
    w = 0.08 * np.clip((f.y - (oy - 0.12)) / (T - (oy - 0.12)), 0, 1)
    skin = intersect(-(slab + w * f.s), ((0.4 + 0.6 * (T - f.y)) - f.x) * f.s)
    (ax, ay), (bx, by) = back[16], back[21]
    gx, gy = inward(back, 18, 0.085)
    glint = f.ellipse(gx, gy, 0.07, 0.032, angle=math.atan2(by - ay, bx - ax), precise=True)

    # Speed lines behind the wave, thickest towards it, clear of the ramp.
    lines = union(f.tapered(-0.62, T + 0.27, 0.03, -0.44, T + 0.27, 0.05),
                  f.tapered(-0.54, T + 0.45, 0.03, -0.3, T + 0.45, 0.05))

    zl = g.part(lines, p["light"])
    g.tone(zl, lower_right(c, lines, 0.03), p["base"])
    zb = g.part(body, STONE["base"])
    g.tone(zb, (f.y - (T - 0.075)) * -f.s, STONE["light"])
    g.tone(zb, lower_right(c, slab, 0.05), STONE["deep"])
    g.tone(zb, intersect(slab, skin), p["deep"])
    g.tone(zb, intersect(swell, above), p["base"])
    g.tone(zb, intersect(upper_left(c, swell, 0.05), above), p["light"])
    g.tone(zb, intersect(curl, above), p["deep"])
    g.tone(zb, intersect(foam, swell), p["foam"])
    g.tone(zb, glint, WHITE)


# ---------------------------------------------------------------------------------------------------------------
# Fatum — a slime ghost with a dotted rim (the hero), at the end of a dotted arc (the predicted trajectory),
# under a small swinging bronze bell.
# ---------------------------------------------------------------------------------------------------------------
def bell_profile(bx, yl, yt, wl):
    """Closed polygon of a bell: flared lip at yl, waist, rounded crown at yt."""
    right = []
    n = 24
    for i in range(n + 1):
        v = i / n
        y = yl + v * (yt - yl)
        if v < 0.72:
            w = 0.62 * wl + 0.38 * wl * (1 - v / 0.72) ** 2.4
        else:
            q = (v - 0.72) / 0.28
            w = 0.62 * wl * math.sqrt(max(0.0, 1 - q * q))
        right.append((bx + w, y))
    left = [(2 * bx - x, y) for x, y in reversed(right)]
    return right + left[1:]


def icon_fatum(g, f):
    c = g.c
    p = PAL["fatum"]
    # Ghost: the Bopl dome with a shallow three-lobed skirt, rimmed with dashes (fill clipped to their centreline).
    gx, gby, ghw, gh = 0.1, -0.47, 0.37, 0.55
    gpts = dome_points(gx, gby, ghw, gh, foot=0.1, corner=0.07, scallops=3, depth=0.05)
    ghost = f.polygon(gpts)
    dashes, _ = dash_union(f, gpts + [gpts[0]], W / (2 * f.s), 2.9 * W / f.s, 1.05 * W / f.s, phase=0.62)

    # Trajectory: equal light dashes on a parabola rising from the lower left and landing in the ghost; the last
    # one shows faintly through the ghost's body.
    P0, P1, P2 = (-0.72, -0.5), (-0.52, 0.42), (gx - 0.15, gby + 0.2)

    def bez(t):
        q0, q1, q2 = (1 - t) ** 2, 2 * t * (1 - t), t * t
        x = q0 * P0[0] + q1 * P1[0] + q2 * P2[0]
        y = q0 * P0[1] + q1 * P1[1] + q2 * P2[1]
        dx = 2 * (1 - t) * (P1[0] - P0[0]) + 2 * t * (P2[0] - P1[0])
        dy = 2 * (1 - t) * (P1[1] - P0[1]) + 2 * t * (P2[1] - P1[1])
        n = math.hypot(dx, dy)
        return x, y, dx / n, dy / n

    def dash(t):
        x, y, dx, dy = bez(t)
        return f.segment(x - dx * 0.03, y - dy * 0.03, x + dx * 0.03, y + dy * 0.03, 0.042)
    trail = union(*[dash(t) for t in (0.0, 0.23, 0.46, 0.69)])
    last = dash(1.0)

    # Bell: small, swinging, hung above the ghost with clear air between them.
    bx, yl, yt, wl, tilt = gx + 0.02, 0.36, 0.6, 0.14, -0.26
    pivot = (bx, yt + 0.05)

    def swing(pts):
        return [(pivot[0] + rx, pivot[1] + ry) for rx, ry in (rot(x - pivot[0], y - pivot[1], tilt) for x, y in pts)]
    kx, ky = swing([(bx, yt + 0.035)])[0]
    body = union(f.polygon(swing(bell_profile(bx, yl, yt, wl))), f.circle(kx, ky, 0.042))
    lx0, ly0 = swing([(bx, yl)])[0]
    lip = f.box(lx0, ly0, wl + 0.03, 0.036, 0.034, angle=tilt)
    cx_, cy_ = swing([(bx + 0.02, yl - 0.085)])[0]
    clap = f.circle(cx_, cy_, 0.042)

    g.part(trail, p["light"], 0.036)
    zg = g.part(ghost, p["base"], 0.0)
    g.tone(zg, intersect(upper_left(c, ghost, 0.09), ghost + 0.03 * f.s), p["light"])
    g.tone(zg, lower_right(c, ghost, 0.065), p["deep"])
    g.tone(zg, last, mix(p["base"], p["light"], 0.55))
    g.tone(zg, f.ellipse(gx - 0.21, gby + 0.42, 0.05, 0.03, angle=0.75, precise=True), WHITE)
    g.ink(dashes, zg)
    for ex in (gx - 0.13, gx + 0.04):
        g.ink(f.ellipse(ex, gby + 0.27, 0.037, 0.06, precise=True), zg)
        g.top(f.circle(ex - 0.01, gby + 0.295, 0.02), WHITE, zg)

    g.part(clap, BRONZE["deep"])
    zb = g.part(body, BRONZE["base"])
    g.tone(zb, lower_right(c, body, 0.06), BRONZE["deep"])
    sx0, sy0 = swing([(bx - 0.075, yl + 0.065)])[0]
    sx1, sy1 = swing([(bx - 0.045, yl + 0.175)])[0]
    g.tone(zb, f.tapered(sx0, sy0, 0.024, sx1, sy1, 0.014), BRONZE["light"])
    zl = g.part(lip, BRONZE["base"], WI)
    g.tone(zl, lower_right(c, lip, 0.03), BRONZE["deep"])


# ---------------------------------------------------------------------------------------------------------------
# Soleil ! — a wide-open almond eye, sun rays for lashes, dark pupil.
# ---------------------------------------------------------------------------------------------------------------
def icon_soleil(g, f):
    c = g.c
    p = PAL["soleil"]
    ex, ey, ehw, ehh = 0.0, -0.05, 0.56, 0.3
    eye = round_lens(f, ex, ey, ehw, ehh, 0.035)
    cc = (ehw * ehw - ehh * ehh) / (2 * ehh)
    R = cc + ehh

    rays = []
    # Upper rays: wide bases, round tips, the centre one longest; gold with orange on the shadow side only.
    for deg, L, r0, r1 in ((38, 0.14, 0.115, 0.05), (63, 0.2, 0.12, 0.05), (90, 0.25, 0.125, 0.05),
                           (117, 0.2, 0.12, 0.05), (142, 0.14, 0.115, 0.05)):
        a = math.radians(deg)
        bx, by = ex + R * math.cos(a), ey - cc + R * math.sin(a)
        dx, dy = math.cos(a), math.sin(a)
        rays.append(f.tapered(bx - dx * 0.06, by - dy * 0.06, r0, bx + dx * L, by + dy * L, r1))
    for deg, L in ((-60, 0.09), (-90, 0.11), (-120, 0.09)):  # lower rays: wider and stubbier
        a = math.radians(deg)
        bx, by = ex + R * math.cos(a), ey + cc + R * math.sin(a)
        dx, dy = math.cos(a), math.sin(a)
        rays.append(f.tapered(bx - dx * 0.06, by - dy * 0.06, 0.1, bx + dx * L, by + dy * L, 0.055))
    rays = union(*rays)

    zr = g.part(rays, p["base"])
    g.tone(zr, lower_right(c, rays, 0.036), p["deep"])

    # The eye: heavier upper lid (1.5 W at the top, W at the corners).
    lid = np.clip((f.y - ey) / ehh, 0, 1) * np.clip(1 - (f.x / ehw) ** 2, 0, 1)
    ze = g.part(eye, p["light"], W * (1 + 0.5 * lid))
    # Lid shadow: a crescent under the upper lid that thins out to nothing at the corners.
    lo, hi = 0.0, 5.0
    for _ in range(60):
        d = 0.5 * (lo + hi)
        if R + d - math.hypot(ehw, cc + d) < 0.075:
            lo = d
        else:
            hi = d
    Rs = math.hypot(ehw, cc + d)
    g.tone(ze, -f.circle(ex, ey - cc - d, Rs), LID_SHADOW)

    # Iris: gold, a thin orange outer ring, ink ring of width WI; pupil and glints.
    icx, icy, ir = ex, ey - 0.02, 0.205
    iris = intersect(f.circle(icx, icy, ir), eye)
    zi = g.part(iris, p["deep"], WI)
    g.tone(zi, f.circle(icx, icy, ir - 0.04), p["base"])
    g.tone(zi, intersect(f.circle(icx, icy, ir - 0.04), upper_left(c, f.circle(icx, icy, ir - 0.04), 0.045)),
           hexcol("#ffe08a"))
    g.ink(f.circle(icx, icy, 0.075), zi)
    g.top(f.circle(icx - 0.07, icy + 0.065, 0.042), WHITE, zi)
    g.top(f.circle(icx + 0.06, icy - 0.065, 0.02), WHITE, zi)


# ---------------------------------------------------------------------------------------------------------------
# Carambole — a shiny ivory ball with a red band and a numbered spot, a row of three red charges above it,
# speed lines behind it and a small squashed impact star at the front contact point.
# ---------------------------------------------------------------------------------------------------------------
def three_glyph(f, cx, cy, h, r):
    """Stroke skeleton of a '3' (two bowls open to the left), height h, stroke radius r."""
    rb = h / 4
    up = f.arc(cx, cy + rb, rb, math.radians(-90), math.radians(150), 2 * r)
    lo = f.arc(cx, cy - rb, rb, math.radians(-150), math.radians(90), 2 * r)
    return union(up, lo)


def icon_carambole(g, f):
    c = g.c
    p = PAL["carambole"]
    bx, by, R = 0.0, -0.08, 0.37
    ball = f.circle(bx, by, R)

    # Band between two arcs of the tilted equator, rotated so that it rises to the right.
    tilt = 0.38
    lx, ly = f.local(bx, by, tilt)
    s = np.sqrt(np.clip(1 - (lx / R) ** 2, 0, 1))
    vc = -0.2 * R * s + 0.02
    band = intersect((np.abs(ly - vc) - 0.105) * f.s, ball)
    sx_, sy_ = rot(0.05, -0.2 * R * math.sqrt(1 - (0.05 / R) ** 2) + 0.02, tilt)
    spot = (bx + sx_, by + sy_)

    # Speed lines: the middle one longest, the group centred on the ball's height.
    lines = union(
        f.tapered(-0.6, by + 0.17, 0.034, -0.36, by + 0.17, 0.058),
        f.tapered(-0.72, by, 0.034, -0.34, by, 0.06),
        f.tapered(-0.6, by - 0.17, 0.034, -0.36, by - 0.17, 0.058),
    )
    # A small comic impact star, squashed against the (unseen) cushion at the front contact point, behind the ball.
    star = burst(f, bx + R + 0.15, by - 0.02, (0.2, 0.14, 0.19, 0.13, 0.2, 0.14, 0.18, 0.15), 0.095,
                 rot=0.2, sx=0.7, sy=1.0, round_=0.02)
    # The three charges: a straight row of pips above the ball, clear of it and of each other (an arc of three
    # dots over a round ball reads as a paw print).
    cr = 0.088
    cpos = [(bx + i * 0.31, by + R + 0.25) for i in (-1, 0, 1)]
    charges = union(*[f.circle(x, y, cr) for x, y in cpos])

    zl = g.part(lines, p["chalk"])
    g.tone(zl, lower_right(c, lines, 0.03), CHALK_DEEP)
    zst = g.part(star, WHITE)
    g.tone(zst, lower_right(c, star, 0.03), p["light"])
    zb = g.part(ball, p["base"])
    g.tone(zb, f.circle(bx - 0.085, by + 0.085, R - 0.095), p["light"])
    cres = lower_right(c, ball, 0.095)
    g.tone(zb, band, RED["base"])
    g.tone(zb, subtract(cres, band), p["deep"])
    g.tone(zb, intersect(cres, band), RED["deep"])
    g.tone(zb, f.ellipse(bx - 0.17, by + 0.18, 0.085, 0.046, angle=0.75, precise=True), WHITE)
    zs = g.part(f.circle(spot[0], spot[1], 0.082), WHITE, WI)
    g.ink(three_glyph(f, spot[0] + 0.004, spot[1], 0.092, 0.0125), zs)
    zc = g.part(charges, RED["base"], WI)
    g.tone(zc, lower_right(c, charges, 0.035), RED["deep"])
    for x, y in cpos:
        g.tone(zc, f.circle(x - 0.031, y + 0.031, 0.025), WHITE)


# ---------------------------------------------------------------------------------------------------------------
# Verre — a glass slab (wide rounded rectangle, ~3:1) with two diagonal glints and a V notch knocked out of its
# top edge: a crack star (four kinked, tapering rays and one straight concentric crack) runs from the notch into
# the glass and three separate shards fly up out of it.
# ---------------------------------------------------------------------------------------------------------------
def icon_verre(g, f):
    c = g.c
    p = PAL["verre"]
    cy, hw, hh, rr = -0.17, 0.62, 0.2, 0.1   # ~3:1
    top = cy + hh
    kx, kd = 0.1, 0.16                       # notch: x of its apex, depth
    box = f.box(0, cy, hw, hh, rr)
    # The V is cut out of the slab BEFORE outlining (its sides run far above the slab, so the outline follows
    # them down into the notch instead of closing over it).
    notch = f.polygon([(kx - 0.42, top - kd + 0.51), (kx, top - kd), (kx + 0.38, top - kd + 0.51)])
    slab = subtract(box, notch)
    ax_, ay_ = kx, top - kd

    # Three shards fanning up out of the notch, clear of the slab.
    # Three separate shards flung up and out of the notch, each pointing away from it, with clear gaps between
    # them (and the slab) so that they read as flying pieces, not as a crown.
    shards = [
        [(kx - 0.06, top + 0.24), (kx + 0.03, top + 0.55), (kx + 0.13, top + 0.25)],    # largest, straight up
        [(kx + 0.35, top + 0.18), (kx + 0.52, top + 0.32), (kx + 0.34, top + 0.31)],    # flung right
        [(kx - 0.36, top + 0.21), (kx - 0.47, top + 0.39), (kx - 0.29, top + 0.31)],    # flung left
    ]
    shard_sdf = [f.polygon(pts) - 0.015 for pts in shards]

    zs = g.part(slab, p["base"])
    g.tone(zs, (f.y - (top - 0.065)) * -f.s, p["light"])
    g.tone(zs, (f.y - (cy - hh + 0.045)) * f.s, p["deep"])
    # Back edge seen through the glass: a thin light line inset at the right end and along the bottom.
    inset = box + 0.085 * f.s
    back = intersect(np.abs(inset) - 0.011, intersect(-(f.x - (hw - 0.34)) * f.s, (f.y - (cy + 0.05)) * f.s))
    g.tone(zs, back, p["light"])
    # Two diagonal glints, ends cut by the same inset outline.
    gl = box + 0.05 * f.s
    for x0, wdt in ((-0.4, 0.06), (-0.24, 0.03)):
        g.tone(zs, intersect(f.box(x0, cy, wdt, 0.6, 0.0, angle=-0.5), gl), WHITE)
    # Crack star from the notch apex: straight rays with one kink each, tapering to a point, and one short
    # straight concentric crack; the two long rays catch a thin light line on their lit side.
    cracks, lights = [], []
    ray = {}
    for a, L, kink, lit in ((-12, 0.44, 0.03, True), (-64, 0.21, -0.015, False), (-118, 0.21, -0.02, False),
                            (-160, 0.36, -0.03, True)):
        ar = math.radians(a)
        dx, dy = math.cos(ar), math.sin(ar)
        mx, my = ax_ + dx * L * 0.45 - dy * kink, ay_ + dy * L * 0.45 + dx * kink
        ex_, ey_ = ax_ + dx * L, ay_ + dy * L
        ray[a] = (mx, my, ex_, ey_)
        cracks.append(union(f.tapered(ax_, ay_, WI / 2 / f.s, mx, my, 0.015 / f.s),
                            f.tapered(mx, my, 0.015 / f.s, ex_, ey_, 0.002)))
        if lit:
            nx, ny = -dy, dx
            if ny < 0:
                nx, ny = -nx, -ny
            o = 0.042
            lights.append(f.polyline([(ax_ + dx * 0.08 + nx * o, ay_ + dy * 0.08 + ny * o), (mx + nx * o, my + ny * o),
                                      (ax_ + dx * L * 0.78 + nx * o * 0.8, ay_ + dy * L * 0.78 + ny * o * 0.8)],
                                     0.01))
    # One straight "concentric" crack bridging the two right-hand rays: glass breaks in straight lines.
    (m1x, m1y, e1x, e1y), (m2x, m2y, e2x, e2y) = ray[-12], ray[-64]
    web = f.segment(m1x + (e1x - m1x) * 0.12, m1y + (e1y - m1y) * 0.12,
                    m2x + (e2x - m2x) * 0.55, m2y + (e2y - m2y) * 0.55, 0.021)
    g.tone(zs, intersect(union(*lights), box + 0.05 * f.s), WHITE)
    # The rays are joined with a small fillet of their own (a large one would pool into a blot at the apex).
    g.ink([intersect(smooth_union(cracks, 0.016), box + 0.04 * f.s), intersect(web, box + 0.04 * f.s)], zs)

    for pts, sd in zip(shards, shard_sdf):
        z = g.part(sd, p["base"])
        g.tone(z, lower_right(c, sd, 0.045), p["deep"])
        (x0, y0), (x1, y1), _ = pts
        cx_, cy_ = sum(q[0] for q in pts) / 3, sum(q[1] for q in pts) / 3
        k = 0.3
        g.tone(z, f.segment(x0 + (cx_ - x0) * k * 1.3, y0 + (cy_ - y0) * k * 1.3,
                            x1 + (cx_ - x1) * k, y1 + (cy_ - y1) * k, 0.024), WHITE)


# ---------------------------------------------------------------------------------------------------------------
# Logo — a round Bopl slime with a bold vector "²" and five gems in the power colours.
# ---------------------------------------------------------------------------------------------------------------
def two_glyph(f, x0, y0, s, r):
    """Stroke skeleton of a '2' (top bowl, diagonal, base), cap radius r, glyph box ~ s wide x 1.4 s tall."""
    pts = []
    for i in range(17):
        a = math.radians(160 - i * (160 + 38) / 16)
        pts.append((x0 + 0.5 * s * math.cos(a), y0 + 0.42 * s + 0.5 * s * math.sin(a)))
    pts += [(x0 - 0.52 * s, y0 - 0.62 * s), (x0 + 0.55 * s, y0 - 0.62 * s)]
    return f.polyline(pts, r)


def gem(f, cx, cy, r):
    """A rounded rhombus gem (taller than wide)."""
    return f.polygon([(cx, cy + r * 1.15), (cx + r * 0.85, cy), (cx, cy - r * 1.15), (cx - r * 0.85, cy)]) - r * 0.18


def logo(c):
    # Backdrop: a mid-value violet lifting towards the upper left, so the ink outlines read against it.
    c.paint(np.ones_like(c.x), c.radial(hexcol("#5a4ca3"), hexcol("#2b2d42"), cx=-0.3, cy=0.35, r=1.7))
    g = Glyph(c)
    f = Frame(c, 1.0, 0.0, 0.0)
    body = dict(light=hexcol("#ffd3de"), base=hexcol("#ff8fac"), deep=hexcol("#d9567d"))
    scx, sby, shw, sh = -0.1, -0.5, 0.5, 0.62
    blob = f.polygon(dome_points(scx, sby, shw, sh, foot=0.12, corner=0.09))
    ocx, ocy, orr = scx, sby + 0.3, 0.68
    c.fill(c.ring(ocx, ocy, orr, 0.016), hexcol("#8b7fd0"), alpha=0.6)
    two = two_glyph(f, 0.53, 0.42, 0.36, 0.082)
    tones = [PAL["contour"], PAL["fatum"], PAL["soleil"], RED, PAL["verre"]]  # Carambole's gem is its red
    gem_pos = [(ocx + orr * math.cos(math.radians(a)), ocy + orr * math.sin(math.radians(a)))
               for a in (212, 176, 140, 104, 68)]
    gems = [gem(f, x, y, 0.09) for x, y in gem_pos]

    zb = g.part(blob, body["base"])
    g.tone(zb, upper_left(c, blob, 0.1), body["light"])
    g.tone(zb, lower_right(c, blob, 0.08), body["deep"])
    g.tone(zb, f.ellipse(scx - 0.27, sby + 0.43, 0.085, 0.045, angle=0.65, precise=True), WHITE)
    for ox in (-0.15, 0.13):
        g.ink(f.ellipse(scx + ox, sby + 0.3, 0.055, 0.09, precise=True), zb)
        g.top(f.circle(scx + ox - 0.018, sby + 0.34, 0.022), WHITE, zb)
    g.tone(zb, f.ellipse(scx - 0.3, sby + 0.18, 0.07, 0.035), body["deep"])
    g.tone(zb, f.ellipse(scx + 0.28, sby + 0.18, 0.07, 0.035), body["deep"])
    g.ink(f.arc(scx - 0.01, sby + 0.24, 0.06, math.radians(200), math.radians(340), 0.03), zb)

    zt = g.part(two, WHITE)
    g.tone(zt, lower_right(c, two, 0.03), hexcol("#d8d2ea"))
    for gd, t, (x, y) in zip(gems, tones, gem_pos):
        z = g.part(gd, t["base"], 0.05)
        g.tone(z, gem(f, x - 0.026, y + 0.03, 0.055), t["light"])
        g.tone(z, f.circle(x - 0.025, y + 0.045, 0.017), WHITE)
    g.render(shadow_kw=dict(color=(0, 0, 0), alpha=0.4, blur=12), rim=(0.022, hexcol("#efeaf8")))


# ---------------------------------------------------------------------------------------------------------------
# rendering, checks and the contact sheet
# ---------------------------------------------------------------------------------------------------------------
# Colour groups for the identity checks: every opaque non-ink pixel is classified by its nearest colour.
GROUPS = {
    "green": [PAL["contour"][k] for k in ("light", "base", "deep")],
    "stone": list(STONE.values()),
    "foam": [PAL["contour"]["foam"]],
    "violet": [PAL["fatum"][k] for k in ("light", "base", "deep")]
    + [mix(PAL["fatum"]["base"], PAL["fatum"]["light"], 0.55)],
    "bronze": list(BRONZE.values()),
    "gold": [PAL["soleil"]["base"], hexcol("#ffe08a")],
    "orange": [PAL["soleil"]["deep"]],
    "eye_white": [PAL["soleil"]["light"], LID_SHADOW],
    "ivory": [PAL["carambole"][k] for k in ("light", "base", "deep")],
    "red": [RED["base"], RED["deep"]],
    "chalk": [PAL["carambole"]["chalk"], CHALK_DEEP],
    "cyan": [PAL["verre"][k] for k in ("light", "base", "deep")],
    "white": [WHITE],
}


def at_least(group, minimum):
    return lambda sh: (sh.get(group, 0) >= minimum, "%s %2.0f%%" % (group, 100 * sh.get(group, 0)))


def leads(a, b, ratio):
    return lambda sh: (sh.get(a, 0) >= ratio * sh.get(b, 0),
                       "%s/%s %.1f" % (a, b, sh.get(a, 0) / max(sh.get(b, 0), 1e-9)))


# name, draw function, scale, colour rules (shares of the opaque non-ink pixels)
ICONS = [
    ("contour", icon_contour, 0.98, [at_least("green", 0.40)]),
    ("fatum", icon_fatum, 0.86, [at_least("violet", 0.65)]),
    ("soleil", icon_soleil, 1.11, [leads("gold", "orange", 1.5)]),
    ("carambole", icon_carambole, 1.0, [at_least("ivory", 0.4)]),
    ("verre", icon_verre, 1.05, [at_least("cyan", 0.6)]),
]


def build(fn, size, scale, off):
    c = Canvas(size)
    f = Frame(c, scale, off[0], off[1])
    g = Glyph(c)
    fn(g, f)
    return c, g


def render_icon(fn, scale):
    # Optical centring: measure the glyph mass on a small render, then move it so that its centroid sits on the
    # vertical axis, CENTRE_UP above the centre.
    c, g = build(fn, 256, scale, (0.0, 0.0))
    cov = c.cover(g.silhouette())
    m = cov.sum()
    off = (-(cov * c.x).sum() / m, CENTRE_UP - (cov * c.y).sum() / m)
    c, g = build(fn, SIZE * SS, scale, off)
    sil = g.render()
    img = np.asarray(c.image(SS)).copy()
    # Fully transparent pixels carry the ink colour, so that straight-alpha bilinear filtering in the game never
    # drags a dark-grey or black fringe into the (ink-coloured) outline and shadow.
    clear = img[..., 3] == 0
    img[clear, :3] = [int(v * 255 + 0.5) for v in INK]
    gl = c.cover(sil)
    gl = gl.reshape(SIZE, SS, SIZE, SS).mean(axis=(1, 3))
    return Image.fromarray(img, "RGBA"), gl


def extent(img):
    """Largest distance from the centre (in units of half the size) of any pixel with alpha >= 4/255."""
    a = np.asarray(img)[..., 3]
    n = a.shape[0]
    ys, xs = np.nonzero(a >= 4)
    if len(xs) == 0:
        return 0.0
    r = np.hypot(xs + 0.5 - n / 2, ys + 0.5 - n / 2) / (n / 2)
    return float(r.max())


def _shift(m, dy, dx):
    out = np.zeros_like(m)
    h, w = m.shape
    out[max(dy, 0):h + min(dy, 0), max(dx, 0):w + min(dx, 0)] = m[max(-dy, 0):h + min(-dy, 0),
                                                                   max(-dx, 0):w + min(-dx, 0)]
    return out


def hairlines(img):
    """Layer seams: runs (3 px or more, 8-connected) of opaque non-ink pixels with ink 1-2 px away on BOTH sides
    (horizontally or vertically). Returns (seam pixels, isolated pinched pixels). An isolated pixel is the very
    tip of a fill corner or of a small round glint inside the ink, not a seam."""
    a = np.asarray(img).astype(int)
    rgb, al = a[..., :3], a[..., 3]
    ink_rgb = np.array([int(v * 255 + 0.5) for v in INK])
    d = np.abs(rgb - ink_rgb).sum(-1)
    isink = (d < 6) & (al > 250)
    cand = (~isink) & (al > 250) & (d > 15)
    hits = np.zeros_like(cand)
    for k in (1, 2):
        hits |= cand & _shift(isink, 0, k) & _shift(isink, 0, -k)
        hits |= cand & _shift(isink, k, 0) & _shift(isink, -k, 0)
    nb = sum(_shift(hits, dy, dx).astype(int) for dy in (-1, 0, 1) for dx in (-1, 0, 1) if dy or dx)
    run = hits & (nb >= 2)
    for dy in (-1, 0, 1):  # a pixel next to the middle of a run belongs to the run
        for dx in (-1, 0, 1):
            run |= hits & _shift(hits & (nb >= 2), dy, dx)
    hairlines.last = (run, hits & ~run)
    return int(run.sum()), int((hits & ~run).sum())


def pockets(glyph_cov, min_width=0.05):
    """Enclosed transparent pockets inside the glyph silhouette: (total area, area thinner than min_width)."""
    tr = glyph_cov < 0.5
    out = np.zeros_like(tr)
    out[0, :], out[-1, :], out[:, 0], out[:, -1] = tr[0, :], tr[-1, :], tr[:, 0], tr[:, -1]
    while True:
        grown = out | (tr & (_shift(out, 1, 0) | _shift(out, -1, 0) | _shift(out, 0, 1) | _shift(out, 0, -1)))
        if (grown == out).all():
            break
        out = grown
    enc = tr & ~out
    pockets.last = enc
    if not enc.any():
        return 0, 0
    k = int(math.ceil(min_width * glyph_cov.shape[0] / 2 / 2))  # half the minimum width, in pixels
    er = enc.copy()
    for _ in range(k):
        er = er & _shift(er, 1, 0) & _shift(er, -1, 0) & _shift(er, 0, 1) & _shift(er, 0, -1)
    op = er.copy()
    for _ in range(k):
        op = op | _shift(op, 1, 0) | _shift(op, -1, 0) | _shift(op, 0, 1) | _shift(op, 0, -1)
    return int(enc.sum()), int((enc & ~op).sum())


def metrics(img, glyph_cov):
    a = np.asarray(img).astype(float)
    rgb, al = a[..., :3], a[..., 3] / 255
    solid = al > 0.95
    ink_rgb = np.array([v * 255 for v in INK])
    ink = solid & (np.abs(rgb - ink_rgb).sum(-1) < 30)
    ys, xs = np.nonzero(solid)
    n = a.shape[0]
    cen = (xs.mean() + 0.5 - n / 2, ys.mean() + 0.5 - n / 2)
    names = [k for k, cols in GROUPS.items() for _ in cols]
    pal = np.array([[v * 255 for v in col] for cols in GROUPS.values() for col in cols])
    px = rgb[solid & ~ink]
    nearest = np.argmin(((px[:, None, :] - pal[None, :, :]) ** 2).sum(-1), axis=1)
    shares = {}
    for i in nearest:
        shares[names[i]] = shares.get(names[i], 0) + 1
    shares = {k: v / len(nearest) for k, v in shares.items()}
    return dict(ink=ink.sum() / solid.sum(), cx=cen[0], cy=cen[1], shares=shares,
                hair=hairlines(img), pockets=pockets(glyph_cov))


def resize(img, n):
    return img.convert("RGBa").resize((n, n), Image.LANCZOS).convert("RGBA")


def resize_nomip(img, n):
    """What the game does at worst: bilinear point sampling of the big texture, no pre-filter."""
    a = np.asarray(img.convert("RGBa")).astype(float)
    N = a.shape[0]
    t = (np.arange(n) + 0.5) / n * N - 0.5
    i0 = np.clip(np.floor(t).astype(int), 0, N - 1)
    i1 = np.clip(i0 + 1, 0, N - 1)
    f = (t - np.floor(t))
    rows = a[i0] * (1 - f)[:, None, None] + a[i1] * f[:, None, None]
    out = rows[:, i0] * (1 - f)[None, :, None] + rows[:, i1] * f[None, :, None]
    return Image.fromarray(np.clip(out + 0.5, 0, 255).astype(np.uint8), "RGBa").convert("RGBA")


def contact_sheet(icons, logo_img, out_dir):
    os.makedirs(out_dir, exist_ok=True)
    bgs = [hexcol("#2b2d42"), hexcol("#e9e4f0")]

    def bgc(b):
        return tuple(int(v * 255 + 0.5) for v in b) + (255,)

    # Full sheet: rows = icons; per background: 512 | 128 | 64.
    pad = 16
    colw = [512, 128, 64]
    width = pad + 2 * (sum(w + pad for w in colw)) + pad
    height = pad + len(icons) * (512 + pad)
    sheet = Image.new("RGBA", (width, height), (20, 20, 28, 255))
    for bi, b in enumerate(bgs):
        x0 = pad + bi * (sum(w + pad for w in colw) + pad)
        tile = Image.new("RGBA", (sum(w + pad for w in colw), height - pad), bgc(b))
        sheet.paste(tile, (x0 - pad // 2, pad // 2))
        for ri, (name, img) in enumerate(icons):
            y = pad + ri * (512 + pad)
            x = x0
            for w in colw:
                im = img if w == 512 else resize(img, w)
                sheet.alpha_composite(im, (x, y))
                x += w + pad
    sheet.save(os.path.join(out_dir, "contact_sheet.png"))

    # Small sheet for close inspection, on four backgrounds: 64 px blown up x3 (Lanczos), 64 px as the game
    # samples it without mipmaps (x3), and 48 / 32 px at true size.
    bg4 = [hexcol("#2b2d42"), hexcol("#5b6178"), hexcol("#8e9ab3"), hexcol("#e9e4f0")]
    cell = 210
    small = Image.new("RGBA", (len(icons) * cell + 20, 2 * cell * len(bg4) + 70 * len(bg4)), (0, 0, 0, 255))
    y = 0
    for b in bg4:
        small.paste(Image.new("RGBA", (small.width, 2 * cell + 70), bgc(b)), (0, y))
        for ci, (name, img) in enumerate(icons):
            ox = 10 + ci * cell
            small.alpha_composite(resize(img, 64).resize((192, 192), Image.NEAREST), (ox + 9, y + 9))
            small.alpha_composite(resize_nomip(img, 64).resize((192, 192), Image.NEAREST), (ox + 9, y + cell + 9))
            small.alpha_composite(resize(img, 48), (ox + 20, y + 2 * cell + 10))
            small.alpha_composite(resize(img, 32), (ox + 110, y + 2 * cell + 18))
        y += 2 * cell + 70
    small.save(os.path.join(out_dir, "sheet_small.png"))

    # Each icon at 512 on both backgrounds, with the cooldown-ring safe circle drawn faintly.
    for name, img in icons:
        prev = Image.new("RGBA", (1024, 512))
        for bi, b in enumerate(bgs):
            prev.paste(Image.new("RGBA", (512, 512), bgc(b)), (bi * 512, 0))
            prev.alpha_composite(img, (bi * 512, 0))
        c = Canvas(512)
        c.stroke(c.circle(0, 0, SAFE_R), 0.006, (1.0, 0.3, 0.3), 0.6)
        ring = c.image()
        prev.alpha_composite(ring, (0, 0))
        prev.alpha_composite(ring, (512, 0))
        prev.save(os.path.join(out_dir, "prev_" + name + ".png"))

    # Logo preview on a dark and a light page, at 256 / 128 / 64.
    if logo_img is not None:
        lp = Image.new("RGBA", (2 * (256 + 128 + 64 + 64), 280), (233, 228, 240, 255))
        lp.paste(Image.new("RGBA", (256 + 128 + 64 + 64, 280), (27, 27, 35, 255)), (0, 0))
        for k in range(2):
            x = k * (256 + 128 + 64 + 64) + 16
            lp.paste(logo_img, (x, 12))
            lp.alpha_composite(resize(logo_img, 128), (x + 256 + 16, 12))
            lp.alpha_composite(resize(logo_img, 64), (x + 256 + 16 + 128 + 16, 12))
        lp.save(os.path.join(out_dir, "logo_preview.png"))
    return os.path.join(out_dir, "contact_sheet.png")


# Thresholds of the automated checks. The ink share has a design target (reported, not enforced: the outline
# weight that keeps the glyphs legible at 64 px, the heavy upper lid of Soleil and the eight outlined rays put
# the busier glyphs a few points above it) and a hard ceiling that catches regressions.
INK_TARGET = 0.40
MAX_INK = 0.47
MAX_CENTROID_PX = 6.0


def main():
    ap = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    ap.add_argument("--sheet-dir", default=os.environ.get("ASSETGEN_WORK")
                    or os.path.join(tempfile.gettempdir(), "bopl2_assetgen"))
    ap.add_argument("--only", default=None, help="comma-separated icon ids (development)")
    args = ap.parse_args()

    os.makedirs(ICON_DIR, exist_ok=True)
    os.makedirs(os.path.dirname(LOGO_PATH), exist_ok=True)
    rendered = []
    failed = []
    for name, fn, scale, rules in ICONS:
        if args.only and name not in args.only.split(","):
            continue
        img, cov = render_icon(fn, scale)
        r = extent(img)
        m = metrics(img, cov)
        colour = [rule(m["shares"]) for rule in rules]
        target_cy = -CENTRE_UP * SIZE / 2
        checks = [
            ("extent", r <= SAFE_R + 1e-6),
            ("ink", m["ink"] <= MAX_INK),
            ("centroid", abs(m["cx"]) <= MAX_CENTROID_PX and abs(m["cy"] - target_cy) <= MAX_CENTROID_PX),
            ("hairlines", m["hair"][0] == 0),
            ("pockets", m["pockets"][1] == 0),
            ("colour", all(ok for ok, _ in colour)),
        ]
        bad = [k for k, ok in checks if not ok]
        failed += [name + ":" + k for k in bad]
        print("%-10s extent %.3f  ink %2.0f%%%s  centroid (%+.1f, %+.1f) px  seams %d px (tips %d)  pockets %d px "
              "(thin %d)  %s%s" % (name, r, 100 * m["ink"], " (> target)" if m["ink"] > INK_TARGET else "",
                                   m["cx"], m["cy"], m["hair"][0], m["hair"][1],
                                   m["pockets"][0],
                                   m["pockets"][1], ", ".join(t for _, t in colour),
                                   "  <-- FAIL: " + ", ".join(bad) if bad else ""))
        print("           colours: " + "  ".join("%s %.0f%%" % (k, 100 * v) for k, v in
                                                sorted(m["shares"].items(), key=lambda kv: -kv[1]) if v >= 0.01))
        img.save(os.path.join(ICON_DIR, name + ".png"), optimize=True)
        rendered.append((name, img))
        if bad:  # a map of the problems: seams red, isolated tips orange, enclosed pockets blue
            dbg = np.asarray(Image.alpha_composite(Image.new("RGBA", img.size, (200, 200, 200, 255)), img)).copy()
            run, tips = hairlines.last
            dbg[pockets.last] = (40, 90, 255, 255)
            dbg[tips] = (255, 160, 0, 255)
            dbg[run] = (255, 0, 0, 255)
            os.makedirs(args.sheet_dir, exist_ok=True)
            Image.fromarray(dbg).save(os.path.join(args.sheet_dir, "problems_" + name + ".png"))

    lc = Canvas(1024)
    logo(lc)
    logo_img = lc.image(4).convert("RGB")
    logo_img.save(LOGO_PATH, optimize=True)

    sheet = contact_sheet(rendered, logo_img.convert("RGBA"), args.sheet_dir)
    print("icons ->", ICON_DIR)
    print("logo  ->", LOGO_PATH)
    print("sheet ->", sheet)
    if failed:
        print("FAILED checks:", ", ".join(failed))
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
