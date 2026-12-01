# Draws the installer's icon (installer/app.ico): the Z keycap inside its progress ring,
# the installer's signature, on the warm light palette. Needs Pillow; run it again only
# to change the drawing.
#
#   python installer/make-icon.py
import os

from PIL import Image, ImageDraw, ImageFont

IVORY = (245, 244, 239, 255)
ACCENT = (180, 83, 42, 255)          # terracotta
TRACK = (226, 222, 212, 255)
CAP_BASE = (196, 191, 180, 255)
CAP = (255, 255, 255, 255)
INK = (31, 30, 27, 255)
FONT = 'C:/Windows/Fonts/segoeuib.ttf'


def draw(size):
    k = 8                                    # supersampling
    n = size * k
    img = Image.new('RGBA', (n, n), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)
    if size <= 24:
        # Too small for the ring: a terracotta tile with a white Z still reads.
        d.rounded_rectangle([0, 0, n - 1, n - 1], radius=int(n * 0.22), fill=ACCENT)
        f = ImageFont.truetype(FONT, int(n * 0.78))
        d.text((n / 2, n / 2), 'Z', font=f, fill=CAP, anchor='mm')
        return img.resize((size, size), Image.LANCZOS)
    d.rounded_rectangle([0, 0, n - 1, n - 1], radius=int(n * 0.22), fill=IVORY)
    m, w = n * 0.10, max(2, int(n * 0.075))
    d.arc([m, m, n - m, n - m], 0, 360, fill=TRACK, width=w)
    d.arc([m, m, n - m, n - m], -90, 180, fill=ACCENT, width=w)   # three quarters: "in progress"
    c = n * 0.27
    d.rounded_rectangle([c, c + n * 0.03, n - c, n - c + n * 0.03], radius=int(n * 0.08), fill=CAP_BASE)
    d.rounded_rectangle([c, c, n - c, n - c], radius=int(n * 0.08), fill=CAP, outline=CAP_BASE, width=max(1, k))
    f = ImageFont.truetype(FONT, int(n * 0.30))
    d.text((n / 2, n / 2 - n * 0.01), 'Z', font=f, fill=INK, anchor='mm')
    return img.resize((size, size), Image.LANCZOS)


here = os.path.dirname(os.path.abspath(__file__))
sizes = [16, 24, 32, 48, 64, 128, 256]
images = [draw(s) for s in sizes]
images[-1].save(os.path.join(here, 'app.ico'), format='ICO', sizes=[(s, s) for s in sizes],
                append_images=images[:-1])
if os.path.isdir(os.path.join(here, 'out')):
    sheet = Image.new('RGBA', (sum(sizes) + 10 * len(sizes), 256), (255, 255, 255, 255))
    x = 0
    for s, im in zip(sizes, images):
        sheet.paste(im, (x, 256 - s), im)
        x += s + 10
    sheet.save(os.path.join(here, 'out', 'icon-preview.png'))
print('app.ico written')
