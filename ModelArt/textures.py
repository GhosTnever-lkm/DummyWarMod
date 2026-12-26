"""Original tileable weapon surfaces: albedo multiplier (RGB) + smoothness (A), and a tangent normal map.

One tile covers 12 cm of the weapon. Everything is generated from fixed seeds, nothing is downloaded.
Usage: textures.py <output dir>   writes <name>_a.png, <name>_n.png and sheet.jpg
"""
import struct
import sys
import zlib
from pathlib import Path
import numpy as np
from PIL import Image, ImageDraw

S = 512
NAMES = ('steel', 'polymer', 'wood', 'rubber', 'paint', 'bare')


def noise(rng, lo, hi, ax=1., ay=1.):
    """Periodic band-passed noise, zero mean and unit deviation. ax/ay above 1 stretch it along x/y."""
    f = np.fft.fftfreq(S) * S
    r = np.hypot(f[None, :] * ax, f[:, None] * ay)
    band = np.exp(-(r / hi) ** 2) * (1 - np.exp(-(r / lo) ** 2))
    n = np.fft.ifft2(np.fft.fft2(rng.standard_normal((S, S))) * band).real
    return (n - n.mean()) / n.std()


def scratches(rng, count, length, slope=.35):
    """Thin wrapped lines, 0..1."""
    im = Image.new('L', (S * 2, S * 2))
    d = ImageDraw.Draw(im)
    for _ in range(count):
        x, y = rng.uniform(0, S * 2, 2)
        a, l = rng.normal(0, slope), rng.uniform(.2, 1) * length * 2
        x2, y2, v = x + l * np.cos(a), y + l * np.sin(a), int(rng.uniform(60, 255))
        for ox in (-S * 2, 0, S * 2):
            for oy in (-S * 2, 0, S * 2):
                d.line((x + ox, y + oy, x2 + ox, y2 + oy), fill=v)
    return np.asarray(im.resize((S, S), Image.BOX), float) / 255


def step(v, a, b):
    t = np.clip((v - a) / (b - a), 0, 1)
    return t * t * (3 - 2 * t)


def build(name):
    rng = np.random.default_rng(4100 + NAMES.index(name))
    fine, mid, big = noise(rng, 60, 170), noise(rng, 12, 45), noise(rng, 1, 6)
    tint = np.ones(3)
    if name == 'steel':        # phosphate / blued steel: fine grain, handling marks, oily patches
        s = scratches(rng, 130, 90)
        worn = step(big + .45 * mid, 1.35, 2.3)
        v = .80 + .018 * fine + .022 * mid + .012 * big + .40 * s + .05 * worn
        gloss = .56 + .04 * big - .03 * fine + .22 * s + .08 * worn
        h, amp = .16 * fine + .08 * mid - 1.6 * s, .40
    elif name == 'bare':       # rubbed edges: brushed along the part
        brush, s = noise(rng, 20, 150, 9, 1), scratches(rng, 220, 120, .15)
        v = .80 + .055 * brush + .05 * big + .35 * s - .10 * step(mid + big, 1.2, 2.4)
        gloss = .60 + .04 * brush + .05 * big
        h, amp = .30 * brush - 1.2 * s, .45
    elif name == 'polymer':    # moulded pebble texture, polished where it is handled
        peb = np.clip(noise(rng, 60, 120), -1.2, 1.6)
        s = scratches(rng, 45, 60, .8)
        rub = step(big, .7, 2.)
        v = .82 + .035 * peb + .02 * fine + .035 * big + .30 * s
        gloss = .30 - .04 * peb + .12 * rub + .08 * s
        h, amp = .5 * peb * (1 - .55 * rub) + .1 * fine - 1. * s, .5
    elif name == 'rubber':
        peb = noise(rng, 45, 90)
        dust = step(big + .5 * mid, .9, 2.2)
        v = .80 + .04 * peb + .04 * big + .10 * dust
        gloss = .16 - .02 * peb - .05 * dust
        h, amp = .6 * peb, .7
    elif name == 'paint':      # cerakote / anodised: even satin coat, chips and grime
        chip = step(noise(rng, 30, 90) + .5 * big, 3.3, 3.7)
        s = scratches(rng, 60, 70, .5)
        v = .86 + .02 * fine + .018 * mid + .018 * big - .38 * chip - .16 * s
        gloss = .33 - .02 * fine + .04 * big + .15 * chip
        h, amp = .28 * fine - 1.6 * chip - .9 * s, .5
    else:                      # oiled walnut / laminate, grain runs along x
        y = np.arange(S)[:, None] / S
        warp = noise(rng, 1, 5, 2.5, 1)
        rings = np.sin(2 * np.pi * (9 * y) + 1.5 * warp + .3 * noise(rng, 6, 30, 9, 1))
        fibre = noise(rng, 30, 160, 25, 1)
        pores = step(noise(rng, 40, 200, 12, 1), 1.5, 2.6)
        dents = step(-noise(rng, 6, 20), 3.2, 3.9)
        v = .76 + .06 * rings + .05 * fibre + .05 * big - .26 * pores - .15 * dents
        gloss = .40 + .04 * rings + .05 * big - .18 * pores
        h, amp = .20 * fibre - .9 * pores - 1.6 * dents, .55
    v = np.clip(v, .18, 1)
    if name == 'wood':         # dark bands go redder instead of only darker
        rgb = np.stack([v ** .85, v ** 1.12, v ** 1.35], 2)
    else:
        rgb = v[..., None] * tint
    dx = (np.roll(h, -1, 1) - np.roll(h, 1, 1)) * .5 * amp
    dy = (np.roll(h, -1, 0) - np.roll(h, 1, 0)) * .5 * amp
    n = np.stack([-dx, dy, np.ones_like(h)], 2)   # rows run down in the image, V runs up
    n /= np.linalg.norm(n, axis=2, keepdims=True)
    albedo = np.dstack([rgb, np.clip(gloss, .04, .95)])
    return (albedo * 255).round().astype('uint8'), ((n * .5 + .5) * 255).round().astype('uint8')


TINT = {'steel': '30353b', 'polymer': '242627', 'wood': '6b3a20', 'rubber': '18191a', 'paint': '917e62', 'bare': '7f7d77'}

if __name__ == '__main__':
    out = Path(sys.argv[1])
    out.mkdir(parents=True, exist_ok=True)
    pack = bytearray(struct.pack('<4sI', b'DWT1', len(NAMES)))
    sheet = Image.new('RGB', (1080, 720))
    light = np.array([.45, .5, .74]); light /= np.linalg.norm(light)
    half = light + [0, 0, 1]; half /= np.linalg.norm(half)
    for i, name in enumerate(NAMES):
        a, n = build(name)
        # Bottom row first, as Unity wants it. Normal alpha stays 255: the Standard shader multiplies X by it.
        rgba = np.dstack([n, np.full((S, S), 255, 'uint8')])
        pack += struct.pack('<Hf', S, a[..., :3].mean() / 255)
        for img in (a, rgba):
            c = zlib.compressobj(9, zlib.DEFLATED, -15)
            raw = c.compress(img[::-1].tobytes()) + c.flush()
            pack += struct.pack('<I', len(raw)) + raw
        Image.fromarray(a, 'RGBA').save(out / (name + '_a.png'))
        Image.fromarray(n, 'RGB').save(out / (name + '_n.png'))
        base = (a[..., :3] / 255. * [c / 255 for c in bytes.fromhex(TINT[name])]) ** 2.2
        nn = n / 127.5 - 1
        g = a[..., 3:] / 255.
        lit = base * (.4 + 2.6 * np.clip(nn @ light, 0, 1)[..., None]) + (.05 + .25 * g) * np.clip(nn @ half, 0, 1)[..., None] ** (10 + 120 * g) * .5
        im = Image.fromarray((np.clip(lit, 0, 1) ** (1 / 2.2) * 255).astype('uint8')).crop((0, 0, 360, 360))
        ImageDraw.Draw(im).text((8, 6), name, fill='white')
        sheet.paste(im, (360 * (i % 3), 360 * (i // 3)))
        print('%-8s mean albedo %.3f  gloss %.3f' % (name, a[..., :3].mean() / 255, a[..., 3].mean() / 255))
    sheet.save(out / 'sheet.jpg', quality=80)
    (out / 'weapon_surfaces.dwtex').write_bytes(pack)
    print('pack %.1f MB' % (len(pack) / 1e6))
