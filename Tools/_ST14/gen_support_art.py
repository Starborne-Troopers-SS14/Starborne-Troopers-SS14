"""Draw the art of the support menu (ST14SupportScreen): the emblems of the four sponsorships, the windows of their cards in
their metals, the rays and the print of their posters, the seal of the news band, the icons of the perks and of the pages.

Usage: py Tools/_ST14/gen_support_art.py <repo root>

Writes into Resources/Textures/_ST14/Interface/Support, needs pillow and numpy.

The eagle and the wings of the emblems follow the outlines of those of Terran Command, the windows and the seal are made from
its pictures in Interface/Hub/UI. The rest is worked out here. No drawn characters in this menu, that is on purpose.

Emblems and icons come in several sizes: the client has no mipmaps and takes the one next to the size on the screen, see
ST14SupportArt. Everything else is drawn at twice its size in canvas units.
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
    "crimson": ["#120203", "#430A0C", "#86181A", "#C23A33", "#EE8F7E", "#FFEDE7"],
}

# the plate of the emblems of Terran Command, without its top left and bottom right corners
PLATE = [(-0.38, -0.80), (0.80, -0.80), (0.80, 0.38), (0.38, 0.80), (-0.80, 0.80), (-0.80, -0.38)]

# the outline of the eagle of the Federation, from the emblem in Hub/UI/loading_background.png, one unit is half its height
EAGLE = [((x - 680) / 479, (y - 551) / 479) for x, y in (
    (574, 72), (784, 72), (800, 330), (900, 318), (1010, 297), (1138, 266), (1186, 418), (1100, 452), (1100, 602), (1028, 628),
    (992, 474), (948, 490), (948, 634), (878, 662), (846, 514), (796, 530), (762, 852), (808, 882), (802, 950), (750, 976),
    (744, 1030), (616, 1030), (610, 976), (556, 950), (550, 882), (598, 852), (564, 530), (514, 514), (482, 662), (412, 634),
    (412, 490), (368, 474), (332, 628), (260, 602), (260, 452), (174, 418), (222, 266), (350, 297), (460, 318), (558, 330),
    (560, 264), (454, 248), (490, 118), (574, 118))]

# the feathers of the right wing of the Mobile Infantry, from Lobby/Backgrounds/mi_logo.png: 0 to 1 from the body outwards
# and down
FEATHERS = [[((x - 118) / 1660, (y - 14) / 1660) for x, y in feather] for feather in (
    ((270, 140), (255, 78), (275, 14), (860, 183), (850, 208), (872, 226), (1265, 292), (1256, 342), (1778, 458), (1700, 468),
     (1640, 466), (1070, 372), (1085, 350), (1062, 326), (660, 268), (690, 216), (668, 202), (438, 202), (450, 296), (118, 296),
     (118, 176)),
    ((473, 237), (636, 237), (622, 262), (620, 292), (1032, 352), (1022, 398), (1536, 488), (1200, 532), (1150, 534), (826, 438),
     (860, 410), (848, 386), (480, 266)),
    ((490, 306), (806, 406), (780, 428), (772, 455), (1076, 546), (880, 574), (848, 574), (584, 432), (614, 430), (614, 398),
     (476, 322)),
    ((380, 328), (416, 328), (536, 394), (506, 398), (506, 432), (756, 564), (486, 580), (400, 440), (436, 440), (436, 402)),
    ((134, 330), (342, 330), (388, 402), (350, 424), (455, 595), (134, 428)))]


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

    def metal(self, points, kind, bevel=0.03, bright=0.0, line=0.006, shadow=None, cut=0.0):
        """A piece of metal with a round edge, or with a flat one as steep as told"""
        if shadow:
            self.shadow(points, *shadow)
        p = Piece(points, 0.03)
        inside = np.clip(-p.d, 0, bevel) / bevel
        v = light(bevel * (inside * cut if cut else np.sin(inside * math.pi / 2) * 1.05)) + bright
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


def wings(emblem, kind, x, y, wide, high, lift):
    """The wings of the Mobile Infantry, raised: x and y are where the upper edge meets the body"""
    for flip in (False, True):
        for feather in FEATHERS[::-1]:
            points = [(x + u * wide, y + v * high - u * lift) for u, v in feather]
            emblem.metal(place(points, flip=flip), kind, 0.026, 0.05, shadow=(0.014, 0.016, 0.7), cut=1.0)


def draw_emblem(tier):
    """0 is no subscription: the plate in dark steel, the eagle hardly stands out from it"""
    emblem = Emblem()
    frame, eagle = (("steel", "steel"), ("bronze", "bronze"), ("silver", "silver"), ("gold", "gold"), ("gold", "gold"))[tier]
    dark, bright = (("#07090C", "#20262E"), ("#120703", "#6E3312"), ("#060C15", "#3D618C"), ("#0B0906", "#3A2B12"), ("#1C0205", "#C41E22"))[tier]
    scale, dy = (0.80, 0.08) if tier == 4 else (0.90, -0.02) if tier == 3 else (1.0, 0.0)
    if tier == 4:
        wings(emblem, "silver", 0.46, -0.30, 1.10, 3.10, 1.22)
        laurel(emblem, frame, [(0.12, 0.90), (0.48, 0.86), (0.80, 0.62)], 0.22, 5)
    if tier == 3:
        laurel(emblem, frame, [(0.14, 0.89), (0.56, 0.85), (0.90, 0.58), (1.05, 0.20), (1.08, -0.22), (0.98, -0.58)], 0.24, 11)

    outer = place(PLATE, 0, dy, scale=scale)
    emblem.metal(outer, frame, 0.045 * scale, 0.03, shadow=(0.03, 0.04, 0.85))
    emblem.dark(Piece(inset(outer, 0.074 * scale), 0.02), 0.80)
    emblem.metal(inset(outer, 0.086 * scale), frame, 0.016 * scale, -0.08, line=0)
    emblem.enamel(inset(outer, 0.114 * scale), dark, bright, (0, dy - 0.10 * scale), scale)

    bird = place(EAGLE, 0, dy + 0.01, scale=0.60 * scale)
    emblem.metal(bird, eagle, 0.046 * scale, -0.16 if tier == 0 else 0.04, shadow=(0.026, 0.024, 0.9), cut=1.15)
    if tier == 4:
        emblem.star(0, dy - 0.93 * scale, 0.25, "gold")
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


def go(d):
    d.line(pts(12.5, 5, 23.5, 16, 12.5, 27), fill=255, width=int(3.8 * U), joint="curve")
    for x, y in ((12.5, 5), (12.5, 27)):
        d.ellipse(box(x - 1.9, y - 1.9, x + 1.9, y + 1.9), fill=255)


def soon(d):
    d.ellipse(box(3, 3, 29, 29), fill=255)
    d.ellipse(box(6.4, 6.4, 25.6, 25.6), fill=0)
    d.line(pts(16, 9.4, 16, 16.4, 21, 19.4), fill=255, width=int(3 * U), joint="curve")


def medal(d):
    # on its ribbon, a star is cut out of it
    d.polygon(pts(7.5, 2, 14, 2, 18.4, 12, 12.4, 14.5), fill=255)
    d.polygon(pts(24.5, 2, 18, 2, 13.6, 12, 19.6, 14.5), fill=255)
    d.ellipse(box(6.8, 11.2, 25.2, 29.6), fill=255)
    d.polygon([((16 + math.cos(-math.pi / 2 + i * math.pi / 5) * (2.7 if i % 2 else 6.4)) * U,
                (20.6 + math.sin(-math.pi / 2 + i * math.pi / 5) * (2.7 if i % 2 else 6.4)) * U) for i in range(10)], fill=0)


def eagle(d):
    d.polygon([((16 + x * 13.6) * U, (16 + y * 13.6) * U) for x, y in EAGLE], fill=255)


ICONS = (chat, ghost, tag, figurine, cosmetics, mention, role, channel, early, lock, tick, everything, link, go, soon)
TABS = (eagle, medal)

# ----------------------------------------------------------------------------------------------------------- frames, posters

# the metal of the windows of the four tiers
WINDOWS = ("bronze", "silver", "gold", "crimson")

# a poster in canvas units, drawn at twice that
POSTER = (424, 328)


def recast(picture, kind):
    """The brass of a frame of Terran Command cast in another metal, its leather stays"""
    data = np.asarray(picture.convert("RGBA"), np.float32) / 255
    v = data[..., :3] @ np.array([0.30, 0.59, 0.11], np.float32)
    metal = ramp(METAL[kind], 0.04 + v * 0.96)
    share = smooth(0.13, 0.26, v)[..., None]
    out = np.dstack([data[..., :3] * (1 - share) + metal * share, data[..., 3]])
    return Image.fromarray((np.clip(out, 0, 1) * 255 + 0.5).astype(np.uint8), "RGBA")


def grey(value, alpha):
    value = np.broadcast_to(value, alpha.shape)
    return Image.fromarray((np.clip(np.dstack([value, value, value, alpha]), 0, 1) * 255 + 0.5).astype(np.uint8), "RGBA")


def draw_poster(out):
    # the rays that turn behind an emblem, 16 of them
    n = 1024
    y, x = (np.mgrid[0:n, 0:n].astype(np.float32) + 0.5) / n * 2 - 1
    r, a = np.sqrt(x * x + y * y), np.arctan2(y, x)
    # the edge of a ray is a pixel wide wherever it is
    rays = np.clip(np.sin(a * 16) * r * n / 32 + 0.5, 0, 1)
    save(grey(np.float32(1), (rays * smooth(1.0, 0.97, r)).astype(np.float32)), "rays", out)

    # the print of a poster over them: dark corners, and dots that grow towards the edges
    w, h = POSTER[0] * 2, POSTER[1] * 2
    y, x = np.mgrid[0:h, 0:w].astype(np.float32) + 0.5
    off = np.sqrt(((x - w / 2) / (w / 2)) ** 2 + ((y - h * 0.44) / (h / 2)) ** 2)
    step = 15.0
    u, v = (x + y) / math.sqrt(2) / step, (x - y) / math.sqrt(2) / step
    dot = np.sqrt((u - np.round(u)) ** 2 + (v - np.round(v)) ** 2)
    size = 0.58 * smooth(0.55, 1.45, off)
    dots = np.clip((size - dot) * step + 0.5, 0, 1) * (size > 0.02)
    shade = np.maximum(0.62 * smooth(0.45, 1.5, off), 0.42 * dots + 0.45 * smooth(0.45, 1.5, off))
    save(grey(np.float32(0), shade.astype(np.float32)), "print", out)


def draw_chip(out):
    """A colour to pick: a plate without two of its corners, white where the colour comes through"""
    k, n, c = 8, 64, 14
    def shape(off):
        cut = c + off * (math.sqrt(2) - 1)
        points = [(cut, off), (n - off, off), (n - off, n - cut), (n - cut, n - off), (off, n - off), (off, cut)]
        image = Image.new("L", (n * k, n * k), 0)
        ImageDraw.Draw(image).polygon([(x * k, y * k) for x, y in points], fill=255)
        return np.asarray(image.resize((n, n), Image.BOX), np.float32) / 255

    whole, face = shape(0), shape(3)
    y = np.linspace(0, 1, n, dtype=np.float32)[:, None]
    edge = 0.78 - 0.40 * y
    save(grey(edge * (1 - face) + face, whole), "chip", out)


def draw_seal(ui, out):
    """The seal of the Federation from the loading screen, on dark glass"""
    picture = Image.open(ui / "loading_background.png").convert("RGB")
    n, side = 1120, 296
    middle = (960, 506.5)
    crop = picture.crop((round(middle[0] - side / 2), round(middle[1] - side / 2), round(middle[0] + side / 2), round(middle[1] + side / 2)))
    crop = crop.resize((n, n), Image.LANCZOS)
    y, x = (np.mgrid[0:n, 0:n].astype(np.float32) + 0.5) - n / 2
    mask = np.clip(141.5 * n / side - np.sqrt(x * x + y * y) + 0.5, 0, 1)
    data = np.dstack([np.asarray(crop, np.float32), mask * 255])
    save(Image.fromarray((data + 0.5).astype(np.uint8), "RGBA").resize((192, 192), Image.LANCZOS), "seal", out)


# ------------------------------------------------------------------------------------------------------------------ files

LICENSE = """- files: [{ours}]
  license: "Custom"
  copyright: "(c) Starborne Troopers. All rights reserved."
  source: "https://github.com/Starborne-Troopers-SS14/Starborne-Troopers-SS14"

- files: [{theirs}]
  license: "Custom"
  copyright: "Made from Starship Troopers: Terran Command art, © The Artistocrats / Slitherine / Sony Pictures. Used with permission."
  source: "https://store.steampowered.com/app/1202130/"
"""


def save(image, name, out):
    image.save(out / f"{name}.png", optimize=True)
    (out / f"{name}.png.yml").write_text("sample:\n  filter: true\n", encoding="utf-8", newline="\n")


def emblem_files(job):
    tier, out = job
    image = draw_emblem(tier)
    for width in EMBLEM_WIDTHS:
        save(image.resize((width, round(width / RATIO)), Image.LANCZOS), f"tier_{tier}_{width}", out)


def two_tone(mask, width):
    """An icon in the manner of the options menu: a bright outline around a darker body, to be coloured"""
    small = mask.resize((256, 256), Image.LANCZOS)
    body = small
    for _ in range(4):
        body = body.filter(ImageFilter.MinFilter(5))
    value = 1 - 0.40 * np.asarray(body.resize((width, width), Image.LANCZOS), np.float32) / 255
    return grey(value, np.asarray(mask.resize((width, width), Image.LANCZOS), np.float32) / 255)


def main():
    root = Path(sys.argv[1]) / "Resources/Textures/_ST14/Interface"
    ui, out = root / "Hub/UI", root / "Support"
    out.mkdir(parents=True, exist_ok=True)
    with ProcessPoolExecutor(5) as pool:
        list(pool.map(emblem_files, [(tier, out) for tier in range(5)]))

    for draw in ICONS:
        for width in ICON_WIDTHS:
            save(two_tone(icon(draw), width), f"icon_{draw.__name__}_{width}", out)

    # the tabs of the bar, in the gold of the icons there
    for draw in TABS:
        mark = np.asarray(two_tone(icon(draw), 104), np.float32) / 255
        t = ((1 - mark[..., :1]) / 0.40).clip(0, 1)
        gold = rgb("#E2CC7E") * (1 - t) + rgb("#A1903F") * t
        save(Image.fromarray((np.dstack([gold, mark[..., 3]]) * 255 + 0.5).astype(np.uint8), "RGBA"), f"tab_{draw.__name__}", out)

    window = Image.open(ui / "window_style.png")
    for tier, kind in enumerate(WINDOWS, 1):
        save(recast(window, kind), f"window_{tier}", out)

    draw_poster(out)
    draw_chip(out)
    draw_seal(ui, out)

    made = [p.name for p in sorted(out.glob("*.png"))]
    theirs = [n for n in made if n.startswith(("window_", "tier_")) or n in ("seal.png", "tab_eagle.png")]
    ours = [n for n in made if n not in theirs]
    names = [", ".join(f'"{n}"' for n in group) for group in (ours, theirs)]
    (out / "attributions.yml").write_text(LICENSE.format(ours=names[0], theirs=names[1]), encoding="utf-8", newline="\n")
    print(len(made), "pictures in", out)


if __name__ == "__main__":
    main()
