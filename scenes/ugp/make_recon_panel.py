# Renders the radiance field (initialisation and trained) in Magi from the test cameras of the torus dataset, and builds the labelled panel against the ground truth views.
import json, subprocess, sys, time, math
import numpy as np
from PIL import Image, ImageDraw, ImageFont
sys.path.insert(0, '.')
import pfm
R = '/home/claude/work/magi/src/pbrt/cmd/bin/Release/net10.0'
spp = 64
seed = 3
frames = json.load(open('torus_dataset/transforms_test.json'))['frames']
def camera(i):
    m = np.array(frames[i]['transform_matrix'])
    p = m[:3, 3]
    up = np.array([0, 1, 0]) if abs(p[2]) > 0.95 * 5 else np.array([0, 0, 1])
    return p, up
def render(ply, i, name):
    p, up = camera(i)
    scene = f'''Scale -1 1 1
LookAt {p[0]} {p[1]} {p[2]}  0 0 0  {up[0]} {up[1]} {up[2]}
Camera "perspective" "float fov" 34
Sampler "independent" "integer pixelsamples" {spp} "integer seed" {seed}
Integrator "integralvolpath" "integer maxdepth" 1 "string version" "mis"
Film "rgb" "integer xresolution" 128 "integer yresolution" 128 "string filename" "{name}.exr"
WorldBegin
MakeNamedMedium "field" "string type" "gaussians" "string filename" "{ply}" "bool radiancefield" true "bool samplelights" false
AttributeBegin
MediumInterface "field" ""
Material "interface"
Shape "sphere" "float radius" 2.2
AttributeEnd
'''
    open('_p.pbrt', 'w').write(scene)
    t = time.time()
    subprocess.run(['dotnet', R + '/pbrt.dll', '--quiet', '_p.pbrt'], check=True)
    seconds = time.time() - t
    subprocess.run(['dotnet', R + '/imgtool.dll', 'convert', '--outfile', name + '.pfm', name + '.exr'], check=True, capture_output=True)
    return pfm.read(name + '.pfm'), seconds
def read_truth(i):
    subprocess.run(['dotnet', R + '/imgtool.dll', 'convert', '--outfile', 'gt%d.pfm' % i, 'torus_dataset/test/r_%03d.exr' % i], check=True, capture_output=True)
    return pfm.read('gt%d.pfm' % i)
def srgb(a):
    a = np.clip(a, 0, 1)
    return np.where(a <= 0.0031308, 12.92 * a, 1.055 * np.power(a, 1 / 2.4) - 0.055)
def psnr(a, b):
    mse = np.mean((np.clip(a, 0, 1) - np.clip(b, 0, 1)) ** 2)
    return -10 * math.log10(max(mse, 1e-12))
font = ImageFont.truetype('/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf', 15)
scale = 3
def tile(img, lines):
    im = Image.fromarray((srgb(img) * 255 + 0.5).astype(np.uint8)).resize((128 * scale, 128 * scale), Image.NEAREST)
    bar = 20 * len(lines) + 6
    out = Image.new('RGB', (128 * scale, 128 * scale + bar), (255, 255, 255))
    out.paste(im, (0, 0))
    d = ImageDraw.Draw(out)
    for k, l in enumerate(lines):
        d.text((4, 128 * scale + 3 + 20 * k), l, fill=(0, 0, 0), font=font)
    return out
rows = []
for i in range(len(frames)):
    truth = read_truth(i)
    init, ti = render('ugp_init.ply', i, 'rf_init_%d' % i)
    trained, tt = render('ugp_trained.ply', i, 'rf_trained_%d' % i)
    rows.append([
        tile(truth, ['ground truth, test view %d' % i, 'volpath mis, 32 spp, seed 3']),
        tile(init, ['dense init (control), test view %d' % i, 'volpath mis, %d spp, seed %d' % (spp, seed), 'PSNR %.2f dB, %.1f s' % (psnr(init, truth), ti)]),
        tile(trained, ['trained, 1000 its, test view %d' % i, 'volpath mis, %d spp, seed %d' % (spp, seed), 'PSNR %.2f dB, %.1f s' % (psnr(trained, truth), tt)])])
    print(i, psnr(init, truth), psnr(trained, truth), flush=True)
W = rows[0][0].width * 3 + 20
H = sum(r[0].height + 10 for r in rows[:2])
for part, sel in (('a', rows[:2]), ('b', rows[2:])):
    if not sel:
        continue
    panel = Image.new('RGB', (rows[0][0].width * 3 + 20, sum(r[1].height + 10 for r in sel)), (255, 255, 255))
    y = 0
    for r in sel:
        for k, t in enumerate(r):
            panel.paste(t, (k * (t.width + 10), y))
        y += r[1].height + 10
    panel.save('ugp_panel_radiance_field_%s.png' % part)
