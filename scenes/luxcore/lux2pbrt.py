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
import os, colorsys, zlib
OUTDIR = os.path.dirname(os.path.abspath(out))

def litnum(name):
    try:
        v = [float(x) for x in name.split()]
        return v if v else None
    except ValueError:
        return None

def isconst(r):
    return r[0] == 'const'

def mean(v):
    return sum(v) / len(v)

def ref_s(r):
    return r[1]

def ref_f(r):
    return r[1] + '_f' if r[2] == 'image' else r[1]

lines_tex = []

def bake_hsv(path, hue, sat):
    # a hue and saturation adjusted copy of an image map (2048 px at most); the value factor travels as the "scale" of the image map
    import cv2, numpy
    from PIL import Image
    key = (path, round(hue, 4), round(sat, 4))
    if key in declared:
        return declared[key]
    n = 'hsv_%s_h%d_s%d' % (os.path.splitext(os.path.basename(path))[0].split('-')[-1], round(hue * 100), round(sat * 100))
    im = Image.open(src + '/' + path).convert('RGB')
    if max(im.size) > 2048:
        im = im.resize((2048, 2048 * im.size[1] // im.size[0]), Image.LANCZOS)
    a = numpy.asarray(im).astype(numpy.float32) / 255.0
    h = cv2.cvtColor(a, cv2.COLOR_RGB2HSV)
    h[..., 0] = (h[..., 0] + (hue - 0.5) * 360.0) % 360.0
    h[..., 1] = numpy.clip(h[..., 1] * sat, 0, 1)
    b = cv2.cvtColor(h, cv2.COLOR_HSV2RGB)
    Image.fromarray((numpy.clip(b, 0, 1) * 255 + 0.5).astype(numpy.uint8)).save(OUTDIR + '/' + n + '.png', optimize=True)
    declared[key] = n + '.png'
    return n + '.png'

imgfile = {}

def declare_image_file(n, filename, gamma, gain, mapping=''):
    imgfile[n] = (filename, gamma, gain)
    enc = 'linear' if gamma == 1.0 else 'sRGB'
    lines_tex.append('Texture "%s" "spectrum" "imagemap" "string filename" "%s" "string encoding" "%s" "float scale" %s%s' % (n, filename, enc, f6(gain), mapping))
    lines_tex.append('Texture "%s_f" "float" "imagemap" "string filename" "%s" "string encoding" "%s" "float scale" %s%s' % (n, filename, enc, f6(gain), mapping))

def equal_area(path, size=1024):
    # a lat-long environment map to the equal-area octahedral square that pbrt wants (the U axis around z, the V axis from +z down)
    import numpy, cv2, OpenEXR, Imath
    f = OpenEXR.InputFile(src + '/' + path)
    dw = f.header()['dataWindow']
    w_, h_ = dw.max.x - dw.min.x + 1, dw.max.y - dw.min.y + 1
    pt = Imath.PixelType(Imath.PixelType.FLOAT)
    chans = [numpy.frombuffer(f.channel(c, pt), dtype=numpy.float32).reshape(h_, w_) for c in 'RGB']
    img = numpy.stack(chans, axis=-1)
    i = (numpy.arange(size) + 0.5) / size
    px, py = numpy.meshgrid(i, i)
    u, v = 2 * px - 1, 2 * py - 1
    up, vp = numpy.abs(u), numpy.abs(v)
    sd = 1 - (up + vp)
    d = numpy.abs(sd)
    r = 1 - d
    with numpy.errstate(divide='ignore', invalid='ignore'):
        phi = numpy.where(r == 0, 1.0, (vp - up) / r + 1) * math.pi / 4
    z = numpy.copysign(1 - r * r, sd)
    k = r * numpy.sqrt(numpy.maximum(2 - r * r, 0))
    x = numpy.copysign(numpy.cos(phi), u) * k
    y = numpy.copysign(numpy.sin(phi), v) * k
    az = numpy.arctan2(y, x)
    sx = ((az / (2 * math.pi) + 0.5) % 1.0) * w_ - 0.5
    sy = numpy.arccos(numpy.clip(z, -1, 1)) / math.pi * h_ - 0.5
    out_img = cv2.remap(img, sx.astype(numpy.float32), sy.astype(numpy.float32), cv2.INTER_LINEAR, borderMode=cv2.BORDER_WRAP)
    n = 'env_equalarea.exr'
    hdr = OpenEXR.Header(size, size)
    hp = Imath.PixelType(Imath.PixelType.HALF)
    hdr['channels'] = {c: Imath.Channel(hp) for c in 'RGB'}
    ox = OpenEXR.OutputFile(OUTDIR + '/' + n, hdr)
    ox.writePixels({c: out_img[..., k_].astype(numpy.float16).tobytes() for k_, c in enumerate('RGB')})
    ox.close()
    return n

def tex(name):
    # -> ('const', [values]) or ('tex', pbrtname, 'image' | 'float' | 'spectrum')
    if name not in T:
        v = litnum(name)
        if v is None:
            notes['unknown texture ' + name] += 1
            return ('const', [0.5])
        return ('const', v)
    key = ('t', name)
    if key in declared:
        return declared[key]
    r = tex_build(name)
    declared[key] = r
    return r

def tex_build(name):
    t = T[name]
    ty = t['type']
    if ty == 'constfloat1':
        return ('const', [float(t['value'])])
    if ty == 'constfloat3':
        return ('const', nums(t['value']))
    if ty in ('fresnelapproxn', 'fresnelapproxk'):
        return tex(t['texture'])
    if ty == 'imagemap':
        n = 'img_' + t['file'].split('-')[-1].split('.')[0]
        # the mapping of LuxCore (the image from the top, v' = sv v + dv) to the one of pbrt (it flips v itself): Sv = -sv, Dv = 1 - dv
        usc = nums(t.get('mapping.uvscale', '1 -1'))
        udl = nums(t.get('mapping.uvdelta', '0 1'))
        su, sv, du, dv = usc[0], -usc[1], udl[0], 1 - udl[1]
        mapping = ''
        if abs(su - 1) > 1e-6 or abs(sv - 1) > 1e-6 or abs(du) > 1e-6 or abs(dv) > 1e-6:
            mapping = ' "float uscale" %s "float vscale" %s "float udelta" %s "float vdelta" %s' % (f6(su), f6(sv), f6(du), f6(dv))
            n += '_m%d' % (zlib.crc32(mapping.encode()) % 100000)
        if ('img', n) not in declared:
            declared[('img', n)] = n
            declare_image_file(n, t['file'], float(t.get('gamma', '2.2')), float(t.get('gain', 1)), mapping)
        return ('tex', n, 'image')
    if ty == 'hsv':
        base = tex(t['texture'])
        hue, sat, val = constval(t.get('hue'), 0.5), constval(t.get('saturation'), 1), constval(t.get('value'), 1)
        if isconst(base):
            c = base[1] if len(base[1]) == 3 else base[1] * 3
            h, s, v = colorsys.rgb_to_hsv(*[min(max(x, 0), 1) for x in c])
            h = (h + hue - 0.5) % 1.0
            s = min(max(s * sat, 0), 1)
            c2 = colorsys.hsv_to_rgb(h, s, v)
            return ('const', [min(x * val, 1.0) if val <= 1 else x * val for x in c2])
        # the baked copy of the image
        if abs(hue - 0.5) < 1e-6 and abs(sat - 1) < 1e-6 and abs(val - 1) < 1e-6:
            return base
        sfile, sgamma, sgain = imgfile[base[1]]
        if abs(hue - 0.5) < 1e-6 and abs(sat - 1) < 1e-6:
            fname = sfile
        else:
            fname = bake_hsv(sfile, hue, sat)
        n = 'hsvimg_' + os.path.splitext(fname)[0].replace('-', '_') + '_v%d' % round(val * 100)
        if ('img', n) not in declared:
            declared[('img', n)] = n
            declare_image_file(n, fname, sgamma, sgain * val)
        return ('tex', n, 'image')
    if ty == 'brightcontrast':
        base = tex(t['texture'])
        br, co = constval(t.get('brightness'), 0), constval(t.get('contrast'), 0)
        if isconst(base):
            return ('const', [(x - 0.5) * (1 + co) + 0.5 + br for x in base[1]])
        if abs(br) < 1e-9 and abs(co) < 1e-9:
            return base
        n = 'bc_' + name
        gain = 1 + co
        off = 0.5 - 0.5 * gain + br
        lines_tex.append('Texture "%s_s" "float" "scale" "texture tex" "%s" "float scale" %s' % (n, ref_f(base), f6(gain)))
        lines_tex.append('Texture "%s" "float" "add" "texture texture1" "%s_s" "float texture2" %s' % (n, n, f6(off)))
        return ('tex', n, 'float')
    if ty == 'subtract':
        a, b = tex(t['texture1']), tex(t['texture2'])
        if isconst(a) and isconst(b):
            return ('const', [x - y for x, y in zip(a[1] * (3 if len(a[1]) == 1 else 1), b[1] * (3 if len(b[1]) == 1 else 1))][:max(len(a[1]), len(b[1]))])
        n = 'sub_' + name
        lines_tex.append('Texture "%s" "float" "subtract" %s %s' % (n, '"texture texture1" "%s"' % ref_f(a) if not isconst(a) else '"float texture1" %s' % f6(mean(a[1])),
                                                                 '"texture texture2" "%s"' % ref_f(b) if not isconst(b) else '"float texture2" %s' % f6(mean(b[1]))))
        return ('tex', n, 'float')
    if ty == 'scale':
        a, b = tex(t['texture1']), tex(t['texture2'])
        if a[0] == 'normalmap' or b[0] == 'normalmap':
            notes['scale of a normal map ignored'] += 1
            return a if a[0] == 'normalmap' else b
        if isconst(a) and isconst(b):
            la, lb = len(a[1]), len(b[1])
            m = max(la, lb)
            return ('const', [x * y for x, y in zip(a[1] * (m // la), b[1] * (m // lb))])
        if isconst(a):
            a, b = b, a
        k = mean(b[1]) if isconst(b) else 1.0
        n = 'scl_' + name
        if a[2] == 'image':
            lines_tex.append('Texture "%s" "spectrum" "scale" "texture tex" "%s" "float scale" %s' % (n, a[1], f6(k)))
            lines_tex.append('Texture "%s_f" "float" "scale" "texture tex" "%s_f" "float scale" %s' % (n, a[1], f6(k)))
            return ('tex', n, 'image')
        lines_tex.append('Texture "%s" "float" "scale" "texture tex" "%s" "float scale" %s' % (n, a[1], f6(k)))
        return ('tex', n, 'float')
    if ty == 'fbm':
        n = 'fbm_' + name
        lines_tex.append('Texture "%s" "float" "fbm" "integer octaves" %d "float roughness" %s' % (n, int(float(t.get('octaves', 8))), t.get('roughness', '0.5')))
        return ('tex', n, 'float')
    if ty == 'mix':
        amt = constval(t.get('amount'), 0.5)
        a, b = tex(t['texture1']), tex(t['texture2'])
        if isconst(a) and isconst(b):
            la, lb = len(a[1]), len(b[1])
            m = max(la, lb)
            return ('const', [(1 - amt) * x + amt * y for x, y in zip(a[1] * (m // la), b[1] * (m // lb))])
        n = 'mix_' + name
        def part(p, r):
            return '"texture %s" "%s"' % (p, ref_s(r)) if not isconst(r) else '"rgb %s" %s' % (p, rgb(r[1] if len(r[1]) == 3 else r[1] * 3))
        lines_tex.append('Texture "%s" "spectrum" "mix" %s %s "float amount" %s' % (n, part('tex1', a), part('tex2', b), f6(amt)))
        return ('tex', n, 'spectrum')
    if ty == 'band':
        base = tex(t['amount'])
        offs, cols = [], []
        i = 0
        while ('offset%d' % i) in t:
            offs.append(float(t['offset%d' % i]))
            cols.append(nums(t['value%d' % i]))
            i += 1
        if isconst(base):
            x = mean(base[1])
            if x <= offs[0]:
                return ('const', cols[0])
            for k in range(1, len(offs)):
                if x <= offs[k]:
                    f = (x - offs[k - 1]) / (offs[k] - offs[k - 1])
                    return ('const', [(1 - f) * a + f * b for a, b in zip(cols[k - 1], cols[k])])
            return ('const', cols[-1])
        n = 'band_' + name
        s = 'Texture "%s" "spectrum" "band" "texture amount" "%s" "string interpolation" "linear"' % (n, ref_f(base))
        for k in range(len(offs)):
            s += ' "float offset%d" %s "rgb value%d" %s' % (k, f6(offs[k]), k, rgb(cols[k]))
        lines_tex.append(s)
        return ('tex', n, 'spectrum')
    if ty == 'hitpointcolor':
        notes['hitpointcolor (vertex colours) as a constant 0.25'] += 1
        return ('const', [0.25])
    if ty == 'hitpointtriangleaov':
        notes['hitpointtriangleaov as constant 0.5'] += 1
        return ('const', [0.5])
    if ty == 'blender_voronoi':
        notes['blender_voronoi as constant 0.4'] += 1
        return ('const', [0.4])
    if ty == 'normalmap':
        return ('normalmap', T[t['texture']]['file'], 'normalmap')
    notes['texture ' + ty] += 1
    return ('const', [0.5])

def spec(param, name):
    r = tex(name)
    if r[0] == 'const':
        v = r[1] if len(r[1]) == 3 else r[1] * 3
        return '"rgb %s" %s' % (param, rgb([min(max(x, 0.0), 1.0) for x in v]) if param in ('reflectance', 'transmittance') else rgb(v))
    return '"texture %s" "%s"' % (param, ref_s(r))

def flt(param, name, default=None):
    if name is None:
        return '"float %s" %s' % (param, f6(default))
    r = tex(name)
    if r[0] == 'const':
        return '"float %s" %s' % (param, f6(mean(r[1])))
    return '"texture %s" "%s"' % (param, ref_f(r))

def constval(name, default):
    if name is None:
        return default
    r = tex(name)
    return mean(r[1]) if isconst(r) else None

def bump(m):
    # bumptex: a float height (the displacement of Magi) or a normal map
    b = m.get('bumptex')
    if b is None:
        return ''
    r = tex(b)
    if r[0] == 'normalmap':
        return ' "string normalmap" "%s"' % r[1]
    if r[0] == 'const':
        return ''
    if r[2] == 'image':
        return ' "texture displacement" "%s_f"' % r[1]
    return ' "texture displacement" "%s"' % r[1]

named = []
matname = {}

def mat_id(name):
    if name not in matname:
        matname[name] = 'm%d_%s' % (len(matname), re.sub(r'[^A-Za-z_]', '', name)[:20])
    return matname[name]

def material(name):
    # -> (type, "params") of the material, or a reference to the material of the base for a coating
    m = M[name]
    ty = m['type']
    g = m.get
    if ty == 'matte':
        return 'diffuse', spec('reflectance', g('kd')) + bump(m)
    if ty == 'mattetranslucent':
        return 'diffusetransmission', spec('reflectance', g('kr')) + ' ' + spec('transmittance', g('kt')) + bump(m)
    if ty == 'roughmatte':
        return 'diffuse', spec('reflectance', g('kd'))
    if ty == 'mix':
        a, b = mat_id(g('material1')), mat_id(g('material2'))
        build(g('material1'))
        build(g('material2'))
        return 'mix', '"string materials" ["%s" "%s"] %s' % (a, b, flt('amount', g('amount'), 0.5))
    if ty == 'glossycoating':
        notes['glossycoating as its base material'] += 1
        return material(g('base'))
    if ty == 'disney':
        spc = constval(g('specular'), 0.5)
        rough = flt('roughness', g('roughness'), 0.5)
        clear = constval(g('clearcoat'), 0)
        if (spc and spc > 0.01) or (clear and clear > 0):
            eta = 1.5
            return 'coateddiffuse', spec('reflectance', g('basecolor')) + ' ' + rough + ' "float eta" ' + f6(eta) + ' "float thickness" 0.01 "bool remaproughness" false' + bump(m)
        notes['disney without specular as diffuse'] += 1
        return 'diffuse', spec('reflectance', g('basecolor')) + bump(m)
    if ty == 'glossy2':
        index = constval(g('index'), 0)
        eta = index if index and index > 1 else 1.5
        return 'coateddiffuse', (spec('reflectance', g('kd')) + ' ' + flt('roughness', g('uroughness'), 0.05) + ' "float eta" ' + f6(eta) +
                                 ' "float thickness" 0.01 "bool remaproughness" false' + bump(m))
    if ty == 'metal2':
        mt = 'multiscatterconductor' if UP else 'conductor'
        if T[g('n')]['type'] == 'constfloat3':
            return mt, spec('eta', g('n')) + ' ' + spec('k', g('k')) + ' ' + flt('roughness', g('uroughness'), 0.0) + ' "bool remaproughness" false'
        return mt, spec('reflectance', g('n')) + ' ' + flt('roughness', g('uroughness'), 0.0) + ' "bool remaproughness" false'
    if ty == 'mirror':
        return ('multiscatterconductor' if UP else 'conductor'), spec('reflectance', g('kr')) + ' "float roughness" 0'
    if ty == 'archglass':
        if ARCH:
            return 'archglass', '"float eta" ' + f6(constval(g('interiorior'), 1.5)) + ' ' + spec('kt', g('kt'))
        return 'thindielectric', '"float eta" ' + f6(constval(g('interiorior'), 1.5))
    if ty == 'glass':
        ior = constval(g('interiorior'), constval(g('iorinside'), 1.5))
        cc = constval(g('cauchyc'), 0)
        if cc and cc > 0:
            return 'dielectric', '"float cauchy" [%s %s]' % (f6(ior), f6(cc))
        return 'dielectric', '"float eta" ' + f6(ior)
    if ty == 'velvet':
        if UP:
            return 'sggxsheen', spec('color', g('kd')) + ' "float roughness" 0.3'
        notes['velvet (as diffuse)'] += 1
        return 'diffuse', spec('reflectance', g('kd'))
    notes['material ' + ty] += 1
    return 'diffuse', '"rgb reflectance" [0.5 0.5 0.5]'

built = set()
def build(name):
    if name in built:
        return
    built.add(name)
    ty, params = material(name)
    named.append('MakeNamedMaterial "%s" "string type" "%s" %s' % (mat_id(name), ty, params))

o = []
w = o.append
w('# Converted from LuxCore SDL (' + src + ') by lux2pbrt.py. Scene in LuxCore units; the camera Scale undoes the mirror of pbrt.')
w('Scale -1 1 1')
orig, tgt, up = nums(cam['lookat.orig']), nums(cam['lookat.target']), nums(cam['up'])
w('LookAt %s  %s  %s' % (rgb(orig)[1:-1], rgb(tgt)[1:-1], rgb(up)[1:-1]))
fov = float(cam['fieldofview'])
aspect = W / H
vfov = fov if aspect <= 1 else math.degrees(2 * math.atan(math.tan(math.radians(fov / 2)) / aspect))
lens = ''
if float(cam.get('lensradius', 0)) > 0:
    lens = ' "float lensradius" %s "float focaldistance" %s' % (cam['lensradius'], cam['focaldistance'])
w('Camera "perspective" "float fov" %s%s' % (f6(vfov), lens))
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
if os.environ.get('ISO'):
    iso = ' "float iso" %s' % os.environ['ISO']
w('Film "rgb" "integer xresolution" [%d] "integer yresolution" [%d] "string filename" "%s"%s' % (W, H, exr, iso))
w('Sampler "independent" "integer pixelsamples" %d' % spp)
INTEGRATOR = os.environ.get('INTEGRATOR', 'volpath')
if INTEGRATOR == 'mlt':
    w('Integrator "mlt" "integer maxdepth" %d "integer mutationsperpixel" %s "string pathestimator" "bdpt"' % (int(os.environ.get('MAXDEPTH', '7')), os.environ.get('MUTATIONS', '64')))
else:
    w('Integrator "%s" "integer maxdepth" %d' % (INTEGRATOR, int(os.environ.get('MAXDEPTH', '7'))))
w('PixelFilter "gaussian"')
w('WorldBegin')
SUN = float(os.environ.get('SUN_ILLUMINANCE', '3'))
for name, l in L.items():
    t = l['type']
    xf = l.get('transformation')
    gain = nums(l.get('gain', '1 1 1'))
    if t in ('sun', 'sky2') and 'hosek' == os.environ.get('SUNSKY', 'hosek') and t == 'sky2':
        d = nums(l['dir'])
        w('LightSource "sky2" "vector3 sundir" %s "float turbidity" %s "float gain" %s' % (rgb(d), l['turbidity'], f6(mean(gain))))
    elif t == 'sun':
        d = nums(l['dir'])
        w('LightSource "distant" "point3 from" %s "point3 to" [0 0 0] "rgb L" [1 0.96 0.88] "float illuminance" %s' % (rgb(d), f6(SUN)))
        notes['sun as a distant light of illuminance %s (uncalibrated)' % SUN] += 1
    elif t == 'infinite':
        w('AttributeBegin')
        if xf:
            w('  Transform [%s]' % ' '.join(xf.split()))
        w('  LightSource "infinite" "string filename" "%s" "float scale" %s' % (equal_area(l['file']), f6(mean(gain))))
        w('AttributeEnd')
    elif t == 'sphere':
        # (a point light at its centre: Magi has no camera-invisible area lights, and the sphere of the scene is out of the camera's sight in LuxCore)
        col = nums(l.get('color', '1 1 1'))
        w('AttributeBegin')
        if xf:
            w('  Transform [%s]' % ' '.join(xf.split()))
        # (the power in watts and the efficacy of SuperLuxCore: the flux is their product; without an efficiency the power is taken as it was)
        eff = float(l.get('efficiency', l.get('efficency', 0)) or 0)
        extra = (' "float efficacy" %s' % f6(eff)) if eff > 0 else ''
        if str(l.get('normalizebycolor', 'true')).lower() in ('0', 'false'):
            extra += ' "bool normalizebycolor" false'
        # (the temperature of SuperLuxCore: its normalisation is written always, as its default is false and ours is the photometric one)
        if l.get('temperature') is not None and float(l['temperature']) >= 0:
            extra += ' "float temperature" %s "bool temperature.normalize" %s' % (f6(float(l['temperature'])),
                      'true' if str(l.get('temperature.normalize', 'false')).lower() in ('1', 'true') else 'false')
        if l.get('iesfile'):
            extra += ' "string iesfile" "%s"' % l['iesfile']
            if str(l.get('flipz', 'false')).lower() in ('1', 'true'):
                extra += ' "bool flipz" true'
        w('  LightSource "point" "rgb I" %s "float power" %s%s' % (rgb(col), f6(float(l['power']) * mean(gain)), extra))
        w('AttributeEnd')
        notes['sphere light as a point light (camera invisibility)'] += 1
    else:
        notes['light ' + t] += 1
body = []
def emission_of(matname_):
    m = M[matname_]
    e = m.get('emission')
    if e is None:
        return None
    return m, e

def object_lines(ob):
    mn = ob['material']
    m = M[mn]
    ply = ob['ply']
    e = m.get('emission')
    out_ = []
    if e is not None and litnum(m.get('emission.gain', '1 1 1')) is not None and e != '' and (e in T or litnum(e) is not None):
        # an emissive plane: the emission texture (an image) or a constant with a power; the transparency is the alpha
        shape = 'Shape "plymesh" "string filename" "%s"' % ply
        alpha = ''
        front, back = m.get('transparency.front'), m.get('transparency.back')
        two = 'false'
        if front is not None and back is not None:
            if litnum(front) is None:
                two = 'true'
                at = tex(front)
                alpha = ' "texture alpha" "%s"' % ref_f(at)
            elif float(front.split()[0]) == 1.0 and float(back.split()[0]) == 0.0:
                two = 'false'
        et = litnum(e) if e in T and T[e]['type'] != 'constfloat3' else None
        if e in T and T[e]['type'] in ('constfloat3', 'constfloat1'):
            et = tex(e)[1]
        elif et is None:
            et = litnum(e)
        if et is not None:
            gn = nums(m.get('emission.gain', '1 1 1'))
            et = [x * y for x, y in zip(et * (3 if len(et) == 1 else 1), gn)]
            power = float(m.get('emission.power', 0))
            eff = float(m.get('emission.efficiency', m.get('emission.efficency', 0)) or 0)
            ptxt = ''
            if power > 0:
                ptxt = '"float power" %s' % f6(power)
                if eff > 0:
                    ptxt += ' "float efficacy" %s' % f6(eff)
                if str(m.get('emission.normalizebycolor', 'true')).lower() in ('0', 'false'):
                    ptxt += ' "bool normalizebycolor" false'
            if m.get('emission.temperature') is not None and float(m['emission.temperature']) >= 0:
                ptxt += ' "float temperature" %s "bool temperature.normalize" %s' % (f6(float(m['emission.temperature'])),
                         'true' if str(m.get('emission.temperature.normalize', 'false')).lower() in ('1', 'true') else 'false')
            # (the colour divided by its luminance where the light has no power: SuperLuxCore's emission.gain.normalize, default false)
            ptxt += ' "bool gain.normalize" %s' % ('true' if str(m.get('emission.gain.normalize', 'false')).lower() in ('1', 'true') else 'false')
            if m.get('emission.iesfile'):
                ptxt += ' "string iesfile" "%s"' % m['emission.iesfile']
            out_.append('AreaLightSource "diffuse" "rgb L" %s %s "bool twosided" %s' % (rgb(et), ptxt, two))
        else:
            r = tex(e)
            file = imgfile[r[1]][0]
            out_.append('AreaLightSource "diffuse" "string filename" "%s" "bool twosided" %s' % (file, two))
        build(mn)
        out_.append('NamedMaterial "%s"' % mat_id(mn))
        out_.append(shape + alpha)
        return out_
    build(mn)
    out_.append('NamedMaterial "%s"' % mat_id(mn))
    tr = m.get('transparency')
    alpha = ''
    if tr is not None and litnum(tr) is None:
        rr = tex(tr)
        if not isconst(rr):
            alpha = ' "texture alpha" "%s"' % ref_f(rr)
    out_.append('Shape "plymesh" "string filename" "%s"%s' % (ply, alpha))
    return out_

inst = collections.Counter((o_['ply'], o_['material']) for o_ in O.values())
made = {}
for n, ob in O.items():
    key = (ob['ply'], ob['material'])
    xf = ob.get('transformation')
    emissive = M[ob['material']].get('emission') is not None and (M[ob['material']]['emission'] in T or litnum(M[ob['material']]['emission']) is not None)
    if inst[key] > 1 and not emissive:
        if key not in made:
            made[key] = 'obj%d' % len(made)
            body.append('ObjectBegin "%s"' % made[key])
            body.extend(object_lines(ob))
            body.append('ObjectEnd')
        body.append('AttributeBegin')
        if xf:
            body.append('  Transform [%s]' % ' '.join(xf.split()))
        body.append('  ObjectInstance "%s"' % made[key])
        body.append('AttributeEnd')
    else:
        body.append('AttributeBegin')
        if xf:
            body.append('  Transform [%s]' % ' '.join(xf.split()))
        for l in object_lines(ob):
            body.append('  ' + l)
        body.append('AttributeEnd')
for l in lines_tex: w(l)
for l in named: w(l)
for l in body: w(l)
open(out, 'w').write('\n'.join(o) + '\n')
print('objects', len(O), 'materials', len(named), 'textures declared', len(lines_tex), 'instances', len(made))
for k, v in notes.items(): print('NOTE', k, v)
