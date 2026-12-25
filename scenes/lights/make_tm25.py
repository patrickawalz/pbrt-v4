# Writes the TM-25 ray files of ies/ (TM-25-13 layout, see src/pbrt/tm25file.cs): synthetic sources, with the rays drawn from known distributions.
#   led_panel.TM25RAY  a Lambertian panel of 400 x 400 mm, 1000 lm (photometric: a luminous flux for each ray), 100000 rays
#   led_beam.TM25RAY   a lensed LED of 12 mm, a beam of cos^40 around the axis, 3 W of radiant flux (radiometric) with one shared spectral table of
#                      a warm white LED (a blue peak and a broad phosphor band), 100000 rays
import struct
import numpy as np

def utf32(text, size):
    b = bytearray(size)
    for i, ch in enumerate(text):
        struct.pack_into('<I', b, 4 * i, ord(ch))
    return bytes(b)

def write(path, rays, flux_column, luminous, radiant, name, table=None, wl_range=(0.0, 0.0)):
    n = len(rays)
    head = bytearray(36288)
    head[0:4] = b'TM25'
    struct.pack_into('<ii', head, 4, 2013, 0)
    struct.pack_into('<ff', head, 12, luminous, radiant)
    struct.pack_into('<Q', head, 20, n)
    head[28:28 + 19] = b'2026-12-22 00:00:00'
    struct.pack_into('<i', head, 60, 3 if table is not None else 0)
    struct.pack_into('<fff', head, 64, float('nan'), wl_range[0], wl_range[1])
    struct.pack_into('<iii', head, 76, 1 if table is not None else 0, 0, 0)
    photometric = flux_column == 'luminous'
    flags = [1, 1, 0 if photometric else 1, 0, 1 if photometric else 0, 0, 0, 0]
    struct.pack_into('<8i', head, 256, *flags)
    head[288:288 + 4000] = utf32(name, 4000)
    head[288 + 4000:288 + 8000] = utf32('Magi test sources', 4000)
    body = b''
    if table is not None:
        t = struct.pack('<i', len(table)) + b''.join(struct.pack('<ff', l, v) for l, v in table)
        t += bytes((32 - len(t) % 32) % 32)
        body += t
    with open(path, 'wb') as f:
        f.write(bytes(head))
        f.write(body)
        f.write(rays.astype('<f4').tobytes())

rng = np.random.default_rng(7)
N = 100000

# the Lambertian panel
u = rng.random(N); v = rng.random(N)
sin_g = np.sqrt(u); cos_g = np.sqrt(1 - u); phi = 2 * np.pi * v
x = (rng.random(N) - 0.5) * 400.0; y = (rng.random(N) - 0.5) * 400.0
rays = np.stack([x, y, np.zeros(N), sin_g * np.cos(phi), sin_g * np.sin(phi), cos_g, np.full(N, 1000.0 / N)], axis=1)
write('ies/led_panel.TM25RAY', rays, 'luminous', 1000.0, 0.0, 'LED PANEL 400', None)

# the lensed LED: cos^40 beam, start points in a disc of 12 mm on a dome 1 mm high
u = rng.random(N); v = rng.random(N)
cos_g = u ** (1.0 / 41.0); sin_g = np.sqrt(1 - cos_g ** 2); phi = 2 * np.pi * v
r = 6.0 * np.sqrt(rng.random(N)); a = 2 * np.pi * rng.random(N)
x = r * np.cos(a); y = r * np.sin(a); z = 1.0 - (r / 6.0) ** 2
rays = np.stack([x, y, z, sin_g * np.cos(phi), sin_g * np.sin(phi), cos_g, np.full(N, 3.0 / N)], axis=1)
lam = np.arange(380, 781, 5.0)
spectrum = 100 * np.exp(-0.5 * ((lam - 450) / 8.0) ** 2) * 0.45 + 100 * np.exp(-0.5 * ((lam - 595) / 55.0) ** 2) * 0.35 + 1.0
table = [(float(l), float(s)) for l, s in zip(lam, spectrum)]
write('ies/led_beam.TM25RAY', rays, 'radiant', 0.0, 3.0, 'LENSED LED 12', table, (380.0, 780.0))
print('2 ray files')
