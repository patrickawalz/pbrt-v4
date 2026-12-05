from gen import *

# 1. Green-tinted glass sphere (attenuation inside) and a gold conductor box
write("cornell_glass_conductor",
 "Cornell box: a glass sphere with volumetric attenuation (it absorbs red and blue, so thick glass is green) and a gold conductor box.\nmlt with the volpath path estimator; light groups: ceiling, lamp.",
 room() + "\n" + lights() + '''
MakeNamedMedium "tint" "string type" "homogeneous" "rgb sigma_a" [4 0.5 3] "rgb sigma_s" [0.01 0.01 0.01] "float scale" 1
AttributeBegin
  MediumInterface "tint" ""
  Material "dielectric" "float eta" 1.5
  Translate 0.42 -0.15 0.45
  Shape "sphere" "float radius" 0.45
AttributeEnd
''' + cube('Material "conductor" "spectrum eta" "metal-Au-eta" "spectrum k" "metal-Au-k" "float roughness" 0.03',
           "  Translate -0.42 0.3 0.55\n  Rotate 24 0 0 1\n  Scale 0.55 0.55 1.1"))

# 2. A Cornell box filling with water
write("cornell_water",
 "Cornell box filled with water to z = 1.1: the water surface and the front are dielectric (eta 1.33) interfaces to a medium that\nabsorbs red most and scatters a little; a gold sphere and a coated box lie on the floor, a lamp (group \"lamp\") is under the water,\nand the ceiling light (group \"ceiling\") reaches the floor only through the surface, as caustics, which is what mlt is for.",
 room(floor='Material "diffuse" "rgb reflectance" [0.6 0.6 0.55]') + "\n" + lights(extra=False) + '''
MakeNamedMedium "water" "string type" "homogeneous" "rgb sigma_a" [0.45 0.07 0.03] "rgb sigma_s" [0.02 0.025 0.03] "float scale" 1
AttributeBegin
  MediumInterface "water" ""
  Material "dielectric" "float eta" 1.33
  ''' + quad([(-1, -1, 1.1), (1, -1, 1.1), (1, 1, 1.1), (-1, 1, 1.1)], (0, 0, 1), False) + '''
  ''' + quad([(-1, -1, 0), (1, -1, 0), (1, -1, 1.1), (-1, -1, 1.1)], (0, -1, 0), False) + '''
AttributeEnd
AttributeBegin
  AreaLightSource "diffuse" "rgb L" [10 22 40] "string layer" "lamp"
  Translate 0.7 0.5 0.35
  Shape "sphere" "float radius" 0.08
AttributeEnd
AttributeBegin
  Material "conductor" "spectrum eta" "metal-Au-eta" "spectrum k" "metal-Au-k" "float roughness" 0.05
  Translate 0.35 -0.2 0.3
  Shape "sphere" "float radius" 0.3
AttributeEnd
''' + cube('Material "coateddiffuse" "rgb reflectance" [0.7 0.2 0.15] "float roughness" 0.02', "  Translate -0.45 0.15 0.3\n  Rotate -22 0 0 1\n  Scale 0.5 0.5 0.6"))

# 3. Materials
mats = [("Material \"conductor\" \"spectrum eta\" \"metal-Au-eta\" \"spectrum k\" \"metal-Au-k\" \"float roughness\" 0.05", -0.55, 0.45),
        ("Material \"dielectric\" \"float eta\" 1.5", 0.0, 0.45),
        ("Material \"coateddiffuse\" \"rgb reflectance\" [0.1 0.3 0.75] \"float roughness\" 0.03 \"float thickness\" 0.01", 0.55, 0.45),
        ("Material \"diffusetransmission\" \"rgb reflectance\" [0.55 0.5 0.3] \"rgb transmittance\" [0.35 0.3 0.15]", -0.3, -0.25),
        ("Material \"coatedconductor\" \"float interface.roughness\" 0.01 \"float conductor.roughness\" 0.15 \"spectrum conductor.eta\" \"metal-Cu-eta\" \"spectrum conductor.k\" \"metal-Cu-k\"", 0.3, -0.25)]
body = room() + "\n" + lights()
for m, x, y in mats:
    body += "\nAttributeBegin\n  %s\n  Translate %g %g 0.26\n  Shape \"sphere\" \"float radius\" 0.26\nAttributeEnd" % (m, x, y)
write("cornell_materials",
 "Cornell box with five materials: gold, glass, blue coated paint (back row), wax (diffuse transmission) and a coated copper conductor (front row).\nmlt with the volpath path estimator; light groups: ceiling, lamp.", body)

# 4. Textures
tex = '''Texture "checks" "spectrum" "checkerboard" "float uscale" 10 "float vscale" 10 "rgb tex1" [0.8 0.8 0.8] "rgb tex2" [0.1 0.1 0.1]
Texture "mottle" "float" "fbm" "integer octaves" 6 "float roughness" 0.55
Texture "veins" "spectrum" "marble" "integer octaves" 7 "float roughness" 0.6 "float scale" 2.5 "float variation" 0.35
Texture "rust" "spectrum" "mix" "rgb tex1" [0.35 0.12 0.05] "rgb tex2" [0.7 0.45 0.2] "texture amount" "mottle"
Texture "floor" "spectrum" "mix" "rgb tex1" [0.35 0.3 0.25] "rgb tex2" [0.75 0.7 0.6] "texture amount" "mottle"
Texture "bump" "float" "scale" "texture tex" "mottle" "float scale" 0.12
'''
body = tex + room(left='Material "diffuse" "texture reflectance" "checks"', back='Material "diffuse" "texture reflectance" "veins"',
                  floor='Material "diffuse" "texture reflectance" "floor"') + "\n" + lights() + '''
AttributeBegin
  Material "coateddiffuse" "texture reflectance" "veins" "float roughness" 0.02
  Translate -0.4 0.1 0.35
  Shape "sphere" "float radius" 0.35
AttributeEnd
AttributeBegin
  Material "conductor" "texture reflectance" "rust" "float roughness" 0.3
  Translate 0.45 -0.25 0.28
  Shape "sphere" "float radius" 0.28
AttributeEnd
''' + cube('Material "diffuse" "texture reflectance" "checks" "texture displacement" "bump"', "  Translate 0.5 0.5 0.3\n  Rotate 35 0 0 1\n  Scale 0.5 0.5 0.6")
write("cornell_textures",
 "Cornell box with textures: a checkerboard left wall, a marble back wall, an fbm-mixed floor, a marble coated sphere, a conductor\nwhose reflectance is a rust mix, and a checkerboard box with a bump. uv and material_id AOVs show the mapping.\nmlt with the volpath path estimator; light groups: ceiling, lamp.", body)

# 5. Fog with light shafts
write("cornell_fog",
 "Cornell box in a fog (a homogeneous medium everywhere, the camera in it): the ceiling light makes a shaft; a gold box and a coated sphere.\nmlt with the volpath path estimator; light groups: ceiling, lamp.",
 room() + "\n" + lights(ceiling=(40, 32, 22)) + '''
AttributeBegin
  Material "coateddiffuse" "rgb reflectance" [0.7 0.25 0.2] "float roughness" 0.04
  Translate 0.4 -0.2 0.35
  Shape "sphere" "float radius" 0.35
AttributeEnd
''' + cube('Material "conductor" "spectrum eta" "metal-Au-eta" "spectrum k" "metal-Au-k" "float roughness" 0.05', "  Translate -0.4 0.3 0.45\n  Rotate 20 0 0 1\n  Scale 0.5 0.5 0.9"),
 pre='MakeNamedMedium "fog" "string type" "homogeneous" "rgb sigma_a" [0.01 0.01 0.01] "rgb sigma_s" [0.3 0.3 0.3] "float scale" 1\n', medium="fog")
