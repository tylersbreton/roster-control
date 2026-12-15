# Makes the beta build's icon from the release icon: the gold frame and bars turn violet, the rest stays.
# Usage: python tools/beta/make-icon.py  ->  src/RosterControl.Desktop/Assets/Beta/roster.ico
import colorsys, os
from PIL import Image

root = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
src = os.path.join(root, "src", "RosterControl.Desktop", "Assets", "roster.ico")
out_dir = os.path.join(root, "src", "RosterControl.Desktop", "Assets", "Beta")
TARGET_HUE = 275 / 360  # violet

def recolor(im):
    im = im.convert("RGBA")
    px = im.load()
    for y in range(im.height):
        for x in range(im.width):
            r, g, b, a = px[x, y]
            if a == 0:
                continue
            h, s, v = colorsys.rgb_to_hsv(r / 255, g / 255, b / 255)
            # Gold/sand tones (hue 20-60 degrees) only: the teal bar and the dark inside keep their colours.
            if s > 0.08 and 20 / 360 <= h <= 60 / 360:
                nr, ng, nb = colorsys.hsv_to_rgb(TARGET_HUE, min(1.0, s * 1.6 + 0.12), v)
                px[x, y] = (round(nr * 255), round(ng * 255), round(nb * 255), a)
    return im

ico = Image.open(src)
sizes = sorted(ico.info["sizes"])
frames = []
for size in sizes:
    ico.size = size
    ico.load()
    frames.append(recolor(ico.copy()))
os.makedirs(out_dir, exist_ok=True)
biggest = frames[-1]
biggest.save(os.path.join(out_dir, "roster.ico"), format="ICO", sizes=sizes, append_images=frames[:-1])
print("wrote", os.path.join(out_dir, "roster.ico"), sizes)
