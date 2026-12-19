# Renders views of the textured bumpy torus with Magi and writes a NeRF style dataset (transforms_train.json and transforms_test.json) for the radiance field reconstruction.
import json, math, os, subprocess, sys
import numpy as np
R = '/home/claude/work/magi/src/pbrt/cmd/bin/Release/net10.0'
out = 'torus_dataset'
size = 128
fov = 34.0
spp = 32
def views(n, offset):
    result = []
    for i in range(n):
        z = 1.0 - 2.0 * (i + 0.5 + offset) / n
        ring = math.sqrt(max(0.0, 1.0 - z * z)); angle = (i + offset) * 2.399963229728653
        result.append(np.array([ring * math.cos(angle), ring * math.sin(angle), z]) * 5.0)
    return result
def camera_matrix(p):
    f = -p / np.linalg.norm(p)
    up = np.array([0, 1, 0]) if abs(f[2]) > 0.95 else np.array([0, 0, 1])
    right = np.cross(up, f); right /= np.linalg.norm(right)
    newup = np.cross(f, right)
    m = np.eye(4)
    m[:3, 0] = -right; m[:3, 1] = newup; m[:3, 2] = -f; m[:3, 3] = p
    return m, up
for split, n, offset in (('train', 24, 0.0), ('test', 4, 0.37)):
    os.makedirs(os.path.join(out, split), exist_ok=True)
    frames = []
    for i, p in enumerate(views(n, offset if split == 'test' else 0.0)):
        m, up = camera_matrix(p)
        name = '%s/r_%03d.exr' % (split, i)
        scene = f'''Scale -1 1 1
LookAt {p[0]} {p[1]} {p[2]}  0 0 0  {up[0]} {up[1]} {up[2]}
Camera "perspective" "float fov" {fov}
Sampler "independent" "integer pixelsamples" {spp} "integer seed" 3
Integrator "integralvolpath" "integer maxdepth" 1 "string version" "mis"
Film "rgb" "integer xresolution" {size} "integer yresolution" {size} "string filename" "{out}/{name}"
WorldBegin
LightSource "point" "rgb I" [60 60 60] "point3 from" [0 -3 4]
Texture "m" "spectrum" "imagemap" "string filename" "torus_texture.png" "float uscale" 6 "float vscale" 2 "string wrap" "repeat" "bool invert" false
Material "diffuse" "texture reflectance" "m"
Shape "plymesh" "string filename" "bumpytorus_uv.ply"
'''
        open('/tmp/torus_view.pbrt', 'w').write(scene)
        subprocess.run(['dotnet', R + '/pbrt.dll', '--quiet', '/tmp/torus_view.pbrt'], check=True)
        frames.append({'file_path': name, 'transform_matrix': m.tolist()})
    json.dump({'camera_angle_x': math.radians(fov), 'frames': frames}, open(os.path.join(out, 'transforms_%s.json' % split), 'w'))
