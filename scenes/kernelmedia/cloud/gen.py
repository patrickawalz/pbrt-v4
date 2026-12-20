# Explicit particle clouds as the reference for the kernel media: absorbing black spheres (radius r) as a Cox process in a slab. The density scale of
# each realisation is drawn from the kernel's distribution (mean 1), so the ensemble of the realisations has the transmittance E[exp(-s tau)] of the
# scale-mixture kernel of kernelmedium.cs. Usage: gen.py kind seed out.pbrt   (kind: poisson | gamma15 | deltasum)
import sys, math, random
kind, seed, out = sys.argv[1], int(sys.argv[2]), sys.argv[3]
rng = random.Random(seed)
radius = 0.01
sigma = 1.2                      # extinction of the slab at scale 1 (per unit length)
half = 0.36                      # the cloud covers the view of the camera
depth = 1.0
if kind == "poisson":
    s = 1.0
elif kind == "gamma15":
    s = rng.gammavariate(1.5, 1.0 / 1.5)          # mean 1, shape 1.5
elif kind == "deltasum":
    s = 0.5 if rng.random() < 0.6 else 1.75         # scales 0.5, 1.75 with weights 0.6, 0.4 (mean 1.05 -> normalised below)
    s /= (0.6 * 0.5 + 0.4 * 1.75)
else:
    raise SystemExit("kind")
volume = (2 * half) ** 2 * depth
count = int(rng.gammavariate(1, 1) * 0) + 0
mean = sigma * s * volume / (math.pi * radius * radius)
# Poisson number of spheres (normal approximation for the large mean)
n = max(0, int(round(rng.gauss(mean, math.sqrt(mean)))))
lines = []
lines.append('LookAt 0 0 -3  0 0 0  0 1 0\nCamera "perspective" "float fov" 10\nSampler "independent"')
lines.append('Integrator "volpath" "integer maxdepth" 2')
lines.append('Film "rgb" "integer xresolution" 16 "integer yresolution" 16 "string filename" "%s.exr"' % out[:-5])
lines.append('WorldBegin')
lines.append('AttributeBegin\nAreaLightSource "diffuse" "rgb L" [1 1 1]\nShape "trianglemesh" "point3 P" [-3 -3 2  3 -3 2  3 3 2  -3 3 2] "integer indices" [0 2 1 0 3 2]\nAttributeEnd')
lines.append('Material "diffuse" "rgb reflectance" [0 0 0]')
for i in range(n):
    x = rng.uniform(-half, half); y = rng.uniform(-half, half); z = rng.uniform(-0.5, 0.5)
    lines.append('AttributeBegin\nTranslate %.5f %.5f %.5f\nShape "sphere" "float radius" %g\nAttributeEnd' % (x, y, z, radius))
open(out, "w").write("\n".join(lines) + "\n")
print(s)
