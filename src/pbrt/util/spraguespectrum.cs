// (not in pbrt-v4) spraguespectrum.cs

using System;

namespace pbrt
{
    // The spectrum of samples at regular wavelengths, interpolated by Sprague's method that CIE 15 (2004) recommends for them: in each
    // interval a polynomial of the fifth degree, of the six samples around it (two before the interval, and three after it, or the
    // interval is shifted by the end conditions below), that passes the samples and is continuous with the neighbours to the second
    // derivative. It reproduces polynomials up to the fourth degree.
    // At the ends the six samples are completed with two extrapolated samples before the first and two after the last, by the
    // coefficients of the CIE tables (they extrapolate linear data exactly). At least six samples are needed.
    // Outside of the samples the spectrum is zero, or the end value if extendEdges. Like all interpolations of values on a regular grid
    // it overshoots at a sharp feature, and it may be negative.
    public sealed class SpragueSpectrum : Spectrum
    {
        public SpragueSpectrum(Float lambdaStart, Float step, Float[] v, bool extendEdges)
        {
            if (v.Length < 6)
            {
                throw new ArgumentException("Sprague interpolation needs at least six samples.");
            }
            if (!(step > 0))
            {
                throw new ArgumentException("The step of the samples must be above zero.");
            }
            this.lambdaStart = lambdaStart;
            this.step = step;
            this.extendEdges = extendEdges;
            int n = v.Length;
            values = new double[n];
            for (int i = 0; i < n; ++i)
            {
                values[i] = v[i];
            }

            // The samples with the two extrapolated ones at each end
            double[] padded = new double[n + 4];
            for (int i = 0; i < n; ++i)
            {
                padded[i + 2] = values[i];
            }
            for (int k = 0; k < 6; ++k)
            {
                padded[0] += EndCoefficients[0, k] * values[k];
                padded[1] += EndCoefficients[1, k] * values[k];
                padded[n + 2] += EndCoefficients[2, k] * values[n - 6 + k];
                padded[n + 3] += EndCoefficients[3, k] * values[n - 6 + k];
            }

            // The polynomial of each interval, in the fraction of the interval, from the samples i - 2 to i + 3 (padded i to i + 5)
            coefficients = new double[(n - 1) * 6];
            for (int i = 0; i + 1 < n; ++i)
            {
                double m2 = padded[i], m1 = padded[i + 1], z = padded[i + 2], p1 = padded[i + 3], p2 = padded[i + 4], p3 = padded[i + 5];
                coefficients[i * 6 + 0] = z;
                coefficients[i * 6 + 1] = (2 * m2 - 16 * m1 + 16 * p1 - 2 * p2) / 24;
                coefficients[i * 6 + 2] = (-m2 + 16 * m1 - 30 * z + 16 * p1 - p2) / 24;
                coefficients[i * 6 + 3] = (-9 * m2 + 39 * m1 - 70 * z + 66 * p1 - 33 * p2 + 7 * p3) / 24;
                coefficients[i * 6 + 4] = (13 * m2 - 64 * m1 + 126 * z - 124 * p1 + 61 * p2 - 12 * p3) / 24;
                coefficients[i * 6 + 5] = (-5 * m2 + 25 * m1 - 50 * z + 50 * p1 - 25 * p2 + 5 * p3) / 24;
            }

            // The integral from the first sample to each sample, in nanometres
            cumulative = new double[n];
            for (int i = 0; i + 1 < n; ++i)
            {
                cumulative[i + 1] = cumulative[i] + step * PieceIntegral(i, 1);
            }
            maximum = FindMaximum();
        }

        public override Float Evaluate(Float lambda)
        {
            int n = values.Length;
            double position = ((double)lambda - lambdaStart) / step;
            if (position < 0)
            {
                return extendEdges ? (Float)values[0] : 0;
            }
            if (position > n - 1)
            {
                return extendEdges ? (Float)values[n - 1] : 0;
            }
            int i = Math.Min((int)position, n - 2);
            double x = position - i;
            int c = i * 6;
            return (Float)(coefficients[c] + x * (coefficients[c + 1] + x * (coefficients[c + 2] + x * (coefficients[c + 3]
                + x * (coefficients[c + 4] + x * coefficients[c + 5])))));
        }

        // A bound on the maximum, from the Bernstein form of the polynomials of sixteenths of each interval: it is not below the true
        // maximum, and above it by the little that the curvature within a sixteenth of an interval makes it
        public override Float MaxValue()
        {
            return maximum;
        }

        public override SampledSpectrum Sample(SampledWavelengths lambda)
        {
            SampledSpectrum s = new SampledSpectrum();
            for (int i = 0; i < pbrt.NSpectrumSamples; ++i)
            {
                s[i] = Evaluate(lambda[i]);
            }
            return s;
        }

        // Exact: each polynomial is integrated, the pieces of the intervals before are kept
        public override double Integral(Float lambdaMin, Float lambdaMax)
        {
            if (lambdaMax <= lambdaMin)
            {
                return 0;
            }
            return IntegralFromFirstSample(lambdaMax) - IntegralFromFirstSample(lambdaMin);
        }

        public override string ToString()
        {
            return pbrt.StringPrintf("[ SpragueSpectrum start: %f step: %f n: %d extendEdges: %s ]", lambdaStart, step, values.Length, extendEdges.ToString());
        }

        private double IntegralFromFirstSample(double lambda)
        {
            int n = values.Length;
            double position = (lambda - lambdaStart) / step;
            if (position <= 0)
            {
                return extendEdges ? position * step * values[0] : 0;
            }
            if (position >= n - 1)
            {
                return cumulative[n - 1] + (extendEdges ? (position - (n - 1)) * step * values[n - 1] : 0);
            }
            int i = Math.Min((int)position, n - 2);
            return cumulative[i] + step * PieceIntegral(i, position - i);
        }

        // The integral of the polynomial of the interval i from 0 to x (in the fraction of the interval)
        private double PieceIntegral(int i, double x)
        {
            int c = i * 6;
            return x * (coefficients[c] + x * (coefficients[c + 1] / 2 + x * (coefficients[c + 2] / 3 + x * (coefficients[c + 3] / 4
                + x * (coefficients[c + 4] / 5 + x * coefficients[c + 5] / 6)))));
        }

        private Float FindMaximum()
        {
            const int parts = 16;
            // C(5, k)
            double[] binomial = { 1, 5, 10, 10, 5, 1 };
            double most = double.NegativeInfinity;
            for (int i = 0; i + 1 < values.Length; ++i)
            {
                for (int j = 0; j < parts; ++j)
                {
                    // The polynomial in u from 0 to 1 over the part j: the coefficients of the Taylor shift to j / parts, scaled
                    double x0 = (double)j / parts;
                    double[] shifted = new double[6];
                    for (int k = 0; k < 6; ++k)
                    {
                        // The k'th derivative at x0 over k!, times the scale of the part to the k
                        double sum = 0;
                        for (int m = k; m < 6; ++m)
                        {
                            sum += Choose(m, k) * coefficients[i * 6 + m] * Math.Pow(x0, m - k);
                        }
                        shifted[k] = sum * Math.Pow(1.0 / parts, k);
                    }
                    // The Bernstein coefficients: b_i = sum over k <= i of C(i, k) / C(5, k) times the power coefficient k
                    for (int b = 0; b < 6; ++b)
                    {
                        double bernstein = 0;
                        for (int k = 0; k <= b; ++k)
                        {
                            bernstein += Choose(b, k) / binomial[k] * shifted[k];
                        }
                        most = Math.Max(most, bernstein);
                    }
                }
            }
            if (extendEdges)
            {
                most = Math.Max(most, Math.Max(values[0], values[values.Length - 1]));
            }
            return (Float)Math.Max(most, 0);
        }

        private static double Choose(int n, int k)
        {
            double result = 1;
            for (int i = 1; i <= k; ++i)
            {
                result = result * (n - k + i) / i;
            }
            return result;
        }

        // The extrapolated samples of the CIE tables: two before the first (from the first six samples) and two after the last (from the
        // last six)
        private static readonly double[,] EndCoefficients =
        {
            { 884.0 / 209, -1960.0 / 209, 3033.0 / 209, -2648.0 / 209, 1080.0 / 209, -180.0 / 209 },
            { 508.0 / 209, -540.0 / 209, 488.0 / 209, -367.0 / 209, 144.0 / 209, -24.0 / 209 },
            { -24.0 / 209, 144.0 / 209, -367.0 / 209, 488.0 / 209, -540.0 / 209, 508.0 / 209 },
            { -180.0 / 209, 1080.0 / 209, -2648.0 / 209, 3033.0 / 209, -1960.0 / 209, 884.0 / 209 }
        };

        private readonly double[] values, coefficients, cumulative;
        private readonly Float lambdaStart, step;
        private readonly bool extendEdges;
        private readonly Float maximum;
    }
}
