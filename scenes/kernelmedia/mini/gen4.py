import sys
def scene(integ, depth, seed, spp, sa, name, extra="", ss=0.6, g=0.5):
    return f'''LookAt 0 3 -3  0 0 0  0 1 0
Camera "perspective" "float fov" 40
Sampler "independent" "integer pixelsamples" {spp} "integer seed" {seed}
Integrator "{integ}" "integer maxdepth" {depth} {extra}
Film "rgb" "integer xresolution" 48 "integer yresolution" 48 "string filename" "mini/{name}.exr"
WorldBegin
MakeNamedMedium "fog" "string type" "homogeneous" "rgb sigma_a" [{sa} {sa} {sa}] "rgb sigma_s" [{ss} {ss} {ss}] "float g" {g}
AttributeBegin
  AreaLightSource "diffuse" "rgb L" [20 20 20]
  Shape "trianglemesh" "integer indices" [0 1 2 0 2 3] "point3 P" [-0.5 1.0 -0.5  0.5 1.0 -0.5  0.5 1.0 0.5  -0.5 1.0 0.5]
AttributeEnd
AttributeBegin
  Material "diffuse" "rgb reflectance" [0.6 0.6 0.6]
  Shape "trianglemesh" "integer indices" [0 1 2 0 2 3] "point3 P" [-4 0 -4  -4 0 4  4 0 4  4 0 -4]
AttributeEnd
AttributeBegin
  MediumInterface "fog" ""
  Material "interface"
  Shape "trianglemesh" "integer indices" [0 1 2 0 2 3  4 6 5 4 7 6  0 5 1 0 4 5  2 7 3 2 6 7  0 3 7 0 7 4  1 6 2 1 5 6] "point3 P" [-3 0.5 -3  3 0.5 -3  3 0.5 3  -3 0.5 3  -3 1.5 -3  3 1.5 -3  3 1.5 3  -3 1.5 3]
AttributeEnd
'''

runs=[]
for d in (1,2):
    for integ in ("volpath","bdpt"):
        for seed in (1,2):
            n=f"li{d}_{integ}_{seed}"
            open(n+".pbrt","w").write(scene(integ,d,seed,512,0.2,n,g=0.0)); runs.append(n)
open("runs_li.txt","w").write(" ".join(runs))
