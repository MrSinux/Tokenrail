"""Builds the README pictures from a --docs recording of the real sidebar.

    dotnet run --project src/Tokenrail -- --docs C:\\temp\\tokenrail-docs --no-autostart-follow
    dotnet run --project src/Tokenrail -- --docs C:\\temp\\tokenrail-light --light --stills --no-autostart-follow
    python tools/make-docs.py C:\\temp\\tokenrail-docs C:\\temp\\tokenrail-light

Writes docs/hero.png, docs/hero-dark.png, docs/social-preview.png (1280x640),
docs/sidebar-in-motion.gif and docs/screenshots/*.png. The recordings use demo data only. The light one
goes into the light hero and the picture of both looks.
Needs Windows (for the Segoe UI fonts), Pillow and NumPy.
"""
import csv
import sys
from pathlib import Path

import numpy as np
from PIL import Image, ImageDraw, ImageFont

ROOT = Path(__file__).resolve().parent.parent
DOCS = ROOT / "docs"
SHOTS = DOCS / "screenshots"
ICON = ROOT / "src" / "Tokenrail" / "Assets" / "gauge-160.png"
FONTS = Path(r"C:\Windows\Fonts")
REC_SCALE = 2  # the recording is rendered at 2x

THEMES = {
    "light": dict(bg=((0xF9, 0xFA, 0xFC), (0xED, 0xF0, 0xF4)), border=(0xE1, 0xE5, 0xEA), fg=(0x14, 0x17, 0x1C),
                  accent=(0x0F, 0x9C, 0x86), muted=(0x55, 0x5E, 0x6B), faint=(0x7A, 0x83, 0x8F),
                  chip=(0xFF, 0xFF, 0xFF), chip_line=(0xD5, 0xDA, 0xE1)),
    "dark": dict(bg=((0x18, 0x1A, 0x1F), (0x0F, 0x11, 0x15)), border=(0x27, 0x2B, 0x32), fg=(0xF3, 0xF5, 0xF8),
                 accent=(0x3C, 0xC9, 0xB3), muted=(0xA4, 0xAC, 0xB8), faint=(0x80, 0x88, 0x94),
                 chip=(0x1D, 0x20, 0x26), chip_line=(0x33, 0x38, 0x40)),
}

HEADLINE = ["Your AI limits and spend,", "one hover away."]
SUBTITLE = ("A Windows 11 sidebar of usage rings that slides out from the edge of the screen: "
            "your Claude and ChatGPT plan limits with live reset countdowns, and what the "
            "Anthropic and OpenAI APIs cost you against budgets you set.")
CHIPS = [".NET 8", "WPF", "Windows 11", "MIT"]
FOOTER = "Unofficial. Not affiliated with or endorsed by Anthropic, OpenAI or Google."


def font(name, size):
    return ImageFont.truetype(str(FONTS / name), int(round(size)))


def wallpaper(w, h):
    """A calm blue desktop, the same everywhere so the pictures read as one set."""
    y, x = np.mgrid[0:h, 0:w].astype(np.float32)
    x /= max(w - 1, 1)
    y /= max(h - 1, 1)
    top = np.array([0x2C, 0x4C, 0x8E], np.float32)
    low = np.array([0x10, 0x18, 0x2E], np.float32)
    t = np.clip(0.6 * y + 0.4 * (1 - x), 0, 1)[..., None]
    img = top * (1 - t) + low * t
    d = np.sqrt(((x - 0.25) / 0.7) ** 2 + ((y - 0.3) / 0.6) ** 2)[..., None]
    img += (np.clip(1 - d, 0, 1) ** 2) * np.array([0x3A, 0x52, 0x8C], np.float32) * 0.5
    return Image.fromarray(np.clip(img, 0, 255).astype(np.uint8), "RGB")


def vertical(w, h, c0, c1):
    t = np.linspace(0, 1, h, dtype=np.float32)[:, None, None]
    img = np.array(c0, np.float32) * (1 - t) + np.array(c1, np.float32) * t
    return Image.fromarray(np.repeat(img, w, axis=1).astype(np.uint8), "RGB")


def rounded_mask(size, radius, ss=3):
    w, h = size
    m = Image.new("L", (w * ss, h * ss), 0)
    ImageDraw.Draw(m).rounded_rectangle((0, 0, w * ss - 1, h * ss - 1), radius * ss, fill=255)
    return m.resize((w, h), Image.LANCZOS)


def bbox(img, threshold=8):
    a = np.asarray(img.getchannel("A")) > threshold
    ys, xs = np.nonzero(a)
    return int(xs.min()), int(ys.min()), int(xs.max()) + 1, int(ys.max()) + 1


def union(boxes):
    return (min(b[0] for b in boxes), min(b[1] for b in boxes), max(b[2] for b in boxes), max(b[3] for b in boxes))


def desktop(still, box, pad, radius):
    """A piece of desktop with the sidebar window on it. box is the part of the window to show,
    pad = (left, top, bottom) of wallpaper around it; the window's right edge is the screen's."""
    x0, y0, x1, y1 = box
    pl, pt, pb = pad
    tile = wallpaper(pl + still.width - x0, pt + (y1 - y0) + pb).convert("RGBA")
    tile.alpha_composite(still.crop((x0 - pl, y0 - pt, still.width, y1 + pb)))
    if radius:
        tile.putalpha(rounded_mask(tile.size, radius))
    return tile


def wrap(draw, text, fnt, width):
    lines, line = [], ""
    for word in text.split():
        trial = f"{line} {word}".strip()
        if draw.textlength(trial, font=fnt) <= width or not line:
            line = trial
        else:
            lines.append(line)
            line = word
    return lines + [line]


# ---------------- Hero and social preview ----------------

def poster(rec, w, h, theme, rounded, scale=2):
    """Text on the left, a desktop with the sidebar on the right. Laid out in 1x units, drawn at `scale`."""
    t = THEMES[theme]
    s = scale
    W, H = int(w * s), int(h * s)
    img = vertical(W, H, *t["bg"]).convert("RGBA")
    draw = ImageDraw.Draw(img)

    m = h * 0.092
    pw, ph = w * 0.43, h - 2 * m
    px, py = w - m - pw, m

    # The desktop: a faint window of "your work" behind the sidebar.
    still = rec["card-claude-plan"]
    box = rec["box:card-claude-plan"]
    panel = wallpaper(int(pw * s), int(ph * s)).convert("RGBA")
    ghost = Image.new("RGBA", panel.size, (0, 0, 0, 0))
    g = ImageDraw.Draw(ghost)
    gx0, gy0, gx1, gy1 = pw * 0.06 * s, ph * 0.1 * s, pw * 0.7 * s, ph * 0.86 * s
    g.rounded_rectangle((gx0, gy0, gx1, gy1), 10 * s, fill=(255, 255, 255, 30))
    g.rounded_rectangle((gx0, gy0, gx1, gy0 + 34 * s), 10 * s, fill=(255, 255, 255, 22))
    g.rectangle((gx0, gy0 + 24 * s, gx1, gy0 + 34 * s), fill=(255, 255, 255, 22))
    for i, frac in enumerate([0.62, 0.8, 0.45, 0.7, 0.55, 0.74, 0.38, 0.66]):
        ly = gy0 + (58 + i * 30) * s
        if ly > gy1 - 24 * s:
            break
        g.rounded_rectangle((gx0 + 22 * s, ly, gx0 + 22 * s + (gx1 - gx0 - 44 * s) * frac, ly + 9 * s), 4 * s, fill=(255, 255, 255, 34))
    panel.alpha_composite(ghost)
    side = still if s == REC_SCALE else still.resize((still.width * s // REC_SCALE, still.height * s // REC_SCALE), Image.LANCZOS)
    pad_l = panel.width - side.width   # the window's right edge is the screen's
    content_h = (box[3] - box[1]) * s // REC_SCALE
    top = int((ph * s - content_h) / 2) - box[1] * s // REC_SCALE
    panel.alpha_composite(side.crop((-pad_l, -top, side.width, -top + panel.height)))
    panel.putalpha(rounded_mask(panel.size, int(16 * s)))
    img.alpha_composite(panel, (int(px * s), int(py * s)))
    # A hairline round the desktop, blended (ImageDraw on RGBA would overwrite the alpha).
    line = Image.new("RGBA", img.size, (0, 0, 0, 0))
    ImageDraw.Draw(line).rounded_rectangle((px * s, py * s, (px + pw) * s - 1, (py + ph) * s - 1), 16 * s,
                                           outline=(255, 255, 255, 26) if theme == "dark" else (0, 0, 0, 24), width=max(1, s // 2))
    img.alpha_composite(line)

    # The words.
    x = m + 4
    col = px - m - x
    icon_size = h * 0.085
    icon = Image.open(ICON).convert("RGBA").resize((int(icon_size * s), int(icon_size * s)), Image.LANCZOS)
    ty = h * 0.2
    img.alpha_composite(icon, (int(x * s), int(ty * s)))
    title = font("segoeuib.ttf", h * 0.062 * s)
    draw.text(((x + icon_size + h * 0.022) * s, (ty + icon_size / 2) * s), "Tokenrail", font=title, fill=t["accent"], anchor="lm")

    size = h * 0.068
    while True:
        head = font("segoeuib.ttf", size * s)
        if max(draw.textlength(line, font=head) for line in HEADLINE) <= col * s or size < 20:
            break
        size -= 1
    hy = ty + icon_size + h * 0.12
    draw.text((x * s, hy * s), HEADLINE[0], font=head, fill=t["fg"], anchor="ls")
    hy += size * 1.22
    draw.text((x * s, hy * s), HEADLINE[1], font=head, fill=t["accent"], anchor="ls")

    sub = font("segoeui.ttf", h * 0.027 * s)
    sy = hy + h * 0.065
    for line in wrap(draw, SUBTITLE, sub, col * s):
        draw.text((x * s, sy * s), line, font=sub, fill=t["muted"], anchor="ls")
        sy += h * 0.027 * 1.45

    chip_font = font("seguisb.ttf", h * 0.021 * s)
    cx, cy = x, sy + h * 0.03
    ch = h * 0.05
    for chip in CHIPS:
        tw = draw.textlength(chip, font=chip_font) / s
        cw = tw + h * 0.042
        draw.rounded_rectangle((cx * s, cy * s, (cx + cw) * s, (cy + ch) * s), ch * s / 2, fill=t["chip"], outline=t["chip_line"], width=max(1, s))
        draw.text(((cx + cw / 2) * s, (cy + ch / 2) * s), chip, font=chip_font, fill=t["fg"], anchor="mm")
        cx += cw + h * 0.012

    foot = font("segoeui.ttf", h * 0.019 * s)
    draw.text((x * s, (py + ph - h * 0.01) * s), FOOTER, font=foot, fill=t["faint"], anchor="ls")

    if rounded:
        mask = rounded_mask(img.size, int(26 * s), ss=2)
        border = Image.new("RGBA", img.size, (0, 0, 0, 0))
        ImageDraw.Draw(border).rounded_rectangle((0, 0, W - 1, H - 1), 26 * s, outline=t["border"], width=s)
        img.alpha_composite(border)
        img.putalpha(mask)
    return img


# ---------------- Screenshots ----------------

def screenshots(rec):
    SHOTS.mkdir(parents=True, exist_ok=True)
    pad = 28 * REC_SCALE
    cards = union([rec["box:" + k] for k in ("card-claude-plan", "card-codex-plan", "card-anthropic-api", "card-openai-api", "card-key-rejected")])
    settings = union([rec["box:" + k] for k in ("settings-sidebar", "settings-token-costs", "settings-problems")])
    edge = union([rec["box:pill"], rec["box:tab"]])
    out = {
        "claude-plan": ("card-claude-plan", cards),
        "chatgpt-plan": ("card-codex-plan", cards),
        "anthropic-api": ("card-anthropic-api", cards),
        "openai-api": ("card-openai-api", cards),
        "key-rejected": ("card-key-rejected", cards),
        "settings-sidebar": ("settings-sidebar", settings),
        "settings-token-costs": ("settings-token-costs", settings),
        "settings-checks": ("settings-problems", settings),
        "tucked": ("tab", (edge[0], cards[1], edge[2], cards[3])),
        "pill": ("pill", (edge[0], cards[1], edge[2], cards[3])),
    }
    for name, (still, box) in out.items():
        # The settings panel reaches the bottom of the window: the desktop ends there too.
        bottom = 0 if box is settings else pad
        tile = desktop(rec[still], box, (pad, pad, bottom), 12 * REC_SCALE)
        tile.save(SHOTS / f"{name}.png", optimize=True)
        print(f"screenshots/{name}.png", tile.size)


def both_looks(light, dark):
    """The same card in the light and the dark look, each on its own piece of desktop."""
    pad, gap = 28 * REC_SCALE, 16 * REC_SCALE
    box = dark["box:card-claude-plan"]
    tiles = [desktop(rec["card-claude-plan"], box, (pad, pad, pad), 12 * REC_SCALE) for rec in (light, dark)]
    out = Image.new("RGBA", (sum(t.width for t in tiles) + gap, tiles[0].height), (0, 0, 0, 0))
    out.alpha_composite(tiles[0], (0, 0))
    out.alpha_composite(tiles[1], (tiles[0].width + gap, 0))
    out.save(SHOTS / "light-and-dark.png", optimize=True)
    print("screenshots/light-and-dark.png", out.size)


# ---------------- The GIF ----------------

ARROW = [(0, 0), (0, 17), (4.3, 13), (7.2, 19.6), (9.8, 18.5), (7, 12.2), (12.4, 12.2)]


def cursor_rows(folder):
    with open(folder / "frames" / "cursor.csv", newline="") as f:
        return [(int(r["frame"]), float(r["x"]), float(r["y"]), r["down"] == "1") for r in csv.DictReader(f)]


def gif(folder, out_scale=0.5, fps=25):
    rows = cursor_rows(folder)
    frames = [folder / "frames" / f"f{n:04d}.png" for n, *_ in rows]
    first = Image.open(frames[0])
    acc = np.zeros(first.size[::-1], bool)
    for p in frames:
        acc |= np.asarray(Image.open(p).getchannel("A")) > 8
    ys, xs = np.nonzero(acc)
    margin = 36 * REC_SCALE
    x0, y0 = max(0, int(xs.min()) - margin), max(0, int(ys.min()) - margin)
    x1, y1 = first.width, min(first.height, int(ys.max()) + 1 + margin)
    # A plain top-to-bottom fade: the wallpaper's soft glow would band in a 256-colour GIF.
    back = vertical(x1 - x0, y1 - y0, (0x28, 0x46, 0x84), (0x12, 0x1C, 0x38)).convert("RGBA")
    size = (int((x1 - x0) * out_scale), int((y1 - y0) * out_scale))

    rgb, ui = [], []
    for n, (p, (_, cx, cy, down)) in enumerate(zip(frames, rows)):
        im = back.copy()
        win = Image.open(p).crop((x0, y0, x1, y1))
        im.alpha_composite(win)
        d = ImageDraw.Draw(im)
        tx, ty = cx * REC_SCALE - x0, cy * REC_SCALE - y0
        k = REC_SCALE * 1.15
        if down:
            r = 11 * REC_SCALE
            halo = Image.new("RGBA", im.size, (0, 0, 0, 0))
            ImageDraw.Draw(halo).ellipse((tx - r, ty - r, tx + r, ty + r), fill=(255, 255, 255, 90))
            im.alpha_composite(halo)
        d.polygon([(tx + ax * k, ty + ay * k) for ax, ay in ARROW], fill=(255, 255, 255, 255), outline=(0, 0, 0, 255), width=REC_SCALE)
        rgb.append(im.convert("RGB").resize(size, Image.LANCZOS))
        if n % 6 == 0:
            a = np.asarray(win.getchannel("A").resize(size, Image.LANCZOS)) > 40
            ui.append(np.asarray(rgb[-1])[a])

    # One palette for every frame, so nothing flickers: the wallpaper's tones plus the sidebar's own
    # colours, chosen apart. Chosen together, the wallpaper outnumbers the rings and greys them out.
    wall = back.convert("RGB").resize(size, Image.LANCZOS).quantize(colors=56, method=Image.Quantize.MEDIANCUT)
    # Every distinct colour counts once, so a thin purple ring weighs as much as a big grey card.
    px = np.unique(np.concatenate(ui), axis=0)
    side = Image.fromarray(px.reshape(1, -1, 3)).quantize(colors=199, method=Image.Quantize.MEDIANCUT)
    pal = Image.new("P", (1, 1))
    pal.putpalette(wall.getpalette()[:56 * 3] + side.getpalette()[:199 * 3] + [0, 0, 0])
    pframes = [f.quantize(palette=pal, dither=Image.Dither.NONE) for f in rgb]
    out = DOCS / "sidebar-in-motion.gif"
    pframes[0].save(out, save_all=True, append_images=pframes[1:], duration=int(1000 / fps), loop=0, optimize=False, disposal=1)
    print("sidebar-in-motion.gif", size, f"{out.stat().st_size / 1e6:.2f} MB", len(pframes), "frames")


def stills(folder):
    rec = {}
    for p in (folder / "stills").glob("*.png"):
        rec[p.stem] = Image.open(p).convert("RGBA")
        rec["box:" + p.stem] = bbox(rec[p.stem])
    return rec


def main():
    if len(sys.argv) != 3:
        sys.exit(__doc__)
    folder = Path(sys.argv[1])
    rec, light = stills(folder), stills(Path(sys.argv[2]))
    DOCS.mkdir(exist_ok=True)

    for theme, name, look in (("light", "hero.png", light), ("dark", "hero-dark.png", rec)):
        img = poster(look, 1600, 760, theme, rounded=True)
        img.save(DOCS / name, optimize=True)
        print(name, img.size)
    social = poster(rec, 1280, 640, "dark", rounded=False).convert("RGB").resize((1280, 640), Image.LANCZOS)
    social.save(DOCS / "social-preview.png", optimize=True)
    print("social-preview.png", social.size)
    screenshots(rec)
    both_looks(light, rec)
    gif(folder)


if __name__ == "__main__":
    main()
