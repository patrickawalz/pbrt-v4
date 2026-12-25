# Photometric files for the lights of Magi

Real luminaires and test files, to use as `"string iesfile" "ies/library/<name>"` on a `point`, `goniometric` or `diffuse` area light (IES LM-63 and EULUMDAT
are told apart by their content). They are here so there is something real to point a light at, and to test the readers against: every file loads, and the table
below has the flux that Magi integrates from each profile (the lamp flux times the output ratio of the file; a few demo files are not physical ones, such as
the three wiki_* files, whose candela hold more flux than their lamps, and tilt_test_synthetic.ies, whose tilt table changes its lamp flux). The six
eulumdat_symmetry_test files are one tiny luminaire in each combination of the EULUMDAT type and symmetry (candela of 0.001, for the tests of the reader).
With a "float power" on the light the luminaire is scaled to emit exactly that flux whatever the file says.

Where they come from: the test data of the eulumdat-rs project (https://github.com/holg/eulumdat-rs, files of lighting manufacturers and of their own
generator). The terms of each file were not checked: treat them as test data until that is done.

| file | format | lamps x lm | flux of the profile (lm) | peak (cd) | planes x vertical angles |
|---|---|---|---|---|---|
| absolute_led.ies | LM-63-2002 type TypeC | lamps 1 x -1 lm | 5174.14 | 3500 | 37 x 19 |
| acrux_452lm.ldt | EULUMDAT type TypeC | lamps 1 x 452.85 lm | 453.94 | 203.66 | 36 x 19 |
| biolux_downlight_150.ldt | EULUMDAT type TypeC | lamps 1 x 2000 lm | 1999.92 | 2338 | 7 x 91 |
| demo_two_lamp_sets.ldt | EULUMDAT type TypeC | lamps 2 x 9744 lm | 15115.5 | 5261.76 | 144 x 44 |
| eulumdat_symmetry_test_0-0-0.ldt | EULUMDAT type TypeC | lamps 1 x 1 lm | 0.00628319 | 0.001 | 24 x 19 |
| eulumdat_symmetry_test_0-2-1.ldt | EULUMDAT type TypeC | lamps 1 x 1 lm | 0.0125664 | 0.001 | 13 x 37 |
| eulumdat_symmetry_test_0-3-2.ldt | EULUMDAT type TypeC | lamps 1 x 1 lm | 0.00628319 | 0.001 | 24 x 19 |
| eulumdat_symmetry_test_1-2-2.ldt | EULUMDAT type TypeC | lamps 1 x 1 lm | 0.00628319 | 0.001 | 13 x 19 |
| eulumdat_symmetry_test_1-3-0.ldt | EULUMDAT type TypeC | lamps 1 x 1 lm | 0.00628319 | 0.001 | 24 x 19 |
| eulumdat_symmetry_test_1-4-1.ldt | EULUMDAT type TypeC | lamps 1 x 1 lm | 0.0125664 | 0.001 | 7 x 37 |
| floodlight_1200w_sym_10.ldt | EULUMDAT type TypeC | lamps 1 x 155000 lm | 154950 | 2.24161E+06 | 16 x 91 |
| floodlight_12w_3000k_54deg.ies | LM-63-2002 type TypeC | lamps 1 x 1000 lm | 1051.71 | 3115.99 | 9 x 181 |
| floodlight_900w_asym_50x110.ldt | EULUMDAT type TypeC | lamps 1 x 123000 lm | 122788 | 68948.9 | 8 x 19 |
| floodlight_900w_sym_60.ldt | EULUMDAT type TypeC | lamps 1 x 120000 lm | 119863 | 117750 | 16 x 37 |
| floor_uplight.ldt | EULUMDAT type TypeC | lamps 1 x 20000 lm | 14532.7 | 8120 | 24 x 47 |
| fluorescent_luminaire.ldt | EULUMDAT type TypeC | lamps 2 x 4050 lm | 3262.74 | 1101.6 | 7 x 19 |
| indoor_60w_120deg_5300lm_5000k.ies | LM-63-2002 type TypeC | lamps 1 x -1 lm | 5300.83 | 1917.09 | 1 x 361 |
| interlab_ipt_fotometria_1.ies | LM-63-1995 type TypeC | lamps 1 x -1 lm | 5608.22 | 6844.25 | 361 x 263 |
| italo_1_5p5_s05.ies | LM-63-2002 type TypeC | lamps 1 x -1 lm | 10579.9 | 5613.79 | 73 x 181 |
| maxwell_8_t4_luxeon_5050_cie.ies | LM-63-1995 type TypeC | lamps 1 x 1000 lm | 999.927 | 424.691 | 73 x 91 |
| maxwell_8_t4_luxeon_5050_iesna.ies | LM-63-1995 type TypeC | lamps 1 x 1000 lm | 999.927 | 424.691 | 73 x 91 |
| outdoor_roadway_60w_4000k.ies | LM-63-1995 type TypeC | lamps 1 x 9155.7 lm | 9155.37 | 5891.81 | 73 x 361 |
| projector.ldt | EULUMDAT type TypeC | lamps 1 x 6500 lm | 5157.98 | 5401.5 | 37 x 55 |
| road_luminaire.ldt | EULUMDAT type TypeC | lamps 1 x 33200 lm | 31359.2 | 17728.8 | 52 x 25 |
| tilt_test_synthetic.ies | LM-63-2002 type TypeC | lamps 1 x 1000 lm | 3226.85 | 1000 | 1 x 5 |
| wiki_batwing.ldt | EULUMDAT type TypeC | lamps 1 x 4000 lm | 11664.4 | 3120 | 1 x 19 |
| wiki_flood.ldt | EULUMDAT type TypeC | lamps 1 x 3000 lm | 4697.69 | 2400 | 1 x 19 |
| wiki_spotlight.ldt | EULUMDAT type TypeC | lamps 1 x 1500 lm | 1150.23 | 1500 | 1 x 19 |
