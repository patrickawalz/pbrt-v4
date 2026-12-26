# Heat-tempered and anodised metal

`Material "oxidized"` is a metal with a thin film of its own oxide on it. The colours of tempered steel (straw, brown, purple, blue) and of anodised titanium and niobium
are interference colours of that film, so the material is the `thinfilm` material (one layer over a conductor) with the optical constants of the metal and the oxide, and a
map from the temperature or the voltage to the thickness of the film.

    Material "oxidized" "string metal" "steel" "float temperature" 300 "float roughness" 0.05
    Material "oxidized" "string metal" "titanium" "float voltage" 22

| parameter | default | meaning |
|---|---|---|
| metal | steel | `steel` (or `iron`), `titanium`, `niobium`: the substrate (n and k from the tabulated spectra) |
| oxide | magnetite | `magnetite` or `hematite`, steel only; titanium has TiO2 and niobium Nb2O5 |
| thickness | 30 nm (steel), 40 nm | thickness of the film in nm, a float texture |
| temperature | | degrees C, a float texture, steel only: thickness from the growth law below |
| time | 3600 | seconds at the temperature |
| thickness230, activation | 20 nm, 3770 K | the constants of the growth law |
| voltage | | anodising voltage, a float texture, titanium and niobium |
| nmpervolt | 2 (titanium), 2.5 (niobium) | thickness per volt |
| roughness, uroughness, vroughness, remaproughness, distribution, gamma, displacement | as `thinfilm` | the conductor surface |

Growth law for steel: `d = d230 sqrt(t / 1 h) exp(E (1/503.15 K - 1/T))`, 20 nm after an hour at 230 C. A temperature texture such as a `bilerp` gives a heat gradient along
a blade, and the colour follows the thickness through the optical constants, nothing is painted.

Data: n and k of Fe (Johnson), Fe3O4 (Querry), Fe2O3 (Querry), Ti (Johnson), TiO2 (Siefke), Nb (Weaver), Nb2O5 (Franta) and Cu (Johnson), from the public domain
refractiveindex.info database, resampled to 20 nm steps between 360 and 840 nm (`oxidized_data.cs`).

What is calibrated and what is not: the colours follow from the optical constants and the thickness. The growth constants (`thickness230`, `activation`) and `nmpervolt` are
empirical values picked so that steel passes through straw, brown, purple, blue between 200 and 300 C and titanium shows purple at about 22 V; real parts depend on the alloy, the
time and the atmosphere. Copper and silver tarnish and patina are not in the material: the data for Cu2O (visible range) and Ag2S were not available. A patina can be had at scene level with a `mix` of this material and a
dielectric with a texture.

Tests (`oxidized_test.cs`): the growth law (monotonic in time and temperature, 20 nm at 230 C for one hour); the materials are made; the film colours follow the thickness (the sequence of the temper colours).

Scenes (`scenes/oxidized`): `oxidized_temper` (200 to 330 C), `oxidized_gradient` (a bar heated from 340 to 200 C along its length), `oxidized_anodised` (titanium and niobium rows at 10 to 34 V).
