"""Draw the art of the support menu (ST14SupportScreen): the emblems of the four sponsorships, the icons of the perks, the
sheets, frames and plates. Nothing is taken from anywhere, all of it is worked out here.

Usage: py Tools/_ST14/gen_support_art.py <repo root>

Writes into Resources/Textures/_ST14/Interface/Support, needs pillow and numpy.

Emblems and icons come in several sizes: the client has no mipmaps and takes the one next to the size on the screen, see
ST14SupportArt. Sheets are drawn at twice their size in canvas units, their corners must be told to ST14SupportArt.
"""
import math
import sys
from concurrent.futures import ProcessPoolExecutor
from pathlib import Path

import numpy as np
from PIL import Image, ImageDraw, ImageFilter

# ---------------------------------------------------------------------------------------------------------------- emblems

EMBLEM_WIDTHS = (800, 400, 200)
H = 1000            # twice the height of the largest picture
RATIO = 1.6
W = int(H * RATIO)
PX = 2 / H          # one pixel: a picture is 2 high and 3.2 wide with the middle at 0, 0
BRUSH = np.asarray(Image.fromarray((np.random.default_rng(7).random((H, W // 24)) * 255).astype(np.uint8))
                   .resize((W, H), Image.BICUBIC), np.float32) / 255 - 0.5

METAL = {
    "bronze": ["#150803", "#4E220C", "#96501F", "#D68C4E", "#F6C592", "#FFF3E2"],
    "silver": ["#0C1015", "#39434F", "#7F8D9B", "#BECAD6", "#EAF0F6", "#FFFFFF"],
    "gold": ["#1C0E02", "#603906", "#B07713", "#EDB93A", "#FFE591", "#FFFCEB"],
    "steel": ["#07090C", "#1F262E", "#424D59", "#6F7B88", "#A5B0BC", "#EDF2F7"],
}

SHIELD = [(-0.36, -0.76), (0.36, -0.76), (0.62, -0.52), (0.62, 0.16), (0.0, 0.80), (-0.62, 0.16), (-0.62, -0.52)]


def rgb(text):
    return np.array([int(text[i:i + 2], 16) / 255 for i in (1, 3, 5)], np.float32)


def smooth(a, b, x):
    t = np.clip((x - a) / (b - a), 0, 1)
    return t * t * (3 - 2 * t)


def ramp(stops, v):
    at = np.linspace(0, 1, len(stops))
    colours = np.array([rgb(s) for s in stops])
    return np.stack([np.interp(np.clip(v, 0, 1), at, colours[:, c]) for c in range(3)], -1).astype(np.float32)


class Piece:
    """The distances to a polygon in a box around it, negative inside"""

    def __init__(self, points, room=0.10):
        p = np.asarray(points, np.float32)
        lo, hi = p.min(0) - room, p.max(0) + room
        x0, x1 = max(0, int((lo[0] + RATIO) / PX)), min(W, int((hi[0] + RATIO) / PX) + 1)
        y0, y1 = max(0, int((lo[1] + 1) / PX)), min(H, int((hi[1] + 1) / PX) + 1)
        y, x = np.mgrid[y0:y1, x0:x1].astype(np.float32)
        self.x = x = (x + 0.5) * PX - RATIO
        self.y = y = (y + 0.5) * PX - 1
        self.box = (slice(y0, y1), slice(x0, x1))

        best = np.full(x.shape, 1e9, np.float32)
        sign = np.ones(x.shape, np.float32)
        for i in range(len(p)):
            (ax, ay), (bx, by) = p[i], p[i - 1]
            ex, ey, wx, wy = bx - ax, by - ay, x - ax, y - ay
            t = np.clip((wx * ex + wy * ey) / (ex * ex + ey * ey + 1e-12), 0, 1)
            best = np.minimum(best, (wx - ex * t) ** 2 + (wy - ey * t) ** 2)
            a, b, c = y >= ay, y < by, ex * wy > ey * wx
            sign = np.where((a & b & c) | (~a & ~b & ~c), -sign, sign)
        self.d = sign * np.sqrt(best)

    def cover(self, grow=0.0):
        """How much of a pixel lies inside, the outline moved out by grow"""
        return np.clip(-(self.d - grow) / PX + 0.5, 0, 1)


def light(height):
    """A studio light on a height map"""
    gy, gx = np.gradient(height, PX)
    nz = 1 / np.sqrt(gx * gx + gy * gy + 1)
    nx, ny = -gx * nz, -gy * nz

    def lobe(x, y, z, power):
        return np.clip((nx * x + ny * y + nz * z) / math.sqrt(x * x + y * y + z * z), 0, 1) ** power

    v = 0.22 + 0.46 * lobe(-0.35, -0.80, 0.50, 1.6) + 0.60 * lobe(-0.30, -0.62, 0.72, 22) + 0.20 * lobe(0.65, 0.65, 0.35, 3)
    # the dark line of the horizon makes metal look like metal
    return v - 0.20 * np.exp(-((ny - 0.20) / 0.12) ** 2) * smooth(0.05, 0.3, np.abs(ny))


class Emblem:
    def __init__(self):
        self.rgb = np.zeros((H, W, 3), np.float32)
        self.a = np.zeros((H, W), np.float32)

    def over(self, box, colour, a):
        old, was = self.rgb[box], self.a[box]
        out = a + was * (1 - a)
        keep = np.where(out > 1e-5, out, 1)[..., None]
        self.rgb[box] = (colour * a[..., None] + old * (was * (1 - a))[..., None]) / keep
        self.a[box] = out

    def dark(self, piece, strength, grow=0.0):
        self.over(piece.box, np.zeros(piece.d.shape + (3,), np.float32), piece.cover(grow) * strength)

    def shadow(self, points, off, soft, strength):
        p = Piece([(x, y + off) for x, y in points], 0.02 + soft * 3)
        mask = Image.fromarray((p.cover() * 255).astype(np.uint8)).filter(ImageFilter.GaussianBlur(soft / PX))
        self.over(p.box, np.zeros(p.d.shape + (3,), np.float32), np.asarray(mask, np.float32) / 255 * strength)

    def metal(self, points, kind, bevel=0.03, bright=0.0, line=0.006, shadow=None):
        """A piece of metal with a round edge"""
        if shadow:
            self.shadow(points, *shadow)
        p = Piece(points, 0.03)
        inside = np.clip(-p.d, 0, bevel) / bevel
        v = light(bevel * np.sin(inside * math.pi / 2) * 1.05) + bright
        # a broad sheen over the flat of it, and the marks of a brush
        v = v + 0.10 * np.cos((p.x * 0.55 + p.y) * 3.1 + 0.5) + BRUSH[p.box] * 0.04
        if line:
            self.dark(p, 0.85, line)
        self.over(p.box, ramp(METAL[kind], v), p.cover())

    def enamel(self, points, dark, bright, middle, scale):
        """A glossy field with rays engraved under it"""
        p = Piece(points, 0.02)
        x, y = (p.x - middle[0]) / scale, (p.y - middle[1]) / scale
        r = np.sqrt(x * x + y * y)
        base = rgb(dark) + (rgb(bright) - rgb(dark)) * (np.clip(1.10 - r * 1.05, 0, 1) * (1 - 0.30 * smooth(-0.6, 0.8, y)))[..., None]
        base = base * (1 + 0.10 * np.cos(np.arctan2(y, x) * 36) * smooth(0.05, 0.4, r))[..., None]
        # it lies deeper than the rim
        base = base * (0.40 + 0.60 * smooth(0, 0.05, -p.d))[..., None]
        shine = 0.16 * smooth(0.08, -0.55, y + 0.35 * x * x) * smooth(0, 0.03, -p.d - 0.012)
        self.over(p.box, np.clip(base + shine[..., None], 0, 1), p.cover())

    def star(self, cx, cy, r, kind):
        """Ten facets"""
        points = [(cx + math.cos(-math.pi / 2 + i * math.pi / 5) * r * (0.42 if i % 2 else 1),
                   cy + math.sin(-math.pi / 2 + i * math.pi / 5) * r * (0.42 if i % 2 else 1)) for i in range(10)]
        self.shadow(points, 0.02, 0.02, 0.85)
        p = Piece(points, 0.04)
        self.dark(p, 0.9, 0.010)
        x, y = p.x - cx, p.y - cy
        facet = np.floor(((np.arctan2(y, x) + math.pi / 2) % (2 * math.pi)) / (math.pi / 5)).astype(int)
        v = np.zeros(p.d.shape, np.float32)
        for i in range(10):
            lean = -math.pi / 2 + (i + 0.5) * math.pi / 5 + (-0.9 if i % 2 else 0.9)
            v[facet == i] = 0.52 + 0.40 * (-0.45 * math.cos(lean) - 0.85 * math.sin(lean))
        v = v + 0.12 * (1 - np.sqrt(x * x + y * y) / r) + 0.25 * np.clip(1 - np.abs(-p.d - 0.010) / 0.010, 0, 1)
        self.over(p.box, ramp(METAL[kind], v), p.cover())

    def image(self):
        out = np.dstack([np.clip(self.rgb, 0, 1), np.clip(self.a, 0, 1)])
        return Image.fromarray((out * 255 + 0.5).astype(np.uint8), "RGBA")


def place(points, dx=0.0, dy=0.0, turn=0.0, flip=False, scale=1.0):
    c, s = math.cos(turn), math.sin(turn)
    out = []
    for x, y in points:
        x, y = x * scale, y * scale
        x, y = x * c - y * s + dx, x * s + y * c + dy
        out.append((-x if flip else x, y))
    return out[::-1] if flip else out


def inset(points, by):
    """The same outline, smaller all round"""
    p = [np.array(q, float) for q in points]
    out = []
    for i in range(len(p)):
        a, b, c = p[i - 1], p[i], p[(i + 1) % len(p)]
        n1 = np.array([-(b - a)[1], (b - a)[0]])
        n2 = np.array([-(c - b)[1], (c - b)[0]])
        n1, n2 = n1 / np.linalg.norm(n1), n2 / np.linalg.norm(n2)
        m = (n1 + n2) / np.linalg.norm(n1 + n2)
        out.append(tuple(b + m * by / max(0.3, m @ n1)))
    return out


def leaf(length, width):
    top = [(length * t, -width * math.sin(math.pi * t ** 0.75)) for t in np.linspace(0, 1, 10)]
    bottom = [(length * t, width * math.sin(math.pi * t ** 0.75)) for t in np.linspace(1, 0, 10)[1:-1]]
    return top + bottom


def laurel(emblem, kind, line, size, count):
    """Two branches from the foot of the shield up its sides, leaves in pairs along a stem"""
    points = np.array(line, float)
    way = np.r_[0, np.cumsum(np.linalg.norm(np.diff(points, axis=0), axis=1))]

    def at(s):
        return np.array([np.interp(s, way, points[:, 0]), np.interp(s, way, points[:, 1])])

    fine = [at(s) for s in np.linspace(0, way[-1] * 0.985, 40)]
    sides = []
    for i, q in enumerate(fine):
        a, b = fine[max(0, i - 1)], fine[min(len(fine) - 1, i + 1)]
        n = np.array([-(b - a)[1], (b - a)[0]])
        sides.append((q, n / np.linalg.norm(n) * 0.013 * (1 - 0.5 * i / len(fine))))
    stem = [tuple(q + n) for q, n in sides] + [tuple(q - n) for q, n in sides[::-1]]

    for flip in (False, True):
        emblem.metal(place(stem, flip=flip), kind, 0.012, -0.05, shadow=(0.008, 0.010, 0.5))
        for i in range(count):
            k = i / (count - 1)
            s = way[-1] * k
            here = at(s)
            ahead = at(min(way[-1], s + 0.05)) - at(max(0, s - 0.05))
            along = math.atan2(ahead[1], ahead[0])
            long = size * (0.80 + 0.30 * math.sin(math.pi * (0.15 + 0.7 * k)))
            for side in (-1, 1) if i < count - 1 else (-1, 1, 0):
                emblem.metal(place(leaf(long, long * 0.20), here[0], here[1], along + side * 0.50, flip), kind, 0.030, 0.05,
                             shadow=(0.008, 0.010, 0.6))


def wings(emblem, back, front):
    """Blades stepped down from the longest at the top, a darker row looks out from under them"""
    for kind, shift, length, bright in ((back, 0.060, 0.93, -0.06), (front, 0.0, 1.0, 0.05)):
        for flip in (False, True):
            for i in range(5)[::-1]:
                size = (1.18 - 0.17 * i) * length
                thick = 0.150 - 0.008 * i
                blade = [(0, 0), (size * 0.72, -0.045), (size, -0.150 + 0.018 * i), (size - 0.10, thick * 0.62),
                         (size * 0.55, thick * 0.95), (0, thick)]
                emblem.metal(place(blade, 0.36 + 0.02 * i, -0.50 + 0.170 * i + shift, -0.20 + 0.085 * i, flip), kind, 0.030, bright,
                             shadow=(0.012, 0.014, 0.6))


def draw_emblem(tier):
    """0 is no subscription: a bare shield"""
    emblem = Emblem()
    kind = ("steel", "bronze", "silver", "gold", "gold")[tier]
    dark, bright = (("#07090C", "#242B34"), ("#140905", "#8A431B"), ("#070D15", "#456A93"), ("#1D0E02", "#B9690C"), ("#1C0205", "#D02226"))[tier]
    scale, dy = (0.90, 0.06) if tier == 4 else (1.0, 0.0)
    if tier == 4:
        wings(emblem, "steel", "silver")
        laurel(emblem, kind, [(0.10 * scale, 0.90 * scale + dy * 0.6), (0.42 * scale, 0.72 * scale + dy), (0.68 * scale, 0.45 * scale + dy)], 0.24 * scale, 5)
    if tier == 3:
        laurel(emblem, kind, [(0.10, 0.90), (0.42, 0.72), (0.70, 0.42), (0.86, 0.05), (0.90, -0.32)], 0.24, 9)

    outer = place(SHIELD, 0, dy, scale=scale)
    emblem.metal(outer, kind, 0.050 * scale, 0.03, shadow=(0.03, 0.04, 0.85))
    emblem.dark(Piece(inset(outer, 0.064 * scale), 0.02), 0.78)
    emblem.metal(inset(outer, 0.076 * scale), "steel" if tier < 3 else kind, 0.022 * scale, -0.03, line=0)
    emblem.enamel(inset(outer, 0.114 * scale), dark, bright, (0, dy - 0.10 * scale), scale)

    count = min(tier, 3)
    k = (1, 1.06, 1.0, 0.92, 0.86)[tier] * scale
    w, h, t, step = 0.375 * k, 0.205 * k, 0.128 * k, 0.192 * k
    top = dy + (0, -0.11, -0.10, -0.10, 0.0)[tier] * scale - ((count - 1) * step + h + t) / 2
    for i in range(count):
        chevron = [(-w, h), (0, 0), (w, h), (w, h + t), (0, t), (-w, h + t)]
        emblem.metal(place(chevron, 0, top + i * step), kind, 0.030 * scale, 0.10, shadow=(0.014, 0.016, 0.8))
    if tier == 4:
        emblem.star(0, dy - 0.68 * scale, 0.31, "gold")
    return emblem.image()


# ------------------------------------------------------------------------------------------------------------------ icons

ICON = 1024
U = ICON / 32  # icons are laid out on 32 units
ICON_WIDTHS = (64, 32)


def box(*v):
    return [x * U for x in v]


def pts(*v):
    return [(v[i] * U, v[i + 1] * U) for i in range(0, len(v), 2)]


def icon(draw):
    image = Image.new("L", (ICON, ICON), 0)
    draw(ImageDraw.Draw(image))
    return image


def chat(d):
    d.rounded_rectangle(box(3, 5, 29, 23), 4 * U, fill=255)
    d.polygon(pts(8, 22, 8, 29, 15.5, 22), fill=255)
    for x in (10, 16, 22):
        d.ellipse(box(x - 1.9, 12.1, x + 1.9, 15.9), fill=0)


def ghost(d):
    d.pieslice(box(6, 3, 26, 23), 180, 360, fill=255)
    d.rectangle(box(6, 13, 26, 25), fill=255)
    for i in range(3):
        d.ellipse(box(6 + i * 20 / 3, 22.2, 6 + (i + 1) * 20 / 3, 28.8), fill=255)
    for i in (1, 2):
        x = 6 + i * 20 / 3
        d.ellipse(box(x - 1.5, 25.6, x + 1.5, 30), fill=0)
    d.ellipse(box(10.2, 11, 14.2, 16.4), fill=0)
    d.ellipse(box(17.8, 11, 21.8, 16.4), fill=0)


def tag(d):
    d.polygon(pts(15.5, 3.5, 28.5, 3.5, 28.5, 16.5, 15.8, 29.2, 2.8, 16.2), fill=255)
    d.ellipse(box(21.2, 6.8, 25.2, 10.8), fill=0)
    for off in (0, 4.6):
        d.line(pts(9.6 + off, 16 - off, 16.4 + off, 22.8 - off), fill=0, width=int(1.9 * U))


def figurine(d):
    d.ellipse(box(12.4, 2.4, 19.6, 9.6), fill=255)
    d.polygon(pts(10.2, 10.8, 21.8, 10.8, 23.6, 13, 22.2, 18.6, 19.8, 18.2, 19.4, 24.2, 12.6, 24.2, 12.2, 18.2, 9.8, 18.6, 8.4, 13), fill=255)
    d.line(pts(16, 18.6, 16, 24.2), fill=0, width=int(1.2 * U))
    d.rounded_rectangle(box(7.4, 25.4, 24.6, 27.4), 0.8 * U, fill=255)
    d.rounded_rectangle(box(5.4, 27.4, 26.6, 30), 0.8 * U, fill=255)


def cosmetics(d):
    # a helmet with its visor
    d.pieslice(box(4.5, 4, 27.5, 27), 180, 360, fill=255)
    d.rectangle(box(4.5, 15.3, 27.5, 20), fill=255)
    d.polygon(pts(4.5, 19.8, 11.4, 19.8, 11.4, 27.8, 7, 26), fill=255)
    d.polygon(pts(27.5, 19.8, 20.6, 19.8, 20.6, 27.8, 25, 26), fill=255)
    d.rounded_rectangle(box(8, 13.8, 24, 18.4), 1.6 * U, fill=0)
    d.rectangle(box(15.1, 4, 16.9, 11.4), fill=0)


def mention(d):
    d.polygon([((16 + math.cos(-math.pi / 2 + i * math.pi / 5) * (5.7 if i % 2 else 13.4)) * U,
                (16.8 + math.sin(-math.pi / 2 + i * math.pi / 5) * (5.7 if i % 2 else 13.4)) * U) for i in range(10)], fill=255)


def role(d):
    d.polygon(pts(16, 2.6, 27.4, 6.6, 27.4, 15.4, 16, 29.6, 4.6, 15.4, 4.6, 6.6), fill=255)
    d.line(pts(10.4, 14.8, 14.6, 19, 21.8, 11), fill=0, width=int(2.6 * U), joint="curve")


def channel(d):
    for x in (12, 21):
        d.line(pts(x + 1.2, 4, x - 2.6, 28), fill=255, width=int(3 * U))
    for y in (11.4, 20.6):
        d.line(pts(4, y, 28, y), fill=255, width=int(3 * U))


def early(d):
    # a key
    d.ellipse(box(3, 9.5, 16, 22.5), fill=255)
    d.ellipse(box(6.7, 13.2, 12.3, 18.8), fill=0)
    d.rectangle(box(14.6, 14.3, 29, 17.7), fill=255)
    d.rectangle(box(21.2, 17, 23.8, 22), fill=255)
    d.rectangle(box(26.2, 17, 29, 23.4), fill=255)


def lock(d):
    d.arc(box(8.6, 3, 23.4, 21), 180, 360, fill=255, width=int(3.2 * U))
    d.rectangle(box(8.6, 11.6, 11.8, 15.5), fill=255)
    d.rectangle(box(20.2, 11.6, 23.4, 15.5), fill=255)
    d.rounded_rectangle(box(5, 14, 27, 29.5), 2.4 * U, fill=255)
    d.ellipse(box(13.8, 18, 18.2, 22.4), fill=0)
    d.polygon(pts(15, 21, 17, 21, 17.9, 26, 14.1, 26), fill=0)


def tick(d):
    d.line(pts(5, 17, 13, 25, 27.4, 8.4), fill=255, width=int(4.2 * U), joint="curve")


def everything(d):
    # all of the tier below
    d.rounded_rectangle(box(13.9, 5, 18.1, 27), U, fill=255)
    d.rounded_rectangle(box(5, 13.9, 27, 18.1), U, fill=255)


def link(d):
    d.polygon(pts(4, 8, 14, 8, 14, 11.2, 7.2, 11.2, 7.2, 24.8, 20.8, 24.8, 20.8, 18, 24, 18, 24, 28, 4, 28), fill=255)
    d.polygon(pts(17, 4, 28, 4, 28, 15, 24.2, 11.2, 15.6, 19.8, 12.2, 16.4, 20.8, 7.8), fill=255)


def back(d):
    d.line(pts(19.5, 5, 8.5, 16, 19.5, 27), fill=255, width=int(3.8 * U), joint="curve")
    for x, y in ((19.5, 5), (19.5, 27)):
        d.ellipse(box(x - 1.9, y - 1.9, x + 1.9, y + 1.9), fill=255)


def go(d):
    d.line(pts(12.5, 5, 23.5, 16, 12.5, 27), fill=255, width=int(3.8 * U), joint="curve")
    for x, y in ((12.5, 5), (12.5, 27)):
        d.ellipse(box(x - 1.9, y - 1.9, x + 1.9, y + 1.9), fill=255)


def soon(d):
    d.ellipse(box(3, 3, 29, 29), fill=255)
    d.ellipse(box(6.4, 6.4, 25.6, 25.6), fill=0)
    d.line(pts(16, 9.4, 16, 16.4, 21, 19.4), fill=255, width=int(3 * U), joint="curve")


ICONS = (chat, ghost, tag, figurine, cosmetics, mention, role, channel, early, lock, tick, everything, link, back, go, soon)

# ----------------------------------------------------------------------------------------------------------------- sheets

CUT = 48     # the cut corner of a sheet, 24 canvas units
EDGE = 56    # its patch margin


def cover(size, points):
    """A polygon with smooth edges, drawn eight times larger"""
    k = 8
    image = Image.new("L", (size[0] * k, size[1] * k), 0)
    ImageDraw.Draw(image).polygon([(x * k, y * k) for x, y in points], fill=255)
    return np.asarray(image.resize(size, Image.BOX), np.float32) / 255


def cut_box(w, h, cut, off=0.0, both=True):
    """A box without its bottom right corner, and without the top left one"""
    c = cut + off * (math.sqrt(2) - 1)
    lo, right, bottom = off, w - off, h - off
    first = [(c, lo)] if both else [(lo, lo)]
    last = [(lo, c)] if both else []
    return first + [(right, lo), (right, h - c), (w - c, bottom), (lo, bottom)] + last


def sheet(colour, alpha, name, out):
    """Colour 0 to 1 by row or for the whole, alpha by pixel, with a little noise against stripes in the dark"""
    h, w = alpha.shape
    colour = np.broadcast_to(np.asarray(colour, np.float32).reshape(-1, 1, 3), (h, w, 3)).copy() * 255
    noise = np.random.default_rng(11).random((h, w, 1)).astype(np.float32) - 0.5
    data = np.dstack([np.clip(colour + noise * (colour < 254), 0, 255) + 0.5, alpha[..., None] * 255 + 0.5]).astype(np.uint8)
    save(Image.fromarray(data, "RGBA"), name, out)


def rows(h, top, bottom, edge=0):
    """A colour for each row, the fade between the patch margins"""
    t = np.clip((np.arange(h) - edge) / max(1, h - 2 * edge - 1), 0, 1)[:, None]
    return rgb(top) * (1 - t) + rgb(bottom) * t


def draw_sheets(out):
    w, h = EDGE * 2 + 16, EDGE * 2 + 200
    whole = cover((w, h), cut_box(w, h, CUT))
    # dark glass, a white one to be coloured, frames of two widths
    sheet(rows(h, "#171A22", "#0C0E13", EDGE), whole * 0.95, "glass", out)
    small = EDGE * 2 + 16
    solid = cover((small, small), cut_box(small, small, CUT))
    sheet(rgb("#FFFFFF"), solid, "fill", out)
    for name, thick in (("line", 2.6), ("line_bold", 5.2)):
        sheet(rgb("#FFFFFF"), np.clip(solid - cover((small, small), cut_box(small, small, CUT, thick)), 0, 1), name, out)

    # plates of buttons and tabs: light from above, a bright edge at the top
    ph = EDGE * 2 + 8
    for name, both in (("plate", False), ("tab", True)):
        shape = cover((small, ph), cut_box(small, ph, CUT, both=both))
        shade = rows(ph, "#FFFFFF", "#C4C4C4")
        shade[:3] = 1
        shade[3:] *= 0.965
        sheet(shade, shape, name, out)

    # the foot of a sheet of glass, to be coloured
    sheet(rgb("#FFFFFF"), cover((small, small), cut_box(small, small, CUT, both=False)), "foot", out)

    # a rounded tile for icons and colours, a ring for numbers
    k = 8
    tile = Image.new("L", (32 * k, 32 * k), 0)
    ImageDraw.Draw(tile).rounded_rectangle((0, 0, 32 * k - 1, 32 * k - 1), 8 * k, fill=255)
    sheet(rgb("#FFFFFF"), np.asarray(tile.resize((32, 32), Image.BOX), np.float32) / 255, "tile", out)
    ring = Image.new("L", (72 * k, 72 * k), 0)
    ImageDraw.Draw(ring).ellipse((2 * k, 2 * k, 70 * k, 70 * k), outline=255, width=int(4.4 * k))
    sheet(rgb("#FFFFFF"), np.asarray(ring.resize((72, 72), Image.BOX), np.float32) / 255, "ring", out)

    # a line that fades out at both ends
    t = np.linspace(0, 1, 512)
    sheet(rgb("#FFFFFF"), np.broadcast_to(smooth(0, 0.35, t) * smooth(1, 0.65, t), (4, 512)).astype(np.float32), "fade", out)

    # beams of light that turn behind an emblem
    n = 512
    y, x = (np.mgrid[0:n, 0:n].astype(np.float32) + 0.5) / n * 2 - 1
    r, a = np.sqrt(x * x + y * y), np.arctan2(y, x)
    beams = 0.5 + 0.5 * np.cos(a * 12) + 0.35 * np.cos(a * 5 + 1.3) + 0.2 * np.cos(a * 19 + 0.4)
    sheet(rgb("#FFFFFF"), (np.clip(beams, 0, 1.4) / 1.4 * smooth(1.0, 0.25, r) * smooth(0.02, 0.2, r)).astype(np.float32), "beams", out)


# ------------------------------------------------------------------------------------------------------------------ files

LICENSE = """- files: [{files}]
  license: "Custom"
  copyright: "(c) Starborne Troopers. All rights reserved."
  source: "https://github.com/Starborne-Troopers-SS14/Starborne-Troopers-SS14"
"""


def save(image, name, out):
    image.save(out / f"{name}.png", optimize=True)
    (out / f"{name}.png.yml").write_text("sample:\n  filter: true\n", encoding="utf-8", newline="\n")


def emblem_files(job):
    tier, out = job
    image = draw_emblem(tier)
    for width in EMBLEM_WIDTHS:
        save(image.resize((width, round(width / RATIO)), Image.LANCZOS), f"tier_{tier}_{width}", out)


def main():
    out = Path(sys.argv[1]) / "Resources/Textures/_ST14/Interface/Support"
    out.mkdir(parents=True, exist_ok=True)
    with ProcessPoolExecutor(5) as pool:
        list(pool.map(emblem_files, [(tier, out) for tier in range(5)]))

    for draw in ICONS:
        mask = icon(draw)
        for width in ICON_WIDTHS:
            small = mask.resize((width, width), Image.LANCZOS)
            white = Image.new("L", small.size, 255)
            save(Image.merge("RGBA", (white, white, white, small)), f"icon_{draw.__name__}_{width}", out)

    draw_sheets(out)
    names = ", ".join(f'"{p.name}"' for p in sorted(out.glob("*.png")))
    (out / "attributions.yml").write_text(LICENSE.format(files=names), encoding="utf-8", newline="\n")
    print(len(list(out.glob("*.png"))), "pictures in", out)


if __name__ == "__main__":
    main()
