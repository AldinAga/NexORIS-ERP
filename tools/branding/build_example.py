"""Draw the logos of the invented example company used by the tests and the demo.

The lettering is made of the outlines of Nunito (SIL Open Font License), so the SVG needs no font.
Usage: pip install cairosvg fonttools pillow && python tools/branding/build_example.py
"""
import hashlib
import io
import json
from pathlib import Path

import cairosvg
from fontTools.pens.svgPathPen import SVGPathPen
from fontTools.ttLib import TTFont
from PIL import Image

ROOT = Path(__file__).resolve().parents[2]
BRANDS = ROOT / "assets/branding"
FONT = TTFont(ROOT / "assets/fonts/nunito/Nunito-Bold.ttf")
INK, GREEN, LEAF, AMBER, WHITE = "#17211C", "#1F5C45", "#4F8F74", "#E0A458", "#FFFFFF"
SIZES = [16, 24, 32, 48, 64, 128, 256]


def letters(text, x, baseline, size, color):
    glyphs, names, scale, out = FONT.getGlyphSet(), FONT.getBestCmap(), size / FONT["head"].unitsPerEm, []
    for letter in text:
        glyph = glyphs[names[ord(letter)]]
        pen = SVGPathPen(glyphs, ntos=lambda n: f"{n:.0f}")
        glyph.draw(pen)
        if pen.getCommands():
            out.append(f'<path fill="{color}" transform="translate({x:.2f} {baseline}) scale({scale:.5f} -{scale:.5f})" d="{pen.getCommands()}"/>')
        x += glyph.width * scale
    return "".join(out), x


def symbol(first, second):
    """An oval mirror on a stand, 100 x 100."""
    return (f'<rect x="24" y="6" width="52" height="68" rx="26" fill="none" stroke="{first}" stroke-width="10"/>'
            f'<path d="M50 74 V92 M30 92 H70 M42 40 L56 26" fill="none" stroke="{second}" stroke-width="9" stroke-linecap="round"/>')


def svg(width, height, title, body):
    return f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 {width} {height}"><title>{title}</title>{body}</svg>\n'


# Sizes are chosen so that the PNG has whole pixels: 1200 x 300 and 1200 x 750.
def wide(name, first, second):
    word, _ = letters("Oglednik", 116, 78, 72, first)
    return svg(440, 110, name, f'<g transform="translate(6 5)">{symbol(first, second)}</g>{word}')


def write(folder, source, files):
    official = {name: hashlib.sha256(content).hexdigest() for name, content in sorted(files.items())}
    (BRANDS / folder).mkdir(parents=True, exist_ok=True)
    for name, content in files.items():
        (BRANDS / folder / name).write_bytes(content)
    (BRANDS / folder / "manifest.json").write_text(json.dumps({"source": source, "official": official}, indent=2) + "\n", encoding="utf-8", newline="\n")


def main():
    word, end = letters("Oglednik", 20, 200, 72, GREEN)
    drawings = {
        "light": wide("Oglednik", GREEN, LEAF), "dark": wide("Oglednik", WHITE, AMBER),
        "mono-black": wide("Oglednik", INK, INK), "mono-white": wide("Oglednik", WHITE, WHITE), "mono-green": wide("Oglednik", GREEN, GREEN),
        "symbol": svg(100, 100, "Oglednik", symbol(GREEN, LEAF)),
        "stacked": svg(360, 225, "Oglednik", f'<g transform="translate({end / 2 - 40:.1f} 12) scale(1.2)">{symbol(GREEN, LEAF)}</g>{word}'),
        "icon": svg(160, 160, "Oglednik", f'<rect x="4" y="4" width="152" height="152" rx="39" fill="{GREEN}"/><g transform="translate(30 30)">{symbol(WHITE, AMBER)}</g>'),
    }
    files = {}
    for name, drawing in drawings.items():
        files[f"Oglednik-{name}.svg"] = drawing.encode()
        files[f"Oglednik-{name}.png"] = cairosvg.svg2png(bytestring=drawing.encode(), output_width=512 if name == "icon" else 1200)
    images = [Image.open(io.BytesIO(cairosvg.svg2png(bytestring=drawings["icon"].encode(), output_width=s, output_height=s))).convert("RGBA") for s in SIZES]
    icon = io.BytesIO()
    images[-1].save(icon, "ICO", sizes=[(s, s) for s in SIZES], append_images=images[:-1])
    files["Oglednik.ico"] = icon.getvalue()
    write("oglednik", "Drawn by tools/branding/build_example.py for an invented company", files)

    word, end = letters("KUĆICA", 116, 78, 62, INK)
    left = (583 - end) / 2  # A company logo is usually much wider than high, and documents leave room for that.
    company = svg(583, 110, "KUĆICA", f'<g transform="translate({left:.1f} 0)"><g transform="translate(6 5)">{symbol(GREEN, AMBER)}</g>{word}</g>')
    write("kucica", "Drawn by tools/branding/build_example.py for an invented company",
          {"KUCICA-wide.png": cairosvg.svg2png(bytestring=company.encode(), output_width=1325)})


if __name__ == "__main__":
    main()
