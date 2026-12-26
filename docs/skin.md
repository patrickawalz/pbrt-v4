# Layered skin

`Material "skin"` is skin built from its chromophores: a thin film of sebum, a stratum corneum and epidermis that absorb with melanin, a dermis that absorbs with the haemoglobin of its blood, and a diffuse base (fat, bone).
The layers are those of the `layered` material (`layerstack.cs`): one random walk through all the interfaces and media, with the polarisation of every event. `skin.cs` computes the absorption spectra from the amounts of melanin and blood.

    Material "skin" "float melanin" 0.03 "float blood" 0.03 "float oxygenation" 0.7 "float oiliness" 0.5

| parameter | default | meaning |
|---|---|---|
| melanin | 0.03 | melanosome volume fraction of the epidermis (0.01-0.03 light, 0.11-0.16 tanned, 0.18-0.43 dark) |
| blood | 0.03 | blood volume fraction of the dermis (0.002-0.07) |
| oxygenation | 0.7 | share of the haemoglobin that carries oxygen: 1 arterial, 0.6-0.7 skin, 0 deoxygenated |
| hemoglobin | 150 | g/L in the blood |
| epidermis, dermis | 0.1, 4 | thickness in mm |
| scattering | 3.2 | reduced scattering coefficient of both layers, 1/mm (isotropic) |
| oiliness | 0 | 0 dry; above 0 a film of sebum (n 1.46, 0.01 mm) whose roughness goes from the skin's to `oilroughness` as it rises to 1 |
| roughness, oilroughness | 0.35, 0.12 | alpha of the surface of the stratum corneum, and of the film at oiliness 1 |
| base | 0.5 | albedo of the base under the dermis |
| skineta | 1.4 | index of the stratum corneum and the epidermis (dermis 1.39) |
| maxdepth, nsamples | 256, 1 | as `layered` |

Absorption (1/cm, wavelength in nm): melanin 6.6e11 l^-3.33; baseline 0.244 + 85.3 exp(-(l - 154)/66.2) (skin without blood and melanin; Jacques 2013, Skin Optics, OMLC); whole blood
2.303 c/64500 (S eps_HbO2 + (1 - S) eps_Hb) with c the haemoglobin concentration in g/L and eps from Prahl's tables (omlc.org/spectra/hemoglobin, 4 nm steps over the Soret peak and the Q bands).
Epidermis: fm melanin + (1 - fm) baseline; dermis: B blood + (1 - B) baseline. The oxygenation changes the colour through the 542/577 nm bands of oxyhaemoglobin and the single 556 nm band of deoxyhaemoglobin,
and through the red edge (deoxygenated blood absorbs ten times more at 660 nm: bluer, darker skin).

What is left out: the scattering is the same at every wavelength (the coefficient of a layer is one number in the walk; real dermis scatters about 1.6 times more at 450 nm than at 650 nm), no pores or hair, no vessel structure,
no fat layer of a thickness (the diffuse base), no separate water or lipid bands (the baseline holds them). The constants are for Caucasian skin from the tables above; the colours are what the optical constants give, nothing is tinted.

Tests (`skin_test.cs`): the bands and peaks of the two haemoglobins, blood at 577 and 650 nm (290 and 2 1/cm), melanin's power law, more oxygen absorbs less in the red.

Scenes (`scenes/skin`): a sphere of skin, the same camera and lights: `skin_default` (the control), `skin_oxy_97` and `skin_oxy_35` (arterial and poorly oxygenated), `skin_mel_12` and `skin_mel_35` (tanned and dark), `skin_oily`.
