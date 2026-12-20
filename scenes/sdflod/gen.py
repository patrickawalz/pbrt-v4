import random, math
random.seed(5)
def parts(n, step):
    out=[]
    for i in range(0,n,step):
        a=2*math.pi*i/n*3; r=0.25+0.7*(i/n)
        x=r*math.cos(a); y=0.9*math.sin(a)*(i/n+0.2); z=0.9*(i/n)-0.45+0.1*random.uniform(-1,1)
        s=("sphere(0.13)" if i%2==0 else "torus(0.14, 0.045)")
        out.append("translate(%s, %.3f, %.3f, %.3f)"%(s,x,y,z))
    return out
def chain(ps, k="0.07", top="smoothunion", tk=True, inner=None):
    # clusters of 6 neighbouring parts blended in a chain, the clusters blended in a balanced tree
    groups=[]
    for i in range(0,len(ps),6):
        e=ps[i]
        for p in ps[i+1:i+6]:
            e=("smoothunion(%s, %s, %s)"%(e,p,k)) if inner is None else ("%s(%s, %s)"%(inner,e,p))
        groups.append(e)
    while len(groups)>1:
        nxt=[]
        for i in range(0,len(groups),2):
            nxt.append(("%s(%s, %s%s)"%(top,groups[i],groups[i+1],", "+k if tk else "")) if i+1<len(groups) else groups[i])
        groups=nxt
    return groups[0]
N=150
high=chain(parts(N,1))
low=chain(parts(N,3),"0.1")
sph="translate(sphere(0.85), 0, 0, 0)"
highh=chain(parts(N,1),"0.07","union",False)
def allhard(ps):
    e=ps[0]
    for p in ps[1:]:
        e="union(%s, %s)"%(e,p)
    return e
hh=chain(parts(N,1),"","union",False,"union")
variants={
 "ref_hard2": (hh,""),
 "paperP_hard2": (hh,'"integer proxies" 6 "bool paperproxies" true'),
 "box_hard2": (hh,'"integer proxies" 6'),
 "paperC_blend": (high,'"integer proxies" 6 "bool paperproxies" true "bool paperlipschitz" true "float papertransition" 2'),
 "paperP_blend": (high,'"integer proxies" 6 "bool paperproxies" true'),
 "ref_hard": (highh,""),
 "box_hard": (highh,'"integer proxies" 6'),
 "paperP_hard": (highh,'"integer proxies" 6 "bool paperproxies" true "float papertransition" 2'),
 "ref":      (high, ""),
 "box":      (high, '"integer proxies" 6'),
 "paperP":   (high, '"integer proxies" 6 "bool paperproxies" true'),
 "lod":      ("lod(%s, %s, 0, -5, 1.6, 4.3, 1.2)"%(high,low), '"integer proxies" 6 "bool paperproxies" true'),
 "warp0":    ("normalwarp(%s, %s, 0)"%(low,high), ''),
 "warp1":    ("normalwarp(%s, %s, 1)"%(low,high), ''),
 "lowonly":  (low, ''),
}
for name,(expr,opt) in variants.items():
    expr=expr.replace('"','\\"')
    open("sdflod_%s.pbrt"%name,"w").write('''# SDF acceleration nodes (Hubert-Brierre et al. 2025): %s
LookAt 0 -5 1.6  0 0 0.0  0 0 1
Camera "perspective" "float fov" 30
Sampler "independent" "integer pixelsamples" 16 "integer seed" 4
Integrator "volpath" "integer maxdepth" 6
Film "rgb" "integer xresolution" 320 "integer yresolution" 240 "string filename" "sdflod_%s.exr"
WorldBegin
LightSource "distant" "point3 from" [-4 -2 5] "point3 to" [0 0 0] "rgb L" [1.4 1.4 1.4]
LightSource "infinite" "rgb L" [0.08 0.09 0.12]
AttributeBegin
Material "diffuse" "rgb reflectance" [0.3 0.3 0.3]
Shape "trianglemesh" "point3 P" [-20 -20 -1.2  20 -20 -1.2  20 20 -1.2  -20 20 -1.2] "integer indices" [0 1 2 0 2 3]
AttributeEnd
AttributeBegin
Material "diffuse" "rgb reflectance" [0.4 0.7 0.9]
Shape "sdf" "string sdf" "%s" "point3 pmin" [-1.4 -1.4 -1.4] "point3 pmax" [1.4 1.4 1.4] %s
AttributeEnd
'''%(name,name,expr,opt))
