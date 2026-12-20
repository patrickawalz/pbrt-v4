# Labels each rendered image (name, integrator, spp, seed, render time) in a bar underneath it, and builds the panel of all of them.
import re, subprocess, sys, os
import numpy as np
from PIL import Image, ImageDraw, ImageFont
IMG = '/home/claude/work/magi/src/pbrt/cmd/bin/Release/net10.0/imgtool.dll'
names = ['control_exponential', 'gamma_kernel_1.5', 'freeflight_uniform', 'freeflight_erlang2', 'freeflight_expsum', 'freeflight_delta',
         'blend_gamma0_linear', 'blend_gamma0.5', 'blend_gamma_grid', 'pink_fgf_H-0.25']
times = {}
for l in open('times.txt'):
    m = re.match(r'(\S+) spp=(\d+) seed=(\d+) time=([\d.]+)s', l)
    if m: times[m.group(1)] = (int(m.group(2)), int(m.group(3)), float(m.group(4)))
font = ImageFont.truetype('/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf', 14)
fontb = ImageFont.truetype('/usr/share/fonts/truetype/dejavu/DejaVuSans-Bold.ttf', 15)
tiles = []
for n in names:
    if n not in times or not os.path.exists(n + '.exr'): continue
    subprocess.run(['dotnet', IMG, 'convert', '--outfile', n + '.pfm', n + '.exr'], capture_output=True, env=dict(os.environ, PATH='/home/claude/dotnet:' + os.environ['PATH']))
    d = open(n + '.pfm', 'rb').read(); k = 0
    hdr = []
    for _ in range(3):
        e = d.index(b'\n', k); hdr.append(d[k:e].split()); k = e + 1
    w, h = int(hdr[1][0]), int(hdr[1][1])
    a = np.frombuffer(d[k:], dtype='<f4').reshape(h, w, 3)[::-1]
    a = np.clip(a, 0, None)
    srgb = np.where(a <= 0.0031308, 12.92 * a, 1.055 * np.power(a, 1 / 2.4) - 0.055)
    im = Image.fromarray((np.clip(srgb, 0, 1) * 255 + 0.5).astype(np.uint8))
    spp, seed, t = times[n]
    bar = Image.new('RGB', (w, 44), (24, 24, 24))
    dr = ImageDraw.Draw(bar)
    dr.text((6, 3), n, font=fontb, fill=(255, 255, 255))
    dr.text((6, 22), 'volpath  |  %d spp  |  seed %d  |  %.0f s' % (spp, seed, t), font=font, fill=(220, 220, 220))
    tile = Image.new('RGB', (w, h + 44)); tile.paste(im, (0, 0)); tile.paste(bar, (0, h))
    tile.save(n + '_labelled.png')
    tiles.append(tile)
cols = 5
rows = (len(tiles) + cols - 1) // cols
w, h = tiles[0].size
panel = Image.new('RGB', (cols * w + (cols + 1) * 6, rows * h + (rows + 1) * 6), (60, 60, 60))
for i, t in enumerate(tiles):
    panel.paste(t, (6 + (i % cols) * (w + 6), 6 + (i // cols) * (h + 6)))
panel.save('kernelmedia_step5b_panel.png')
print(len(tiles), panel.size)
