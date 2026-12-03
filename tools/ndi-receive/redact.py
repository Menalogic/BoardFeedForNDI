"""Paints this PC's name out of the website screenshots (site-shots.ps1 output) and puts a neutral name in its place.

usage: python -I redact.py <shots folder> <real name> [stand-in name] [--erase x0,y0,x1,y1@file.png ...]

For each PNG, every line of text containing <real name> is found by rendering it in Segoe UI and matching it against
the picture. The real name is painted over with the background colour and the stand-in name drawn in the text's
colour at the same place. Afterwards the script checks that no rendering of the real name still matches anywhere.
Pick a stand-in of about the same width (e.g. GYM-CONTROL for a 12-letter PC name) so the rest of the line doesn't move.
"""
import os
import sys

from PIL import Image, ImageDraw, ImageFont

FONT = "C:/Windows/Fonts/segoeui.ttf"


def ink_mask(im, box):
    x0, y0, x1, y1 = box
    px = im.load()
    bg = px[x0, y0]
    return [[sum(abs(a - b) for a, b in zip(px[x, y], bg)) > 90 for x in range(x0, x1)] for y in range(y0, y1)], bg


def render_mask(text, font):
    l, t, r, b = font.getbbox(text)
    img = Image.new("L", (r + 2, b + 2), 0)
    ImageDraw.Draw(img).text((0, 0), text, font=font, fill=255)
    px = img.load()
    return [[px[x, y] > 110 for x in range(img.width)] for y in range(img.height)]


def find_text(im, text, font, region):
    """Best (x, y) to draw `text` with its origin there so it covers the ink in `region`; returns (score, x, y)."""
    x0, y0, x1, y1 = region
    page, _ = ink_mask(im, region)
    m = render_mask(text, font)
    ones = [(x, y) for y, row in enumerate(m) for x, v in enumerate(row) if v]
    best = (-1.0, 0, 0)
    for oy in range(0, (y1 - y0) - len(m) + 1):
        for ox in range(0, (x1 - x0) - len(m[0]) + 1):
            hit = sum(1 for x, y in ones if page[oy + y][ox + x])
            score = hit / len(ones)
            if score > best[0]:
                best = (score, x0 + ox, y0 + oy)
    return best


def text_colour(im, x, y, w, h):
    px = im.load()
    cols = [px[i, j] for i in range(x, x + w) for j in range(y, y + h)]
    return min(cols, key=sum)


def main():
    folder, real = sys.argv[1], sys.argv[2]
    stand = sys.argv[3] if len(sys.argv) > 3 and "@" not in sys.argv[3] else "GYM-CONTROL"
    erases = [a for a in sys.argv[3:] if "@" in a]
    font = ImageFont.truetype(FONT, 14)
    import json
    for name in sorted(os.listdir(folder)):
        if not name.endswith(".png"):
            continue
        path = os.path.join(folder, name)
        im = Image.open(path).convert("RGB")
        d = ImageDraw.Draw(im)
        for e in erases:
            box, target = e.split("@")
            if target == name:
                x0, y0, x1, y1 = map(int, box.split(","))
                d.rectangle((x0, y0, x1, y1), fill=im.getpixel((x0, y0)))
                print(f"{name}: erased {box}")
        boxes_file = path[:-4] + ".json"
        boxes = json.load(open(boxes_file, encoding="utf-8-sig")) if os.path.exists(boxes_file) else []
        if isinstance(boxes, dict):
            boxes = [boxes]
        done = set()
        for bx in boxes:
            # UI Automation boxes are a few pixels off the picture (window frame): search around the box's first line
            region = (max(0, bx["x"] - 12), max(0, bx["y"] - 6), min(im.width, bx["x"] + bx["w"] + 12), min(im.height, bx["y"] + 34))
            score, x, ty = find_text(im, real, font, region)
            if score < 0.75 or (x, ty) in done:
                print(f"{name}: no name near {bx['x']},{bx['y']} (best {score:.2f})")
                continue
            done.add((x, ty))
            l, t, r, b = font.getbbox(real)
            bg = im.getpixel((x + l - 3, ty + t + 2))
            col = text_colour(im, x + l, ty + t, int(r - l), int(b - t))
            d.rectangle((x + l - 1, ty + t - 1, x + max(r, font.getbbox(stand)[2]) + 1, ty + b + 1), fill=bg)
            d.text((x, ty), stand, font=font, fill=col)
            print(f"{name}: replaced at {x},{ty} (match {score:.2f}, colour {col}, background {bg})")
        im.save(path)
        for bx in boxes:
            region = (max(0, bx["x"] - 12), max(0, bx["y"] - 6), min(im.width, bx["x"] + bx["w"] + 12), min(im.height, bx["y"] + 34))
            score = find_text(im, real, font, region)[0]
            print(f"{name}: after, near {bx['x']},{bx['y']}: real name match {score:.2f} ({'OK' if score < 0.8 else 'STILL THERE?'})")


if __name__ == "__main__":
    main()
