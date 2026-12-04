// (not in pbrt-v4) util/cubicspectrum.cs
//
// Spectra that interpolate their samples with a cubic spline of the not-a-knot end condition, in place of the piecewise linear
// interpolation of PiecewiseLinearSpectrum. The CIE recommends a cubic or a Sprague interpolation of tabulated spectral data
// (CIE 15, CIE 167); the spline needs no regular spacing, so it is one method for the CIE tables (regular) and the measured spectra (not).
//
//   PiecewiseCubicSpectrum: the samples at any increasing wavelengths (PiecewiseLinearSpectrum with a spline)
//   RegularCubicSpectrum:   the samples at lambdaStart + i * step, so the interval of a wavelength is found without a search
//
// The not-a-knot condition is that the third derivative is continuous at the second and at the last but one knot (the first two
// pieces are one cubic, and the last two): the spline is the cubic through the points if the data are of a cubic, whatever the
// spacing, and it has no condition on the derivatives of the data at the ends that the data do not have. Fewer than four samples
// have no knots to be inside of: three are the parabola through them, two are the line, one is a constant.
//
// A cubic that interpolates data can leave the range of the data (it rings by a step, and it can be below zero where the
// data touch zero); with monotone (the Fritsch-Carlson limiter) it does neither and is C1. Evaluate returns the cubic, and MaxValue is the maximum of the cubic, not of the samples.

using System;
using System.Collections.Generic;

namespace pbrt
{
    using static pbrt;

    // NotAKnotCubic Definition
    internal static class NotAKnotCubic
    {
        // The slopes of the spline at the knots x[i], for the values y[i] (the slopes, not the second derivatives, make a tridiagonal
        // system of the not-a-knot condition, as the rows of the end conditions have two entries)
        public static double[] Slopes(double[] x, double[] y)
        {
            int n = x.Length;
            double[] slopes = new double[n];
            if (n < 2)
            {
                return slopes;
            }
            double[] dx = new double[n - 1];
            double[] secant = new double[n - 1];
            for (int i = 0; i < n - 1; ++i)
            {
                dx[i] = x[i + 1] - x[i];
                secant[i] = (y[i + 1] - y[i]) / dx[i];
            }
            if (n == 2)
            {
                slopes[0] = secant[0];
                slopes[1] = secant[0];
                return slopes;
            }
            if (n == 3)
            {
                // The parabola through the three points
                double second = (secant[1] - secant[0]) / (x[2] - x[0]);
                slopes[0] = secant[0] - second * dx[0];
                slopes[1] = secant[0] + second * dx[0];
                slopes[2] = secant[0] + second * (dx[0] + 2 * dx[1]);
                return slopes;
            }

            double[] lower = new double[n];
            double[] diagonal = new double[n];
            double[] upper = new double[n];
            double[] rhs = new double[n];
            // The first knot: the third derivative is continuous at the second knot
            double span = x[2] - x[0];
            diagonal[0] = dx[1];
            upper[0] = span;
            rhs[0] = ((dx[0] + 2 * span) * dx[1] * secant[0] + dx[0] * dx[0] * secant[1]) / span;
            for (int i = 1; i < n - 1; ++i)
            {
                lower[i - 1] = dx[i];
                diagonal[i] = 2 * (dx[i - 1] + dx[i]);
                upper[i] = dx[i - 1];
                rhs[i] = 3 * (dx[i] * secant[i - 1] + dx[i - 1] * secant[i]);
            }
            // The last knot: the same at the last but one
            span = x[n - 1] - x[n - 3];
            lower[n - 2] = span;
            diagonal[n - 1] = dx[n - 3];
            rhs[n - 1] = (dx[n - 2] * dx[n - 2] * secant[n - 3] + (2 * span + dx[n - 2]) * dx[n - 3] * secant[n - 2]) / span;

            SolveTridiagonal(n, lower, diagonal, upper, rhs);
            return rhs;
        }

        // The coefficients of the pieces: p(t) = y[i] + s[i] t + c[i] t^2 + d[i] t^3 for t = x - x[i] in [0, x[i + 1] - x[i]]
        public static void Pieces(double[] x, double[] y, double[] slopes, out double[] quadratic, out double[] cubic)
        {
            int pieces = Math.Max(x.Length - 1, 0);
            quadratic = new double[pieces];
            cubic = new double[pieces];
            for (int i = 0; i < pieces; ++i)
            {
                double h = x[i + 1] - x[i];
                double secant = (y[i + 1] - y[i]) / h;
                quadratic[i] = (3 * secant - 2 * slopes[i] - slopes[i + 1]) / h;
                cubic[i] = (slopes[i] + slopes[i + 1] - 2 * secant) / (h * h);
            }
        }

        // The integral of the piece from 0 to t
        public static double PieceIntegral(double y, double slope, double quadratic, double cubic, double t)
        {
            return t * (y + t * (slope / 2 + t * (quadratic / 3 + t * cubic / 4)));
        }

        // The integral of the pieces from the first knot to each knot
        public static double[] Cumulative(double[] x, double[] y, double[] slopes, double[] quadratic, double[] cubic)
        {
            double[] cumulative = new double[x.Length];
            for (int i = 0; i + 1 < x.Length; ++i)
            {
                cumulative[i + 1] = cumulative[i] + PieceIntegral(y[i], slopes[i], quadratic[i], cubic[i], x[i + 1] - x[i]);
            }
            return cumulative;
        }

        public static double Piece(double y, double slope, double quadratic, double cubic, double t)
        {
            return y + t * (slope + t * (quadratic + t * cubic));
        }

        // The maximum of the piece over [0, h]: at the ends and at the zeros of the derivative inside
        public static double PieceMaximum(double y0, double y1, double slope, double quadratic, double cubic, double h)
        {
            double maximum = Math.Max(y0, y1);
            double a = 3 * cubic, b = 2 * quadratic, c = slope;
            double first = double.NaN, second = double.NaN;
            if (Math.Abs(a) < 1e-300)
            {
                if (Math.Abs(b) > 1e-300)
                {
                    first = -c / b;
                }
            }
            else
            {
                double discriminant = b * b - 4 * a * c;
                if (discriminant >= 0)
                {
                    double root = Math.Sqrt(discriminant);
                    first = (-b + root) / (2 * a);
                    second = (-b - root) / (2 * a);
                }
            }
            if (first > 0 && first < h)
            {
                maximum = Math.Max(maximum, Piece(y0, slope, quadratic, cubic, first));
            }
            if (second > 0 && second < h)
            {
                maximum = Math.Max(maximum, Piece(y0, slope, quadratic, cubic, second));
            }
            return maximum;
        }

        // The solution of a tridiagonal system with the pivoting of LAPACK's dgtsv (the rows of the ends are not dominant, so the
        // elimination without a pivot is not safe for every spacing). The solution replaces the right hand side.
        // The monotone limiter of Fritsch and Carlson (1980) with the sign rule of Hyman: the slopes are changed so that the cubic of an
        // interval does not leave the values at its ends (no ringing, and no values below zero where the data are not). A knot between a
        // rise and a fall (or a flat step) gets the slope zero; elsewhere a slope more than three times the secant on either side is
        // brought to that bound by the circle alpha^2 + beta^2 <= 9. The spline is then C1, not C2: the price of not ringing.
        public static void LimitSlopes(double[] x, double[] y, double[] slopes)
        {
            int n = x.Length;
            if (n < 3)
            {
                return;
            }
            double[] secant = new double[n - 1];
            for (int i = 0; i < n - 1; ++i)
            {
                secant[i] = (y[i + 1] - y[i]) / (x[i + 1] - x[i]);
            }
            for (int i = 0; i < n; ++i)
            {
                double before = i > 0 ? secant[i - 1] : secant[0];
                double after = i < n - 1 ? secant[i] : secant[n - 2];
                if (before * after <= 0)
                {
                    slopes[i] = 0;
                }
                else if (slopes[i] * before < 0)
                {
                    slopes[i] = 0;
                }
            }
            for (int i = 0; i < n - 1; ++i)
            {
                if (secant[i] == 0)
                {
                    slopes[i] = 0;
                    slopes[i + 1] = 0;
                    continue;
                }
                double alpha = slopes[i] / secant[i];
                double beta = slopes[i + 1] / secant[i];
                double radius = alpha * alpha + beta * beta;
                if (radius > 9)
                {
                    double tau = 3 / Math.Sqrt(radius);
                    slopes[i] = tau * alpha * secant[i];
                    slopes[i + 1] = tau * beta * secant[i];
                }
            }
        }

        private static void SolveTridiagonal(int n, double[] lower, double[] diagonal, double[] upper, double[] rhs)
        {
            for (int i = 0; i < n - 1; ++i)
            {
                if (Math.Abs(diagonal[i]) >= Math.Abs(lower[i]))
                {
                    if (diagonal[i] != 0)
                    {
                        double factor = lower[i] / diagonal[i];
                        diagonal[i + 1] -= factor * upper[i];
                        rhs[i + 1] -= factor * rhs[i];
                    }
                    lower[i] = 0;
                }
                else
                {
                    double factor = diagonal[i] / lower[i];
                    diagonal[i] = lower[i];
                    double temporary = diagonal[i + 1];
                    diagonal[i + 1] = upper[i] - factor * temporary;
                    if (i < n - 2)
                    {
                        lower[i] = upper[i + 1];
                        upper[i + 1] = -factor * lower[i];
                    }
                    upper[i] = temporary;
                    temporary = rhs[i];
                    rhs[i] = rhs[i + 1];
                    rhs[i + 1] = temporary - factor * rhs[i + 1];
                }
            }
            rhs[n - 1] /= diagonal[n - 1];
            rhs[n - 2] = (rhs[n - 2] - upper[n - 2] * rhs[n - 1]) / diagonal[n - 2];
            for (int i = n - 3; i >= 0; --i)
            {
                rhs[i] = (rhs[i] - upper[i] * rhs[i + 1] - lower[i] * rhs[i + 2]) / diagonal[i];
            }
        }
    }

    // PiecewiseCubicSpectrum Definition
    public sealed class PiecewiseCubicSpectrum : Spectrum
    {
        // PiecewiseCubicSpectrum Public Methods
        // The samples at the increasing wavelengths l. Outside of the wavelengths the spectrum is zero, or the value of the first or
        // the last sample if extendEdges.
        public PiecewiseCubicSpectrum(Float[] l, Float[] v, bool extendEdges, bool monotone = false)
        {
            CHECK_EQ(l.Length, v.Length);
            for (int i = 0; i < l.Length - 1; ++i)
            {
                CHECK_LT(l[i], l[i + 1]);
            }
            this.extendEdges = extendEdges;
            lambdas = new double[l.Length];
            values = new double[v.Length];
            for (int i = 0; i < l.Length; ++i)
            {
                lambdas[i] = l[i];
                values[i] = v[i];
            }
            slopes = NotAKnotCubic.Slopes(lambdas, values);
            if (monotone)
            {
                NotAKnotCubic.LimitSlopes(lambdas, values, slopes);
            }
            NotAKnotCubic.Pieces(lambdas, values, slopes, out quadratics, out cubics);
            cumulative = NotAKnotCubic.Cumulative(lambdas, values, slopes, quadratics, cubics);
        }

        public void Scale(Float s)
        {
            for (int i = 0; i < values.Length; ++i)
            {
                values[i] *= s;
                slopes[i] *= s;
                cumulative[i] *= s;
            }
            for (int i = 0; i < cubics.Length; ++i)
            {
                quadratics[i] *= s;
                cubics[i] *= s;
            }
        }

        // Exact: the integral of the cubic from the first sample to a wavelength is the sum of the pieces before it (kept) and the
        // part of the piece that it is in; outside of the samples the integrand is zero, or the end sample if extendEdges
        public override double Integral(Float lambdaMin, Float lambdaMax)
        {
            return IntegralFromFirstSample(lambdaMax) - IntegralFromFirstSample(lambdaMin);
        }

        private double IntegralFromFirstSample(double lambda)
        {
            int n = lambdas.Length;
            if (n == 0)
            {
                return 0;
            }
            if (lambda <= lambdas[0])
            {
                return extendEdges ? (lambda - lambdas[0]) * values[0] : 0;
            }
            if (lambda >= lambdas[n - 1])
            {
                return cumulative[n - 1] + (extendEdges ? (lambda - lambdas[n - 1]) * values[n - 1] : 0);
            }
            int low = 0, high = n - 1;
            while (high - low > 1)
            {
                int middle = (low + high) / 2;
                if (lambdas[middle] <= lambda)
                {
                    low = middle;
                }
                else
                {
                    high = middle;
                }
            }
            return cumulative[low] + NotAKnotCubic.PieceIntegral(values[low], slopes[low], quadratics[low], cubics[low], lambda - lambdas[low]);
        }

        public override Float Evaluate(Float lambda)
        {
            int n = lambdas.Length;
            if (n == 0)
            {
                return 0;
            }
            if (lambda < lambdas[0])
            {
                return extendEdges ? (Float)values[0] : 0;
            }
            if (lambda > lambdas[n - 1])
            {
                return extendEdges ? (Float)values[n - 1] : 0;
            }
            if (n == 1)
            {
                return (Float)values[0];
            }
            // The last knot that is not above lambda (and one before the last, so that there is a piece)
            int low = 0, high = n - 1;
            while (high - low > 1)
            {
                int middle = (low + high) / 2;
                if (lambdas[middle] <= lambda)
                {
                    low = middle;
                }
                else
                {
                    high = middle;
                }
            }
            return (Float)NotAKnotCubic.Piece(values[low], slopes[low], quadratics[low], cubics[low], lambda - lambdas[low]);
        }

        public override SampledSpectrum Sample(SampledWavelengths lambda)
        {
            SampledSpectrum s = new SampledSpectrum();
            for (int i = 0; i < NSpectrumSamples; ++i)
            {
                s[i] = Evaluate(lambda[i]);
            }
            return s;
        }

        // The maximum of the cubic, which is not the maximum of the samples
        public override Float MaxValue()
        {
            int n = values.Length;
            if (n == 0)
            {
                return 0;
            }
            double maximum = values[0];
            for (int i = 0; i + 1 < n; ++i)
            {
                maximum = Math.Max(maximum, NotAKnotCubic.PieceMaximum(values[i], values[i + 1], slopes[i], quadratics[i], cubics[i], lambdas[i + 1] - lambdas[i]));
            }
            return (Float)maximum;
        }

        public override string ToString()
        {
            string ret = "[ PiecewiseCubicSpectrum ";
            for (int i = 0; i < lambdas.Length; ++i)
            {
                ret += $"{lambdas[i]:F6} {values[i]:F6} ";
            }
            return ret + " ]";
        }

        // The samples as pbrt has them in its tables (the wavelength and the value, one after the other). The spectrum is the
        // value of the first and of the last sample outside of the samples, so that the visible range is covered without the samples
        // that PiecewiseLinearSpectrum adds at the ends (a spline through them would ring).
        public static PiecewiseCubicSpectrum FromInterleaved(Float[] samples, bool normalize)
        {
            CHECK_EQ(0, samples.Length % 2);
            int n = samples.Length / 2;
            Float[] l = new Float[n];
            Float[] v = new Float[n];
            for (int i = 0; i < n; ++i)
            {
                l[i] = samples[2 * i];
                v[i] = samples[2 * i + 1];
            }
            PiecewiseCubicSpectrum spec = new PiecewiseCubicSpectrum(l, v, true);
            if (normalize)
            {
                // Normalize to have luminance of 1.
                spec.Scale(CIE_Y_integral / InnerProduct(spec, Spectra.Y()));
            }
            return spec;
        }

        // PiecewiseCubicSpectrum Private Members
        private readonly double[] lambdas, values, slopes, quadratics, cubics, cumulative;
        private readonly bool extendEdges;
    }

    // RegularCubicSpectrum Definition
    public sealed class RegularCubicSpectrum : Spectrum
    {
        // RegularCubicSpectrum Public Methods
        // The samples v at lambdaStart + i * step (step > 0). Outside of the samples the spectrum is zero, or the value of the first or
        // the last sample if extendEdges.
        public RegularCubicSpectrum(Float lambdaStart, Float step, Float[] v, bool extendEdges, bool monotone = false)
        {
            CHECK_GT(step, 0);
            this.lambdaStart = lambdaStart;
            this.step = step;
            this.extendEdges = extendEdges;
            double[] positions = new double[v.Length];
            values = new double[v.Length];
            for (int i = 0; i < v.Length; ++i)
            {
                positions[i] = (double)lambdaStart + i * (double)step;
                values[i] = v[i];
            }
            slopes = NotAKnotCubic.Slopes(positions, values);
            if (monotone)
            {
                NotAKnotCubic.LimitSlopes(positions, values, slopes);
            }
            NotAKnotCubic.Pieces(positions, values, slopes, out quadratics, out cubics);
            cumulative = NotAKnotCubic.Cumulative(positions, values, slopes, quadratics, cubics);
        }

        public void Scale(Float s)
        {
            for (int i = 0; i < values.Length; ++i)
            {
                values[i] *= s;
                slopes[i] *= s;
                cumulative[i] *= s;
            }
            for (int i = 0; i < cubics.Length; ++i)
            {
                quadratics[i] *= s;
                cubics[i] *= s;
            }
        }

        // Exact, and a division and a polynomial: the integral from the first sample to each sample is kept
        public override double Integral(Float lambdaMin, Float lambdaMax)
        {
            return IntegralFromFirstSample(lambdaMax) - IntegralFromFirstSample(lambdaMin);
        }

        private double IntegralFromFirstSample(double lambda)
        {
            int n = values.Length;
            if (n == 0)
            {
                return 0;
            }
            double position = (lambda - lambdaStart) / step;
            if (position <= 0)
            {
                return extendEdges ? position * step * values[0] : 0;
            }
            if (position >= n - 1)
            {
                return cumulative[n - 1] + (extendEdges ? (position - (n - 1)) * step * values[n - 1] : 0);
            }
            int piece = Math.Min((int)position, n - 2);
            return cumulative[piece] + NotAKnotCubic.PieceIntegral(values[piece], slopes[piece], quadratics[piece], cubics[piece], (position - piece) * step);
        }

        public override Float Evaluate(Float lambda)
        {
            int n = values.Length;
            if (n == 0)
            {
                return 0;
            }
            double position = ((double)lambda - lambdaStart) / step;
            if (position < 0)
            {
                return extendEdges ? (Float)values[0] : 0;
            }
            if (position > n - 1)
            {
                return extendEdges ? (Float)values[n - 1] : 0;
            }
            if (n == 1)
            {
                return (Float)values[0];
            }
            // The piece is a division: there is no search
            int piece = Math.Min((int)position, n - 2);
            return (Float)NotAKnotCubic.Piece(values[piece], slopes[piece], quadratics[piece], cubics[piece], (position - piece) * step);
        }

        public override SampledSpectrum Sample(SampledWavelengths lambda)
        {
            SampledSpectrum s = new SampledSpectrum();
            for (int i = 0; i < NSpectrumSamples; ++i)
            {
                s[i] = Evaluate(lambda[i]);
            }
            return s;
        }

        // The maximum of the cubic, which is not the maximum of the samples
        public override Float MaxValue()
        {
            int n = values.Length;
            if (n == 0)
            {
                return 0;
            }
            double maximum = values[0];
            for (int i = 0; i + 1 < n; ++i)
            {
                maximum = Math.Max(maximum, NotAKnotCubic.PieceMaximum(values[i], values[i + 1], slopes[i], quadratics[i], cubics[i], step));
            }
            return (Float)maximum;
        }

        public override string ToString()
        {
            string ret = $"[ RegularCubicSpectrum start: {lambdaStart:F6} step: {step:F6} ";
            for (int i = 0; i < values.Length; ++i)
            {
                ret += $"{values[i]:F6} ";
            }
            return ret + " ]";
        }

        // RegularCubicSpectrum Private Members
        private readonly double[] values, slopes, quadratics, cubics, cumulative;
        private readonly Float lambdaStart, step;
        private readonly bool extendEdges;
    }
}
