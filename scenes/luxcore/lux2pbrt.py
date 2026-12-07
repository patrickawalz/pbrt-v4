#!/usr/bin/env python3
# LuxCore SDL (scene.scn + render.cfg) to pbrt-v4 (Magi). Prototype of the converter: Hotel and Prism sort of scenes.
import re, sys, math, collections
src, out = sys.argv[1], sys.argv[2]
exr = sys.argv[3] if len(sys.argv) > 3 else 'out.exr'
W, H = int(sys.argv[4]) if len(sys.argv) > 4 else 1024, int(sys.argv[5]) if len(sys.argv) > 5 else 576
spp = int(sys.argv[6]) if len(sys.argv) > 6 else 64
p = collections.defaultdict(lambda: collections.defaultdict(dict))
cam = {}
for line in open(src + '/scene.scn'):
    line = line.strip()
    if not line or line.startswith('#'):
        continue
    k, v = line.split(' = ', 1)
    parts = k.split('.')
    v = v.strip()
    if v.startswith('"'):
        v = v.strip('"')
    if parts[1] == 'camera':
        cam['.'.join(parts[2:])] = v
    elif parts[1] in ('textures', 'materials', 'objects', 'lights'):
        p[parts[1]][parts[2]]['.'.join(parts[3:])] = v
T, M, O, L = p['textures'], p['materials'], p['objects'], p['lights']
notes = collections.Counter()
UP = len(sys.argv) > 7 and sys.argv[7] in ('upgrade', 'upgrade-thin')
ARCH = len(sys.argv) > 7 and sys.argv[7] == 'upgrade'

def nums(s):
    return [float(x) for x in s.split()]

def f6(x):
    return ('%.6g' % x)

def rgb(v):
    return '[' + ' '.join(f6(x) for x in v) + ']'

declared = {}
def tex(name):
    # -> ('const', [values]) or ('tex', pbrtname, kind)
    t = T[name]
    ty = t['type']
    if ty == 'constfloat1':
        return ('const', [float(t['value'])])
    if ty == 'constfloat3':
        return ('const', nums(t['value']))
    if ty in ('fresnelapproxn', 'fresnelapproxk'):
        return tex(t['texture'])
    if ty == 'imagemap':
        return ('tex', declare_image(name), 'image')
    if ty == 'scale':
        a, b = tex(t['texture1']), tex(t['texture2'])
        if a[0] == 'const' and b[0] == 'tex':
            return ('tex', declare_scaled(name, b[1], sum(a[1]) / len(a[1])), 'image')
        if a[0] == 'tex' and b[0] == 'const':
            return ('tex', declare_scaled(name, a[1], sum(b[1]) / len(b[1])), 'image')
        if a[0] == 'const' and b[0] == 'const':
            return ('const', [x * y for x, y in zip(a[1] * (len(b[1]) // len(a[1])) if len(a[1]) < len(b[1]) else a[1], b[1] * (len(a[1]) // len(b[1])) if len(b[1]) < len(a[1]) else b[1])])
        notes['scale of two textures'] += 1
        return a
    notes['texture ' + ty] += 1
    return ('const', [0.5])

lines_tex = []
def tid(name):
    return 'T' + str(len(declared))

def declare_image(name):
    key = ('img', name)
    if key in declared:
        return declared[key]
    n = 'img_' + name.split('-')[-1]
    t = T[name]
    gamma = t.get('gamma', '2.2')
    enc = 'linear' if float(gamma) == 1.0 else 'sRGB'
    lines_tex.append('Texture "%s" "spectrum" "imagemap" "string filename" "%s" "string encoding" "%s" "float scale" %s' % (n, t['file'], enc, f6(float(t.get('gain', 1)))))
    # (the same image as a float texture: the average of its channels)
    lines_tex.append('Texture "%s_f" "float" "imagemap" "string filename" "%s" "string encoding" "%s" "float scale" %s' % (n, t['file'], enc, f6(float(t.get('gain', 1)))))
    declared[key] = n
    return n

def declare_scaled(name, base, factor):
    key = ('scl', name)
    if key in declared:
        return declared[key]
    n = 'scl_' + name.split('-')[-1]
    lines_tex.append('Texture "%s" "spectrum" "scale" "texture tex" "%s" "float scale" %s' % (n, base, f6(factor)))
    lines_tex.append('Texture "%s_f" "float" "scale" "texture tex" "%s_f" "float scale" %s' % (n, base, f6(factor)))
    declared[key] = n
    return n

def spec(param, name):
    r = tex(name)
    if r[0] == 'const':
        v = r[1] if len(r[1]) == 3 else r[1] * 3
        return '"rgb %s" %s' % (param, rgb(v))
    return '"texture %s" "%s"' % (param, r[1])

def flt(param, name, default=None):
    if name is None:
        return '"float %s" %s' % (param, f6(default))
    r = tex(name)
    if r[0] == 'const':
        return '"float %s" %s' % (param, f6(sum(r[1]) / len(r[1])))
    return '"texture %s" "%s_f"' % (param, r[1])

def constval(name, default):
    if name is None:
        return default
    r = tex(name)
    return sum(r[1]) / len(r[1]) if r[0] == 'const' else None

def material(name):
    m = M[name]
    ty = m['type']
    g = m.get
    if ty == 'matte':
        return 'Material "diffuse" ' + spec('reflectance', g('kd'))
    if ty == 'mattetranslucent':
        return 'Material "diffusetransmission" ' + spec('reflectance', g('kr')) + ' ' + spec('transmittance', g('kt'))
    if ty == 'roughmatte':
        return 'Material "diffuse" ' + spec('reflectance', g('kd'))
    if ty == 'glossy2':
        index = constval(g('index'), 0)
        ks = constval(g('ks'), 0.04)
        if index and index > 1:
            eta = index
        else:
            f0 = max(min(ks, 0.9), 0.0)
            s = math.sqrt(f0)
            eta = 1.5 if f0 < 0.001 else (1 + s) / (1 - s)
        u = g('uroughness')
        return ('Material "coateddiffuse" ' + spec('reflectance', g('kd')) + ' ' + flt('roughness', u, 0.05) +
                ' "float eta" ' + f6(eta) + ' "float thickness" 0.01 "bool remaproughness" false')
    if ty == 'metal2':
        if T[g('n')]['type'] == 'constfloat3':
            return ('Material "' + ('multiscatterconductor' if UP else 'conductor') + '" ' + spec('eta', g('n')) + ' ' + spec('k', g('k')) + ' ' + flt('roughness', g('uroughness'), 0.0) +
                    ' "bool remaproughness" false')
        return ('Material "' + ('multiscatterconductor' if UP else 'conductor') + '" ' + spec('reflectance', g('n')) + ' ' + flt('roughness', g('uroughness'), 0.0) +
                ' "bool remaproughness" false')
    if ty == 'mirror':
        return 'Material "' + ('multiscatterconductor' if UP else 'conductor') + '" ' + spec('reflectance', g('kr')) + ' "float roughness" 0'
    if ty == 'archglass':
        if ARCH:
            return 'Material "archglass" "float eta" ' + f6(constval(g('interiorior'), 1.5)) + ' ' + spec('kt', g('kt'))
        return 'Material "thindielectric" "float eta" ' + f6(constval(g('interiorior'), 1.5))
    if ty == 'glass':
        return 'Material "dielectric" "float eta" ' + f6(constval(g('iorinside'), 1.5))
    if ty == 'velvet':
        if UP:
            return 'Material "sggxsheen" ' + spec('color', g('kd')) + ' "float roughness" 0.3'
        notes['velvet (as diffuse)'] += 1
        return 'Material "diffuse" ' + spec('reflectance', g('kd'))
    notes['material ' + ty] += 1
    return 'Material "diffuse" "rgb reflectance" [0.5 0.5 0.5]'

o = []
w = o.append
w('# Converted from LuxCore SDL (' + src + ') by lux2pbrt.py. Scene in LuxCore units; the camera Scale undoes the mirror of pbrt.')
w('Scale -1 1 1')
orig, tgt, up = nums(cam['lookat.orig']), nums(cam['lookat.target']), nums(cam['up'])
w('LookAt %s  %s  %s' % (rgb(orig)[1:-1], rgb(tgt)[1:-1], rgb(up)[1:-1]))
fov = float(cam['fieldofview'])
aspect = W / H
vfov = fov if aspect <= 1 else math.degrees(2 * math.atan(math.tan(math.radians(fov / 2)) / aspect))
w('Camera "perspective" "float fov" %s' % f6(vfov))
# LuxCore scales the image in its pipeline ("TONEMAP_LINEAR"; the Hotel by 0.000777) because its sun and sky are in physical units; the
# imaging ratio of the pbrt film is exposuretime * iso / 100, so that "iso" carries the scale and the image is seen as in LuxCore.
iso = ''
try:
    for cfgline in open(src + '/render.cfg'):
        key, value = (cfgline.split('=') + [''])[:2]
        if key.strip() == 'film.imagepipeline.0.scale':
            if abs(float(value) - 1) > 1e-6:
                iso = ' "float iso" %s' % f6(float(value) * 100)
except OSError:
    pass
w('Film "rgb" "integer xresolution" [%d] "integer yresolution" [%d] "string filename" "%s"%s' % (W, H, exr, iso))
w('Sampler "independent" "integer pixelsamples" %d' % spp)
w('Integrator "volpath" "integer maxdepth" 6')
w('PixelFilter "gaussian"')
w('WorldBegin')
for name, l in L.items():
    d = nums(l['dir']) if 'dir' in l else [0, 0, 1]
    if l['type'] in ('sun', 'sky2'):
        if l['type'] == 'sky2':
            w('LightSource "hosek" "vector3 sundir" %s "float turbidity" %s' % (rgb(d), l['turbidity']))
        # (the sun of the hosek light is the sun of the scene)
    else:
        notes['light ' + l['type']] += 1
body = []
mats = {}
for n in M:
    mats[n] = material(n)
inst = collections.Counter((o_['ply'], o_['material']) for o_ in O.values())
made = {}
for n, ob in O.items():
    key = (ob['ply'], ob['material'])
    xf = ob.get('transformation')
    if inst[key] > 1:
        if key not in made:
            made[key] = 'obj%d' % len(made)
            body.append('ObjectBegin "%s"' % made[key])
            body.append(mats[ob['material']])
            body.append('Shape "plymesh" "string filename" "%s"' % ob['ply'])
            body.append('ObjectEnd')
        body.append('AttributeBegin')
        if xf: body.append('  Transform [%s]' % ' '.join(xf.split()))
        body.append('  ObjectInstance "%s"' % made[key])
        body.append('AttributeEnd')
    else:
        body.append('AttributeBegin')
        if xf: body.append('  Transform [%s]' % ' '.join(xf.split()))
        body.append('  ' + mats[ob['material']])
        body.append('  Shape "plymesh" "string filename" "%s"' % ob['ply'])
        body.append('AttributeEnd')
for l in lines_tex: w(l)
for l in body: w(l)
open(out, 'w').write('\n'.join(o) + '\n')
print('objects', len(O), 'materials', len(M), 'textures declared', len(lines_tex), 'instances', len(made))
for k, v in notes.items(): print('NOTE', k, v)
