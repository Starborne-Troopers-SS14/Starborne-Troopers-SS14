#!/usr/bin/env python3
"""Draws the cracks of the engineers' walls and the debris they leave.

    python Tools/_ST14/gen_wall_cracks.py .

wall_cracks.png is read by the shader wall_cracks.swsl, nobody sees it as it is. It is a row of cells of 64x96 pixels, a
cell is what may break on one wall. The middle of the tile a wall stands on is 32 pixels from the left and 16 from the
bottom of the cell: the face of the wall is over it, the walkway starts 28 pixels up. In a pixel
    red    how dark it gets: 255 a crack, about half of it a dent
    green  how much light catches it: the lower lip of a crack, bare metal under a claw
    blue   how broken the wall must be before it shows, 255 is "about to fall"
The cells: 0-3 a wall, four different ones; 4 the leaves of a gate; 5 a field of cracks without an end for the flight of
stairs: the upper 64 pixels of the cell go on sideways into themselves, and upwards into themselves 32 pixels further on,
so a flight as wide as a tile shows the same crack only every four tiles.

wall_debris.rsi has the bits that fly (chip1-6) and what stays on the ground (debris1-6), in the colours of the wall.
wall_dust.rsi is the cloud that goes up from it.
"""
import json
import math
import random
import sys
from pathlib import Path

import numpy as np
from PIL import Image

W, H = 64, 96
OX, OY = 32, 80  # column and row of the middle of the tile (row counted from the top, the tile's middle is under it)
NEVER = 9.0

PALETTE = ["#1d1d1d", "#2a2a2a", "#353638", "#4a4a4a", "#5d6161", "#757979"]


class Cell:
    """dark, light and time of every pixel; the earlier mark wins, a crack wins over a dent"""

    def __init__(self, seed, wrap=False):
        self.rng = random.Random(seed)
        self.wrap = wrap
        self.h = W if wrap else H
        self.dark = np.zeros((self.h, W))
        self.light = np.zeros((self.h, W))
        self.time = np.full((self.h, W), NEVER)
        self.crack = np.zeros((self.h, W), bool)
        self.holes = {}
        self.rims = {}

    def at(self, x, y):
        """a pixel by its place from the middle of the tile, up is up"""
        x, y = int(math.floor(x)), int(math.floor(y))
        if self.wrap:
            return self.h - 1 - y % self.h, (x + 32 * (y // self.h)) % W
        r, c = OY - 1 - y, x + OX
        return (r, c) if 0 <= r < self.h and 0 <= c < W else None

    def put(self, x, y, dark, light, time, crack=False):
        p = self.at(x, y)
        if p is None or time > 1:
            return
        if self.crack[p] and not crack:
            return
        if crack or time < self.time[p]:
            self.time[p] = min(self.time[p], time)
            self.dark[p] = max(dark, self.dark[p]) if crack else dark
            self.light[p] = 0 if crack else light
            self.crack[p] |= crack

    # ---- marks

    def line(self, x, y, angle, length, start, pace, box, kink=30, branch=0.07, depth=0):
        """a crack: a thin line that goes straight for a few pixels, then turns a little, and now and then splits. It
        gapes wider where it began once the wall is badly broken"""
        rng = self.rng
        path = []
        heading = angle
        run = rng.randint(3, 6)
        for step in range(int(length)):
            if run == 0:
                heading = angle + math.radians(rng.uniform(-kink, kink))
                run = rng.randint(2, 6)
            run -= 1
            x += math.cos(heading)
            y += math.sin(heading)
            if box and not (box[0] <= x < box[2] and box[1] <= y < box[3]):
                break
            path.append((math.floor(x), math.floor(y), start + step * pace))
            if depth < 1 and step > 3 and rng.random() < branch:
                side = rng.choice((-1, 1)) * math.radians(rng.uniform(35, 70))
                self.line(x, y, heading + side, (length - step) * rng.uniform(0.4, 0.75), start + step * pace, pace * 1.2, box,
                          kink, branch, depth + 1)
        # no corners: of three pixels round a corner the middle one goes
        thin = []
        for p in path:
            if thin and thin[-1][:2] == p[:2]:
                continue
            if len(thin) > 1 and abs(thin[-2][0] - p[0]) == 1 and abs(thin[-2][1] - p[1]) == 1:
                thin.pop()
            thin.append(p)
        for px, py, t in thin:
            self.put(px, py, 1.0, 0, t, crack=True)

        wide = abs(math.cos(angle)) < 0.7  # a crack going up or down gapes sideways
        for i, (px, py, t) in enumerate(thin[:int(len(thin) * 0.45)] if depth == 0 else ()):
            self.put(px + (1 if wide else 0), py - (0 if wide else 1), 0.8, 0, max(t, 0.6) + i * 0.03, crack=False)

    def hole(self, x, y, rx, ry, start):
        """a hole broken through: black, two bars of the frame showing in it, the lower edge caught by the light"""
        rng = self.rng
        bumps = [rng.uniform(0.7, 1.2) for _ in range(9)]
        inside = {}
        for dy in range(-int(ry) - 2, int(ry) + 3):
            for dx in range(-int(rx) - 2, int(rx) + 3):
                a = math.atan2(dy, dx) / math.tau * 9 % 9
                edge = bumps[int(a)] + (bumps[(int(a) + 1) % 9] - bumps[int(a)]) * (a % 1)
                d = math.hypot(dx / rx, dy / ry) / edge
                if d < 1:
                    inside[(dx, dy)] = start + d * 0.2
        bars = (-round(rx * 0.45), round(rx * 0.45))
        for (dx, dy), t in inside.items():
            p = self.at(x + dx, y + dy)
            if p is None or t > 1:
                continue
            bar = dx in bars
            self.crack[p] = True
            # what was there before the hole shows until the hole gets to it
            self.holes[p] = (0.72 if bar else 1.0, t)
            if (dx, dy - 1) not in inside:
                below = self.at(x + dx, y + dy - 1)
                if below is not None:
                    self.rims[below] = t

    def dent(self, x, y, rx, ry, start, pace):
        """a dent: dark where it goes in, light on its lower rim"""
        rng = self.rng
        bumps = [rng.uniform(0.75, 1.15) for _ in range(8)]
        for dy in range(-int(ry) - 2, int(ry) + 3):
            for dx in range(-int(rx) - 2, int(rx) + 3):
                a = math.atan2(dy, dx) / math.tau * 8 % 8
                edge = bumps[int(a)] + (bumps[(int(a) + 1) % 8] - bumps[int(a)]) * (a % 1)
                d = math.hypot(dx / rx, dy / ry) / edge
                t = start + d * pace
                if d < 0.62:
                    self.put(x + dx, y + dy, 0.62, 0, t)
                elif d < 1:
                    self.put(x + dx, y + dy, 0.45 if dy >= -ry * 0.35 else 0, 0 if dy >= -ry * 0.35 else 0.9, t)

    def claws(self, x, y, size, start, lean=1):
        """three strokes side by side: bright metal with a shadow behind it"""
        rng = self.rng
        angle = math.radians(-62 + rng.uniform(-6, 6))
        for i, share in enumerate((0.72, 1.0, 0.8)):
            n = max(3, int(size * share))
            sx = x + (i - 1) * 3.6 * lean
            sy = y + size * 0.42 + (0.8 if i == 1 else 0) - i * 0.6
            for step in range(n):
                px = sx + math.cos(angle) * step * lean + math.sin(step / n * math.pi) * 0.7 * lean
                py = sy + math.sin(angle) * step
                tip = step in (0, n - 1)
                self.put(px, py, 0, 0.5 if tip else 1.0, start + i * 0.012)
                if not tip:
                    self.put(px + lean, py, 0.55, 0, start + i * 0.012)

    def chip(self, x, y, w, h, start):
        """a piece knocked off an edge"""
        for dx in range(w):
            deep = h - (1 if dx in (0, w - 1) else 0) - (1 if self.rng.random() < 0.3 else 0)
            for dy in range(max(1, deep)):
                self.put(x + dx, y - dy, 0.85, 0, start + dx * 0.01)
            self.put(x + dx, y - max(1, deep), 0, 0.7, start + dx * 0.01)

    def lips(self):
        """light catches the lower lip of a crack"""
        for r in range(self.h - 1):  # the seam of an endless field has no lips, a pixel of it is not missed
            for c in range(W):
                if self.crack[r, c] and not self.crack[r + 1, c] and self.dark[r + 1, c] < 0.4:
                    t = self.time[r, c] + 0.015
                    if t < self.time[r + 1, c] and t <= 1:
                        self.time[r + 1, c] = t
                        self.light[r + 1, c] = 0.55
                        self.dark[r + 1, c] = 0

    def finish(self):
        """light catches the lower lip of a crack; the holes come last and take what is in their place"""
        self.lips()
        for p, t in self.rims.items():
            if p not in self.holes:
                self.dark[p], self.light[p], self.time[p] = 0, 0.8, max(t, 0.02)
        for p, (dark, t) in self.holes.items():
            # a pixel holds one mark: one that was dark before stays as it was, only the hole decides how dark
            self.time[p] = min(self.time[p], t) if self.dark[p] > 0.9 else t
            self.dark[p], self.light[p] = dark, 0

    def image(self):
        self.finish()
        out = np.zeros((H, W, 4), np.uint8)
        out[..., 3] = 255
        out[..., 2] = 255
        seen = self.time <= 1
        out[:self.h, :, 0] = np.where(seen, self.dark * 255, 0)
        out[:self.h, :, 1] = np.where(seen, self.light * 255, 0)
        out[:self.h, :, 2] = np.where(seen, np.clip(self.time, 0.02, 1) * 255, 255)
        return Image.fromarray(out)


def wall(seed):
    cell = Cell(seed)
    rng = cell.rng
    side = rng.choice((-1, 1))

    # the face, where the bugs reach: strokes first, then dents with cracks running out of them
    face = (-20, -16, 20, 28)
    hit = [(side * rng.uniform(3, 7), rng.uniform(4, 9)), (-side * rng.uniform(5, 9), rng.uniform(-6, 1))]
    cell.claws(hit[0][0] + side * 1.5, hit[0][1] + rng.uniform(3, 6), 11, 0.03, side)
    cell.claws(hit[1][0], hit[1][1] + 6, 10, 0.16, -side)
    cell.claws(side * rng.uniform(5, 9), rng.uniform(-10, -5), 9, 0.34, side)
    cell.claws(-side * rng.uniform(4, 9), rng.uniform(16, 20), 8, 0.52, -side)

    for i, (x, y) in enumerate(hit):
        start = 0.1 + i * 0.16
        cell.dent(x, y, 4.6 - i * 0.6, 3.8 - i * 0.4, start, 0.42)
        around = rng.uniform(0, math.tau)
        rays = 5 - i
        for ray in range(rays):
            a = around + math.tau * ray / rays + rng.uniform(-0.3, 0.3)
            cell.line(x + math.cos(a) * 2, y + math.sin(a) * 2, a, rng.uniform(15, 24), start + 0.05 + ray * 0.04, 0.032, face)
        cell.hole(x, y, 5.2 - i * 1.2, 4.2 - i, 0.62 + i * 0.16)

    # one crack goes all the way up the face to the walkway
    cell.line(hit[0][0], hit[0][1] + 2, math.radians(90 + side * rng.uniform(-14, 14)), 40, 0.32, 0.014, (-20, -16, 20, 62), kink=34, branch=0.04)

    # the edge of the walkway loses pieces
    for i, x in enumerate(rng.sample((-14, -9, -4, 1, 6, 11), 3)):
        cell.chip(x, 33 - rng.randint(0, 1), rng.randint(3, 5), rng.randint(2, 3), 0.4 + i * 0.2)

    # the walkway: all that is seen of a wall with another one in front of it
    top = (-17, 30, 17, 63)
    x, y = -side * rng.uniform(2, 7), rng.uniform(41, 47)
    cell.dent(x, y, 3.8, 3.0, 0.2, 0.5)
    around = rng.uniform(0, math.tau)
    for ray in range(5):
        a = around + math.tau * ray / 5 + rng.uniform(-0.3, 0.3)
        cell.line(x + math.cos(a) * 1.5, y + math.sin(a) * 1.5, a, rng.uniform(14, 22), 0.04 + ray * 0.07, 0.034, top)
    cell.line(side * rng.uniform(5, 10), 31, math.radians(90 - side * rng.uniform(0, 20)), 30, 0.5, 0.017, top)
    cell.hole(x, y, 4.2, 3.2, 0.7)
    return cell.image()


def leaf(seed):
    """the two halves of a gate, buckled in the middle"""
    cell = Cell(seed)
    rng = cell.rng
    box = (-21, -12, 21, 26)
    cell.claws(-9, 12, 12, 0.03, 1)
    cell.claws(8, 6, 12, 0.13, -1)
    cell.claws(-7, 0, 10, 0.3, -1)
    cell.claws(12, 17, 9, 0.5, 1)
    for i, (x, y) in enumerate(((-6, 7), (7, 3), (13, 14))):
        start = 0.12 + i * 0.17
        cell.dent(x, y, 5.2 - i * 0.5, 4.4 - i * 0.4, start, 0.42)
        around = rng.uniform(0, math.tau)
        for ray in range(4):
            a = around + math.tau * ray / 4 + rng.uniform(-0.35, 0.35)
            cell.line(x + math.cos(a) * 2, y + math.sin(a) * 2, a, rng.uniform(12, 20), start + 0.06 + ray * 0.04, 0.034, box)
        if i < 2:
            cell.hole(x, y, 5.4 - i, 4.2 - i * 0.6, 0.64 + i * 0.16)
    return cell.image()


def field(seed):
    cell = Cell(seed, wrap=True)
    rng = cell.rng
    for i in range(8):
        x, y = (i % 2) * 32 + rng.uniform(4, 28), (i // 2) * 16 + rng.uniform(2, 14)
        start = (0.05, 0.4, 0.22, 0.6, 0.12, 0.5, 0.3, 0.7)[i]
        cell.dent(x, y, 2.8, 2.2, start, 0.4)
        a = rng.uniform(0, math.tau)
        for ray in range(3):
            cell.line(x, y, a + math.tau * ray / 3 + rng.uniform(-0.4, 0.4), rng.uniform(10, 18), start, 0.03, None)
        if i % 3 == 0:
            cell.hole(x, y, 3.4, 2.6, 0.7 + i * 0.03)
    return cell.image()


# ---- debris

def rgb(i):
    c = PALETTE[max(0, min(len(PALETTE) - 1, i))]
    return tuple(int(c[k:k + 2], 16) for k in (1, 3, 5))


def bit(px, cx, cy, w, h, rng, tone):
    """one broken piece: a corner cut off it, light from above, its side in the shade"""
    cut = rng.choice(((0, 0), (1, 0), (0, 1), (1, 1)))
    lean = rng.uniform(-0.5, 0.5)
    body = set()
    for y in range(h):
        shift = round(lean * (y - h / 2))
        for x in range(w):
            corner = (x if cut[0] == 0 else w - 1 - x) + (y if cut[1] == 0 else h - 1 - y)
            if corner < min(w, h) // 2 - (1 if min(w, h) < 4 else 0):
                continue
            body.add((cx - w // 2 + x + shift, cy - h // 2 + y))
    for x, y in body:
        if (x, y - 1) not in body:
            t = tone + 1
        elif (x, y + 1) not in body:
            t = tone - 2
        elif (x + 1, y) not in body:
            t = tone - 1
        else:
            t = tone
        px[(x, y)] = rgb(t) + (255,)
    for x, y in body:  # its shadow on the ground
        if (x, y + 1) not in body and (x, y + 1) not in px:
            px[(x, y + 1)] = (20, 16, 12, 110)


def paint(px, size=32):
    im = Image.new("RGBA", (size, size))
    for (x, y), c in px.items():
        if 0 <= x < size and 0 <= y < size:
            im.putpixel((x, y), c)
    return im


def debris(seed):
    """a loose heap, drawn out to one side or the other, with a few bits that rolled off"""
    rng = random.Random(seed)
    px = {}
    long, wide, tilt = rng.uniform(11, 14), rng.uniform(4.5, 8), rng.uniform(-0.7, 0.7)
    mx, my = 15.5 + rng.uniform(-1.5, 1.5), 16.5 + rng.uniform(-1.5, 1.5)

    def place(along, across):
        return mx + along * math.cos(tilt) - across * math.sin(tilt), my + along * math.sin(tilt) + across * math.cos(tilt)

    # dust under it all, thinner to the edge
    for y in range(32):
        for x in range(32):
            dx, dy = x - mx, y - my
            d = math.hypot((dx * math.cos(tilt) + dy * math.sin(tilt)) / (long + 2), (dy * math.cos(tilt) - dx * math.sin(tilt)) / (wide + 3))
            if d < 1 and rng.random() < (1 - d) * 0.5:
                px[(x, y)] = rgb(rng.choice((2, 3, 3, 4))) + (150,)
    spots = []
    sizes = [(8, 5), (6, 5), (6, 4), (5, 4), (4, 4), (4, 3), (3, 3), (3, 2), (3, 3), (2, 2), (2, 2), (2, 1)]
    for i, (w, h) in enumerate(sizes[rng.randint(0, 2):]):
        far = 1.5 if w < 4 and rng.random() < 0.35 else 1
        for _ in range(80):
            a, r = rng.uniform(0, math.tau), rng.random() ** 0.8 * far
            x, y = map(int, place(math.cos(a) * r * (long - w / 2), math.sin(a) * r * wide))
            if not (w // 2 <= x < 32 - w // 2 and h // 2 <= y < 31 - h // 2):
                continue
            if all(abs(x - sx) >= (w + sw) / 2 + 0.5 or abs(y - sy) >= (h + sh) / 2 + 0.5 for sx, sy, sw, sh in spots):
                spots.append((x, y, w, h))
                break
    for x, y, w, h in sorted(spots, key=lambda s: s[1]):
        bit(px, x, y, w, h, rng, rng.choice((3, 3, 4)))
    return paint(px)


def chip(i):
    rng = random.Random(100 + i)
    px = {}
    w, h = ((7, 5), (6, 4), (5, 4), (4, 4), (4, 3), (3, 3))[i]
    bit(px, 16, 16, w, h, rng, 3 + i % 2)
    return paint({k: v for k, v in px.items() if v[3] == 255})


# ---- dust

DUST_FRAMES = 9
DUST_SIZE = 64


def dust(seed):
    """a cloud of round puffs that swells, drifts up and falls to pieces; three flat tones, light on top"""
    rng = random.Random(seed)
    puffs = []
    for i in range(11):
        a = math.tau * i / 11 + rng.uniform(-0.3, 0.3)
        puffs.append((math.cos(a) * rng.uniform(5, 15), math.sin(a) * rng.uniform(3, 9), rng.uniform(6, 10), rng.uniform(0, 0.25)))
    grain = np.random.default_rng(seed).random((DUST_SIZE // 2, DUST_SIZE // 2)).repeat(2, 0).repeat(2, 1)
    sheet = Image.new("RGBA", (DUST_SIZE * DUST_FRAMES, DUST_SIZE))
    ys, xs = np.mgrid[0:DUST_SIZE, 0:DUST_SIZE]
    for f in range(DUST_FRAMES):
        t = f / (DUST_FRAMES - 1)
        height = np.full((DUST_SIZE, DUST_SIZE), -1.0)
        for x, y, r, late in puffs:
            age = max(0.0, (t - late * 0.5) / (1 - late * 0.5))
            grow = 0.45 + 0.75 * math.sqrt(age)
            cx = 32 + x * (0.55 + 0.75 * math.sqrt(age))
            cy = 38 + y * (0.6 + 0.5 * age) - 9 * age
            size = r * grow
            d = np.hypot(xs + 0.5 - cx, (ys + 0.5 - cy) * 1.1) / size
            height = np.maximum(height, np.where(d < 1, 1 - d * d + (cy - ys) / size * 0.5, -1.0))
        inside = height > -0.9
        inside &= grain > max(0.0, t - 0.45) * 1.7  # it falls to pieces towards the end
        tone = np.where(height > 0.95, 2, np.where(height > 0.2, 1, 0))
        colours = np.array([(116, 112, 106), (148, 144, 137), (180, 176, 168)])
        out = np.zeros((DUST_SIZE, DUST_SIZE, 4), np.uint8)
        out[..., :3] = colours[tone]
        out[..., 3] = np.where(inside, int(215 * (1 - t ** 1.6 * 0.75)), 0)
        sheet.paste(Image.fromarray(out), (f * DUST_SIZE, 0))
    return sheet


def main():
    root = Path(sys.argv[1] if len(sys.argv) > 1 else ".") / "Resources/Textures/_ST14/Structures/Walls"
    cells = [wall(s) for s in (3, 8, 21, 34)] + [leaf(5), field(2)]
    sheet = Image.new("RGBA", (W * len(cells), H))
    for i, cell in enumerate(cells):
        sheet.paste(cell, (i * W, 0))
    sheet.save(root / "wall_cracks.png", optimize=True)
    (root / "wall_cracks.png.yml").write_text("srgb: false\n", newline="\n")

    rsi = root / "wall_debris.rsi"
    rsi.mkdir(exist_ok=True)
    states = {f"chip{i + 1}": chip(i) for i in range(6)} | {f"debris{i + 1}": debris(40 + i) for i in range(6)}
    for name, im in states.items():
        im.save(rsi / f"{name}.png", optimize=True)
    meta = {
        "version": 1,
        "license": "All-Rights-Reserved",
        "copyright": "(c) Starborne Troopers. All rights reserved.",
        "size": {"x": 32, "y": 32},
        "states": [{"name": name} for name in states],
    }
    (rsi / "meta.json").write_text(json.dumps(meta, indent=2) + "\n", newline="\n")

    rsi = root / "wall_dust.rsi"
    rsi.mkdir(exist_ok=True)
    clouds = {f"dust{i + 1}": dust(60 + i) for i in range(3)}
    for name, im in clouds.items():
        im.save(rsi / f"{name}.png", optimize=True)
    meta["size"] = {"x": DUST_SIZE, "y": DUST_SIZE}
    meta["states"] = [{"name": name, "delays": [[0.1] * DUST_FRAMES]} for name in clouds]
    (rsi / "meta.json").write_text(json.dumps(meta, indent=2) + "\n", newline="\n")


if __name__ == "__main__":
    main()
