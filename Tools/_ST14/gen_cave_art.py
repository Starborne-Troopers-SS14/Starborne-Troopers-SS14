"""Cut the cave sheets into the sprites and floors of the game. No pixel is redrawn: every state is put together from whole
32 px cells of the sheets, the way the artist put them together on their own maps.

Usage: py Tools/_ST14/gen_cave_art.py <repo root> <folder with the sheets>

The sheets are not in the repository, only what is cut out of them:
  entrance.png   128x160  the arch in the face of a mountain
  rock.png       608x608  walls under black rock, arches, the edges of a chasm
  ledges_a.png  1152x576  ledges: without a top, with a red, a mossy and a dark top
  ledges_b.png   576x864  ledges: with a brown, a grey and a blue top
  small.png      576x416  mushrooms, plants, stones, shelf fungi, webs, marks on the ground, pits
  rocks.png      704x640  boulders, rubble, stalagmites
  floors.png    1024x384  six floors with transparent edges, 12x4 cells each, and 4x4 plain cells
  floors_on.png 1152x384  the three floors of earth lying over the three of moss, edges filled in

Run Tools/_ST14/gen_cave_prototypes.py after it.
"""
import json
import sys
from pathlib import Path

import numpy as np
from PIL import Image

T = 32
LICENSE = "All-Rights-Reserved"
COPYRIGHT = "(c) Starborne Troopers, Denlero. All rights reserved."

# a piece of wall is one tile wide: the cell of its rim is the tile it stands on, the face hangs down from it. The frame
# leaves half a tile on either side for what sticks out
WALL_FRAME = (64, 160)
LEDGE_FRAME = (64, 96)
RIM = (16, 0)

# order of the middle cells of a face, by its height in tiles. Neighbours never show the same cell side by side when the
# builder takes another order for each
FRONT_ORDERS = {
    3: ("12", "23", "31", "13", "21", "32"),
    4: ("123", "231", "312", "132", "213", "321"),
}
SLOPE_ORDER = {3: (0, 2), 4: (0, 1, 2)}
LETTERS = "abcdef"

# what is nothing at all in a chasm
DARK = (4, 4, 4)

TOPS = {  # sheet and the cell its prism begins at
    "red": ("ledges_a", 18, 0),
    "moss": ("ledges_a", 0, 9),
    "dark": ("ledges_a", 18, 9),
    "brown": ("ledges_b", 0, 0),
    "grey": ("ledges_b", 0, 9),
    "blue": ("ledges_b", 0, 18),
}
MOSSES = {"red": 0, "dark": 4, "moss": 8}
EARTHS = {"brown": 0, "grey": 4, "blue": 8}


class Sheets:
    def __init__(self, folder):
        self.images = {p.stem: Image.open(p).convert("RGBA") for p in Path(folder).glob("*.png")}

    def cell(self, sheet, x, y, w=1, h=1):
        return self.images[sheet].crop((x * T, y * T, (x + w) * T, (y + h) * T))

    def box(self, sheet, box):
        return self.images[sheet].crop(box)


class Rsi:
    def __init__(self, root, path, size):
        self.folder = Path(root) / "Resources/Textures/_ST14" / path
        self.size = size
        self.states = []

    def add(self, name, image):
        assert image.size == self.size, (self.folder.name, name, image.size)
        assert image.getchannel("A").getextrema()[1] > 0, f"{self.folder.name}: {name} is empty"
        self.states.append((name, image))

    def write(self):
        self.folder.mkdir(parents=True, exist_ok=True)
        for old in self.folder.glob("*.png"):
            old.unlink()
        for name, image in self.states:
            image.save(self.folder / f"{name}.png", optimize=True)
        meta = {
            "version": 1,
            "license": LICENSE,
            "copyright": COPYRIGHT,
            "size": {"x": self.size[0], "y": self.size[1]},
            "states": [{"name": name} for name, _ in self.states],
        }
        (self.folder / "meta.json").write_text(json.dumps(meta, indent=2, ensure_ascii=False) + "\n", encoding="utf-8", newline="\n")
        print(f"{self.folder.name}: {len(self.states)} states {self.size[0]}x{self.size[1]}")


def centred(image, size, bottom=True):
    """the picture in the middle of a frame, standing on its lower edge"""
    out = Image.new("RGBA", size)
    out.alpha_composite(image, ((size[0] - image.width) // 2, size[1] - image.height if bottom else (size[1] - image.height) // 2))
    return out


def piece(cells, frame=WALL_FRAME):
    """a piece of wall out of cells: (picture, column, row), the rim at 0, 0"""
    out = Image.new("RGBA", frame)
    for image, column, row in cells:
        x, y = RIM[0] + column * T, RIM[1] + row * T
        left, top = max(0, -x), max(0, -y)
        image = image.crop((left, top, min(T, frame[0] - x), min(T, frame[1] - y)))
        out.alpha_composite(image, (x + left, y + top))
    return out


def walls(s, root):
    rsi = Rsi(root, "Structures/Cave/walls.rsi", WALL_FRAME)
    c = lambda x, y: s.cell("rock", x, y)
    rsi.add("north_a", piece([(c(3, 1), 0, 0)]))
    rsi.add("north_b", piece([(c(9, 1), 0, 0)]))
    rsi.add("north_west", piece([(c(2, 1), 0, 0)]))
    rsi.add("north_east", piece([(c(4, 1), 0, 0)]))
    rsi.add("west", piece([(c(0, 3), -1, 0), (c(1, 3), 0, 0)]))
    rsi.add("east", piece([(c(6, 3), 1, 0), (c(5, 3), 0, 0)]))
    for height, orders in FRONT_ORDERS.items():
        for i, order in enumerate(orders):
            middle = [(c(3, 5 + int(n)), 0, row + 1) for row, n in enumerate(order)]
            rsi.add(f"south{height}_{LETTERS[i]}", piece([(c(3, 5), 0, 0), *middle, (c(3, 9), 0, height)]))

        # the big stones of the square block: three columns that belong side by side
        for i in range(3):
            middle = [(c(8 + i, 3 + row), 0, row + 1) for row in range(height - 1)]
            rsi.add(f"south{height}_big_{LETTERS[i]}", piece([(c(9, 2), 0, 0), *middle, (c(8 + i, 6), 0, height)]))

        order = SLOPE_ORDER[height]
        rsi.add(f"south_west{height}", piece([(c(1, 4), 0, 0), *((c(1, 5 + n), 0, row + 1) for row, n in enumerate(order)), (c(1, 8), 0, height)]))
        rsi.add(f"south_east{height}_a", piece([(c(4, 5), 0, 0), *((c(4, 6 + n), 0, row + 1) for row, n in enumerate(order)), (c(4, 9), 0, height)]))
        rsi.add(f"south_east{height}_b", piece([(c(5, 4), 0, 0), *((c(5, 5 + n), 0, row + 1) for row, n in enumerate(order)), (c(5, 8), 0, height)]))

    # where the rock in front stands higher than the foot of a wall, only some rows of the face are to be seen
    for height in (2, 3):
        def cut(x, y, order=(1, 2, 3)):
            return piece([(c(x, y), 0, 0), *((c(x, y + n), 0, row + 1) for row, n in enumerate(order[:height]))])

        for i, order in enumerate(FRONT_ORDERS[4][:3]):
            rsi.add(f"south_cut{height}_{LETTERS[i]}", cut(3, 5, [int(n) for n in order]))
        rsi.add(f"south_west_cut{height}", cut(1, 4))
        rsi.add(f"south_east_cut{height}_a", cut(4, 5))
        rsi.add(f"south_east_cut{height}_b", cut(5, 4))
    rsi.write()


def without_dark(cell):
    """a cell of a chasm without its darkness: that lies under it as a piece of its own"""
    pixels = np.array(cell)
    pixels[(pixels[..., :3] == DARK).all(axis=2)] = 0
    return Image.fromarray(pixels)


def chasm(s, root):
    """the edges of a chasm: the same pieces as the walls have, nine rows further down on the sheet"""
    rsi = Rsi(root, "Structures/Cave/chasm.rsi", WALL_FRAME)
    c = lambda x, y: s.cell("rock", x, y)
    d = lambda x, y: without_dark(c(x, y))
    rsi.add("dark", piece([(c(0, 10), 0, 0)]))
    for side, x in {"north": 3, "north_west": 2, "north_east": 4}.items():
        rsi.add(side, piece([(c(x, 10), 0, 0)]))
        # in a narrow chasm the far face goes on behind the near edge
        rsi.add(f"{side}_face", piece([(c(x + 6, 10), 0, 0)]))
    rsi.add("west", piece([(d(0, 12), -1, 0), (c(1, 12), 0, 0)]))
    rsi.add("east", piece([(d(6, 12), 1, 0), (c(5, 12), 0, 0)]))
    for height in (1, 2, 3, 4):
        # the last row of a whole face fades into the dark, a lower one is cut off by the near edge
        def face(x, y, order=(1, 2, 3)):
            rows = [(d(x, y + n), 0, row + 1) for row, n in enumerate(order[:height])]
            return piece([(c(x, y), 0, 0), *rows, *([(d(x, y + 4), 0, 4)] if height == 4 else [])])

        for i, order in enumerate(FRONT_ORDERS[4][:6 if height == 4 else 3]):
            rsi.add(f"south{height}_{LETTERS[i]}", face(3, 14, [int(n) for n in order]))
        rsi.add(f"south_west{height}", face(1, 13))
        rsi.add(f"south_east{height}_a", face(4, 14))
        rsi.add(f"south_east{height}_b", face(5, 13))
    for name, x in {"west": 0, "east": 6}.items():
        for i in range(4):
            rsi.add(f"side_{name}_{i + 1}", piece([(d(x, 13 + i), 0, 0)]))
    rsi.write()


def ledges(s, root):
    rsi = Rsi(root, "Structures/Cave/ledges.rsi", LEDGE_FRAME)
    for top, (sheet, ox, oy) in TOPS.items():
        c = lambda x, y: s.cell(sheet, ox + x, oy + y)
        rsi.add(f"{top}_north", piece([(c(3, 0), 0, 0)], LEDGE_FRAME))
        rsi.add(f"{top}_north_west", piece([(c(2, 0), 0, 0)], LEDGE_FRAME))
        rsi.add(f"{top}_north_east", piece([(c(4, 0), 0, 0)], LEDGE_FRAME))
        rsi.add(f"{top}_west", piece([(c(0, 2), -1, 0), (c(1, 2), 0, 0)], LEDGE_FRAME))
        rsi.add(f"{top}_east", piece([(c(6, 2), 1, 0), (c(5, 2), 0, 0)], LEDGE_FRAME))
        for height in (1, 2):
            middle = lambda x, y: [(c(x, y), 0, 1)] if height == 2 else []
            rsi.add(f"{top}_south{height}_a", piece([(c(3, 4), 0, 0), *middle(3, 5), (c(3, 8), 0, height)], LEDGE_FRAME))
            rsi.add(f"{top}_south{height}_b", piece([(c(9, 1), 0, 0), *middle(9, 2), (c(9, 5), 0, height)], LEDGE_FRAME))
            rsi.add(f"{top}_south_west{height}", piece([(c(1, 3), 0, 0), *middle(1, 4), (c(1, 7), 0, height)], LEDGE_FRAME))
            rsi.add(f"{top}_south_east{height}", piece([(c(5, 3), 0, 0), *middle(5, 4), (c(5, 7), 0, height)], LEDGE_FRAME))
    rsi.write()


def edge_cells():
    """the cells of the 12x4 set in reading order, without the two empty ones"""
    return [(x, y) for y in range(4) for x in range(12) if (x, y) not in ((10, 1), (9, 2))]


def strip(root, name, cells):
    out = Image.new("RGBA", (len(cells) * T, T))
    for i, image in enumerate(cells):
        assert image.getchannel("A").getextrema()[0] == 255, f"{name}: cell {i} has holes"
        out.paste(image, (i * T, 0))
    path = Path(root) / "Resources/Textures/_ST14/Tiles/Cave" / f"{name}.png"
    path.parent.mkdir(parents=True, exist_ok=True)
    out.save(path, optimize=True)
    print(f"{path.name}: {len(cells)} variants")


def floors(s, root):
    strip(root, "rock", [s.cell("rock", x, y) for x, y in ((3, 3), (3, 2), (3, 4), (2, 3), (4, 3))])
    for moss, row in MOSSES.items():
        strip(root, moss, [s.cell("floors", 28 + x, row + y) for y in range(4) for x in range(4)])
    for earth, row in EARTHS.items():
        plain = [s.cell("floors", 12 + x, row + y) for y in range(4) for x in range(4)]
        for moss, column in {"red": 0, "dark": 12, "moss": 24}.items():
            edges = [s.cell("floors_on", column + x, row + y) for x, y in edge_cells()]
            strip(root, f"{earth}_on_{moss}", edges + plain)


def split(image, gap, least):
    """the separate things on a picture: boxes of what lies further apart than some pixels, small crumbs left out"""
    solid = np.array(image)[..., 3] > 0
    height, width = solid.shape
    seen = np.zeros_like(solid)
    boxes = []
    for y in range(height):
        for x in range(width):
            if not solid[y, x] or seen[y, x]:
                continue
            stack, box, count = [(x, y)], [x, y, x, y], 0
            seen[y, x] = True
            while stack:
                i, j = stack.pop()
                count += 1
                box = [min(box[0], i), min(box[1], j), max(box[2], i), max(box[3], j)]
                for v in range(max(0, j - gap), min(height, j + gap + 1)):
                    for u in range(max(0, i - gap), min(width, i + gap + 1)):
                        if solid[v, u] and not seen[v, u]:
                            seen[v, u] = True
                            stack.append((u, v))
            if count >= least:
                boxes.append((box[0], box[1], box[2] + 1, box[3] + 1))
    return boxes


# boxes on the sheets. What the artist drew twice, once mirrored, is in both ways round here too
BOULDERS = [
    (2, 3, 63, 63), (77, 0, 116, 64), (130, 18, 158, 64), (172, 5, 239, 64), (262, 10, 312, 59),
    (13, 79, 96, 157), (109, 75, 178, 153), (195, 71, 314, 192), (320, 7, 447, 118), (336, 143, 433, 216),
    (3, 171, 157, 311), (167, 192, 299, 320), (331, 228, 434, 320),
    (385, 323, 446, 383), (332, 320, 371, 384), (290, 338, 318, 384), (209, 325, 276, 384), (136, 330, 186, 379),
    (352, 399, 435, 477), (270, 395, 339, 473), (134, 391, 253, 512), (1, 327, 128, 438), (15, 463, 112, 536),
    (291, 491, 445, 631), (149, 512, 281, 640), (14, 548, 117, 640),
]
RUBBLE = [
    (451, 12, 507, 54), (512, 2, 576, 64), (523, 65, 561, 96), (455, 80, 503, 114), (512, 102, 544, 125),
    (546, 104, 573, 121), (544, 128, 576, 160), (450, 135, 540, 187), (449, 198, 527, 255), (462, 258, 533, 320),
    (517, 332, 573, 374), (448, 322, 512, 384), (463, 385, 501, 416), (521, 400, 569, 434), (480, 422, 512, 445),
    (451, 424, 478, 441), (448, 448, 480, 480), (484, 455, 574, 507), (465, 518, 543, 575), (459, 578, 530, 640),
]
STALAGMITES = [
    (555, 201, 565, 220), (584, 201, 597, 216), (617, 201, 626, 217), (555, 165, 567, 189), (555, 235, 565, 271),
    (585, 234, 595, 272), (616, 240, 631, 276), (580, 145, 605, 181), (615, 140, 636, 185),
    (592, 4, 624, 61), (592, 69, 626, 127), (648, 14, 688, 84), (652, 109, 692, 179), (640, 192, 689, 272),
    (591, 291, 623, 348), (589, 356, 623, 414), (655, 288, 704, 368), (640, 401, 686, 480), (658, 497, 704, 576),
    (608, 576, 672, 635),
]
WEBS = {
    "swag": [(101, 148, 155, 199), (293, 212, 347, 263)],
    "curtain": [(169, 148, 216, 216), (232, 244, 279, 312)],
    "corner_left": [(0, 134, 39, 204), (64, 134, 94, 196)],
    "corner_right": [(409, 198, 448, 268), (354, 198, 384, 260)],
    "standing": [(295, 128, 345, 192), (103, 224, 153, 288)],
    "side": [(230, 143, 266, 211), (182, 239, 218, 307)],
    "threads": [(352, 142, 409, 187), (39, 238, 96, 283), (423, 143, 448, 178), (0, 239, 25, 274)],
}
PITS = [
    (551, 11, 569, 23), (546, 40, 572, 58), (512, 70, 542, 89), (553, 74, 574, 86), (452, 99, 509, 124),
    (521, 97, 566, 125), (470, 139, 535, 181), (449, 1, 526, 64), (455, 203, 473, 215), (452, 232, 478, 250),
    (482, 262, 512, 281), (450, 266, 471, 278), (515, 291, 572, 316), (458, 289, 503, 317), (489, 331, 554, 373),
    (498, 193, 575, 256),
]


def things(s, root):
    boulders = Rsi(root, "Structures/Cave/boulders.rsi", (160, 144))
    for i, box in enumerate(BOULDERS):
        boulders.add(f"boulder_{i + 1}", centred(s.box("rocks", box), boulders.size))
    boulders.write()

    rubble = Rsi(root, "Structures/Cave/rubble.rsi", (96, 64))
    for i, box in enumerate(RUBBLE):
        rubble.add(f"rubble_{i + 1}", centred(s.box("rocks", box), rubble.size))
    rubble.write()

    stalagmites = Rsi(root, "Structures/Cave/stalagmites.rsi", (64, 80))
    for i, box in enumerate(STALAGMITES):
        stalagmites.add(f"stalagmite_{i + 1}", centred(s.box("rocks", box), stalagmites.size))
    stalagmites.write()

    mushrooms = Rsi(root, "Structures/Cave/mushrooms.rsi", (32, 32))
    for name, (x, y) in {"big_1": (0, 0), "big_2": (1, 1), "small_1": (1, 0), "small_2": (0, 1)}.items():
        mushrooms.add(name, s.cell("small", x, y))
    mushrooms.write()

    shelves = Rsi(root, "Structures/Cave/shelves.rsi", (32, 32))
    for name, row in {"blue": 0, "red": 2}.items():
        for i in range(8):
            shelves.add(f"{name}_{i + 1}", s.cell("small", 10 + i % 4, row + i // 4))
    shelves.write()

    webs = Rsi(root, "Structures/Cave/webs.rsi", (64, 72))
    for name, boxes in WEBS.items():
        for i, box in enumerate(boxes):
            webs.add(f"{name}_{i + 1}", centred(s.box("small", box), webs.size))
    webs.write()

    pits = Rsi(root, "Structures/Cave/pits.rsi", (80, 64))
    for i, box in enumerate(PITS):
        pits.add(f"pit_{i + 1}", centred(s.box("small", box), pits.size, bottom=False))
    pits.write()


def entrance(s, root):
    """the arch, untouched: the dark behind it is part of the picture, the deeper the darker"""
    arch = s.images["entrance"]
    rsi = Rsi(root, "Structures/Cave/entrance.rsi", arch.size)
    rsi.add("entrance", arch)
    rsi.write()


def decals(s, root):
    rsi = Rsi(root, "Decals/cave.rsi", (32, 32))
    for i in range(6):
        rsi.add(f"flower_white_{i + 1}", s.cell("small", 2 + i % 3, i // 3))
        rsi.add(f"flower_orange_{i + 1}", s.cell("small", 5 + i % 3, i // 3))
    rsi.add("tuft_white", s.cell("small", 8, 0))
    rsi.add("tuft_orange", s.cell("small", 9, 0))
    rsi.add("reeds_red", s.cell("small", 8, 1))
    rsi.add("reeds_green", s.cell("small", 9, 1))
    for i in range(20):
        rsi.add(f"stone_{i + 1}", s.cell("small", i % 10, 2 + i // 10))

    # the same marks in the colour of brown and of dark ground
    for name, row in {"brown": 9, "dark": 11}.items():
        count = 0
        for y in (0, 1):
            for x in range(14):
                # the webs of the sheet hang down into the row of the brown marks: what the dark twin has not is a web
                pixels = np.array(s.cell("small", x, row + y))
                pixels[np.array(s.cell("small", x, 11 + y))[..., 3] == 0] = 0
                if pixels[..., 3].any():
                    count += 1
                    rsi.add(f"mark_{name}_{count}", Image.fromarray(pixels))

    # a tile of rock that touches open ground with a corner only: a stone or two of the rim in that corner
    for name, (x, y) in {"nw": (2, 2), "ne": (4, 2), "sw": (2, 4), "se": (4, 4)}.items():
        rsi.add(f"rock_corner_{name}", corner(s.cell("rock", x, y), name))
    for name, (x, y) in {"nw": (2, 1), "ne": (4, 1), "sw": (2, 3), "se": (4, 3)}.items():
        rsi.add(f"ledge_corner_{name}", s.cell("ledges_a", x, y))
    for name, (x, y) in {"nw": (2, 11), "ne": (4, 11), "sw": (2, 13), "se": (4, 13)}.items():
        rsi.add(f"chasm_corner_{name}", s.cell("rock", x, y))

    # the side of a face where the ground goes on past it, from the rim down
    for name, x in {"west": 0, "east": 6}.items():
        for i in range(4):
            rsi.add(f"side_{name}_{i + 1}", s.cell("rock", x, 4 + i))
    rsi.write()


def corner(cell, name):
    """what is not plain black rock in one corner of a cell"""
    pixels = np.array(cell)
    lit = pixels[..., :3].max(axis=2) > 24
    quarter = np.zeros_like(lit)
    quarter[slice(0, 14) if name[0] == "n" else slice(18, 32), slice(0, 14) if name[1] == "w" else slice(18, 32)] = True
    lit &= quarter
    # with the dark pixels between the lit ones, or the plain rock would show through the stones
    grown = lit.copy()
    for _ in range(2):
        padded = np.pad(grown, 1)
        grown = padded[1:-1, 1:-1] | padded[:-2, 1:-1] | padded[2:, 1:-1] | padded[1:-1, :-2] | padded[1:-1, 2:]
    pixels[~(grown & quarter)] = 0
    return Image.fromarray(pixels)


def main():
    root, folder = sys.argv[1], sys.argv[2]
    s = Sheets(folder)
    walls(s, root)
    chasm(s, root)
    ledges(s, root)
    floors(s, root)
    things(s, root)
    entrance(s, root)
    decals(s, root)


if __name__ == "__main__":
    main()
