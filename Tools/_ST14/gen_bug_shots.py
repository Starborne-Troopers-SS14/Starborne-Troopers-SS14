"""Draws what belongs to the shots of the spitter and the shard: the crushing spit, the pieces of the puddle and of the spikes,
the icons of their abilities.

The drops, the shards, the puddle and the cluster of spikes themselves are drawn by hand, this script only reads them:
Objects/Weapons/Bugs/shots.rsi, Effects/Acid/puddle.rsi, the cluster in Effects/Spikes/spikes.rsi. After a change to one of
them run it again. All that flies in those pictures flies to the right.

    python Tools/_ST14/gen_bug_shots.py .
"""
import json
import math
import os
import sys

import numpy as np
from PIL import Image

OUT = sys.argv[1] + "/Resources/Textures/_ST14/"
RIGHTS = "(c) Starborne Troopers. All rights reserved."


def tones(text):
    return [tuple(int(c[i:i + 2], 16) for i in (0, 2, 4)) for c in text.split()]


PLATE = tones("1A0C0A 2A1411 3A1D18 6B3A2B")
BUG = tones("261000 5C2A15 85481F B06F2A D59C3D F8CB5B")
# the colours of the pictures drawn by hand
ACID = tones("20280B 42521A 61771F 8CA129 AEBC3E")
GLEAM = tones("EEF3B0")[0]
SHARD = tones("2A2128 40333B 624F59 8E757F A78E96 A35D18 D58626 ECA642")
DIRT = tones("3A2A20 5E4433 86654A A98660")


# --- helpers

def canvas(size):
    return np.zeros((size, size, 4), np.uint8)


def grid(size):
    """The middles of the pixels, from the middle of the picture"""
    y, x = np.mgrid[0:size, 0:size] + 0.5 - size / 2
    return x, y


def put(picture, mask, color, alpha=255):
    picture[mask] = (*color, alpha)


def spread(mask):
    out = mask.copy()
    out[1:] |= mask[:-1]
    out[:-1] |= mask[1:]
    out[:, 1:] |= mask[:, :-1]
    out[:, :-1] |= mask[:, 1:]
    return out


def load(path, frames=1, size=None):
    """The frames of a state that was drawn by hand"""
    sheet = np.array(Image.open(OUT + path).convert("RGBA"))
    width, height = size or (sheet.shape[1], sheet.shape[0])
    columns = sheet.shape[1] // width
    return [sheet[i // columns * height:(i // columns + 1) * height, i % columns * width:(i % columns + 1) * width] for i in range(frames)]


def save_rsi(path, size, states, turns=False, keep=()):
    """states: name -> (frames, seconds a frame or a list of them). What turns as it flies gets a texture of its own: in the
    common atlas of the game the edge of a turned picture picks up pixels of its neighbours, a row of stray dots beside it.
    keep: states drawn by hand that stay as they are"""
    os.makedirs(OUT + path, exist_ok=True)
    width, height = size if isinstance(size, tuple) else (size, size)
    listed = [{"name": name} for name in keep]
    for name, (frames, delay) in states.items():
        columns = math.ceil(math.sqrt(len(frames)))
        sheet = np.zeros((math.ceil(len(frames) / columns) * height, columns * width, 4), np.uint8)
        for i, picture in enumerate(frames):
            y, x = i // columns * height, i % columns * width
            sheet[y:y + height, x:x + width] = picture
        Image.fromarray(sheet).save(f"{OUT}{path}/{name}.png")
        delays = delay if isinstance(delay, list) else [delay] * len(frames)
        listed.append({"name": name, "delays": [delays]} if len(frames) > 1 else {"name": name})
    for file in os.listdir(OUT + path):
        if file.endswith(".png") and file[:-4] not in {state["name"] for state in listed}:
            os.remove(f"{OUT}{path}/{file}")
    meta = {"version": 1, "license": "All-Rights-Reserved", "copyright": RIGHTS, "size": {"x": width, "y": height}, "states": listed}
    if turns:
        meta["metaAtlas"] = False
    with open(f"{OUT}{path}/meta.json", "w", encoding="utf-8", newline="\n") as f:
        json.dump(meta, f, indent=2, ensure_ascii=False)
        f.write("\n")


# --- in flight

def lay(picture, art, x, y):
    """Lays what is drawn in a small picture on a larger one, its middle at the point"""
    rows, columns = np.nonzero(art[..., 3])
    art = art[rows.min():rows.max() + 1, columns.min():columns.max() + 1]
    height, width = art.shape[:2]
    left, top = x - width // 2, y - height // 2
    solid = art[..., 3] > 0
    picture[top:top + height, left:left + width][solid] = art[solid]


def heavy(step):
    """The crushing spit: the great drop, and small ones that were torn off it behind"""
    picture = canvas(32)
    small, great = load("Objects/Weapons/Bugs/shots.rsi/glob_1.png")[0], load("Objects/Weapons/Bugs/shots.rsi/glob_3.png")[0]
    for x, y in (((11, 14), (5, 18)), ((10, 15), (6, 17)), ((11, 17), (5, 15)), ((10, 16), (6, 14)))[step]:
        lay(picture, small, x, y)
    lay(picture, great, 20, 16)
    return picture


# --- on the ground

# the middle of the puddle in its picture, and how large the frame of a quarter is: a tile and what hangs over its edge
PUDDLE = (68, 45)
PUDDLE_MIDDLE = (34, 25)
QUARTER = (40, 32)


def quarter(picture, right, upper):
    """The puddle lies on four tiles, any of them may be on top of a wall or missing, so each shows its own quarter. The
    middle of the frame is the middle of the tile, the middle of the puddle is on its inner corner"""
    frame = np.zeros((QUARTER[1], QUARTER[0], 4), np.uint8)
    part = picture[:PUDDLE_MIDDLE[1]] if upper else picture[PUDDLE_MIDDLE[1]:]
    part = part[:, PUDDLE_MIDDLE[0]:] if right else part[:, :PUDDLE_MIDDLE[0]]
    height, width = part.shape[:2]
    left = QUARTER[0] // 2 - 16 if right else QUARTER[0] // 2 + 16 - width
    top = QUARTER[1] // 2 + 16 - height if upper else QUARTER[1] // 2 - 16
    frame[top:top + height, left:left + width] = part
    return frame


def pieces(picture):
    """What hangs together in the cluster of spikes, side by side, from left to right"""
    solid, seen, found = picture[..., 3] > 0, np.zeros(picture.shape[:2], bool), []
    for start in zip(*np.nonzero(solid)):
        if seen[start]:
            continue
        seen[start], ends, piece = True, [start], []
        while ends:
            y, x = ends.pop()
            piece.append((y, x))
            for to in ((y + 1, x), (y - 1, x), (y, x + 1), (y, x - 1)):
                if 0 <= to[0] < solid.shape[0] and 0 <= to[1] < solid.shape[1] and solid[to] and not seen[to]:
                    seen[to] = True
                    ends.append(to)
        ys, xs = [p[0] for p in piece], [p[1] for p in piece]
        art = np.zeros((max(ys) - min(ys) + 1, max(xs) - min(xs) + 1, 4), np.uint8)
        for y, x in piece:
            art[y - min(ys), x - min(xs)] = picture[y, x]
        found.append((min(xs), art))
    return [art for _, art in sorted(found, key=lambda f: f[0])]


# where the ground is in the frame of a spike, and how much of it is out in each frame: it shoots up, stands and goes back
GROUND = 20
OUT_OF_GROUND = [0.3, 0.75, 1.0, 1.0, 0.75, 0.4, 0.15]
SPIKE_TIMES = [0.04, 0.04, 0.05, 1.55, 0.07, 0.07, 0.08]


def spike(art, out):
    """A piece of the cluster as far out of the ground: its upper rows stand on the ground, the rest is still in it"""
    picture = canvas(32)
    height, width = art.shape[:2]
    rows = max(1, round(height * out))
    left = 16 - width // 2
    # the ground it broke open
    x = np.arange(32) - 15.5
    for row, half, color, alpha in ((GROUND - 1, width / 2 + 0.5, DIRT[0], 150), (GROUND, width / 2 + 1.5, DIRT[0], 190), (GROUND + 1, width / 2 - 0.5, DIRT[0], 120)):
        put(picture[row], np.abs(x) < half, color, alpha)
    part = art[:rows]
    solid = part[..., 3] > 0
    picture[GROUND + 1 - rows:GROUND + 1, left:left + width][solid] = part[solid]
    return picture


def dust(step, count, seed):
    """Lumps of ground fly up where something breaks out of it"""
    random = np.random.default_rng(seed)
    picture = canvas(32)
    t = (step + 0.7) / count
    for _ in range(13):
        way, high, big = random.uniform(-1, 1), random.uniform(4, 11), random.uniform(0.6, 1.9)
        x = 15.5 + way * (4 + 9 * t)
        y = GROUND - high * 4 * t * (1 - t) + 1.5 * abs(way)
        tone = DIRT[1 + int(random.integers(0, 3))]
        r = big * (1 - 0.6 * t)
        gx, gy = grid(32)
        put(picture, (gx + 15.5 - x) ** 2 + (gy + 15.5 - y) ** 2 < r * r + 0.3, tone, 255 if t < 0.8 else 170)
    return picture


# --- icons: a plate of 22 pixels in the middle of the picture, dark at the top and the left, light at the bottom and the
# right, a figure on it and one accent. The figure stands in the middle of the 20 pixels inside, to the pixel

def plate(lit=None):
    """lit: the colour of the rim while the ability is switched on"""
    picture = canvas(32)
    picture[5:27, 5:27] = (*(PLATE[2] if lit else PLATE[1]), 255)
    picture[5:27, 26] = picture[26, 5:27] = (*(lit or PLATE[3]), 255)
    picture[5, 5:27] = picture[5:27, 5] = (*(lit or PLATE[0]), 255)
    picture[26, 5] = picture[5, 26] = (*(lit or PLATE[2]), 255)
    return picture


def stamp(picture, figure, both=False):
    """Lays a figure of 20 pixels on the plate, with a dark line round it. Its right half is the mirror of the left one, and
    if asked its lower half that of the upper one"""
    figure[:, 10:] = figure[:, 9::-1]
    if both:
        figure[10:] = figure[9::-1]
    inside = picture[6:26, 6:26]
    solid = figure[..., 3] > 0
    put(inside, spread(solid) & ~solid, PLATE[0])
    inside[solid] = figure[solid]
    return picture


def thorn(figure, x0, y0, angle, near, far, width):
    """A shard that points away from (x0, y0), its tip glows"""
    x, y = grid(20)
    u = (x - x0) * math.cos(angle) + (y - y0) * math.sin(angle)
    v = -(x - x0) * math.sin(angle) + (y - y0) * math.cos(angle)
    part = (u - near) / (far - near)
    half = np.where(part < 0.3, 0.55 + part * 1.5, (1 - part) / 0.7) * width / 2
    shape = (part >= 0) & (part <= 1) & (np.abs(v) <= np.maximum(half, 0.51))
    put(figure, shape, SHARD[2])
    put(figure, shape & (part > 0.3), SHARD[4])
    put(figure, shape & (part > 0.55), SHARD[6])
    put(figure, shape & (part > 0.8), SHARD[7])


def prong(figure, cx, ground, high, wide):
    """A shard that stands on its broad end, with a dark line round it"""
    x, y = grid(20)
    part = np.clip((ground - y) / high, 0, 1)
    half = np.maximum(wide / 2 * (1 - part) ** 0.75, 0.6)
    shape = (y < ground) & (y > ground - high) & (np.abs(x - cx) <= half)
    put(figure, spread(shape) & (y < ground), PLATE[0])
    put(figure, shape, SHARD[2])
    # its side to the middle is in the light
    lit = np.abs(x) < abs(cx) + 0.5
    put(figure, shape & lit, SHARD[4])
    put(figure, shape & (part > 0.42), SHARD[5])
    put(figure, shape & (part > 0.42) & lit, SHARD[6])
    put(figure, shape & (part > 0.72), SHARD[7])


def jaws(figure):
    """The jaws of a bug, open upwards: what it spits comes out between them"""
    x, y = grid(20)
    ring = np.hypot(x / 1.12, y - 3.2)
    blade = (ring < 6.8) & (ring > 3.6 + np.clip(-y, 0, 9) * 0.55) & ((y > 4) | (np.abs(x) > 3))
    put(figure, blade, BUG[2])
    put(figure, blade & (ring > 4.9), BUG[3])
    put(figure, blade & (ring > 5.8) & (y < 5), BUG[4])
    put(figure, blade & (y < -1), BUG[5])


def icon_spit(lit):
    figure = canvas(20)
    x, y = grid(20)
    jaws(figure)
    # the drop flies up out of the jaws, its tail behind it
    put(figure, (np.abs(x) < 1) & (y > -2) & (y < 7), ACID[2])
    put(figure, (np.abs(x) < 2) & (y > -4) & (y < 3), ACID[2])
    put(figure, np.hypot(x, y + 5) < 3.6, ACID[2])
    put(figure, np.hypot(x, y + 5.6) < 2.7, ACID[3])
    put(figure, np.hypot(x, y + 6.5) < 1.5, ACID[4])
    return stamp(plate(ACID[4] if lit else None), figure)


def icon_shot(lit):
    figure = canvas(20)
    jaws(figure)
    # a shard flies up out of the jaws: how wide it is and its colour, row by row from the tip
    rows = ((1, 7), (1, 7), (1, 7), (2, 7), (2, 6), (2, 6), (3, 6), (3, 5), (3, 4), (3, 4), (3, 3), (2, 3), (2, 2), (2, 2), (1, 1), (1, 1))
    x, y = grid(20)
    for row, (half, tone) in enumerate(rows):
        put(figure, (y == row - 9.5) & (np.abs(x) < half), SHARD[tone])
        put(figure, (y == row - 9.5) & (np.abs(np.abs(x) - half - 0.5) < 0.1), PLATE[0])
    return stamp(plate(SHARD[7] if lit else None), figure)


def icon_lob():
    figure = canvas(20)
    x, y = grid(20)
    # the way of the glob up to the top and down on the other side, two pixels wide, in dashes
    for px, py in ((-8, 8), (-8, 6), (-7, 2), (-7, 0), (-5, -4)):
        put(figure, (np.abs(x - px) < 1) & (np.abs(y - py) < 1), ACID[3])
    # the wall in the middle
    put(figure, (np.abs(x) < 3) & (y > 0) & (y < 9), BUG[1])
    put(figure, (np.abs(x) < 3) & (y > 0) & (y < 2), BUG[3])
    put(figure, (np.abs(x) < 3) & (y > 4) & (y < 5), BUG[0])
    # the glob at the top of its way
    ring = np.hypot(x, y + 5)
    put(figure, ring < 3.9, ACID[2])
    put(figure, ring < 2.9, ACID[3])
    put(figure, np.hypot(x, y + 5) < 1.5, ACID[4])
    return stamp(plate(), figure)


def icon_crush():
    figure = canvas(20)
    x, y = grid(20)
    far, angle = np.hypot(x, y), np.arctan2(y, x)
    put(figure, far < 4.7 + 1.5 * np.cos(angle * 4), ACID[2])
    put(figure, far < 3.6 + 0.9 * np.cos(angle * 4), ACID[3])
    put(figure, far < 1.6, ACID[4])
    for sx in (-1, 1):
        for sy in (-1, 1):
            drop_far = np.hypot(x - sx * 6, y - sy * 6)
            put(figure, drop_far < 2.2, ACID[2])
            put(figure, drop_far < 1.3, ACID[4])
    return stamp(plate(), figure, both=True)


def icon_breath():
    figure = canvas(20)
    x, y = grid(20)
    jaws(figure)
    # the stream out of the jaws, wider the further it gets, its end torn
    up = 5 - y
    half = 1.1 + np.clip(up, 0, 20) * 0.42
    end = np.where(np.abs(x) < 1, 15, np.where(np.abs(x) < 2, 13.6, np.where(np.abs(x) < 4, 14.6, np.where(np.abs(x) < 5, 12.8, 13.8))))
    stream = (up > 0) & (up < end) & (np.abs(x) < half)
    put(figure, stream, ACID[2])
    put(figure, stream & (np.abs(x) < half * 0.72) & (up < end - 1), ACID[3])
    put(figure, stream & (np.abs(x) < half * 0.4) & (up < end - 3), ACID[4])
    put(figure, stream & (np.abs(x) < 1) & (up < 9), GLEAM)
    return stamp(plate(), figure)


def icon_rain():
    figure = canvas(20)
    down = math.pi / 2
    x, y = grid(20)
    for cx, top in ((0, -3), (-4, -6), (-8, -9)):
        thorn(figure, cx, top, down, 0, 12, 3.6)
        # the trail over it
        put(figure, (np.abs(x - cx) < 1) & (y > top - 4) & (y < top - 2), SHARD[3])
    return stamp(plate(), figure)


def icon_burst():
    figure = canvas(20)
    for i in range(8):
        thorn(figure, 0, 0, i * math.pi / 4, 4.0, 9.8 if i % 2 == 0 else 11.6, 3.6)
    x, y = grid(20)
    far = np.hypot(x, y)
    put(figure, far < 3.6, BUG[2])
    put(figure, far < 2.9, BUG[3])
    put(figure, far < 1.6, BUG[5])
    return stamp(plate(), figure, both=True)


def icon_spikes():
    figure = canvas(20)
    x, y = grid(20)
    for cx, high, wide in ((-7.5, 7.5, 5), (-4.0, 11, 6), (0, 15.4, 7)):
        prong(figure, cx, 6, high, wide)
    # the ground they came out of
    put(figure, (y > 5) & (y < 9 - np.abs(x) * 0.12), BUG[1])
    put(figure, (y > 5) & (y < 6), BUG[3])
    put(figure, (y > 6) & (y < 8) & (np.abs(np.abs(x) - 4.5) < 1), BUG[0])
    return stamp(plate(), figure)


def set_icons():
    path = OUT + "Interface/Actions/bug_abilities.rsi/"
    icons = {
        "spit": icon_spit(False), "spit_on": icon_spit(True), "lob": icon_lob(), "crush": icon_crush(), "breath": icon_breath(),
        "shot": icon_shot(False), "shot_on": icon_shot(True), "rain": icon_rain(), "burst": icon_burst(), "spikes": icon_spikes(),
    }
    with open(path + "meta.json", encoding="utf-8") as f:
        meta = json.load(f)
    have = {state["name"] for state in meta["states"]}
    for name, picture in icons.items():
        Image.fromarray(picture).save(f"{path}{name}.png")
        if name not in have:
            meta["states"].append({"name": name})
    with open(path + "meta.json", "w", encoding="utf-8", newline="\n") as f:
        json.dump(meta, f, indent=2, ensure_ascii=False)
        f.write("\n")


save_rsi("Objects/Weapons/Bugs/crush.rsi", 32, {"crush": ([heavy(i) for i in range(4)], 0.08)}, turns=True)

puddle = load("Effects/Acid/puddle.rsi/puddle.png", 16, PUDDLE)
save_rsi("Effects/Acid/pool.rsi", QUARTER, {
    f"pool_{right}{upper}": ([quarter(frame, right, upper) for frame in puddle], 0.12) for right in (0, 1) for upper in (0, 1)
})

cluster = load("Effects/Spikes/spikes.rsi/cluster.png")[0]
save_rsi("Effects/Spikes/spikes.rsi", 32, {
    **{f"spike_{i + 1}": ([spike(art, out) for out in OUT_OF_GROUND], SPIKE_TIMES) for i, art in enumerate(pieces(cluster))},
    "dust": ([dust(i, 5, 21) for i in range(5)], 0.07),
}, keep=("cluster",))
set_icons()
