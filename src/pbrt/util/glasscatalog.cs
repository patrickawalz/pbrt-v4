// Dispersion formulas of the optical glass catalogs, as index spectra (wavelength in the formulas is in micrometres)
//   SchottSpectrum      n^2 = A0 + A1 l^2 + A2 l^-2 + A3 l^-4 + A4 l^-6 + A5 l^-8
//   HerzbergerSpectrum  n = A + B L + C L^2 + D l^2 + E l^4 + F l^6, with L = 1 / (l^2 - 0.028)
//   ConradySpectrum     n = n0 + A / l + B / l^3.5
using System;

namespace pbrt
{
    // Shared by the three formulas: the maximum over the rendered range
    public abstract class GlassFormulaSpectrum : Spectrum
    {
        protected void FindMaximum()
        {
            maxValue = 0;
            for (Float lambda = pbrt.Lambda_min; lambda <= pbrt.Lambda_max; ++lambda)
            {
                maxValue = std.max(maxValue, Evaluate(lambda));
            }
        }

        public override SampledSpectrum Sample(SampledWavelengths lambda)
        {
            SampledSpectrum s = new SampledSpectrum(0f);
            for (int i = 0; i < pbrt.NSpectrumSamples; ++i)
            {
                s[i] = Evaluate(lambda[i]);
            }
            return s;
        }

        public override Float MaxValue()
        {
            return maxValue;
        }

        private Float maxValue;
    }

    public sealed class SchottSpectrum : GlassFormulaSpectrum
    {
        public SchottSpectrum(Float[] coefficients)
        {
            if (coefficients == null || coefficients.Length != 6)
            {
                throw new ArgumentException("The Schott formula needs the six coefficients A0..A5.");
            }
            a = new double[6];
            for (int i = 0; i < 6; ++i)
            {
                a[i] = coefficients[i];
            }
            FindMaximum();
        }

        public static double Index(double[] a, double lambdaNanometres)
        {
            double l2 = (lambdaNanometres * 1e-3) * (lambdaNanometres * 1e-3);
            double n2 = a[0] + a[1] * l2 + a[2] / l2 + a[3] / (l2 * l2) + a[4] / (l2 * l2 * l2) + a[5] / (l2 * l2 * l2 * l2);
            return n2 > 0 ? Math.Sqrt(n2) : 0;
        }

        public override Float Evaluate(Float lambda)
        {
            return (Float)Index(a, lambda);
        }

        public override string ToString()
        {
            return pbrt.StringPrintf("[ SchottSpectrum A: %f %f %f %f %f %f ]", (Float)a[0], (Float)a[1], (Float)a[2], (Float)a[3], (Float)a[4], (Float)a[5]);
        }

        private readonly double[] a;
    }

    public sealed class HerzbergerSpectrum : GlassFormulaSpectrum
    {
        private const double Offset = 0.028;

        public HerzbergerSpectrum(Float[] coefficients)
        {
            if (coefficients == null || coefficients.Length != 6)
            {
                throw new ArgumentException("The Herzberger formula needs the six coefficients A B C D E F.");
            }
            c = new double[6];
            for (int i = 0; i < 6; ++i)
            {
                c[i] = coefficients[i];
            }
            FindMaximum();
        }

        public override Float Evaluate(Float lambda)
        {
            double l = lambda * 1e-3;
            double l2 = l * l;
            double big = 1.0 / (l2 - Offset);
            return (Float)(c[0] + c[1] * big + c[2] * big * big + c[3] * l2 + c[4] * l2 * l2 + c[5] * l2 * l2 * l2);
        }

        // Exact. With s = sqrt(0.028) and G(l) = ln|(l - s) / (l + s)|:
        //   integral of 1 / (l^2 - s^2) = G / (2 s),  integral of 1 / (l^2 - s^2)^2 = -l / (2 s^2 (l^2 - s^2)) - G / (4 s^3)
        // The pole is at 167 nm, outside the rendered range; a range that contains it falls back to the quadrature.
        public override double Integral(Float lambdaMin, Float lambdaMax)
        {
            double s = Math.Sqrt(Offset);
            if (!(lambdaMax > lambdaMin) || lambdaMin * 1e-3 <= s)
            {
                return base.Integral(lambdaMin, lambdaMax);
            }
            Func<double, double> antiderivative = (double lambda) =>
            {
                double l = lambda * 1e-3;
                double l2 = l * l;
                double g = Math.Log(Math.Abs((l - s) / (l + s)));
                double firstInverse = g / (2 * s);
                double secondInverse = -l / (2 * Offset * (l2 - Offset)) - g / (4 * s * Offset);
                return 1e3 * (c[0] * l + c[1] * firstInverse + c[2] * secondInverse + c[3] * l * l2 / 3 + c[4] * l2 * l2 * l / 5 + c[5] * l2 * l2 * l2 * l / 7);
            };
            return antiderivative(lambdaMax) - antiderivative(lambdaMin);
        }

        public override string ToString()
        {
            return pbrt.StringPrintf("[ HerzbergerSpectrum C: %f %f %f %f %f %f ]", (Float)c[0], (Float)c[1], (Float)c[2], (Float)c[3], (Float)c[4], (Float)c[5]);
        }

        private readonly double[] c;
    }

    public sealed class ConradySpectrum : GlassFormulaSpectrum
    {
        public ConradySpectrum(Float n0, Float a, Float b)
        {
            this.n0 = n0;
            this.a = a;
            this.b = b;
            FindMaximum();
        }

        public override Float Evaluate(Float lambda)
        {
            double l = lambda * 1e-3;
            return (Float)(n0 + a / l + b / Math.Pow(l, 3.5));
        }

        // Exact: n0 l + A ln l - B l^-2.5 / 2.5
        public override double Integral(Float lambdaMin, Float lambdaMax)
        {
            if (!(lambdaMax > lambdaMin) || !(lambdaMin > 0))
            {
                return base.Integral(lambdaMin, lambdaMax);
            }
            Func<double, double> antiderivative = (double lambda) =>
            {
                double l = lambda * 1e-3;
                return 1e3 * (n0 * l + a * Math.Log(l) - b * Math.Pow(l, -2.5) / 2.5);
            };
            return antiderivative(lambdaMax) - antiderivative(lambdaMin);
        }

        public override string ToString()
        {
            return pbrt.StringPrintf("[ ConradySpectrum n0: %f A: %f B: %f ]", n0, a, b);
        }

        private readonly double n0, a, b;
    }
}
