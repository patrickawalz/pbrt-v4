# Generates the Cornell box demo scenes (z is up; the room is x,y in [-1,1], z in [0,2]; the front, y = -1, is open).
HEAD = '''Integrator "mlt" "string pathestimator" "volpath" "bool polarised" true "integer maxdepth" 12 "integer mutationsperpixel" 96
Sampler "independent" "integer pixelsamples" 96
Film "rgb" "integer xresolution" 640 "integer yresolution" 640 "string filename" "%s.exr"
  "string aovs" ["depth" "normal" "albedo" "material_id" "uv" "lux:direct_diffuse" "lux:direct_glossy" "lux:indirect_diffuse" "lux:indirect_glossy" "lpe:all=C.*L"]
'''
def quad(points, normal, uv=True):
    P = " ".join("%g %g %g" % p for p in points)
    N = " ".join("%g %g %g" % normal for _ in points)
    s = 'Shape "trianglemesh" "integer indices" [0 1 2 0 2 3] "point3 P" [%s] "normal N" [%s]' % (P, N)
    if uv:
        s += ' "point2 uv" [0 0 1 0 1 1 0 1]'
    return s
def room(left="red", right="green", back="white", floor="white", ceiling="white", front=None):
    out = []
    mats = {"red": [0.63, 0.065, 0.05], "green": [0.14, 0.45, 0.091], "white": [0.73, 0.73, 0.73]}
    def wall(m, points, normal):
        if m in mats:
            mat = 'Material "diffuse" "rgb reflectance" [%g %g %g]' % tuple(mats[m])
        else:
            mat = m
        return "AttributeBegin\n  %s\n  %s\nAttributeEnd" % (mat, quad(points, normal))
    out.append(wall(floor, [(-1, -1, 0), (1, -1, 0), (1, 1, 0), (-1, 1, 0)], (0, 0, 1)))
    out.append(wall(ceiling, [(-1, -1, 2), (-1, 1, 2), (1, 1, 2), (1, -1, 2)], (0, 0, -1)))
    out.append(wall(back, [(-1, 1, 0), (1, 1, 0), (1, 1, 2), (-1, 1, 2)], (0, -1, 0)))
    out.append(wall(left, [(-1, -1, 0), (-1, 1, 0), (-1, 1, 2), (-1, -1, 2)], (1, 0, 0)))
    out.append(wall(right, [(1, 1, 0), (1, -1, 0), (1, -1, 2), (1, 1, 2)], (-1, 0, 0)))
    return "\n".join(out)
def lights(extra=True, ceiling=(18, 15, 10)):
    s = '''# Light groups: the ceiling panel ("ceiling") and, if there is one, a small lamp ("lamp")
AttributeBegin
  AreaLightSource "diffuse" "rgb L" [%g %g %g] "string layer" "ceiling"
  %s
AttributeEnd
''' % (ceiling + (quad([(-0.3, -0.3, 1.995), (-0.3, 0.3, 1.995), (0.3, 0.3, 1.995), (0.3, -0.3, 1.995)], (0, 0, -1), False),))
    if extra:
        s += '''AttributeBegin
  AreaLightSource "diffuse" "rgb L" [6 12 34] "string layer" "lamp"
  Translate -0.75 0.55 0.25
  Shape "sphere" "float radius" 0.07
AttributeEnd
'''
    return s
def camera(medium=None):
    s = "Scale -1 1 1\nLookAt 0 -4.6 1  0 0 1  0 0 1\n"
    if medium:
        s += 'MediumInterface "" "%s"\n' % medium
    s += 'Camera "perspective" "float fov" 25\n'
    return s
def cube(material, transform):
    # A unit cube centred on the origin of its own frame, with outward normals; transform is the lines before the shape
    faces = [((0, 0, 1), [(-.5, -.5, .5), (.5, -.5, .5), (.5, .5, .5), (-.5, .5, .5)]),
             ((0, 0, -1), [(-.5, -.5, -.5), (-.5, .5, -.5), (.5, .5, -.5), (.5, -.5, -.5)]),
             ((0, -1, 0), [(-.5, -.5, -.5), (.5, -.5, -.5), (.5, -.5, .5), (-.5, -.5, .5)]),
             ((0, 1, 0), [(.5, .5, -.5), (-.5, .5, -.5), (-.5, .5, .5), (.5, .5, .5)]),
             ((-1, 0, 0), [(-.5, .5, -.5), (-.5, -.5, -.5), (-.5, -.5, .5), (-.5, .5, .5)]),
             ((1, 0, 0), [(.5, -.5, -.5), (.5, .5, -.5), (.5, .5, .5), (.5, -.5, .5)])]
    P = []; N = []; I = []; U = []
    for k, (n, pts) in enumerate(faces):
        for p in pts:
            P += list(p); N += list(n)
        I += [4 * k, 4 * k + 1, 4 * k + 2, 4 * k, 4 * k + 2, 4 * k + 3]
        U += [0, 0, 1, 0, 1, 1, 0, 1]
    j = lambda a: " ".join("%g" % x for x in a)
    return ("AttributeBegin\n  %s\n%s  Shape \"trianglemesh\" \"integer indices\" [%s] \"point3 P\" [%s] \"normal N\" [%s] \"point2 uv\" [%s]\nAttributeEnd" %
            (material, transform, " ".join(str(i) for i in I), j(P), j(N), j(U)))
def write(name, comment, body, pre="", medium=None):
    text = "# " + comment.replace("\n", "\n# ") + "\n" + pre + camera(medium) + HEAD % name + "WorldBegin\n" + body + "\n"
    open(name + ".pbrt", "w").write(text)
