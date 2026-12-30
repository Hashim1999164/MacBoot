#!/usr/bin/env python3
"""Makes every picture MacBoot uses from the drawings in assets.

    python3 tools/make-icons.py

assets/branding/app-icon.svg becomes the PNG files next to it and the icon of the program. Lucide's icons in
assets/icons become src/MacBoot.UI/Theme/Icons.axaml. The results are committed, so only whoever changes a drawing has to
run this. It needs nothing but Python.
"""
import math
import re
import struct
import xml.etree.ElementTree as ET
import zlib
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
BRANDING = ROOT / "assets/branding"
PNG_SIZES = (16, 32, 64, 128, 256)
# What Windows asks for at 100 to 300 %: 16 in lists and the title bar, 24 in the taskbar, 32 and 48 on the desktop.
ICO_SIZES = (16, 20, 24, 32, 40, 48, 64, 256)
SAMPLES = 16


def shapes(svg):
    """The shapes of a drawing in the order they are drawn, as (name, attributes, id)."""
    for element in ET.parse(svg).getroot():
        if isinstance(element.tag, str):
            yield element.tag.split("}")[1], element.attrib, element.get("id")


def number(value):
    return f"{value:.3f}".rstrip("0").rstrip(".")


# --- Drawing the app icon ---

def outline(name, attributes):
    """The corners of a rectangle or polygon. Those are the only shapes the app icon may consist of."""
    if name == "polygon":
        return [tuple(map(float, point.split(","))) for point in attributes["points"].split()]
    if name != "rect":
        raise SystemExit(f"The app icon can't contain a <{name}>.")
    x, y, width, height, r = (float(attributes.get(key, 0)) for key in ("x", "y", "width", "height", "rx"))
    if r == 0:
        return [(x, y), (x + width, y), (x + width, y + height), (x, y + height)]
    centres = ((x + width - r, y + r), (x + width - r, y + height - r), (x + r, y + height - r), (x + r, y + r))
    return [(cx + r * math.cos(angle), cy + r * math.sin(angle))
            for quarter, (cx, cy) in enumerate(centres)
            for angle in (math.radians(90 * (quarter - 1) + 90 * step / 24) for step in range(25))]


def coverage(corners, size):
    """How much of each pixel lies inside the outline, from 0 to 1."""
    rows = [[0.0] * size for _ in range(size)]
    edges = list(zip(corners, corners[1:] + corners[:1]))
    for line in range(size * SAMPLES):
        y = (line + 0.5) / SAMPLES
        crossings = sorted(x1 + (y - y1) * (x2 - x1) / (y2 - y1) for (x1, y1), (x2, y2) in edges if (y1 <= y) != (y2 <= y))
        for left, right in zip(crossings[::2], crossings[1::2]):
            for x in range(max(0, int(left)), min(size, math.ceil(right))):
                rows[line // SAMPLES][x] += max(0.0, min(right, x + 1) - max(left, x)) / SAMPLES
    return rows


def draw(svg, size):
    """The drawing as rows of (red, green, blue, alpha), each from 0 to 255."""
    pixels = [[(0.0, 0.0, 0.0, 0.0)] * size for _ in range(size)]
    for name, attributes, _ in shapes(svg):
        colour = [int(attributes["fill"][i:i + 2], 16) for i in (1, 3, 5)]
        corners = [(x * size / 16, y * size / 16) for x, y in outline(name, attributes)]
        for row, covered in zip(pixels, coverage(corners, size)):
            for x, new in enumerate(covered):
                if new > 0:
                    *old, alpha = row[x]
                    total = new + alpha * (1 - new)
                    row[x] = (*((c * new + o * alpha * (1 - new)) / total for c, o in zip(colour, old)), total)
    return [[(round(r), round(g), round(b), round(a * 255)) for r, g, b, a in row] for row in pixels]


def png(pixels):
    def chunk(kind, data):
        return struct.pack(">I", len(data)) + kind + data + struct.pack(">I", zlib.crc32(kind + data))

    size = len(pixels)
    raw = b"".join(b"\0" + bytes(value for pixel in row for value in pixel) for row in pixels)
    header = struct.pack(">IIBBBBB", size, size, 8, 6, 0, 0, 0)
    return b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", header) + chunk(b"IDAT", zlib.compress(raw, 9)) + chunk(b"IEND", b"")


def bitmap(pixels):
    """The older form of a picture in an ICO file: colours from the bottom up, then one bit for each pixel that's empty."""
    size = len(pixels)
    colours = b"".join(bytes((b, g, r, a)) for row in reversed(pixels) for r, g, b, a in row)
    width = (size + 31) // 32 * 32
    mask = b"".join(int("".join("0" if x < size and row[x][3] else "1" for x in range(width)), 2).to_bytes(width // 8, "big")
                    for row in reversed(pixels))
    return struct.pack("<IiiHHIIiiII", 40, size, size * 2, 1, 32, 0, len(colours) + len(mask), 0, 0, 0, 0) + colours + mask


def ico(pictures):
    """PNG only at 256, where Windows itself uses it. Some programs can't read smaller ones."""
    data = [png(pixels) if len(pixels) == 256 else bitmap(pixels) for pixels in pictures]
    offset = 6 + 16 * len(data)
    entries = b""
    for pixels, stored in zip(pictures, data):
        side = len(pixels) % 256
        entries += struct.pack("<BBBBHHII", side, side, 0, 0, 1, 32, len(stored), offset)
        offset += len(stored)
    return struct.pack("<HHH", 0, 1, len(data)) + entries + b"".join(data)


# --- Turning shapes into what the window draws ---

def path(name, attributes):
    """The shape in the path language that SVG and Avalonia share."""
    get = lambda key: float(attributes.get(key, 0))
    if name == "path":
        # Several paths become one. Starting with "m" would then mean "from where the last one ended".
        start = re.match(r"m\s*(-?[\d.]+)[\s,]*(-?[\d.]+)\s*", attributes["d"])
        if not start:
            return attributes["d"]
        rest = attributes["d"][start.end():]
        return f"M{start[1]} {start[2]}{'l' if re.match(r'[-.0-9]', rest) else ''}{rest}"
    if name == "circle":
        x, y, r = get("cx"), get("cy"), get("r")
        arcs = "".join(f"A{number(r)} {number(r)} 0 0 1 {number(end)} {number(y)}" for end in (x + r, x - r))
        return f"M{number(x - r)} {number(y)}{arcs}Z"
    if name == "polygon":
        return "M" + "L".join(f"{number(x)} {number(y)}" for x, y in outline(name, attributes)) + "Z"
    if name != "rect":
        raise SystemExit(f"Icons with a <{name}> aren't supported yet.")
    x, y, width, height, r = get("x"), get("y"), get("width"), get("height"), get("rx")
    corner = lambda dx, dy: f"a{number(r)} {number(r)} 0 0 1 {number(dx)} {number(dy)}" if r else ""
    across, down = number(width - 2 * r), number(height - 2 * r)
    return (f"M{number(x + r)} {number(y)}h{across}{corner(r, r)}v{down}{corner(-r, r)}"
            f"h-{across}{corner(-r, -r)}v-{down}{corner(r, -r)}Z")


def resources():
    geometries = []
    for svg in sorted((ROOT / "assets/icons").glob("*.svg")):
        key = "Icon." + "".join(word.capitalize() for word in svg.stem.split("-"))
        geometries.append((key, "".join(path(name, attributes) for name, attributes, _ in shapes(svg))))
    parts = {}
    for name, attributes, part in shapes(BRANDING / "app-icon.svg"):
        parts[part] = parts.get(part, "") + path(name, attributes)
    geometries += [(f"AppIcon.{part}", data) for part, data in parts.items()]
    lines = [f'  <StreamGeometry x:Key="{key}">{data}</StreamGeometry>' for key, data in geometries]
    return "\n".join([
        '<ResourceDictionary xmlns="https://github.com/avaloniaui" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">',
        "  <!-- Made by tools/make-icons.py from the drawings in assets. Change those, not this file. -->",
        *lines, "</ResourceDictionary>", ""])


def main():
    drawings = {size: draw(BRANDING / "app-icon.svg", size) for size in {*PNG_SIZES, *ICO_SIZES}}
    for size in PNG_SIZES:
        (BRANDING / f"app-icon-{size}.png").write_bytes(png(drawings[size]))
    (BRANDING / "app-icon.ico").write_bytes(ico([drawings[size] for size in ICO_SIZES]))
    target = ROOT / "src/MacBoot.UI/Theme/Icons.axaml"
    target.parent.mkdir(parents=True, exist_ok=True)
    target.write_bytes(resources().encode())


if __name__ == "__main__":
    main()
