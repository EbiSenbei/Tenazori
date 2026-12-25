"""Tenazori のアイコンを描く。使い方: python make_icon.py [比較画像の出力先]
座標は 256x256 を基準とし、小さいサイズでは線を太くして見分けやすくする。"""
import math
import sys
from pathlib import Path

from PIL import Image, ImageDraw

SIZES = [16, 20, 24, 32, 40, 48, 64, 128, 256]
SCALE = 8
WHITE, RED = (255, 255, 255), (255, 92, 92)
CURSOR = [(0, 0), (0, 112), (27, 88), (45, 128), (68, 118), (50, 79), (86, 76)]


def bezier(p0, p1, p2, p3, n=200):
    for i in range(n + 1):
        t = i / n
        u = 1 - t
        yield tuple(u**3 * a + 3 * u * u * t * b + 3 * u * t * t * c + t**3 * d
                    for a, b, c, d in zip(p0, p1, p2, p3))


class Canvas:
    def __init__(self, size, top, bottom):
        self.k = size * SCALE / 256
        n = size * SCALE
        gradient = Image.new("RGB", (1, n))
        for y in range(n):
            gradient.putpixel((0, y), tuple(round(a + (b - a) * y / n) for a, b in zip(top, bottom)))
        mask = Image.new("L", (n, n))
        ImageDraw.Draw(mask).rounded_rectangle(self.scale((8, 8, 248, 248)), 56 * self.k, fill=255)
        self.image = Image.new("RGBA", (n, n))
        self.image.paste(gradient.resize((n, n)), mask=mask)
        self.size = size

    def scale(self, values):
        return [v * self.k for v in values]

    def layer(self, draw, color, alpha=1.0):
        mask = Image.new("L", self.image.size)
        draw(ImageDraw.Draw(mask))
        mask = mask.point(lambda v: round(v * alpha))
        self.image.alpha_composite(Image.merge("RGBA", [Image.new("L", mask.size, c) for c in color] + [mask]))

    def dot(self, x, y, r, color, alpha=1.0):
        self.layer(lambda d: d.ellipse(self.scale((x - r, y - r, x + r, y + r)), fill=255), color, alpha)

    def stroke(self, points, width, color, alpha=1.0):
        r = width / 2
        points = list(points)

        def draw(d):
            d.line([tuple(self.scale(p)) for p in points], fill=255, width=round(width * self.k), joint="curve")
            for x, y in points:
                d.ellipse(self.scale((x - r, y - r, x + r, y + r)), fill=255)
        self.layer(draw, color, alpha)

    def cursor(self, x, y, zoom, outline, border):
        points = [(x + a * zoom, y + b * zoom) for a, b in CURSOR]
        self.stroke(points + points[:1], border * 2, outline)
        self.layer(lambda d: d.polygon([tuple(self.scale(p)) for p in points], fill=255), outline)
        self.stroke(points + points[:1], 6, WHITE)
        self.layer(lambda d: d.polygon([tuple(self.scale(p)) for p in points], fill=255), WHITE)

    def finish(self):
        return self.image.resize((self.size, self.size), Image.LANCZOS)


def trace(size):
    """A: 赤い記録点から伸びた軌跡を、カーソルがなぞる。"""
    small = size <= 32
    c = Canvas(size, (38, 198, 190), (28, 92, 200))
    path = list(bezier((56, 194), (28, 30), (128, 10), (128, 104)))
    c.stroke(path, 30 if small else 22, WHITE)
    c.dot(58, 190, 34 if small else 28, WHITE)
    c.dot(58, 190, 24 if small else 19, RED)
    c.cursor(118, 92, 0.98, (24, 72, 160), 14 if small else 11)
    return c.finish()


def repeat(size):
    """B: 繰り返しの矢印の中にカーソル。"""
    small = size <= 32
    c = Canvas(size, (255, 160, 80), (226, 72, 96))
    arc = [(128 + 78 * math.cos(math.radians(a)), 128 + 78 * math.sin(math.radians(a))) for a in range(-40, 236, 3)]
    c.stroke(arc, 26 if small else 19, WHITE)
    c.layer(lambda d: d.polygon([tuple(c.scale(p)) for p in ((160, 34), (222, 96), (150, 104))], fill=255), WHITE)
    c.cursor(100, 76, 0.80, (160, 40, 70), 12 if small else 9)
    return c.finish()


def letter(size):
    """C: 軌跡で書いた T。終点が記録の赤い点。"""
    small = size <= 32
    c = Canvas(size, (92, 84, 214), (48, 36, 130))
    width = 36 if small else 28
    c.stroke(bezier((52, 92), (90, 48), (160, 110), (206, 66)), width, WHITE)
    c.stroke(bezier((132, 84), (116, 130), (150, 150), (128, 176)), width, WHITE)
    c.dot(126, 190, 34 if small else 28, WHITE)
    c.dot(126, 190, 24 if small else 19, RED)
    return c.finish()


def save_ico(draw, path):
    images = [draw(s) for s in SIZES]
    images[-1].save(path, sizes=[(s, s) for s in SIZES], append_images=images[:-1])


if __name__ == "__main__":
    root = Path(__file__).resolve().parents[2]
    save_ico(trace, root / "src/Tenazori/Assets/tenazori.ico")
    if len(sys.argv) > 1:
        shown = [256, 128, 64, 48, 32, 24, 16]
        sheet = Image.new("RGB", (sum(shown) + 20 * 8 + 170, 3 * 280), (243, 243, 243))
        ImageDraw.Draw(sheet).rectangle((sum(shown) + 160, 0, sheet.width, sheet.height), fill=(32, 32, 32))
        for row, draw in enumerate((trace, repeat, letter)):
            x = 20
            for s in shown:
                sheet.paste(draw(s), (x, row * 280 + 12), draw(s))
                x += s + 20
            for i, s in enumerate((32, 24, 16)):
                sheet.paste(draw(s), (x + 20 + i * 45, row * 280 + 12), draw(s))
            enlarged = draw(16).resize((128, 128), Image.NEAREST)
            sheet.paste(enlarged, (x + 18, row * 280 + 80), enlarged)
        sheet.save(sys.argv[1])
