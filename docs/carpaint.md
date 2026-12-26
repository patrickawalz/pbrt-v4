# Car paint presets

The `pearlescent` material (Guillen et al. 2020: platelets under a smooth container) already is a car paint: the container is the clear coat, the platelets are the flakes and the Lambertian
base is the base coat. `"string preset"` adds the flake kinds of metallic and pearl paints as defaults of the parameters; every parameter can still be given and overrides the preset.

    Material "pearlescent" "string preset" "mica-gold"
    Material "pearlescent" "string preset" "xirallic-copper" "float kappa" 2 "rgb reflectance" [ 0.02 0.01 0.01 ]

| preset | flake | coating (TiO2 n 2.6) | substrate | spread | kappa | roughness |
|---|---|---|---|---|---|---|
| mica-silver | mica n 1.58, 400 nm | 50 nm | | 60 nm | 3 | 0.12 |
| mica-gold, mica-red, mica-blue, mica-green | mica n 1.58, 400 nm | 90, 115, 135, 155 nm | | 60 nm | 3 | 0.12 |
| xirallic-silver, xirallic-copper, xirallic-blue | Al2O3 n 1.76, 250 nm | 45, 105, 135 nm | | 8 nm | 1.5 | 0.06 |
| silica-green | SiO2 n 1.46, 450 nm | 150 nm | | 20 nm | 2.5 | 0.08 |

All presets use a clear coat of index 1.5 and a nearly black base coat (albedo 0.03). The coating thicknesses are the known sequence of the TiO2-on-mica pearl pigments (silver, yellow, gold, red, violet and blue, green
with the thickness), and the colours of the presets follow from the thin film optics, nothing is painted. The kinds that are not here: metal flakes (aluminium flakes in a silver metallic need a metal platelet, which the platelet model of the container does not have) and
multilayer flakes with a metal mirror (ChromaFlair): the platelet is coating, substrate, coating.

Tests (`carpaint_test.cs`): gold, blue, green and red flakes lose and keep the wavelengths that their coating thickness gives; silver is nearly flat; a narrow spread of the substrate thickness keeps more of the fringes than the wide spread (the Xirallic against the mica flake); all presets exist.

Scenes (`scenes/carpaint`): one sphere per variant, the same camera, lights and settings: `carpaint_control` (clear coat over the base coat, no flakes), `carpaint_mica_silver`, `carpaint_mica_gold`, `carpaint_mica_red`, `carpaint_mica_blue`, `carpaint_xirallic_copper`, `carpaint_silica_green`.
