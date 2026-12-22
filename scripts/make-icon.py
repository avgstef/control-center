#!/usr/bin/env python3
"""Draws assets/avgstef.ico, assets/avgstef-logo.png and the splash picture. Needs cairocffi and Pillow."""
import io, math, struct, pathlib
import cairocffi as cairo
from PIL import Image, ImageFilter

ROOT = pathlib.Path(__file__).resolve().parent.parent

def picture(surface):
    data = bytes(surface.get_data()); w, h = surface.get_width(), surface.get_height()
    im = Image.frombuffer("RGBA", (w, h), data, "raw", "BGRa", surface.get_stride(), 1)
    return im.convert("RGBA") if im.mode != "RGBA" else im.copy()

def hexagon(c, x, y, r):
    for i in range(6):
        a = math.radians(60 * i - 90)
        (c.move_to if i == 0 else c.line_to)(x + r * math.cos(a), y + r * math.sin(a))
    c.close_path()

def rounded(c, x, y, w, h, r):
    c.new_sub_path()
    for i, (cx, cy) in enumerate([(x + w - r, y + r), (x + w - r, y + h - r), (x + r, y + h - r), (x + r, y + r)]):
        c.arc(cx, cy, r, math.radians(-90 + 90 * i), math.radians(90 * i))
    c.close_path()

def orange(c, s):
    g = cairo.LinearGradient(s * .2, s * .1, s * .8, s * .9)
    g.add_color_stop_rgb(0, 1, .70, .36); g.add_color_stop_rgb(.5, 1, .478, .102); g.add_color_stop_rgb(1, .93, .27, 0)
    return g

def mark(c, s, r, width, core):
    c.set_line_join(cairo.LINE_JOIN_ROUND)
    c.set_source(orange(c, s)); c.set_line_width(width); hexagon(c, s / 2, s / 2, r); c.stroke()
    c.set_source(orange(c, s)); c.set_line_width(core * .35); hexagon(c, s / 2, s / 2, core); c.fill_preserve(); c.stroke()

def icon(s):
    small = s <= 32
    base = cairo.ImageSurface(cairo.FORMAT_ARGB32, s, s); c = cairo.Context(base)
    m = 0 if small else s * .03
    rounded(c, m, m, s - 2 * m, s - 2 * m, s * .23)
    g = cairo.LinearGradient(0, 0, 0, s); g.add_color_stop_rgb(0, .20, .135, .095); g.add_color_stop_rgb(1, .055, .042, .035)
    c.set_source(g); c.fill_preserve()
    c.set_source_rgba(1, .6, .3, .28); c.set_line_width(max(1, s * .012)); c.stroke()
    r, width, core = s * (.33 if small else .30), s * (.125 if small else .082), s * (.105 if small else .088)
    out = picture(base)
    if not small:
        light = cairo.ImageSurface(cairo.FORMAT_ARGB32, s, s); mark(cairo.Context(light), s, r, width * 1.2, core * 1.2)
        glow = picture(light).filter(ImageFilter.GaussianBlur(s * .07)); glow.putalpha(glow.getchannel("A").point(lambda a: int(a * .75)))
        mask = out.getchannel("A"); out = Image.alpha_composite(out, glow); out.putalpha(mask)
    top = cairo.ImageSurface(cairo.FORMAT_ARGB32, s, s); mark(cairo.Context(top), s, r, width, core)
    return Image.alpha_composite(out, picture(top))

def bitmap(im):
    """Classic icon bitmaps: every part of Windows can show them, unlike small PNG pictures."""
    w, h = im.size; px = im.tobytes("raw", "BGRA"); rows = b"".join(px[y * w * 4:(y + 1) * w * 4] for y in range(h - 1, -1, -1))
    a = im.getchannel("A").tobytes(); line = ((w + 31) // 32) * 4; mask = b""
    for y in range(h - 1, -1, -1):
        bits = bytearray(line)
        for x in range(w):
            if a[y * w + x] < 8: bits[x // 8] |= 128 >> (x % 8)
        mask += bytes(bits)
    return struct.pack("<IiiHHIIiiII", 40, w, h * 2, 1, 32, 0, len(rows) + len(mask), 0, 0, 0, 0) + rows + mask

sizes = [16, 20, 24, 30, 32, 36, 40, 48, 60, 64, 72, 80, 96, 128, 256]
parts = []
for s in sizes:
    im = icon(s)
    if s == 256:
        b = io.BytesIO(); im.save(b, "PNG"); parts.append(b.getvalue())
    else:
        parts.append(bitmap(im))
at = 6 + 16 * len(sizes); head = struct.pack("<HHH", 0, 1, len(sizes))
for s, p in zip(sizes, parts):
    head += struct.pack("<BBBBHHII", s % 256, s % 256, 0, 0, 1, 32, len(p), at); at += len(p)
(ROOT / "assets/avgstef.ico").write_bytes(head + b"".join(parts))
icon(1024).save(ROOT / "assets/avgstef-logo.png")

# Splash: the same smoked glass as the window.
W, H, K = 460, 280, 2
s = cairo.ImageSurface(cairo.FORMAT_ARGB32, W * K, H * K); c = cairo.Context(s); c.scale(K, K)
rounded(c, 10, 10, W - 20, H - 20, 18)
g = cairo.LinearGradient(0, 0, W, H); g.add_color_stop_rgb(0, .115, .085, .068); g.add_color_stop_rgb(1, .05, .042, .038); c.set_source(g); c.fill_preserve(); c.clip_preserve()
g = cairo.RadialGradient(W / 2, H * .36, 0, W / 2, H * .36, 190); g.add_color_stop_rgba(0, 1, .478, .102, .34); g.add_color_stop_rgba(1, 1, .478, .102, 0); c.set_source(g); c.paint(); c.reset_clip()
rounded(c, 10, 10, W - 20, H - 20, 18); c.set_source_rgba(1, .6, .3, .35); c.set_line_width(1); c.stroke()
c.save(); c.translate(W / 2 - 60, H * .36 - 60); mark(c, 120, 36, 9.5, 10.5); c.restore()
c.set_source_rgb(.96, .95, .94); c.select_font_face("DejaVu Sans", cairo.FONT_SLANT_NORMAL, cairo.FONT_WEIGHT_BOLD); c.set_font_size(26)
x = c.text_extents("avgstef"); c.move_to(W / 2 - x[2] / 2 - x[0], H * .75); c.show_text("avgstef")
picture(s).resize((W, H), Image.LANCZOS).save(ROOT / "src/avgstef.App/Assets/splash.png")
