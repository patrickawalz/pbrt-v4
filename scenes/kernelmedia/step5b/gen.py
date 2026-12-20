# Demo scenes of the designed free flights (Bitterli 2018), the blended transmittance (Vicini 2021) and the pink noise of fgf (Guo 2019):
# one box of fog, the same geometry, camera, light and sampler (independent) in each; only the transport of the medium differs.
import sys
base = '''LookAt 0 1.2 -4.2  0 0.35 0  0 1 0
Camera "perspective" "float fov" 38
Sampler "independent"
Integrator "%(integrator)s" "integer maxdepth" 40
Film "rgb" "integer xresolution" 320 "integer yresolution" 240 "string filename" "%(name)s.exr"
WorldBegin
LightSource "spot" "rgb I" [260 250 235] "point3 from" [-1.6 3.2 -1.4] "point3 to" [0 0.3 0] "float coneangle" 38 "float conedeltaangle" 8
LightSource "point" "rgb I" [5 6 9] "point3 from" [2.5 1.5 -3.0]
MakeNamedMedium "fog" "string type" "homogeneous" "rgb sigma_a" [0.05 0.08 0.15] "rgb sigma_s" [1.9 1.6 1.2] "float g" 0.35 "float scale" 1.3 %(transport)s
AttributeBegin
  Material "diffuse" "rgb reflectance" [0.55 0.5 0.45]
  Shape "trianglemesh" "point3 P" [-6 -0.5 -6  6 -0.5 -6  6 -0.5 6  -6 -0.5 6] "integer indices" [0 2 1 0 3 2]
AttributeEnd
AttributeBegin
  Material "diffuse" "rgb reflectance" [0.75 0.2 0.15]
  Translate 0.2 -0.2 1.2
  Shape "sphere" "float radius" 0.3
AttributeEnd
AttributeBegin
  MediumInterface "" "fog"
  Material "interface"
  Shape "trianglemesh" "point3 P" [-1.4 -0.5 -1.0  1.4 -0.5 -1.0  1.4 1.5 -1.0  -1.4 1.5 -1.0  -1.4 -0.5 1.8  1.4 -0.5 1.8  1.4 1.5 1.8  -1.4 1.5 1.8] "integer indices" [0 2 1 0 3 2  4 5 6 4 6 7  0 1 5 0 5 4  2 3 7 2 7 6  0 4 7 0 7 3  1 2 6 1 6 5]
AttributeEnd
'''
variants = {
 'control_exponential': ('', 'volpath'),
 'gamma_kernel_1.5':    ('"string kernel" "gamma" "float kernelalpha" 1.5', 'volpath'),
 'freeflight_uniform':  ('"string freeflight" "uniform" "float freeflightmin" 0 "float freeflightmax" 2', 'volpath'),
 'freeflight_erlang2':  ('"string freeflight" "erlang" "float freeflightrate" 2', 'volpath'),
 'freeflight_expsum':   ('"string freeflight" "exponentials" "float freeflightrates" [0.4 3] "float freeflightweights" [0.45 0.55]', 'volpath'),
 'freeflight_delta':    ('"string freeflight" "delta" "float freeflightmean" 1', 'volpath'),
 'blend_gamma0_linear': ('"string transmittancemodel" "blend" "float gamma" 0', 'volpath'),
 'blend_gamma0.5':      ('"string transmittancemodel" "blend" "float gamma" 0.5', 'volpath'),
 'blend_gamma_grid':    ('"string transmittancemodel" "blend" "float gammagrid" [1 0.5 0  1 0.5 0] "integer gammares" [3 1 2] "point3 gammap0" [-1.4 -0.5 -1.0] "point3 gammap1" [1.4 1.5 1.8] "float marchstep" 0.1', 'volpath'),
 'pink_fgf_H-0.25':     ('"string kernel" "fgf" "float fgfhurst" -0.25 "float fgfextinction" 1.9', 'volpath'),
}
for name, (transport, integrator) in variants.items():
    open(name + '.pbrt', 'w').write(base % dict(name=name, transport=transport, integrator=integrator))
print(list(variants))
