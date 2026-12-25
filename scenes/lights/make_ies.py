# Generates the sample IES files of the scenes in this folder (LM-63-2002): a narrow downlight (type C, the same all around),
# an asymmetric wall washer (type C, one half of the planes, bilateral about the 0-180 plane) and an elliptical flood light (type B).
import math

def write(name, header, ptype, vert, horiz, fn, lumens=-1, mult=1.0, watts=50):
    lines = ["IESNA:LM-63-2002"]
    lines += header
    lines.append("TILT=NONE")
    lines.append("1 %g %g %d %d %d 2 0.15 0.15 0.05" % (lumens, mult, len(vert), len(horiz), ptype))
    lines.append("1 1 %g" % watts)
    lines.append(" ".join("%g" % v for v in vert))
    lines.append(" ".join("%g" % h for h in horiz))
    for h in horiz:
        lines.append(" ".join("%.4f" % fn(h, v) for v in vert))
    open(name, "w").write("\n".join(lines) + "\n")

d2r = math.pi / 180
frange = lambda a, b, s: [a + i * s for i in range(int(round((b - a) / s)) + 1)]

write("ies/downlight.ies", ["[TEST] downlight", "[MANUFAC] Magi samples", "[LUMCAT] narrow downlight, type C, axially symmetric",
      "[MORE] a cosine to the 40th power"], 1, frange(0, 90, 2.5), [0],
      lambda h, v: 1200 * max(0.0, math.cos(v * d2r)) ** 40)

write("ies/washer.ies", ["[TEST] wall washer", "[MANUFAC] Magi samples", "[LUMCAT] asymmetric wall washer, type C, planes 0 to 180"],
      1, frange(0, 90, 2.5), frange(0, 180, 15),
      lambda h, v: 900 * max(0.0, math.cos(v * d2r)) ** 6 * (0.15 + 0.85 * max(0.0, math.sin(h * d2r)) ** 2))

write("ies/flood.ies", ["[TEST] flood light", "[MANUFAC] Magi samples", "[LUMCAT] elliptical flood light, type B (beam wider sideways)"],
      2, frange(-90, 90, 5), frange(-90, 90, 5),
      lambda h, v: 900 * math.exp(-(h / 28.0) ** 2 - (v / 10.0) ** 2))


# The same two luminaires in EULUMDAT (LDT), the European format: the intensities are in cd per 1000 lm of the lamps (here 1000 lm lamps, so
# they are the candela of the IES files). The downlight is symmetric about the vertical axis (indicator 1, one plane); the washer is symmetric
# about the plane C0 to C180 (indicator 2, planes 0 to 180) and is written with decimal commas, as European programs do.
def write_ldt(name, title, symmetry, plane_count, planes, gammas, fn, comma=False):
    number = (lambda v: ("%g" % v).replace(".", ",")) if comma else (lambda v: "%g" % v)
    lines = ["Magi samples", "1", str(symmetry), str(1 if symmetry == 1 else plane_count), number(360.0 / plane_count),
             str(len(gammas)), number(gammas[1] - gammas[0]), "sample", title, "1", name, "2026", "400", "400", "100",
             "0", "0", "0", "0", "0", "0", "100", "100", "1", "0", "1", "1", "LED", "1000", "3000", "80", "20"]
    lines += ["50"] * 10
    lines += [number(p) for p in ([0] if symmetry == 1 else [360.0 * i / plane_count for i in range(plane_count)])]
    lines += [number(g) for g in gammas]
    for p in planes:
        lines += [number(round(fn(p, g), 4)) for g in gammas]
    open(name, "w").write("\n".join(lines) + "\n")

write_ldt("ies/downlight.ldt", "narrow downlight", 1, 24, [0], frange(0, 90, 2.5),
          lambda h, v: 1200 * max(0.0, math.cos(v * d2r)) ** 40)
write_ldt("ies/washer.ldt", "asymmetric wall washer", 2, 24, frange(0, 180, 15), frange(0, 90, 2.5),
          lambda h, v: 900 * max(0.0, math.cos(v * d2r)) ** 6 * (0.15 + 0.85 * max(0.0, math.sin(h * d2r)) ** 2), comma=True)
