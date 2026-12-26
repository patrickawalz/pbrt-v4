# LED spectra

LEDs are named spectra for every light (`lampspectra.cs`), as the discharge lamps are (`docs/lamps.md`): `"spectrum L" "led-white-4000"` on an area, point, spot, distant or goniometric light (IES luminaires too), with `power` in lumens or watts. The film takes half of its wavelengths from the bands of the LED, so the narrow colour LEDs are not a speckle (unbiased importance sampling).

| Name | Spectrum |
|---|---|
| `led-white-6500`, `-5000`, `-4000`, `-3000`, `-2700` | phosphor-converted white: a 450 nm pump (20 nm wide), the yellow YAG:Ce phosphor (560 nm, 106 nm wide) and, for 4000 K and warmer, a red nitride phosphor (630 nm, 85 nm wide); the shares are set so that the colour temperature is the one named |
| `led-rgb-white` | three chips (460, 525, 625 nm, 25, 35, 20 nm wide) mixed to the white point of D65 |
| `led-violet-405`, `-blue-450`, `-blue-470`, `-cyan-505`, `-green-525`, `-lime-565`, `-amber-595`, `-red-630`, `-deepred-660` | one band, full width 15 to 35 nm as is usual for each colour |
| `led:525:35` | any LED: a peak wavelength and a full width at half maximum, in nm |

Each band is a Gaussian. A real LED band is a little skewed (a longer tail on the red side) and its peak moves with the temperature of the chip; the phosphor shares of a real white LED differ between makers, with the colour rendering index to match. The white LEDs have the colour temperature of their names (tested to 60 K, the error of the fit of the CIE curves that set the shares); the colour LEDs have the peak and width in their names (tested). Not modelled: the drift of an LED with temperature and current, and the angular emission of the package (use an IES file for that).
