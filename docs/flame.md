# Flame medium

`MakeNamedMedium "flame" "string type" "flame" ...` is a flame in two parts.

* **Soot.** A volume fraction `f_v(x)` absorbs with `sigma_a(lambda) = K f_v 550 nm / lambda` and, by Kirchhoff's law, emits `sigma_a B(lambda, T)` with the Planck radiance at the gas temperature `T(x)`. The yellow-orange is the blackbody curve at 1300 to 1500 K seen through the flame's own absorption. Test `ThickFlameRadiatesAsABlackbody` checks the limit.
* **Reaction zone.** A thin shell at the base emits the CH (431 nm) and C2 Swan (474, 516, 564 nm) bands: `j` W m^-3 sr^-1, no temperature.

| Parameter | Default | Meaning |
|---|---|---|
| `string shape` | candle | `candle` (teardrop) or `torch` (tapering) |
| `float height`, `radius` | 0.04, 0.005 | in scene units; the base is the origin and the axis is +y |
| `float metersperunit` | 1 | |
| `float temperature` | 1500 | K, at the soot zone |
| `float sootabsorption` | 400 | 1/m at 550 nm for the largest soot fraction; `sootscale` multiplies it (0.03 gives a blue burner) |
| `float blueemission` | 600 | W m^-3 sr^-1 of the reaction zone |
| `float turbulence`, `turbulencefrequency`, `integer seed` | 0.3, 3, 1 | bends the axis and roughens the surface |
| `point3 p0`, `p1` | from the shape | box of the medium; put a box shape with `Material "interface"` around it |
| `float controlsamples`, `wavelengthfraction`, `bool emission_nee` | 4, 0.3, true | sampling |

The shape and the soot/temperature profiles are procedural stand-ins, not a combustion simulation. For a simulated flame use `uniformgrid` or `nanovdb` with a temperature grid.
