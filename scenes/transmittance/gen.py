import math, random
random.seed(3)
N=24
blobs=[(random.random(),random.random(),random.random(),0.08+0.12*random.random(),0.5+random.random()) for _ in range(14)]
def dens(i,j,k):
    x,y,z=(i+.5)/N,(j+.5)/N,(k+.5)/N
    d=0.0
    for bx,by,bz,r,a in blobs:
        d+=a*math.exp(-((x-bx)**2+(y-by)**2+(z-bz)**2)/(2*r*r))
    return d
grid=[dens(i,j,k) for k in range(N) for j in range(N) for i in range(N)]
m=max(grid); grid=[g/m for g in grid]
gs=" ".join("%.4f"%g for g in grid)
cases={ # name: (sigma_a, sigma_s, scale)
 "grey_thin":("0.02 0.02 0.02","1 1 1",0.8),
 "grey_dense":("0.02 0.02 0.02","1 1 1",3.5),
 "rgb_dense":("0.02 0.05 0.2","1 0.8 0.5",3.5)}
ests=["ratio","raymarching","pseriescmf","pseriescumulative"]
head="""# Grid medium (24x24x24 smooth blobs) in a Cornell box, "{est}" transmittance estimator, {case}.
# Render all four estimators of a case with run.sh / run.bat and compare with compare.py (equal samples, time per estimator).
LookAt 0 1.5 -5.8  0 1.3 1  0 1 0
Camera "perspective" "float fov" 45
Sampler "independent" "integer pixelsamples" {spp}
Integrator "integralvolpath" "integer maxdepth" 12
Film "rgb" "integer xresolution" 640 "integer yresolution" 360 "string filename" "{name}.exr"
WorldBegin
MakeNamedMedium "smoke" "string type" "uniformgrid" "integer nx" {N} "integer ny" {N} "integer nz" {N} "point3 p0" [-1.5 0 1.5] "point3 p1" [1.5 3 4.5] "float density" [{grid}] "rgb sigma_a" [{sa}] "rgb sigma_s" [{ss}] "float scale" {sc} "float g" 0.3 "string transmittance" "{est}"
"""
tail="""AttributeBegin
  AreaLightSource "diffuse" "rgb L" [30 28 24]
  Shape "trianglemesh" "integer indices" [0 1 2 0 2 3] "point3 P" [-1.5 3.39 0.5  1.5 3.39 0.5  1.5 3.39 2.0  -1.5 3.39 2.0]
AttributeEnd
AttributeBegin
  Material "diffuse" "rgb reflectance" [0.6 0.6 0.6]
  Shape "trianglemesh" "integer indices" [0 1 2 0 2 3] "point3 P" [-5 0 -7  5 0 -7  5 0 7  -5 0 7]
  Shape "trianglemesh" "integer indices" [0 1 2 0 2 3] "point3 P" [-5 3.4 -7  -5 3.4 7  5 3.4 7  5 3.4 -7]
  Shape "trianglemesh" "integer indices" [0 1 2 0 2 3] "point3 P" [-5 0 7  5 0 7  5 3.4 7  -5 3.4 7]
AttributeEnd
AttributeBegin
  Material "diffuse" "rgb reflectance" [0.7 0.25 0.2]
  Shape "trianglemesh" "integer indices" [0 1 2 0 2 3] "point3 P" [-5 0 -7  -5 0 7  -5 3.4 7  -5 3.4 -7]
AttributeEnd
AttributeBegin
  Material "diffuse" "rgb reflectance" [0.2 0.4 0.7]
  Shape "trianglemesh" "integer indices" [0 1 2 0 2 3] "point3 P" [5 0 -7  5 3.4 -7  5 3.4 7  5 0 7]
AttributeEnd
AttributeBegin
  MediumInterface "smoke" ""
  Material "interface"
  Translate 0 1.5 3.0
  Shape "sphere" "float radius" 2.6
AttributeEnd
"""
for case,(sa,ss,sc) in cases.items():
    for est in ests+["reference"]:
        e="ratio" if est=="reference" else est
        spp=1024 if est=="reference" else 64
        name="grid_%s_%s"%(case,est)
        open(name+".pbrt","w").write(head.format(est=e,case=case,spp=spp,name=name,N=N,grid=gs,sa=sa,ss=ss,sc=sc)+tail)
