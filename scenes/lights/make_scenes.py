# Writes the scenes of this folder: the physical units of the lights (power in watts times efficacy, normalizebycolor, temperature) and
# the IES luminaires, each with its control. One room (floor, back wall and two side walls), lit by the light under test.
ROOM = '''Scale -1 1 1
LookAt 0 -6.2 1.7  0 0 1.1  0 0 1
Camera "perspective" "float fov" 42
Integrator "volpath" "integer maxdepth" 4
Sampler "independent" "integer pixelsamples" 96
Film "rgb" "integer xresolution" 480 "integer yresolution" 360 "float iso" 8 "string filename" "%(name)s.exr"
WorldBegin
AttributeBegin
  Material "diffuse" "rgb reflectance" [0.72 0.72 0.70]
  Shape "trianglemesh" "integer indices" [0 1 2 0 2 3] "point3 P" [-3 -3 0 3 -3 0 3 3 0 -3 3 0] "normal N" [0 0 1 0 0 1 0 0 1 0 0 1]
  Shape "trianglemesh" "integer indices" [0 1 2 0 2 3] "point3 P" [-3 3 0 3 3 0 3 3 3 -3 3 3] "normal N" [0 -1 0 0 -1 0 0 -1 0 0 -1 0]
  Shape "trianglemesh" "integer indices" [0 1 2 0 2 3] "point3 P" [-3 -3 0 -3 3 0 -3 3 3 -3 -3 3] "normal N" [1 0 0 1 0 0 1 0 0 1 0 0]
  Shape "trianglemesh" "integer indices" [0 1 2 0 2 3] "point3 P" [3 3 0 3 -3 0 3 -3 3 3 3 3] "normal N" [-1 0 0 -1 0 0 -1 0 0 -1 0 0]
AttributeEnd
'''
QUAD = '''AttributeBegin
  AreaLightSource "diffuse" "rgb L" [1 0.95 0.85] %(light)s
  Shape "trianglemesh" "integer indices" [0 1 2 0 2 3] "point3 P" [-0.2 -0.2 2.6 -0.2 0.2 2.6 0.2 0.2 2.6 0.2 -0.2 2.6] "normal N" [0 0 -1 0 0 -1 0 0 -1 0 0 -1]
AttributeEnd
'''
scenes = {
  'lights_control_point': ('a point light of 1000 lm (the power without an efficacy is the power in lumens), no IES file',
      'LightSource "point" "point3 from" [0 0 2.6] "float power" 1000'),
  'lights_units_power_efficacy': ('the same 1000 lm as 50 W at an efficacy of 20 lm/W: the image of lights_control_point',
      'LightSource "point" "point3 from" [0 0 2.6] "float power" 50 "float efficacy" 20'),
  'lights_ies_downlight': ('the narrow downlight of ies/downlight.ies (type C), 1000 lm: the candela of the file are scaled so that the luminaire emits the power',
      'LightSource "point" "point3 from" [0 0 2.6] "float power" 50 "float efficacy" 20 "string iesfile" "ies/downlight.ies"'),
  'lights_ies_downlight_absolute': ('the downlight with its own candela (no power): the photometry of the file as it is',
      'LightSource "point" "point3 from" [0 0 2.6] "string iesfile" "ies/downlight.ies"'),
  'lights_ies_washer': ('the asymmetric wall washer of ies/washer.ies (type C, planes 0 to 180), aimed at the back wall, 1000 lm',
      'LightSource "point" "point3 from" [0 -1 2.6] "point3 to" [0 2 0.9] "float power" 1000 "string iesfile" "ies/washer.ies"'),
  'lights_ldt_downlight': ('the downlight of ies/downlight.ldt, the EULUMDAT file of the same luminaire as ies/downlight.ies: the image of lights_ies_downlight',
      'LightSource "point" "point3 from" [0 0 2.6] "float power" 50 "float efficacy" 20 "string iesfile" "ies/downlight.ldt"'),
  'lights_atla_downlight': ('the downlight of ies/downlight.atla.xml, the ATLA S001 / TM-33 file (XML, IntData h= v=) of the same luminaire as ies/downlight.ies: the image of lights_ies_downlight',
      'LightSource "point" "point3 from" [0 0 2.6] "float power" 50 "float efficacy" 20 "string iesfile" "ies/downlight.atla.xml"'),
  'lights_atla_washer': ('the washer of ies/washer.atla.json, the ATLA S001 / TM-33 file (JSON, arrays h, v, IntDataSymm) of the same luminaire as ies/washer.ies: the image of lights_ies_washer',
      'LightSource "point" "point3 from" [0 -1 2.6] "point3 to" [0 2 0.9] "float power" 1000 "string iesfile" "ies/washer.atla.json"'),
  'lights_ldt_washer': ('the washer of ies/washer.ldt (EULUMDAT, symmetry about C0 to C180, decimal commas): the image of lights_ies_washer',
      'LightSource "point" "point3 from" [0 -1 2.6] "point3 to" [0 2 0.9] "float power" 1000 "string iesfile" "ies/washer.ldt"'),
  'lights_ies_flood_b': ('the elliptical flood light of ies/flood.ies (type B, wide sideways), aimed down the room, 1000 lm',
      'LightSource "point" "point3 from" [0 -2.4 2.6] "point3 to" [0 0 0.8] "float power" 1000 "string iesfile" "ies/flood.ies"'),
  'lights_tm25_panel': ('the Lambertian panel of ies/led_panel.TM25RAY (400 x 400 mm, 1000 lm, 100000 rays): the image of lights_area_lambertian',
      'LightSource "rayfile" "point3 from" [0 0 2.6] "string filename" "ies/led_panel.TM25RAY" "integer positionresolution" 4 "integer directionresolution" 24'),
  'lights_tm25_beam': ('the lensed LED of ies/led_beam.TM25RAY (a cos^40 beam, 3 W with a spectral table, the lumens from the table), aimed down; its own flux',
      'LightSource "rayfile" "point3 from" [0 0 2.6] "string filename" "ies/led_beam.TM25RAY" "integer positionresolution" 4 "integer directionresolution" 48'),
  'lights_tm25_beam_1000lm': ('the same lensed LED with a power of 1000 lm: the light of the file with its flux set by the scene',
      'LightSource "rayfile" "point3 from" [0 0 2.6] "string filename" "ies/led_beam.TM25RAY" "float power" 1000 "integer positionresolution" 4 "integer directionresolution" 48'),
  'lights_area_lambertian': ('an area light (a 0.4 m square facing down) of 1000 lm, Lambertian: the control of the next',
      None),
  'lights_area_ies_downlight': ('the same area light with the distribution of ies/downlight.ies: the same flux, the light goes down',
      None),
  'lights_spot_smoothstep': ('a spot light of 1000 lm, the smoothstep falloff of pbrt', 
      'LightSource "spot" "point3 from" [0 0 2.6] "point3 to" [0 0 0] "float coneangle" 40 "float conedeltaangle" 15 "float power" 1000'),
  'lights_spot_power4_compensated': ('the same spot with the fourth power falloff and the compensation of the cosine of SuperLuxCore',
      'LightSource "spot" "point3 from" [0 0 2.6] "point3 to" [0 0 0] "float coneangle" 40 "float conedeltaangle" 15 "float power" 1000 "string falloff" "power4" "bool cosinecompensation" true'),
  'lights_colour_normalized': ('a red point light of 1000 lm with normalizebycolor (the default): the colour is the hue and the flux is 1000 lm',
      'LightSource "point" "point3 from" [0 0 2.6] "rgb I" [1 0.25 0.1] "float power" 1000'),
  'lights_colour_unnormalized': ('the same red light with normalizebycolor false: the colour also scales the flux, as in pbrt',
      'LightSource "point" "point3 from" [0 0 2.6] "rgb I" [1 0.25 0.1] "float power" 1000 "bool normalizebycolor" false'),
  'lights_temperature_2700': ('a point light of 1000 lm that is a blackbody of 2700 K',
      'LightSource "point" "point3 from" [0 0 2.6] "float temperature" 2700 "float power" 1000'),
}
for name, (what, light) in scenes.items():
    s = '# %s\n' % what
    s += ROOM % {'name': name}
    if name == 'lights_area_lambertian':
        s += QUAD % {'light': '"float power" 1000 "bool twosided" false'}
    elif name == 'lights_area_ies_downlight':
        s += QUAD % {'light': '"float power" 1000 "string iesfile" "ies/downlight.ies"'}
    else:
        s += light + '\n'
    open(name + '.pbrt', 'w').write(s)
print(len(scenes), 'scenes')

# The beams: a laser in a faint fog, so that the beam is seen, and where it strikes the wall and the floor.
BEAM_ROOM = ROOM.replace('LookAt', 'MakeNamedMedium "fog" "string type" "homogeneous" "rgb sigma_a" [0.002 0.002 0.002] "rgb sigma_s" [0.2 0.2 0.2]\nMediumInterface "" "fog"\nLookAt', 1) \
                .replace('"float iso" 8', '"float iso" 30').replace('"integer maxdepth" 4', '"integer maxdepth" 6')
FROM_TO = '"point3 from" [-2.4 -2.6 1.8] "point3 to" [1.0 2.0 0.4]'
beams = {
  'lights_laser_efficacy': ('a green laser line (532 nm) of 10 mW at an efficacy of 300 lm/W: 3 lm, the power times the efficacy',
      'LightSource "laser" %s "float power" 0.01 "float efficacy" 300 "float wavelength" 532 "float waist" 0.05 "float divergence" 0.01' % FROM_TO),
  'lights_laser_watts': ('the same beam given as radiant watts (a laser without an efficacy has its power in watts of that wavelength, 0.004977 W is 3 lm at 532 nm): the image of lights_laser_efficacy',
      'LightSource "laser" %s "float power" 0.004977 "float wavelength" 532 "float waist" 0.05 "float divergence" 0.01' % FROM_TO),
  'lights_laser_gain': ('the beam of lights_laser_efficacy with a gain of 0.5: half of the light',
      'LightSource "laser" %s "float power" 0.01 "float efficacy" 300 "float gain" 0.5 "float wavelength" 532 "float waist" 0.05 "float divergence" 0.01' % FROM_TO),
  'lights_laser2_red_normalized': ('a red beam of any spectrum (laser2), 3 lm with normalizebycolor (the default): the colour is the hue and the flux is 3 lm',
      'LightSource "laser2" %s "rgb L" [1 0.2 0.1] "float power" 0.01 "float efficacy" 300 "float waist" 0.05 "float divergence" 0.01' % FROM_TO),
  'lights_laser2_red_unnormalized': ('the same red beam with normalizebycolor false: the colour also scales the flux',
      'LightSource "laser2" %s "rgb L" [1 0.2 0.1] "float power" 0.01 "float efficacy" 300 "bool normalizebycolor" false "float waist" 0.05 "float divergence" 0.01' % FROM_TO),
}
for name, (what, light) in beams.items():
    open(name + '.pbrt', 'w').write('# %s\n' % what + BEAM_ROOM % {'name': name} + light + '\n')
print(len(beams), 'beam scenes')
