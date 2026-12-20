import sys, subprocess, numpy as np
from PIL import Image, ImageDraw, ImageFont
sys.path.insert(0, '../ugp')
import pfm
R = '/home/claude/work/magi/src/pbrt/cmd/bin/Release/net10.0/imgtool.dll'
font = ImageFont.truetype('/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf', 15)
times = {}
for line in open('times.txt'):
    p = line.split()
    if len(p) == 2 and p[1].isdigit():
        times[p[0]] = int(p[1])
def srgb(a):
    a = np.clip(a, 0, 1)
    return np.where(a <= 0.0031308, 12.92 * a, 1.055 * np.power(a, 1 / 2.4) - 0.055)
def load(n):
    subprocess.run(['dotnet', R, 'convert', '--outfile', n + '.pfm', n + '.exr'], check=True, capture_output=True)
    return np.asarray(pfm.read(n + '.pfm'))
def tile(n, lines, control=None):
    im = load(n)
    mean = im.mean()
    extra = ['mean %.5f' % mean]
    if control is not None:
        extra[0] += ' (%+.2f%% vs control)' % ((mean / control - 1) * 100)
    lines = lines + ['32 spp, seed 4, independent', 'render %d s' % times[n]] + extra
    ti = Image.fromarray((srgb(im) * 255 + .5).astype(np.uint8)).resize((480, 360), Image.BICUBIC)
    o = Image.new('RGB', (480, 360 + 20 * len(lines) + 8), 'white')
    o.paste(ti, (0, 0))
    d = ImageDraw.Draw(o)
    for k, s in enumerate(lines):
        d.text((4, 364 + 20 * k), s, fill='black', font=font)
    return o, mean
def panel(name, specs):
    tiles = []
    control = None
    for n, lines, is_control in specs:
        t, m = tile(n, lines, None if is_control or control is None else control)
        if is_control:
            control = m
        tiles.append(t)
    h = max(t.height for t in tiles)
    P = Image.new('RGB', (sum(t.width for t in tiles) + 10 * (len(tiles) - 1), h), 'white')
    x = 0
    for t in tiles:
        P.paste(t, (x, 0))
        x += t.width + 10
    P.save(name)
which = sys.argv[1]
if which == 'se':
    panel('scgpis_panel_se.png', [('ref_gpis', ['control: exact GP (gpis)', 'volpath, SE l 0.3 sigma 0.07'], True),
                                 ('sc_se_16', ['sparse conv, Bernoulli, 16/cell', 'volpath'], False),
                                 ('sc_se_normal', ['sparse conv, normal weights', '16/cell, volpath'], False)])
elif which == 'matern':
    panel('scgpis_panel_matern.png', [('ref_gpis_matern52', ['control: exact GP Matern 5/2', 'volpath, l 0.3 sigma 0.07'], True),
                                     ('sc_matern25', ['sparse conv Matern 5/2', '16/cell, volpath'], False)])
elif which == 'fields':
    panel('scgpis_panel_fields.png', [('sc_se_16', ['control: stationary SE', 'volpath'], True),
                                     ('sc_amp_ramp', ['amplitude ramp, left to right', 'sigma 0.02 to 0.13'], False),
                                     ('sc_scale_ramp', ['length scale ramp, bottom to top', '0.12 to 0.6 (2 levels)'], False),
                                     ('sc_gabor', ['Gabor, bands along x', 'sigma 0.05'], False)])
elif which == 'integrators':
    panel('scgpis_panel_integrators.png', [('sc_se_16', ['sparse conv SE', 'volpath'], True),
                                          ('sc_se_bdpt', ['sparse conv SE', 'bdpt'], False),
                                          ('sc_se_pol', ['sparse conv SE', 'volpath polarised'], False)])
elif which == 'refs':
    panel('scgpis_panel_refs.png', [('ref_gpis', ['exact GP', 'volpath'], True),
                                   ('ref_gpis_bdpt', ['exact GP', 'bdpt'], False),
                                   ('ref_gpis_pol', ['exact GP', 'volpath polarised'], False)])
