"""Makes the Mac app icon (src/RosterControl.Desktop/Assets/Mac/roster.icns) from the iOS icon.

A Mac icon isn't masked by the system the way an iPhone's is: it's drawn as Apple's template, a rounded square of
824 × 824 px on a 1024 px canvas, with a soft drop shadow. Run from the repository root: python tools/mac/make-icon.py
"""
from PIL import Image, ImageDraw, ImageFilter

SOURCE = "src/RosterControl.iOS/Assets.xcassets/AppIcon.appiconset/AppIcon.png"
OUT = "src/RosterControl.Desktop/Assets/Mac/roster.icns"
CANVAS, BODY, RADIUS = 1024, 824, 185  # Apple's macOS app icon grid

def icon(scale=4):
    # Drawn 4× larger and scaled down, for smooth corners.
    size, body, radius = CANVAS * scale, BODY * scale, RADIUS * scale
    offset = (size - body) // 2
    art = Image.open(SOURCE).convert("RGBA").resize((body, body), Image.LANCZOS)
    mask = Image.new("L", (body, body), 0)
    ImageDraw.Draw(mask).rounded_rectangle((0, 0, body - 1, body - 1), radius=radius, fill=255)
    shadow = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    ImageDraw.Draw(shadow).rounded_rectangle(
        (offset, offset + 10 * scale, offset + body, offset + body + 10 * scale), radius=radius, fill=(0, 0, 0, 90))
    shadow = shadow.filter(ImageFilter.GaussianBlur(14 * scale))
    out = shadow
    out.paste(art, (offset, offset), mask)
    return out.resize((CANVAS, CANVAS), Image.LANCZOS)

if __name__ == "__main__":
    big = icon()
    big.save(OUT, sizes=[(16, 16), (32, 32), (64, 64), (128, 128), (256, 256), (512, 512), (1024, 1024)])
    print("Wrote", OUT)
