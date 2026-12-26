"""Draw the pictures of the sector mapping guide (docs/st14-mapping-guide.html) from the files of the repository.

Usage: py gen_mapping_guide_figures.py <repo root>

- sector_template.png: Resources/Maps/_ST14/Sectors/template.yml as it is, tile by tile: the ground, the storm walls,
  the spawn points and the queen places, with the hexagon of the old 200 tile sectors drawn over it for scale
- rock_wall_pieces.png: every piece of the rock wall (wall.rsi) with its entity id, sprites untouched
- dunes_multitile.png: the big dunes floor and how it is cut into 4x4 tiles
- cave_entrance.png: the arch of a cave in the place of two straight pieces of a rock face
cave.png and tunnels.png are not drawn here: they are caves of the generator, as st14_sector_caves shows them.
Writes into docs/st14-mapping-guide/. Size and hexagon follow ST14SectorGeometry: change SIZE here with it.
"""
import math
import re
import sys
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont

ROOT = Path(sys.argv[1])
OUT = ROOT / "docs/st14-mapping-guide"
SIZE = 350
CORNER_MARGIN = 4
APOTHEM = int((SIZE // 2 - CORNER_MARGIN) * 0.8660254)
OLD_SIZE, OLD_APOTHEM = 200, 83
STORM_DEPTH = 4

FONT = "C:/Windows/Fonts/segoeui.ttf"
FONT_BOLD = "C:/Windows/Fonts/segoeuib.ttf"


def font(size, bold=False):
    return ImageFont.truetype(FONT_BOLD if bold else FONT, size)


def edge_depth(x, y, apothem, size):
    ox, oy = x + 0.5 - size / 2, y + 0.5 - size / 2
    depth = 1e9
    for i in range(6):
        a = math.pi / 3 * i
        depth = min(depth, apothem - (ox * math.cos(a) + oy * math.sin(a)))
    return depth


def entity_positions(map_file):
    """proto id -> list of (x, y) from a map file, by the pos lines of each entity"""
    result = {}
    proto = None
    for line in map_file.read_text(encoding="utf-8").splitlines():
        m = re.match(r"^- proto: (\S*)", line)
        if m:
            proto = m.group(1)
            continue
        m = re.match(r"^\s+pos: (-?[\d.]+),(-?[\d.]+)", line)
        if m and proto:
            result.setdefault(proto, []).append((float(m.group(1)), float(m.group(2))))
    return result


def sector_template():
    px = 4  # pixels per tile
    pad_top, pad_bottom = 70, 160
    w = SIZE * px
    img = Image.new("RGB", (w, SIZE * px + pad_top + pad_bottom), (244, 234, 216))
    d = ImageDraw.Draw(img)

    def to_px(x, y):
        # map y goes up, the picture's y goes down
        return x * px, pad_top + (SIZE - y) * px

    d.rectangle([0, pad_top, w, pad_top + SIZE * px], fill=(92, 72, 48))
    for x in range(SIZE):
        for y in range(SIZE):
            if edge_depth(x, y, APOTHEM, SIZE) >= 0:
                x0, y0 = to_px(x, y + 1)
                d.rectangle([x0, y0, x0 + px - 1, y0 + px - 1], fill=(226, 205, 160))

    ents = entity_positions(ROOT / "Resources/Maps/_ST14/Sectors/template.yml")
    for x, y in ents.get("ST14SandstormWall", []):
        x0, y0 = to_px(x - 0.5, y + 0.5)
        d.rectangle([x0, y0, x0 + px - 1, y0 + px - 1], fill=(176, 120, 60))

    # the hexagon of the old 200 tile sector, centred the same, for scale
    c = SIZE / 2
    r_old = OLD_APOTHEM / math.cos(math.pi / 6)
    pts = []
    for i in range(6):
        a = math.pi / 6 + math.pi / 3 * i
        pts.append(to_px(c + r_old * math.cos(a), c + r_old * math.sin(a)))
    for i in range(6):
        x0, y0 = pts[i]
        x1, y1 = pts[(i + 1) % 6]
        steps = 40
        for s in range(0, steps, 2):
            d.line([x0 + (x1 - x0) * s / steps, y0 + (y1 - y0) * s / steps,
                    x0 + (x1 - x0) * (s + 1) / steps, y0 + (y1 - y0) * (s + 1) / steps], fill=(90, 90, 90), width=3)

    # the strip by the storm where troopers come out of the next sector
    r_new = APOTHEM / math.cos(math.pi / 6)
    inner = (APOTHEM - STORM_DEPTH - 4) / math.cos(math.pi / 6)
    ring = [to_px(c + inner * math.cos(math.pi / 6 + math.pi / 3 * i), c + inner * math.sin(math.pi / 6 + math.pi / 3 * i)) for i in range(6)]
    d.polygon(ring, outline=(47, 107, 58), width=2)

    def dot(x, y, color, r=7):
        cx, cy = to_px(x, y)
        d.ellipse([cx - r, cy - r, cx + r, cy + r], fill=color, outline=(30, 30, 30))

    for x, y in ents.get("SpawnPointLatejoin", []):
        dot(x, y, (120, 190, 120), 5)
    for x, y in ents.get("ST14SpawnPointEngineer", []):
        dot(x, y, (47, 107, 58))
    for x, y in ents.get("ST14SpawnPointBug", []):
        dot(x, y, (154, 59, 38))
    for x, y in ents.get("ST14SpawnPointBrainBug", []):
        dot(x, y, (110, 30, 90), 10)
    for x, y in ents.get("ST14SectorQueenSlot", []):
        cx, cy = to_px(x, y)
        d.rectangle([cx - 10, cy - 10, cx + 10, cy + 10], outline=(154, 59, 38), width=4)

    # where the server puts two resource points on a map without any (half way to the edge, turned by the sector)
    for sign in (1, -1):
        ang = 0.6
        x, y = c + sign * APOTHEM / 2 * math.cos(ang), c + sign * APOTHEM / 2 * math.sin(ang)
        cx, cy = to_px(x, y)
        d.polygon([(cx, cy - 12), (cx + 12, cy), (cx, cy + 12), (cx - 12, cy)], fill=(201, 164, 106), outline=(107, 76, 28))

    # centre cross
    cx, cy = to_px(c, c)
    d.line([cx - 10, cy, cx + 10, cy], fill=(60, 60, 60), width=2)
    d.line([cx, cy - 10, cx, cy + 10], fill=(60, 60, 60), width=2)

    d.text((w / 2, 12), f"Заготовка сектора {SIZE}×{SIZE} (template.yml, по файлу карты)", fill=(34, 32, 28), font=font(34, True), anchor="mt")
    legend = [
        ((226, 205, 160), "пол, шестиугольник"),
        ((176, 120, 60), f"буря ST14SandstormWall ({len(ents.get('ST14SandstormWall', []))} шт.)"),
        ((47, 107, 58), "точки десанта"),
        ((154, 59, 38), "точки жуков, места королев"),
        ((110, 30, 90), "мозговой жук"),
        ((201, 164, 106), "точки ресурсов по умолчанию"),
    ]
    y0 = pad_top + SIZE * px + 18
    x0 = 30
    for i, (color, text) in enumerate(legend):
        col, row = i % 3, i // 3
        lx, ly = x0 + col * 470, y0 + row * 44
        d.rectangle([lx, ly, lx + 26, ly + 26], fill=color, outline=(40, 40, 40))
        d.text((lx + 36, ly + 13), text, fill=(34, 32, 28), font=font(24), anchor="lm")
    ly = y0 + 2 * 44
    d.line([x0, ly + 13, x0 + 26, ly + 13], fill=(47, 107, 58), width=3)
    d.text((x0 + 36, ly + 13), "4 тайла от бури: здесь выходят из соседнего сектора", fill=(34, 32, 28), font=font(24), anchor="lm")
    d.line([x0 + 2 * 470, ly + 13, x0 + 2 * 470 + 26, ly + 13], fill=(90, 90, 90), width=3)
    d.text((x0 + 2 * 470 + 36, ly + 13), f"старый сектор {OLD_SIZE}×{OLD_SIZE}", fill=(34, 32, 28), font=font(24), anchor="lm")
    img.save(OUT / "sector_template.png", optimize=True)


def rock_wall_pieces():
    rsi = ROOT / "Resources/Textures/_ST14/Structures/Terrain/wall.rsi"
    states = sorted(p.stem for p in rsi.glob("*.png"))
    cols = 6
    cell_w, cell_h = 170, 270
    rows = (len(states) + cols - 1) // cols
    img = Image.new("RGBA", (cols * cell_w, rows * cell_h), (244, 234, 216, 255))
    d = ImageDraw.Draw(img)
    for i, state in enumerate(states):
        piece = Image.open(rsi / f"{state}.png").convert("RGBA")
        x, y = (i % cols) * cell_w, (i // cols) * cell_h
        # 32 px tile grid under the piece: the entity stands on the bottom-left tile of its canvas
        for gx in range(0, 128 + 1, 32):
            d.line([x + 21 + gx, y + 8, x + 21 + gx, y + 8 + 224], fill=(226, 214, 193))
        for gy in range(0, 224 + 1, 32):
            d.line([x + 21, y + 8 + gy, x + 21 + 128, y + 8 + gy], fill=(226, 214, 193))
        img.alpha_composite(piece, (x + 21, y + 8))
        entity = "ST14WallRock" + "".join(part.capitalize() for part in state.split("_"))
        d.text((x + cell_w / 2, y + 240), state, fill=(34, 32, 28), font=font(15, True), anchor="mt")
        d.text((x + cell_w / 2, y + 258), entity, fill=(107, 100, 90), font=font(11), anchor="mt")
    img.convert("RGB").save(OUT / "rock_wall_pieces.png", optimize=True)


def dunes_multitile():
    tex = Image.open(ROOT / "Resources/Textures/_ST14/Tiles/Dunes/dunes.png").convert("RGBA")
    pieces = tex.width // 32
    # the strip of 16 variants laid back out 4x4, twice over, with the tile grid drawn on it
    big = Image.new("RGBA", (128, 128))
    for i in range(pieces):
        big.alpha_composite(tex.crop((i * 32, 0, i * 32 + 32, 32)), ((i % 4) * 32, (i // 4) * 32))
    scale = 3
    area = Image.new("RGBA", (256 * scale, 128 * scale))
    for ox in (0, 128):
        area.alpha_composite(big.resize((128 * scale, 128 * scale), Image.NEAREST), (ox * scale, 0))
    d = ImageDraw.Draw(area)
    for i in range(0, 256 + 1, 32):
        d.line([i * scale, 0, i * scale, 128 * scale], fill=(255, 255, 255, 120), width=1)
    for i in range(0, 128 + 1, 32):
        d.line([0, i * scale, 256 * scale, i * scale], fill=(255, 255, 255, 120), width=1)
    d.rectangle([0, 0, 128 * scale - 1, 128 * scale - 1], outline=(154, 59, 38), width=4)
    for i in range(16):
        d.text(((i % 4) * 96 + 48, (i // 4) * 96 + 48), str(i), fill=(255, 255, 255), font=font(26, True), anchor="mm")
    area.convert("RGB").save(OUT / "dunes_multitile.png", optimize=True)


def cave_entrance():
    face = Image.open(ROOT / "Resources/Textures/_ST14/Structures/Terrain/wall.rsi/face_front.png").convert("RGBA")
    arch = Image.open(ROOT / "Resources/Textures/_ST14/Structures/Cave/entrance.rsi/entrance.png").convert("RGBA")
    dunes = Image.open(ROOT / "Resources/Textures/_ST14/Tiles/Dunes/dunes.png").convert("RGBA")
    tiles, height, under, scale = 12, 7, 2, 2
    size = (tiles * 32, (height + under) * 32)

    def stretch(pieces, at=None):
        img = Image.new("RGBA", size)
        for y in range(height + under):
            for x in range(tiles):
                piece = (y % 4) * 4 + x % 4
                img.paste(dunes.crop((piece * 32, 0, piece * 32 + 32, 32)), (x * 32, y * 32))
        for x in pieces:
            # the frame of a piece begins a tile to the left of the tile it stands on
            img.alpha_composite(face, ((x - 1) * 32, height * 32 - face.height))
        if at is not None:
            img.alpha_composite(arch, (at * 32, height * 32 - arch.height))
        return img.resize((size[0] * scale, size[1] * scale), Image.NEAREST)

    pad, gap, title = 24, 40, 52
    w, h = size[0] * scale, size[1] * scale
    img = Image.new("RGB", (2 * w + gap + 2 * pad, h + title + pad), (244, 234, 216))
    d = ImageDraw.Draw(img)
    pictures = [("Прямая стена: пять кусков ST14WallRockFaceFront", stretch((1, 3, 5, 7, 9)), (3, 5)),
                ("Два куска убраны, на их место встал ST14CaveEntrance", stretch((1, 7, 9), 3), (3,))]
    for i, (text, picture, stands) in enumerate(pictures):
        x0, y0 = pad + i * (w + gap), title
        img.paste(picture.convert("RGB"), (x0, y0))
        d.text((x0 + w / 2, title / 2), text, fill=(34, 32, 28), font=font(24, True), anchor="mm")
        for x in stands:
            # the tile the entity stands on: the bottom left one
            left, top = x0 + x * 32 * scale, y0 + (height - 1) * 32 * scale
            d.rectangle([left, top, left + 32 * scale - 1, top + 32 * scale - 1], outline=(47, 107, 58), width=5)
    img.save(OUT / "cave_entrance.png", optimize=True)


if __name__ == "__main__":
    OUT.mkdir(parents=True, exist_ok=True)
    sector_template()
    rock_wall_pieces()
    dunes_multitile()
    cave_entrance()
    print("written to", OUT)
