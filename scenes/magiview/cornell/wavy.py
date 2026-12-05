# Cornell box with a wavy water surface: gen.py's room, and a water surface that is a grid of triangles displaced by a few waves,
# with the normals of the waves (so that it is smooth), over a front pane that follows the surface at its edge.
import math
from gen import *
LEVEL = 1.1
N = 96
waves = [  # amplitude, direction (x, y), wavelength, phase
    (0.016, (1.0, 0.3), 0.55, 0.4), (0.011, (-0.6, 1.0), 0.38, 2.1), (0.008, (0.9, -0.8), 0.27, 4.0),
    (0.005, (0.2, 1.0), 0.19, 1.3), (0.004, (-1.0, -0.4), 0.15, 5.2)]
def height(x, y):
    h = 0.0
    for a, d, wl, ph in waves:
        n = math.hypot(*d); k = 2 * math.pi / wl
        h += a * math.sin(k * (d[0] * x + d[1] * y) / n + ph)
    return LEVEL + h
def gradient(x, y):
    gx = gy = 0.0
    for a, d, wl, ph in waves:
        n = math.hypot(*d); k = 2 * math.pi / wl
        c = a * k * math.cos(k * (d[0] * x + d[1] * y) / n + ph)
        gx += c * d[0] / n; gy += c * d[1] / n
    return gx, gy
P, Nn, I = [], [], []
for j in range(N + 1):
    for i in range(N + 1):
        x = -1 + 2 * i / N; y = -1 + 2 * j / N
        gx, gy = gradient(x, y); l = math.sqrt(gx * gx + gy * gy + 1)
        P += [x, y, height(x, y)]; Nn += [-gx / l, -gy / l, 1 / l]
for j in range(N):
    for i in range(N):
        a = j * (N + 1) + i; b = a + 1; c = a + N + 1; d = c + 1
        I += [a, b, d, a, d, c]
surface = 'Shape "trianglemesh" "integer indices" [%s] "point3 P" [%s] "normal N" [%s]' % (
    " ".join(map(str, I)), " ".join("%.5g" % v for v in P), " ".join("%.5g" % v for v in Nn))
# the front pane: a strip from the floor to the surface at y = -1
FP, FN, FI = [], [], []
for i in range(N + 1):
    x = -1 + 2 * i / N
    FP += [x, -1, 0, x, -1, height(x, -1)]; FN += [0, -1, 0, 0, -1, 0]
for i in range(N):
    a = 2 * i
    FI += [a, a + 2, a + 3, a, a + 3, a + 1]
pane = 'Shape "trianglemesh" "integer indices" [%s] "point3 P" [%s] "normal N" [%s]' % (
    " ".join(map(str, FI)), " ".join("%.5g" % v for v in FP), " ".join(map(str, FN)))
body = room(floor='Material "diffuse" "rgb reflectance" [0.62 0.62 0.58]') + "\n" + '''# Light groups: a small ceiling panel ("ceiling") and a small bright lamp ("lamp"), both above the water: small lights make sharp caustics
AttributeBegin
  AreaLightSource "diffuse" "rgb L" [12 10.5 8] "string layer" "ceiling"
  ''' + quad([(-0.2, -0.2, 1.995), (-0.2, 0.2, 1.995), (0.2, 0.2, 1.995), (0.2, -0.2, 1.995)], (0, 0, -1), False) + '''
AttributeEnd
AttributeBegin
  AreaLightSource "diffuse" "rgb L" [260 240 205] "string layer" "lamp"
  Translate -0.55 0.25 1.75
  Shape "sphere" "float radius" 0.04
AttributeEnd
MakeNamedMedium "water" "string type" "homogeneous" "rgb sigma_a" [0.30 0.045 0.02] "rgb sigma_s" [0.01 0.012 0.015] "float scale" 1
# The water: the displaced surface and the front pane, dielectric (eta 1.33) boundaries of the medium
AttributeBegin
  MediumInterface "water" ""
  Material "dielectric" "float eta" 1.33
  %s
  %s
AttributeEnd
AttributeBegin
  Material "conductor" "spectrum eta" "metal-Au-eta" "spectrum k" "metal-Au-k" "float roughness" 0.05
  Translate 0.4 -0.15 0.3
  Shape "sphere" "float radius" 0.3
AttributeEnd
''' % (surface, pane) + cube('Material "coateddiffuse" "rgb reflectance" [0.7 0.2 0.15] "float roughness" 0.02', "  Translate -0.45 0.2 0.3\n  Rotate -22 0 0 1\n  Scale 0.5 0.5 0.6")
write("cornell_water_waves",
 "Cornell box filled with water to z = 1.1 with a wavy surface (five sine waves, a grid of triangles with the normals of the waves) over a front pane\nthat follows the surface at its edge. Two small lights above the water, group \"ceiling\" and group \"lamp\", make caustics on the floor and the\nobjects: light that mlt finds through the surface. The medium absorbs red most and scatters a little.", body)
