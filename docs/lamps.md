# Discharge lamps

Two ways to use a lamp, both from `src/pbrt/lampspectra.cs`.

**As the spectrum of any light** (area, point, spot, distant, goniometric and IES luminaires): `"spectrum L" "lamp-hps"`, with `power` in lumens or watts and efficacy as for the other lights. The film takes half of its wavelengths from the lines and bands of the lamp (importance sampling, unbiased), so the narrow sodium lines are not a speckle.

**As the gas of a glow discharge tube**: `"string gas" "fluorescent" "string lamp" "2700"`, the tube of the glow discharge medium with the spectrum of the lamp. The luminous efficacy that sets the power of the tube now integrates the width of each line or band (before it took the centre of each line).

| Spectrum | Gas name | Option `lamp` | Colour temperature |
|---|---|---|---|
| `lamp-lps` | `lowpressuresodium` | | the D lines, 589.0 and 589.6 nm |
| `lamp-hps` | `highpressuresodium` | | 2080 K, dip at 589 nm |
| `lamp-hpm`, `lamp-hpm-deluxe` | `highpressuremercury` | `deluxe` | 6100 K, 3950 K |
| `lamp-fluorescent-2700` ... `-6500` | `fluorescent` | `2700`, `4000`, `5000`, `6500` | as named |
| `lamp-mh-nasc`, `-dytl`, `-tlin` | `metalhalide` | `nasc`, `dytl`, `tlin` | 3900, 5200, 5500 K |

## What the spectra are

Each is a sum of Gaussians: the lines and bands of the elements and phosphors at their wavelengths, with the width of their pressure broadening. The centres are the lines of NIST and the published bands of the phosphors (BAM blue 450 nm, LaPO4:Ce,Tb green 543.5 nm, Y2O3:Eu red 611 nm). The widths of the broadened lines and the shares of the continua are a fit of the usual shape of each lamp type, set so that the colour temperature is the one in the table: they are not the measurement of one lamp, and real lamps of one type differ by more than the fit does.

Checked in `lampspectra_test.cs`: the colour temperatures; the fluorescent tube of 4000 K against the CIE illuminant F11 (distance 0.0007 in xy), 5000 K against F10 (0.007) and 2700 K against F12 (0.024: F12 is 3000 K); the low pressure sodium efficacy (522 lm/W); the self-reversal dip of high pressure sodium; the tristimulus values of the sampled wavelengths against the integral (no bias).

Not modelled: the fluorescent tube as a volume emitter is not the tube as a lamp (the phosphor shines from the wall: use an area light on a cylinder with the spectrum); a high pressure arc is brighter in its middle than a uniform tube; the warm up and the flicker.
