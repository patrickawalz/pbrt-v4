# Writes the ATLA S001 / TM-33 versions of the sample luminaires: ies/downlight.atla.xml (the IntData h= v= form of the draft and of TM-33-18)
# and ies/washer.atla.json (the JSON form, arrays h, v and IntDataSymm), from the tables of ies/downlight.ies and ies/washer.ies.
# The images of lights_atla_downlight and lights_atla_washer are those of lights_ies_downlight and lights_ies_washer.
import json

def read_ies(name):
    lines = open(name).read().split("\n")
    start = [i for i, l in enumerate(lines) if l.upper().startswith("TILT=")][0] + 1
    nums = " ".join(lines[start:]).split()
    n_v, n_h = int(nums[3]), int(nums[4])
    p = 10 + 3
    v = [float(x) for x in nums[p:p + n_v]]; p += n_v
    h = [float(x) for x in nums[p:p + n_h]]; p += n_h
    table = [[float(x) for x in nums[p + i * n_v:p + (i + 1) * n_v]] for i in range(n_h)]
    return h, v, table

h, v, t = read_ies("ies/downlight.ies")
out = ['<?xml version="1.1"?>', '<ATLA_S001_A>', '  <Version>1.0</Version>',
       '  <Header><Manufacturer>Magi samples</Manufacturer><Description>narrow downlight, cosine to the 40th power</Description></Header>',
       '  <Luminaire><NumEmitter>1</NumEmitter></Luminaire>',
       '  <Equipment><Gonioradiometer><Type>IES_C</Type></Gonioradiometer></Equipment>',
       '  <Emitter>', '    <Quantity>1</Quantity>', '    <InputWattage>50</InputWattage>',
       '    <LuminousData>', '      <LuminousIntensity>', '        <AbsolutePhotometry>true</AbsolutePhotometry>', '        <Symm>Symm_Full</Symm>',
       '        <NumberHorz>%d</NumberHorz>' % len(h), '        <NumberVert>%d</NumberVert>' % len(v)]
for i, a in enumerate(h):
    for j, b in enumerate(v):
        out.append('        <IntData h="%g" v="%g">%g</IntData>' % (a, b, t[i][j]))
out += ['      </LuminousIntensity>', '    </LuminousData>', '  </Emitter>', '</ATLA_S001_A>']
open("ies/downlight.atla.xml", "w").write("\n".join(out) + "\n")

h, v, t = read_ies("ies/washer.ies")
doc = {"FileType": "ATLA_S001_A", "Version": 1.0,
       "Header": {"Manufacturer": "Magi samples", "Description": "asymmetric wall washer"},
       "Equipment": {"Gonioradiometer": {"Type": "IES_C"}},
       "Emitter": [{"Quantity": 1, "InputWattage": 50,
                    "LuminousData": {"LuminousIntensity": {"AbsolutePhotometry": True, "Symm": "Symm_Bi_0", "NumberHorz": len(h), "NumberVert": len(v),
                                                           "h": h, "v": v, "IntDataSymm": [x for row in t for x in row]}}}]}
json.dump(doc, open("ies/washer.atla.json", "w"), indent=1)
