# Cubic spectra

`src/pbrt/util/cubicspectrum.cs`, tests `cubicspectrum_test.cs`.

* `PiecewiseCubicSpectrum(Float[] l, Float[] v, bool extendEdges)`: the samples at any increasing wavelengths (the cubic counterpart of
  `PiecewiseLinearSpectrum`). `FromInterleaved(samples, normalize)` reads the tables of pbrt.
* `RegularCubicSpectrum(Float lambdaStart, Float step, Float[] v, bool extendEdges)`: the samples at `lambdaStart + i * step`; the piece of
  a wavelength is a division, not a search.

Both are a cubic spline of the **not-a-knot** end condition (the third derivative is continuous at the second and the last but one
knot), solved for the slopes (a tridiagonal system, with the pivoting of LAPACK `dgtsv`). A spline of not-a-knot is exactly the cubic
through the samples of a cubic, for any spacing (tested, including spacings from 1 nm to 100 nm). Fewer than four samples are a parabola,
a line, a constant. Outside of the samples the value is zero, or the end sample if `extendEdges` (so `FromInterleaved` does not add the samples
at the ends that the linear spectrum adds; a spline through them would ring).

A cubic through data can leave their range: `Evaluate` returns the cubic and `MaxValue` is the maximum of the cubic (found from the zeros
of its derivative), not of the samples. The spectra are not clamped.

Measured on the CIE Y table (1 nm) rebuilt from every 5, 10, 20 nm (maximum error): linear 2.2e-3, 7.2e-3, 3.0e-2; cubic 1.5e-4, 1.6e-3, 7.3e-3.

Not done: the spectra are not yet what the scene reader and the named spectra build (they are still `PiecewiseLinearSpectrum`), and
Sprague's interpolation is not implemented for comparison.
