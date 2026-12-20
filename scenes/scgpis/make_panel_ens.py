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
spp = {l.split()[0]: int(l.split()[1]) for l in open('spp.txt') if l.strip()}
def srgb(a):
    a = np.clip(a, 0, 1)
    return np.where(a <= 0.0031308, 12.92 * a, 1.055 * np.power(a, 1 / 2.4) - 0.055)
def load(n):
    subprocess.run(['dotnet', R, 'convert', '--outfile', n + '.pfm', n + '.exr'], check=True, capture_output=True)
    return np.asarray(pfm.read(n + '.pfm'))
def region(im):
    return im.mean(axis=2)[30:100, 40:120]
def noise(im):
    a = region(im)
    d = (a[:, 1:] - a[:, :-1]) / np.sqrt(2)
    return d.std() / np.sqrt(a.size)
specs = [
 ('ens_ref_global', ['reference: global memory', 'smooth conductor, volpath'], 'global'),
 ('ens_global', ['control: global memory', 'smooth conductor, volpath'], 'global'),
 ('ens_renewal_uni', ['renewal, UNI only'], 'renewal'),
 ('ens_renewal_emitter', ['renewal, UNI+emitter'], 'renewal'),
 ('ens_renewal_all', ['renewal, UNI+emitter+CPNEE'], 'renewal'),
 ('ens_renewalplus_all', ['Renewal+, UNI+emitter+CPNEE'], 'renewalplus')]
tiles = []
ref = None
rows = []
for n, lines, kind in specs:
    im = load(n)
    m = region(im).mean()
    if ref is None:
        ref = m
    lines = lines + ['%d spp, seed 4, independent' % spp[n], 'render %d s' % times[n], 'sphere mean %.4f +- %.4f' % (m, noise(im)), '(%+.1f%% vs reference)' % ((m / ref - 1) * 100)]
    ti = Image.fromarray((srgb(im) * 255 + .5).astype(np.uint8)).resize((400, 300), Image.BICUBIC)
    o = Image.new('RGB', (400, 300 + 20 * len(lines) + 8), 'white')
    o.paste(ti, (0, 0))
    d = ImageDraw.Draw(o)
    for k, s in enumerate(lines):
        d.text((4, 304 + 20 * k), s, fill='black', font=font)
    tiles.append(o)
    rows.append((n, m, noise(im)))
h = max(t.height for t in tiles)
P = Image.new('RGB', (sum(t.width for t in tiles) + 10 * (len(tiles) - 1), h), 'white')
x = 0
for t in tiles:
    P.paste(t, (x, 0)); x += t.width + 10
P.save('ens_panel.png')
for r in rows:
    print(r)
