"""The parts pictures of the spitter and the shard for ST14BugWalkSystem, out of the parts of the tiger and the sprites of
the two. Both have the outline of the tiger, with horns, thorns and a longer tail drawn on.
What is seen of a part while the bug stands takes the pixels of its sprite as they are. What was drawn beyond the outline of
the tiger goes with the part it touches. What other parts cover gets the colours the same part has where it is seen.
There is a row for each view, the west one too (mirrored, `west: true` in walk_rigs.yml): it is not the mirror of the east.

    python Tools/_ST14/gen_tiger_kin_walk.py .
"""
import collections
import sys

import numpy as np
from PIL import Image

BUGS = sys.argv[1] + "/Resources/Textures/_ST14/Mobs/Bugs/"
KIN = ("spitter", "shard")

# view, its row in the picture of the tiger, its place in the sheet of the sprite, whether it is seen mirrored
VIEWS = (("South", 0, 0, 0, False), ("North", 1, 64, 0, False), ("East", 2, 0, 64, False), ("West", 2, 64, 64, True))

# the thin far legs are upright pictures twice as fine as the sprite, they are not cut out of it
STRAIGHT = {0: (17, 18, 19, 20), 1: (14, 15, 16, 17), 2: (15, 16, 17, 18, 20)}

# the gold of the tiger became one thing on the body of its kin and another on their claws, legs and crest
BODY = {0: {12, 15, 16}, 1: {10, 13}, 2: {8, 10, 11}}

PARTS = range(1, 21)
LARVA = 21


def load(path):
    return np.array(Image.open(BUGS + path).convert("RGBA"))


def key(color):
    return tuple(int(v) for v in color[:3])


TIGER = load("tiger.rsi/alive.png")
TIGER_PARTS = load("tiger_walk_parts.png")


def frame(sheet, x, y, mirrored):
    view = sheet[y:y + 64, x:x + 64]
    return view[:, ::-1].copy() if mirrored else view.copy()


def tiger_part(row, part):
    return TIGER_PARTS[row * 64:row * 64 + 64, (part - 1) * 64:part * 64]


def seen(row, part, tiger):
    cell = tiger_part(row, part)
    return (cell[..., 3] == 255) & (cell == tiger).all(2)


class Colors:
    """What each colour of the tiger became: on the very part, on parts of the same kind, anywhere"""

    def __init__(self, sheet):
        self.part = collections.defaultdict(collections.Counter)
        self.kind = collections.defaultdict(collections.Counter)
        self.any = collections.defaultdict(collections.Counter)
        for _, row, x, y, mirrored in VIEWS:
            tiger, new = frame(TIGER, x, y, mirrored), frame(sheet, x, y, mirrored)
            far = tiger[..., 3] > 0
            for part in PARTS:
                far &= tiger_part(row, part)[..., 3] != 255
                for at in zip(*np.nonzero(seen(row, part, tiger) & (new[..., 3] > 0))):
                    old, now = key(tiger[at]), key(new[at])
                    self.part[row, part, old][now] += 1
                    self.kind[part in BODY[row], old][now] += 1
                    self.any[old][now] += 1
            for at in zip(*np.nonzero(far & (new[..., 3] > 0))):
                self.any[key(tiger[at])][key(new[at])] += 1

    def turn(self, row, part, old):
        for counter in (self.part.get((row, part, old)), self.kind.get((part in BODY[row], old)), self.any.get(old)):
            if counter:
                return counter.most_common(1)[0][0]
        # a filler that is no colour of the sprite: like the one nearest to it
        return self.turn(row, part, min(self.any, key=lambda other: sum((a - b) ** 2 for a, b in zip(old, other))))


def grow(new, tiger, owner, tiles):
    """From the outline outwards every pixel goes to the part most of its neighbours are on"""
    left = set(zip(*np.nonzero((new[..., 3] > 0) & (tiger[..., 3] == 0))))
    while left:
        found = {}
        for y, x in left:
            near = collections.Counter()
            for dy in (-1, 0, 1):
                for dx in (-1, 0, 1):
                    at = (y + dy, x + dx)
                    if (dy or dx) and 0 <= at[0] < 64 and 0 <= at[1] < 64 and owner[at]:
                        near[owner[at]] += 1 if dy and dx else 2
            if near:
                found[y, x] = near.most_common(1)[0][0]
        assert found, "something is drawn apart from the bug"
        for at, part in found.items():
            owner[at] = part
            tiles[part][at] = (*new[at][:3], 255)
        left -= found.keys()


def make(name):
    sheet, larva = load(name + ".rsi/alive.png"), load(name + ".rsi/alive_larva.png")
    colors = Colors(sheet)
    out = np.zeros((64 * len(VIEWS), 64 * LARVA, 4), np.uint8)
    for index, (view, row, x, y, mirrored) in enumerate(VIEWS):
        tiger, new, carrying = (frame(s, x, y, mirrored) for s in (TIGER, sheet, larva))
        owner, tiles = np.zeros((64, 64), int), {}
        for part in reversed(PARTS):
            old, tile = tiger_part(row, part), np.zeros((64, 64, 4), np.uint8)
            shown = seen(row, part, tiger)
            for at in zip(*np.nonzero(old[..., 3])):
                if not shown[at]:
                    tile[at] = (*colors.turn(row, part, key(old[at])), old[at][3])
                elif new[at][3]:
                    tile[at] = (*new[at][:3], 255)
                    owner[at] = part
            tiles[part] = tile

        grow(new, tiger, owner, tiles)
        gap = (new[..., 3] == 0) & (tiger[..., 3] > 0)
        for part, tile in tiles.items():
            if part not in STRAIGHT[row]:
                tile[gap] = 0
            out[index * 64:index * 64 + 64, (part - 1) * 64:part * 64] = tile

        rides = (new != carrying).any(2) & (carrying[..., 3] > 0)
        out[index * 64:index * 64 + 64, (LARVA - 1) * 64:][rides] = carrying[rides]

    Image.fromarray(out).save(BUGS + name + "_walk_parts.png")


for bug in KIN:
    make(bug)
