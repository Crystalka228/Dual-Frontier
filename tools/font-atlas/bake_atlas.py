#!/usr/bin/env python3
"""Bakes the glyph atlas of the game's text: assets/fonts/ui.dfatlas. MODULE.md beside this file has the commands.

One channel holds the signed distance to the outline, 0.5 on it and more inside, over RANGE texels in all. The
distance is measured on a bitmap of the glyph drawn OVER times larger, so overlapping contours of a variable font
count as the renderer of the font fills them. UiAtlas of DualFrontier.Runtime reads the file; a change of its
layout raises VERSION in both.
"""
import argparse
import struct
import sys
import time
import zlib
from pathlib import Path

import numpy as np
from PIL import Image, ImageDraw, ImageFont, features

VERSION = 1
RANGE = 8          # texels of distance the byte covers, half of it on each side of the outline
OVER = 15          # odd, so that a texel has a bitmap pixel in its very middle
METRIC = 1000      # size at which advances and kerning are read: one pixel is a thousandth of the em
WIDTH = 2048
EM = 48            # texels per em: text is drawn smaller than this, and a glyph keeps sharp corners that way
TITLE_EM = 64      # titles are drawn larger

HERE = Path(__file__).resolve().parent
FONTS = HERE / "fonts"
OUTPUT = HERE.parent.parent / "assets" / "fonts" / "ui.dfatlas"


def span(first, last):
    return "".join(chr(c) for c in range(first, last + 1))


SOFT_HYPHEN = "\u00ad"
LATIN = span(0x20, 0x7E) + span(0xA0, 0xFF).replace(SOFT_HYPHEN, "") + "Ÿ"
CYRILLIC = span(0x410, 0x44F) + "ЁёҐґЄєІіЇї"
SIGNS = "‘’‚“”„‹›–—−…•№←↑→↓"
ALL = LATIN + CYRILLIC + SIGNS
# A small letter whose capital is no letter of this list stays, as the German sharp s.
CAPITALS = "".join(c for c in ALL if c == c.upper() or c.upper() not in ALL)

# Name, file, axes of a variable font, texels per em, characters, and the font a character comes from that the
# first one does not have. The order is the numbering of UiFont.
REGULAR, MEDIUM = "PlexMono-Regular.ttf", "PlexMono-Medium.ttf"
FACES = [
    ("Tektur 600", "Tektur.ttf", [100, 600], TITLE_EM, CAPITALS, MEDIUM),
    ("Tektur 700", "Tektur.ttf", [100, 700], TITLE_EM, CAPITALS, MEDIUM),
    ("Exo 2 400", "Exo2.ttf", [400], EM, ALL, REGULAR),
    ("Exo 2 500", "Exo2.ttf", [500], EM, ALL, REGULAR),
    ("Exo 2 600", "Exo2.ttf", [600], EM, ALL, MEDIUM),
    ("Exo 2 700", "Exo2.ttf", [700], EM, ALL, MEDIUM),
    ("Plex Mono 400", REGULAR, None, EM, ALL, REGULAR),
    ("Plex Mono 500", MEDIUM, None, EM, ALL, MEDIUM),
]


class Font:
    """One font at the size its outlines are drawn at and at the size its lengths are read at."""

    def __init__(self, file, axes, em):
        self.big = self._load(file, em * OVER, axes, ImageFont.Layout.BASIC)
        self.metric = self._load(file, METRIC, axes, ImageFont.Layout.RAQM)
        self._missing = self._look("\ufffe")

    @staticmethod
    def _load(file, size, axes, engine):
        font = ImageFont.truetype(str(FONTS / file), size, layout_engine=engine)
        if axes:
            font.set_variation_by_axes(axes)
        return font

    def _look(self, char):
        return self.metric.getlength(char), bytes(self.metric.getmask(char))

    def has(self, char):
        return self._look(char) != self._missing

    def length(self, text, kerning=False):
        return self.metric.getlength(text, features=["kern" if kerning else "-kern", "-liga"])

    def height(self, letter):
        return -self.metric.getbbox(letter, anchor="ls")[1] / METRIC


def bitmap(font, char, pad):
    """The filled pixels of a glyph with an empty margin, and the place of the origin in them."""
    left, top, right, bottom = font.getbbox(char, anchor="ls")
    if right <= left or bottom <= top:
        return None, 0, 0
    # The margin and the origin are whole texels, so that a texel of the cell is a texel of the em grid.
    x0 = (left // OVER) * OVER - pad
    y0 = (top // OVER) * OVER - pad
    x1 = -(-right // OVER) * OVER + pad
    y1 = -(-bottom // OVER) * OVER + pad
    image = Image.new("L", (x1 - x0, y1 - y0), 0)
    ImageDraw.Draw(image).text((-x0, -y0), char, fill=255, font=font, anchor="ls")
    return np.asarray(image) >= 128, x0 // OVER, y0 // OVER


def box(em, height):
    """What stands for a character no face has: an empty box on the baseline, as high as a capital."""
    width, tall, stroke = round(0.5 * em), round(height * em), max(2, round(0.07 * em))
    pad = RANGE // 2
    mask = np.zeros(((tall + 2 * pad) * OVER, (width + 2 * pad) * OVER), bool)
    edge, inner = pad * OVER, (pad + stroke) * OVER
    mask[edge:-edge, edge:-edge] = True
    mask[inner:-inner, inner:-inner] = False
    side = round(0.05 * em)
    return distance(mask), side - pad, -tall - pad, (width + 2 * side) / em


def to_nearest(mask, reach):
    """Squared distance from the middle of each texel to the nearest set pixel, not farther than reach."""
    far = 4 * reach
    height, width = mask.shape
    column = np.where(mask, 0, far).astype(np.int32)
    for y in range(1, height):
        np.minimum(column[y], column[y - 1] + 1, out=column[y])
    for y in range(height - 2, -1, -1):
        np.minimum(column[y], column[y + 1] + 1, out=column[y])
    rows = column[OVER // 2::OVER]
    padded = np.pad(rows, ((0, 0), (reach, reach)), constant_values=far)
    middle = np.arange(OVER // 2, width, OVER) + reach
    best = np.full((rows.shape[0], middle.size), far * far, dtype=np.int64)
    for dx in range(-reach, reach + 1):
        np.minimum(best, padded[:, middle + dx].astype(np.int64) ** 2 + dx * dx, out=best)
    return best


def distance(mask):
    reach = OVER * (RANGE // 2 + 2)
    # The outline runs half a pixel before the first pixel of the other side.
    inside = np.sqrt(to_nearest(~mask, reach)) - 0.5
    outside = np.sqrt(to_nearest(mask, reach)) - 0.5
    middle = mask[OVER // 2::OVER, OVER // 2::OVER]
    texels = np.where(middle, inside, -outside) / OVER
    return np.clip(np.rint((0.5 + texels / RANGE) * 255), 0, 255).astype(np.uint8)


def classes(table):
    """The number of each row among the different rows, and those rows."""
    rows, first, number = np.unique(table, axis=0, return_index=True, return_inverse=True)
    order = np.argsort(first)
    rank = np.empty_like(order)
    rank[order] = np.arange(order.size)
    if order.size > 256:
        sys.exit(f"{order.size} kerning classes do not fit a byte")
    return rank[number.reshape(-1)].astype(np.uint8), rows[order]


class Face:
    def __init__(self, name, file, axes, em, characters, fallback):
        font, spare = Font(file, axes, em), Font(fallback, None, em)
        self.em = em
        self.capital = font.height("H")
        # The height most letters of the face share, which the game brings to whole pixels.
        self.shared = font.height("x") if "x" in characters else self.capital
        cell, left, top, advance = box(em, self.capital)
        self.glyphs = [(cell, left, top, advance)]
        self.number = {}
        borrowed = []
        for char in sorted(set(characters)):
            source = font if font.has(char) else spare
            if source is spare:
                borrowed.append(char)
                if not spare.has(char):
                    sys.exit(f"{name}: no font has {char!r}")
            mask, left, top = bitmap(source.big, char, RANGE // 2 * OVER)
            cell = np.zeros((0, 0), np.uint8) if mask is None else distance(mask)
            self.number[char] = len(self.glyphs)
            self.glyphs.append((cell, left, top, source.length(char) / METRIC))
        kerning = np.zeros((len(self.glyphs), len(self.glyphs)), np.int16)
        own = [char for char in self.number if char not in borrowed]
        for a in own:
            for b in own:
                pair = font.length(a + b, kerning=True) - font.length(a + b)
                kerning[self.number[a], self.number[b]] = round(pair * 1000 / METRIC)
        self.left, rows = classes(kerning)
        self.right, columns = classes(rows.T)
        self.kerning = columns.T
        assert (self.kerning[self.left][:, self.right] == kerning).all()
        # A face without small letters shows their capitals.
        for char in ALL:
            if char not in self.number and char.upper() in self.number:
                self.number[char] = self.number[char.upper()]
        print(f"{name}: {len(self.glyphs)} glyphs, {np.count_nonzero(kerning)} kerning pairs in "
              f"{self.kerning.shape[0]} x {self.kerning.shape[1]} classes, capitals {self.capital}, shared height "
              f"{self.shared}, from {fallback}: {''.join(borrowed) or 'none'}")

    def pack(self, places):
        out = bytearray(struct.pack("<fffHHHH", self.em, self.shared, self.capital, len(self.glyphs),
                                    len(self.number), *self.kerning.shape))
        for (cell, left, top, advance), (x, y) in zip(self.glyphs, places):
            out += struct.pack("<HHHHhhf", x, y, cell.shape[1], cell.shape[0], left, top, advance)
        for char, glyph in sorted(self.number.items()):
            out += struct.pack("<HH", ord(char), glyph)
        return out + self.left.tobytes() + self.right.tobytes() + self.kerning.astype("<i2").tobytes()


def place(cells):
    """Shelves, the tallest first; one empty texel between cells."""
    x = y = shelf = 0
    places = {}
    for key, cell in sorted(cells.items(), key=lambda item: (-item[1].shape[0], item[0])):
        height, width = cell.shape
        if x + width > WIDTH:
            x, y, shelf = 0, y + shelf + 1, 0
        places[key] = (x, y)
        x += width + 1
        shelf = max(shelf, height)
    return places, (y + shelf + 3) // 4 * 4


def bake():
    faces = [Face(*face) for face in FACES]
    cells = {(f, g): glyph[0] for f, face in enumerate(faces) for g, glyph in enumerate(face.glyphs) if glyph[0].size}
    places, height = place(cells)
    texels = np.zeros((height, WIDTH), np.uint8)
    for key, cell in cells.items():
        x, y = places[key]
        texels[y:y + cell.shape[0], x:x + cell.shape[1]] = cell
    body = b"".join(bytes(face.pack([places.get((f, g), (0, 0)) for g in range(len(face.glyphs))]))
                    for f, face in enumerate(faces)) + texels.tobytes()
    header = b"DFUA" + struct.pack("<HHHHf", VERSION, len(faces), WIDTH, height, RANGE)
    used = sum(cell.size for cell in cells.values())
    print(f"atlas {WIDTH} x {height}, {100 * used // texels.size}% used")
    return header + zlib.compress(body, 9), texels


def main():
    parser = argparse.ArgumentParser(description="Bakes assets/fonts/ui.dfatlas.")
    parser.add_argument("--check", action="store_true", help="write nothing; fail when the file is another one")
    parser.add_argument("--preview", metavar="PNG", help="also write the texels as a picture")
    arguments = parser.parse_args()
    if not features.check("raqm"):
        sys.exit("PIL without raqm reads no kerning of an OpenType font")
    start = time.time()
    data, texels = bake()
    print(f"{len(data)} bytes, {time.time() - start:.0f} s")
    if arguments.preview:
        Image.fromarray(texels).save(arguments.preview)
    if not arguments.check:
        OUTPUT.write_bytes(data)
    elif not OUTPUT.exists() or OUTPUT.read_bytes() != data:
        sys.exit(f"{OUTPUT} is not what this script and these fonts give here")


if __name__ == "__main__":
    main()
