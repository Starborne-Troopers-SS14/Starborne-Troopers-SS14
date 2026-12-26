"""Write the shapes the sector generator lays the ground out with: which part of every rock, wall piece, pit, plant and
floor decal is drawn and which part of it is solid, in cells of 4 pixels (an eighth of a tile).

Usage: py Tools/_ST14/gen_sector_shapes.py <repo root> [--check]

The server never loads textures, so the generator works with this table instead: things are laid next to each other by
their real outline, not by a box around it. Run it again after a sprite, an offset or a hitbox of one of them changes;
--check only says whether the table is up to date (exit code 1 when it is not).
Reads the prototypes below and their .rsi folders, writes Content.Server/_ST14/Sectors/Generator/ST14SectorShapes.Table.cs
"""
import json
import re
import sys
from pathlib import Path

from PIL import Image

CELL = 4            # pixels
TILE = 32
PROTO = "Resources/Prototypes/_ST14"
OUT = "Content.Server/_ST14/Sectors/Generator/ST14SectorShapes.Table.cs"

ENTITIES = [
    f"{PROTO}/Entities/Structures/Terrain/wall.yml",
    f"{PROTO}/Entities/Structures/Terrain/rock_formations.yml",
    f"{PROTO}/Entities/Structures/Terrain/cactus.yml",
    f"{PROTO}/Entities/Structures/Terrain/pits.yml",
    f"{PROTO}/Entities/Structures/Terrain/tar_pit.yml",
    f"{PROTO}/Entities/Structures/Terrain/cave.yml",
]
DECALS = [
    f"{PROTO}/Decals/FloorDecals.yml",
    f"{PROTO}/Decals/RocksDecals.yml",
    f"{PROTO}/Decals/VegetationDecals.yml",
    f"{PROTO}/Decals/CaveDecals.yml",
]
# thin drawings: what is between the lines belongs to them, nothing is laid there
HOLLOW = ("Crack", "Footprint")
# drawings without light and shadow look right turned round, that makes several out of one: which quarter turns
# (counter-clockwise) each of them may get besides none at all
TURNS = {"Crack": (1, 2, 3), "Footprint": (1, 2, 3), "Dune": (2,)}
SKIP = ("ST14RockFormationLarge", "ST14RockFormationShort", "ST14RockFormation", "_ST14ShortRocksDecal", "ST14CaveExit")


def blocks(text):
    """the prototypes of one of our own yaml files, as raw text blocks"""
    return [b for b in re.split(r"(?m)^(?=- type: )", text) if b.startswith("- type:")]


def field(block, name):
    m = re.search(rf"(?m)^\s+{name}: *(.+?)\s*$", block)
    return m.group(1).strip("\"'") if m else None


def frame(root, rsi, state):
    folder = root / "Resources/Textures" / rsi
    size = json.loads((folder / "meta.json").read_text(encoding="utf-8-sig"))["size"]
    im = Image.open(folder / f"{state}.png").convert("RGBA")
    return im.crop((0, 0, size["x"], size["y"]))  # the first frame of an animated state


def polygon_contains(poly, x, y):
    inside = False
    for i in range(len(poly)):
        (x0, y0), (x1, y1) = poly[i - 1], poly[i]
        if (y0 > y) != (y1 > y) and x < (x1 - x0) * (y - y0) / (y1 - y0) + x0:
            inside = not inside
    return inside


def close_gaps(cells, width, height):
    """a hollow drawing is filled row by row and column by column between its outer lines"""
    filled = set()
    for y in range(height):
        row = [x for x in range(width) if (x, y) in cells]
        if row:
            filled |= {(x, y) for x in range(min(row), max(row) + 1)}
    both = set()
    for x in range(width):
        col = [y for y in range(height) if (x, y) in cells]
        if col:
            both |= {(x, y) for y in range(min(col), max(col) + 1)}
    return cells | (filled & both)


def mask(cells):
    """(left, bottom, width, height, rows from the bottom as hex)"""
    if not cells:
        return 0, 0, 0, 0, ""
    x0, x1 = min(c[0] for c in cells), max(c[0] for c in cells)
    y0, y1 = min(c[1] for c in cells), max(c[1] for c in cells)
    w, h = x1 - x0 + 1, y1 - y0 + 1
    digits = (w + 3) // 4
    rows = []
    for y in range(y0, y1 + 1):
        bits = 0
        for x in range(x0, x1 + 1):
            if (x, y) in cells:
                bits |= 1 << (x - x0)
        rows.append(f"{bits:0{digits}x}")
    return x0, y0, w, h, "".join(rows)


def drawn_cells(im, left, bottom, hollow):
    """cells with something opaque in them; left and bottom: the frame's corner in pixels from the anchor, y up"""
    px = im.load()
    cells = set()
    for y in range(im.height):
        for x in range(im.width):
            if px[x, y][3] < 200:
                continue
            wx, wy = left + x, bottom + (im.height - 1 - y)
            cells.add((int(wx // CELL), int(wy // CELL)))
    if hollow and cells:
        ox, oy = min(c[0] for c in cells), min(c[1] for c in cells)
        w, h = max(c[0] for c in cells) - ox + 1, max(c[1] for c in cells) - oy + 1
        cells = {(x + ox, y + oy) for x, y in close_gaps({(x - ox, y - oy) for x, y in cells}, w, h)}
    return cells


def turned(im, quarters):
    """the picture after some quarter turns counter-clockwise, and the corner of its frame in pixels from the corner of
    the frame as it was: a decal is turned round the middle of its frame. A frame with one odd and one even side would
    come to lie between the pixels, the generator lays such a decal half a pixel further up and to the right"""
    out = im.transpose({1: Image.Transpose.ROTATE_90, 2: Image.Transpose.ROTATE_180, 3: Image.Transpose.ROTATE_270}[quarters])
    left, bottom = (im.width - out.width) / 2, (im.height - out.height) / 2
    if left % 1:
        left, bottom = left + 0.5, bottom + 0.5
    return out, int(left), int(bottom)


def solid_cells(block):
    """cells under the hitbox, from the anchor (the bottom left corner of the tile the thing stands on)"""
    cells = set()
    shapes = []
    for m in re.finditer(r'bounds: "([^"]+)"', block):
        l, b, r, t = (float(v) for v in m.group(1).split(","))
        shapes.append([(l, b), (r, b), (r, t), (l, t)])
    for m in re.finditer(r"vertices:\n((?:\s+- \"[^\"]+\"\n)+)", block):
        shapes.append([tuple(float(v) for v in p.split(",")) for p in re.findall(r'"([^"]+)"', m.group(1))])
    for poly in shapes:
        poly = [((x + 0.5) * TILE / CELL, (y + 0.5) * TILE / CELL) for x, y in poly]
        xs, ys = [p[0] for p in poly], [p[1] for p in poly]
        for x in range(int(min(xs)) - 1, int(max(xs)) + 2):
            for y in range(int(min(ys)) - 1, int(max(ys)) + 2):
                if any(polygon_contains(poly, x + dx, y + dy) for dx in (0.25, 0.75) for dy in (0.25, 0.75)):
                    cells.add((x, y))
    return cells


def shapes(root):
    """(prototype, quarter turns, drawn, solid)"""
    table = []
    for path in ENTITIES:
        base, bases = None, {}
        for block in blocks((root / path).read_text(encoding="utf-8-sig")):
            ident, sprite, state = field(block, "id"), field(block, "sprite"), field(block, "state")
            offset = field(block, "offset")
            if "abstract: true" in block:
                base = bases[ident] = (sprite, offset)
                continue
            if ident in SKIP:
                continue
            base = bases.get(field(block, "parent"), base)
            sprite = sprite if sprite and "/" in sprite else base[0]
            offset = offset or base[1] or "0, 0"
            ox, oy = (float(v) for v in offset.split(","))
            im = frame(root, sprite, state or "puddle")
            left, bottom = TILE / 2 + ox * TILE - im.width / 2, TILE / 2 + oy * TILE - im.height / 2
            table.append((ident, 0, mask(drawn_cells(im, left, bottom, False)), mask(solid_cells(block))))

    for path in DECALS:
        for block in blocks((root / path).read_text(encoding="utf-8-sig")):
            ident = field(block, "id")
            if "abstract: true" in block or ident in SKIP:
                continue
            sprite = re.search(r"sprite: (\S+\.rsi)", block).group(1)
            im = frame(root, sprite, field(block, "state"))
            hollow = any(h in ident for h in HOLLOW)
            table.append((ident, 0, mask(drawn_cells(im, 0, 0, hollow)), mask(set())))
            for name, turns in TURNS.items():
                for turn in turns if name in ident else ():
                    picture, left, bottom = turned(im, turn)
                    table.append((ident, turn, mask(drawn_cells(picture, left, bottom, hollow)), mask(set())))
    return table


def main():
    root = Path(sys.argv[1])
    lines = ["""// Generated by Tools/_ST14/gen_sector_shapes.py, run it again instead of editing: the outlines of the sprites and hitboxes
// the sector generator lays out, in cells of an eighth of a tile. Rows go from the bottom up, the lowest bit is on the left.

namespace Content.Server._ST14.Sectors.Generator;

public static partial class ST14SectorShapes
{
    private static readonly ST14SectorShape[] Table =
    {
"""]
    count = 0
    for ident, turn, drawn, solid in shapes(root):
        d = f'{drawn[0]}, {drawn[1]}, {drawn[2]}, {drawn[3]}, "{drawn[4]}"'
        s = f'{solid[0]}, {solid[1]}, {solid[2]}, {solid[3]}, "{solid[4]}"'
        lines.append(f'        new("{ident}", {turn}, new({d}), new({s})),\n')
        count += 1
    lines.append("    };\n}\n")
    text = "".join(lines)

    out = root / OUT
    if "--check" in sys.argv:
        current = out.read_text(encoding="utf-8") if out.exists() else ""
        if current != text:
            print(f"{OUT} is out of date: run py Tools/_ST14/gen_sector_shapes.py .")
            sys.exit(1)
        print(f"{count} shapes, up to date")
        return
    out.write_text(text, encoding="utf-8", newline="\n")
    print(f"{count} shapes -> {out}")


if __name__ == "__main__":
    main()
