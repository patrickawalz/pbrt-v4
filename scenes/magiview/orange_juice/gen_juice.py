# Generates orange_juice.pbrt and milk.pbrt: a tumbler of orange juice. The glass is built as shells that meet exactly, each with the relative index
# of the two media it separates (pbrt has no boundary priority, so nested media are made by non-overlapping boundaries):
#   air | glass        outside of the glass and its rim (eta 1.5)
#   glass | air        inside of the glass above the juice (eta 1.5)
#   glass | juice      inside of the glass below the juice (eta 1.5 / 1.33, the juice medium is on the outer side of the normal)
#   juice | air        the surface of the juice (eta 1.33, the juice medium is on the inner side)
import math
R, Ri, H, L, B, rho = 0.42, 0.38, 1.2, 0.95, 0.12, 0.07
SEG = 96
def arc(c, r, a0, a1, n):
    return [(c[0] + r * math.cos(a0 + (a1 - a0) * i / n), c[1] + r * math.sin(a0 + (a1 - a0) * i / n)) for i in range(n + 1)]
def lathe(profile):
    # profile: list of (r, z); the normal of a segment is (dz, -dr) turned, smoothed over the polyline
    normals = []
    for i, (r, z) in enumerate(profile):
        ns = []
        for a, b in ((i - 1, i), (i, i + 1)):
            if a < 0 or b >= len(profile):
                continue
            dr, dz = profile[b][0] - profile[a][0], profile[b][1] - profile[a][1]
            length = math.hypot(dr, dz)
            ns.append((dz / length, -dr / length))
        nr = sum(n[0] for n in ns) / len(ns); nz = sum(n[1] for n in ns) / len(ns)
        length = math.hypot(nr, nz)
        normals.append((nr / length, nz / length))
    P, N, I = [], [], []
    for j in range(SEG + 1):
        t = 2 * math.pi * j / SEG
        for (r, z), (nr, nz) in zip(profile, normals):
            P += [r * math.cos(t), r * math.sin(t), z]
            N += [nr * math.cos(t), nr * math.sin(t), nz]
    m = len(profile)
    for j in range(SEG):
        for i in range(m - 1):
            a, b, c, d = j * m + i, j * m + i + 1, (j + 1) * m + i + 1, (j + 1) * m + i
            for tri in ((a, b, c), (a, c, d)):
                p = [P[3 * k:3 * k + 3] for k in tri]
                u = [p[1][q] - p[0][q] for q in range(3)]; v = [p[2][q] - p[0][q] for q in range(3)]
                cross = (u[1] * v[2] - u[2] * v[1], u[2] * v[0] - u[0] * v[2], u[0] * v[1] - u[1] * v[0])
                if math.sqrt(sum(x * x for x in cross)) > 1e-12:
                    I += list(tri)
    f = lambda a: " ".join("%.6g" % x for x in a)
    return 'Shape "trianglemesh" "integer indices" [%s] "point3 P" [%s] "normal N" [%s]' % (" ".join(map(str, I)), f(P), f(N))
outer = [(0, 0)] + arc((R - rho, rho), rho, -math.pi / 2, 0, 8) + [(R, H)]
rim = [(R, H), (Ri, H)]
cavity = [(Ri, H), (Ri, L)]
glassjuice = [(Ri, L), (Ri, B + rho)] + arc((Ri - rho, B + rho), rho, 0, -math.pi / 2, 6)[1:] + [(0, B)]
top = [(Ri, L), (0, L)]
# the glass profile is traversed so that (dz, -dr) is the normal that is wanted: outward, up, towards the axis, towards the axis/up, up
glassjuice = [(Ri, L), (Ri, B + rho)] + [(Ri - rho + rho * math.cos(a), B + rho + rho * math.sin(a)) for a in [(-math.pi / 2) * k / 6 for k in range(1, 7)]] + [(0, B)]
def piece(profile, comment, eta, inside, outside):
    return "# %s\nAttributeBegin\n  MediumInterface \"%s\" \"%s\"\n  Material \"dielectric\" \"float eta\" %.6g\n  %s\nAttributeEnd\n" % (comment, inside, outside, eta, lathe(profile))
glass = (piece(outer, "outside of the glass (air | glass)", 1.5, "", "") + piece(rim, "rim (air | glass)", 1.5, "", "") +
         piece(cavity, "inside of the glass above the juice (glass | air)", 1.5, "", "") +
         piece(glassjuice, "inside of the glass below the juice (glass | juice): 1.5 / 1.33, the juice is on the side the normal points to", 1.5 / 1.33, "", "juice") +
         piece(top, "surface of the juice (juice | air)", 1.33, "juice", ""))
text = '''# %(title)s
# Glass (ior 1.5), liquid (ior 1.33, a scattering and absorbing medium) and air, as shells that meet exactly (see gen_juice.py). pbrt has
# no boundary priority: each boundary carries the relative index of the two media on its sides, and the medium of each side.
# mlt with the volpath path estimator; light groups: window, rim, front, sky. 1 unit = 10 cm.
# %(source)s
Scale -1 1 1
LookAt 0 -5.5 1.9  0 0 0.62  0 0 1
Camera "perspective" "float fov" 22
Sampler "independent" "integer pixelsamples" 128
Integrator "mlt" "string pathestimator" "volpath" "bool polarised" true "integer maxdepth" 120 "integer mutationsperpixel" 128
Film "rgb" "integer xresolution" 960 "integer yresolution" 720 "string filename" "%(name)s.exr"
  "string aovs" ["depth" "normal" "albedo" "material_id" "uv" "lux:direct_diffuse" "lux:direct_glossy" "lux:indirect_diffuse" "lux:indirect_glossy" "lpe:all=C.*L"]
WorldBegin
LightSource "infinite" "rgb L" [0.08 0.09 0.13] "string layer" "sky"
AttributeBegin
  AreaLightSource "diffuse" "rgb L" [5 4.7 4] "string layer" "window"
  Shape "trianglemesh" "integer indices" [0 1 2 0 2 3] "point3 P" [-3.2 1.6 0.2  -3.2 1.6 3.4  -3.2 -1.8 3.4  -3.2 -1.8 0.2] "normal N" [1 0 0  1 0 0  1 0 0  1 0 0]
AttributeEnd
AttributeBegin
  AreaLightSource "diffuse" "rgb L" [16 12 7] "string layer" "rim"
  Shape "trianglemesh" "integer indices" [0 1 2 0 2 3] "point3 P" [1.6 2.6 0.3  1.6 2.6 2.6  2.4 1.2 2.6  2.4 1.2 0.3] "normal N" [-0.5 -0.8 0  -0.5 -0.8 0  -0.5 -0.8 0  -0.5 -0.8 0]
AttributeEnd
# a soft white light from the front, a large panel behind the camera, to light the face of the glass
AttributeBegin
  AreaLightSource "diffuse" "rgb L" [2.4 2.4 2.4] "string layer" "front"
  Shape "trianglemesh" "integer indices" [0 1 2 0 2 3] "point3 P" [-3.2 -7.4 0.3  3.2 -7.4 0.3  3.2 -7.4 4.6  -3.2 -7.4 4.6] "normal N" [0 1 0  0 1 0  0 1 0  0 1 0]
AttributeEnd
Texture "cloth" "spectrum" "checkerboard" "float uscale" 14 "float vscale" 14 "rgb tex1" [0.75 0.72 0.66] "rgb tex2" [0.35 0.1 0.08]
Texture "mottle" "float" "fbm" "integer octaves" 6 "float roughness" 0.6
Texture "peel" "float" "scale" "texture tex" "mottle" "float scale" 0.02
AttributeBegin
  Material "diffuse" "texture reflectance" "cloth"
  Shape "trianglemesh" "integer indices" [0 1 2 0 2 3] "point3 P" [-12 -12 0  12 -12 0  12 12 0  -12 12 0] "normal N" [0 0 1 0 0 1 0 0 1 0 0 1] "point2 uv" [0 0 1 0 1 1 0 1]
AttributeEnd
AttributeBegin
  Material "diffuse" "rgb reflectance" [0.55 0.55 0.58]
  Shape "trianglemesh" "integer indices" [0 1 2 0 2 3] "point3 P" [-12 3.5 0  12 3.5 0  12 3.5 8  -12 3.5 8] "normal N" [0 -1 0 0 -1 0 0 -1 0 0 -1 0]
AttributeEnd
# an orange beside the glass
AttributeBegin
  Material "coateddiffuse" "rgb reflectance" [0.95 0.42 0.04] "float roughness" 0.2 "texture displacement" "peel"
  Translate 1.15 -0.3 0.42
  Shape "sphere" "float radius" 0.42
AttributeEnd
# the juice: orange, cloudy. Per unit (10 cm): it absorbs blue most and green some, and scatters about equally
MakeNamedMedium "juice" "string type" "homogeneous" "rgb sigma_a" [%(sa)s] "rgb sigma_s" [%(ss)s] "float g" 0 "float scale" 1
''' + glass
# The coefficients are per mm in the sources; 1 unit = 100 mm, and DENSITY scales both: the appearance of a thick body of liquid depends on
# the albedo (sigma_s / (sigma_s + sigma_a)) and not on the density, but the number of scattering events along a path does, and a path
# through 8 cm of milk at its real density has some thousands of them. With DENSITY 0.2 the mean free path is 2 mm to 5 mm.
DENSITY = 0.2
UNIT = 100 * DENSITY
def per_unit(values):
    return " ".join("%.5g" % (v * UNIT) for v in values)
liquids = [
    ("orange_juice", "A tumbler of orange juice.",
     "Orange juice: ESTIMATED, not measured: reduced scattering of a cloudy juice (0.9 1.0 1.3 per mm, isotropic equivalent), absorption of carotenoids (0.001 0.012 0.12 per mm).",
     [0.001, 0.012, 0.12], [0.9, 1.0, 1.3]),
    ("milk", "A tumbler of whole milk.",
     "Whole milk: sigma_s' (2.55 3.21 3.77 per mm) and sigma_a (0.0011 0.0024 0.014 per mm) of Jensen et al., SIGGRAPH 2001 (as recalled, not checked against the paper), isotropic equivalent (g = 0, sigma_s = sigma_s').",
     [0.0011, 0.0024, 0.014], [2.55, 3.21, 3.77])]
for name, title, source, sigma_a, sigma_s in liquids:
    open(name + ".pbrt", "w").write(text % {"title": title, "source": source, "name": name, "sa": per_unit(sigma_a), "ss": per_unit(sigma_s)})
