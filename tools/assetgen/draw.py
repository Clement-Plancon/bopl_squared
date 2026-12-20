"""Bopl² — tiny signed-distance-field vector renderer for icons and sprites (numpy only).

Shapes are signed distance functions over a pixel grid in normalised coordinates (x right, y up, the canvas
spans [-1, 1] on its shorter side). Coverage is computed analytically from the distance (one-pixel smooth
step), so edges are anti-aliased without supersampling and every output is bit-for-bit reproducible.
"""
import math
import numpy as np
from PIL import Image


class Canvas:
    def __init__(self, w, h=None):
        h = h or w
        self.w, self.h = w, h
        s = min(w, h)
        xs = (np.arange(w) + 0.5 - w / 2) / (s / 2)
        ys = -(np.arange(h) + 0.5 - h / 2) / (s / 2)
        self.x, self.y = np.meshgrid(xs, ys)
        self.px = 2.0 / s  # one pixel in normalised units
        self.rgb = np.zeros((h, w, 3))  # premultiplied
        self.a = np.zeros((h, w))

    # -- compositing ---------------------------------------------------------------------------
    def cover(self, sdf, soft=1.0):
        """Coverage in [0, 1] of the region sdf < 0 with a `soft`-pixel wide edge."""
        return np.clip(0.5 - sdf / (self.px * soft), 0.0, 1.0)

    def paint(self, coverage, color, alpha=1.0):
        """Composite `color` (rgb tuple in 0..1, or HxWx3 array) over the canvas with the given coverage."""
        col = np.asarray(color, dtype=float)
        if col.ndim == 1:
            col = col[None, None, :3]
        a = np.clip(coverage * alpha, 0, 1)
        self.rgb = col * a[..., None] + self.rgb * (1 - a[..., None])
        self.a = a + self.a * (1 - a)

    def fill(self, sdf, color, alpha=1.0, soft=1.0):
        self.paint(self.cover(sdf, soft), color, alpha)

    def stroke(self, sdf, width, color, alpha=1.0):
        self.fill(np.abs(sdf) - width / 2, color, alpha)

    def outlined(self, sdf, fill, outline, width):
        """A filled shape with an outline of `width` straddling outside the edge (the classic sticker look)."""
        self.fill(sdf - width, outline)
        self.fill(sdf, fill)

    def shadow(self, sdf, offset=(0.0, -0.06), color=(0, 0, 0), alpha=0.35, blur=6.0):
        dx, dy = offset
        sh = self._shift(sdf, dx, dy)
        self.paint(self.cover(sh, soft=blur), color, alpha)

    def _shift(self, sdf, dx, dy):
        # Shifting a sampled field by whole pixels keeps it exact.
        sx = int(round(dx / self.px))
        sy = int(round(-dy / self.px))
        out = np.full_like(sdf, sdf.max())
        h, w = sdf.shape
        ys = slice(max(sy, 0), h + min(sy, 0))
        xs = slice(max(sx, 0), w + min(sx, 0))
        yd = slice(max(-sy, 0), h + min(-sy, 0))
        xd = slice(max(-sx, 0), w + min(-sx, 0))
        out[ys, xs] = sdf[yd, xd]
        return out

    def shifted(self, sdf, dx, dy):
        """The field `sdf` moved by (dx, dy) normalised units (rounded to whole pixels; y up)."""
        return self._shift(sdf, dx, dy)

    def image(self, ss=1):
        """The canvas as an RGBA image. With `ss` > 1 the canvas is treated as supersampled: it is box-filtered
        down by that integer factor in premultiplied space (clean edges, no dark fringes, deterministic)."""
        rgb, a = self.rgb, self.a
        if ss > 1:
            h, w = self.h // ss, self.w // ss
            rgb = rgb[:h * ss, :w * ss].reshape(h, ss, w, ss, 3).mean(axis=(1, 3))
            a = a[:h * ss, :w * ss].reshape(h, ss, w, ss).mean(axis=(1, 3))
        a = np.clip(a, 0, 1)
        rgb = np.where(a[..., None] > 1e-6, rgb / np.maximum(a[..., None], 1e-6), 0)
        img = np.zeros(a.shape + (4,), np.uint8)
        img[..., :3] = (np.clip(rgb, 0, 1) * 255 + 0.5).astype(np.uint8)
        img[..., 3] = (a * 255 + 0.5).astype(np.uint8)
        return Image.fromarray(img, "RGBA")

    def save(self, path, ss=1):
        self.image(ss).save(path, optimize=True)

    # -- shapes (return signed distance fields) --------------------------------------------------
    def circle(self, cx, cy, r):
        return np.hypot(self.x - cx, self.y - cy) - r

    def ellipse(self, cx, cy, rx, ry, angle=0.0, precise=False):
        x, y = self._local(cx, cy, angle)
        k = np.hypot(x / rx, y / ry)
        if precise:
            # First-order distance k(k-1)/|grad k|: an even outline width all around, even for flat ellipses.
            g = np.hypot(x / (rx * rx), y / (ry * ry))
            return k * (k - 1) / np.maximum(g, 1e-9)
        # Approximate distance (exact on the minor axis, good enough for icon work).
        return (k - 1) * np.minimum(rx, ry)

    def box(self, cx, cy, hw, hh, r=0.0, angle=0.0):
        x, y = self._local(cx, cy, angle)
        qx = np.abs(x) - hw + r
        qy = np.abs(y) - hh + r
        return np.hypot(np.maximum(qx, 0), np.maximum(qy, 0)) + np.minimum(np.maximum(qx, qy), 0) - r

    def segment(self, ax, ay, bx, by, r):
        px, py = self.x - ax, self.y - ay
        dx, dy = bx - ax, by - ay
        h = np.clip((px * dx + py * dy) / max(dx * dx + dy * dy, 1e-12), 0, 1)
        return np.hypot(px - dx * h, py - dy * h) - r

    def polyline(self, pts, r):
        d = None
        for (ax, ay), (bx, by) in zip(pts[:-1], pts[1:]):
            s = self.segment(ax, ay, bx, by, r)
            d = s if d is None else np.minimum(d, s)
        return d

    def polygon(self, pts):
        """Exact signed distance to a simple polygon (negative inside)."""
        x, y = self.x, self.y
        n = len(pts)
        d = np.full(x.shape, np.inf)
        sign = np.ones(x.shape)
        for i in range(n):
            ax, ay = pts[i]
            bx, by = pts[i - 1]
            ex, ey = bx - ax, by - ay
            wx, wy = x - ax, y - ay
            h = np.clip((wx * ex + wy * ey) / (ex * ex + ey * ey), 0, 1)
            d = np.minimum(d, (wx - ex * h) ** 2 + (wy - ey * h) ** 2)
            c1 = y >= ay
            c2 = y < by
            c3 = ex * wy > ey * wx
            flip = (c1 & c2 & c3) | (~c1 & ~c2 & ~c3)
            sign = np.where(flip, -sign, sign)
        return sign * np.sqrt(d)

    def arc(self, cx, cy, r, a0, a1, width):
        """Stroke of a circular arc from angle a0 to a1 (radians, counter-clockwise), round caps."""
        x, y = self.x - cx, self.y - cy
        ang = np.arctan2(y, x)
        span = (a1 - a0) % (2 * math.pi)
        rel = (ang - a0) % (2 * math.pi)
        on = rel <= span
        d_ring = np.abs(np.hypot(x, y) - r)
        p0 = (r * math.cos(a0), r * math.sin(a0))
        p1 = (r * math.cos(a0 + span), r * math.sin(a0 + span))
        d_caps = np.minimum(np.hypot(x - p0[0], y - p0[1]), np.hypot(x - p1[0], y - p1[1]))
        return np.where(on, d_ring, d_caps) - width / 2

    def star(self, cx, cy, r_out, r_in, n, rot=0.0):
        pts = []
        for i in range(2 * n):
            rr = r_out if i % 2 == 0 else r_in
            a = rot + math.pi / 2 + i * math.pi / n
            pts.append((cx + rr * math.cos(a), cy + rr * math.sin(a)))
        return self.polygon(pts)

    def ring(self, cx, cy, r, width):
        """A full circular band of the given width centred on radius r."""
        return np.abs(np.hypot(self.x - cx, self.y - cy) - r) - width / 2

    def lens(self, cx, cy, hw, hh, angle=0.0):
        """Almond (vesica) shape with pointed ends at (+-hw, 0) and half-height hh: two intersecting circles."""
        x, y = self._local(cx, cy, angle)
        c = (hw * hw - hh * hh) / (2 * hh)  # circle centres sit at (0, +-c)
        r = c + hh
        return np.maximum(np.hypot(x, y - c), np.hypot(x, y + c)) - r

    def tapered(self, ax, ay, r1, bx, by, r2):
        """Exact distance to an uneven capsule: a disc of radius r1 at A joined to a disc of radius r2 at B by
        their common tangents (teardrops, tapered strokes, rays). Requires |r1 - r2| < |AB|."""
        h = max(math.hypot(bx - ax, by - ay), 1e-9)
        ux, uy = (bx - ax) / h, (by - ay) / h  # local +y axis
        px, py = self.x - ax, self.y - ay
        ly = px * ux + py * uy
        lx = np.abs(px * uy - py * ux)
        b = (r1 - r2) / h
        a = math.sqrt(max(1.0 - b * b, 0.0))
        k = -b * lx + a * ly
        return np.where(k < 0, np.hypot(lx, ly) - r1,
                        np.where(k > a * h, np.hypot(lx, ly - h) - r2, lx * a + ly * b - r1))

    def triangle(self, a, b, c):
        return self.polygon([a, b, c])

    def capsules(self, pts, r):
        """Union of round-capped segments through `pts` (alias of polyline, for readability)."""
        return self.polyline(pts, r)

    def _local(self, cx, cy, angle):
        x, y = self.x - cx, self.y - cy
        if angle:
            c, s = math.cos(-angle), math.sin(-angle)
            x, y = x * c - y * s, x * s + y * c
        return x, y

    # -- colour fields ---------------------------------------------------------------------------
    def linear(self, c0, c1, angle=math.pi / 2, lo=-1.0, hi=1.0):
        """Linear gradient from c0 to c1 along `angle` (default: bottom to top)."""
        t = (self.x * math.cos(angle) + self.y * math.sin(angle) - lo) / (hi - lo)
        t = np.clip(t, 0, 1)[..., None]
        return np.asarray(c0)[None, None, :] * (1 - t) + np.asarray(c1)[None, None, :] * t

    def radial(self, c0, c1, cx=0.0, cy=0.0, r=1.0):
        t = np.clip(np.hypot(self.x - cx, self.y - cy) / r, 0, 1)[..., None]
        return np.asarray(c0)[None, None, :] * (1 - t) + np.asarray(c1)[None, None, :] * t


def union(*ds):
    out = ds[0]
    for d in ds[1:]:
        out = np.minimum(out, d)
    return out


def subtract(a, b):
    return np.maximum(a, -b)


def intersect(a, b):
    return np.maximum(a, b)


def smooth_union(a, b, k):
    h = np.clip(0.5 + 0.5 * (b - a) / k, 0, 1)
    return b * (1 - h) + a * h - k * h * (1 - h)


def hexcol(s, alpha=None):
    s = s.lstrip("#")
    c = tuple(int(s[i:i + 2], 16) / 255 for i in (0, 2, 4))
    return c
