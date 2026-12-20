import sys
def scene(integ, depth, seed, spp, sa, name, extra=""):
    return f'''LookAt 0 3 -3  0 0 0  0 1 0
Camera "perspective" "float fov" 40
Sampler "independent" "integer pixelsamples" {spp} "integer seed" {seed}
Integrator "{integ}" "integer maxdepth" {depth} {extra}
Film "rgb" "integer xresolution" 48 "integer yresolution" 48 "string filename" "mini/{name}.exr"
WorldBegin
MakeNamedMedium "fog" "string type" "homogeneous" "rgb sigma_a" [{sa} {sa} {sa}] "rgb sigma_s" [0 0 0] "float g" 0
AttributeBegin
  AreaLightSource "diffuse" "rgb L" [20 20 20]
  Shape "trianglemesh" "integer indices" [0 1 2 0 2 3] "point3 P" [-0.5 2 -0.5  0.5 2 -0.5  0.5 2 0.5  -0.5 2 0.5]
AttributeEnd
AttributeBegin
  Material "diffuse" "rgb reflectance" [0.6 0.6 0.6]
  Shape "trianglemesh" "integer indices" [0 1 2 0 2 3] "point3 P" [-4 0 -4  -4 0 4  4 0 4  4 0 -4]
AttributeEnd
AttributeBegin
  MediumInterface "fog" ""
  Material "interface"
  Shape "trianglemesh" "integer indices" [0 1 2 0 2 3  4 5 6 4 6 7  0 1 5 0 5 4  2 3 7 2 7 6  0 3 7 0 7 4  1 2 6 1 6 5] "point3 P" [-3 0.5 -3  3 0.5 -3  3 0.5 3  -3 0.5 3  -3 1.5 -3  3 1.5 -3  3 1.5 3  -3 1.5 3]
AttributeEnd
'''
runs=[]
for integ in ("volpath","bdpt"):
    for seed in (1,2,3):
        n=f"m_{integ}_{seed}"
        open(n+".pbrt","w").write(scene(integ,1,seed,256,1.5,n)); runs.append(n)
open("runs.txt","w").write(" ".join(runs))
