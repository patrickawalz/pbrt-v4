// (not in pbrt-v4) dilluminant.cs

using System;

namespace pbrt
{
    // The CIE D series illuminant of a temperature, S = S0 + M1 S1 + M2 S2, where S0, S1 and S2 are the tabulated basis functions
    // (Spectra.CIE_S0, CIE_S1 and CIE_S2, 300 nm to 830 nm in steps of 5 nm), and M1 and M2 are of the chromaticity of the
    // daylight locus at the correlated colour temperature. It is Spectra.D as a Spectrum, in the same units (the table is of 100 at
    // 560 nm), and below 4000 K, where the series is not defined, it is the blackbody.
    // The spectrum has no table of its own: it keeps M1 and M2, and evaluates the three basis functions, which are interpolated
    // once for every spectrum (linearly or by the not-a-knot cubic). The integral is the sum of the three integrals of the basis
    // functions, in closed form, as the interpolations are linear in the table values.
    public sealed class DIlluminantSpectrum : Spectrum
    {
        public enum Interpolation
        {
            Linear,
            Cubic
        }

        public DIlluminantSpectrum(Float temperature, Interpolation interpolation = Interpolation.Linear)
        {
            this.temperature = temperature;
            this.interpolation = interpolation;

            // Convert temperature to CCT (the constant of the radiation, 1.4380e-2 to 1.4388e-2 m K)
            double cct = temperature * 1.4388 / 1.4380;
            if (cct < 4000)
            {
                // CIE D ill-defined, use blackbody
                blackbody = new BlackbodySpectrum((Float)cct);
                return;
            }

            // Convert CCT to xy
            double x;
            if (cct <= 7000)
            {
                x = -4.607e9 / (cct * cct * cct) + 2.9678e6 / (cct * cct) + 0.09911e3 / cct + 0.244063;
            }
            else
            {
                x = -2.0064e9 / (cct * cct * cct) + 1.9018e6 / (cct * cct) + 0.24748e3 / cct + 0.23704;
            }
            double y = -3 * x * x + 2.870 * x - 0.275;

            // Interpolate D spectrum
            double m = 0.0241 + 0.2562 * x - 0.7341 * y;
            m1 = (-1.3515 - 1.7703 * x + 5.9114 * y) / m;
            m2 = (0.0300 - 31.4424 * x + 30.0717 * y) / m;

            basis = interpolation == Interpolation.Cubic ? Basis.Cubic : Basis.Linear;
            maximum = FindMaximum();
        }

        public override Float Evaluate(Float lambda)
        {
            if (blackbody != null)
            {
                return blackbody.Evaluate(lambda);
            }
            return (Float)((basis[0].Evaluate(lambda) + m1 * basis[1].Evaluate(lambda) + m2 * basis[2].Evaluate(lambda)) * 0.01);
        }

        public override Float MaxValue()
        {
            if (blackbody != null)
            {
                return blackbody.MaxValue();
            }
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

        public override double Integral(Float lambdaMin, Float lambdaMax)
        {
            if (lambdaMax <= lambdaMin)
            {
                return 0;
            }
            if (blackbody != null)
            {
                return blackbody.Integral(lambdaMin, lambdaMax);
            }
            return (basis[0].Integral(lambdaMin, lambdaMax) + m1 * basis[1].Integral(lambdaMin, lambdaMax)
                + m2 * basis[2].Integral(lambdaMin, lambdaMax)) * 0.01;
        }

        public override string ToString()
        {
            return pbrt.StringPrintf("[ DIlluminantSpectrum T: %f %s ]", temperature, interpolation.ToString());
        }

        // The maximum of the sum is not the sum of the maxima of the basis functions: it is found once, on the interpolation of the
        // combined table, which is not kept (for the linear interpolation it is the largest entry, for the cubic the maximum of the
        // cubic)
        private Float FindMaximum()
        {
            Float[] values = new Float[Spectra.nCIES];
            for (int i = 0; i < Spectra.nCIES; ++i)
            {
                values[i] = (Float)((Spectra.CIE_S0[i] + Spectra.CIE_S1[i] * m1 + Spectra.CIE_S2[i] * m2) * 0.01);
            }
            if (interpolation == Interpolation.Cubic)
            {
                return new RegularCubicSpectrum(Spectra.CIE_S_lambda[0], Spectra.CIE_S_lambda[1] - Spectra.CIE_S_lambda[0], values, false).MaxValue();
            }
            return new PiecewiseLinearSpectrum(Spectra.CIE_S_lambda, values).MaxValue();
        }

        // The interpolations of S0, S1 and S2, shared by all of the spectra
        private static class Basis
        {
            public static readonly Spectrum[] Linear =
            {
                new PiecewiseLinearSpectrum(Spectra.CIE_S_lambda, Spectra.CIE_S0),
                new PiecewiseLinearSpectrum(Spectra.CIE_S_lambda, Spectra.CIE_S1),
                new PiecewiseLinearSpectrum(Spectra.CIE_S_lambda, Spectra.CIE_S2)
            };

            public static readonly Spectrum[] Cubic =
            {
                new RegularCubicSpectrum(Spectra.CIE_S_lambda[0], Spectra.CIE_S_lambda[1] - Spectra.CIE_S_lambda[0], Spectra.CIE_S0, false),
                new RegularCubicSpectrum(Spectra.CIE_S_lambda[0], Spectra.CIE_S_lambda[1] - Spectra.CIE_S_lambda[0], Spectra.CIE_S1, false),
                new RegularCubicSpectrum(Spectra.CIE_S_lambda[0], Spectra.CIE_S_lambda[1] - Spectra.CIE_S_lambda[0], Spectra.CIE_S2, false)
            };
        }

        private readonly Float temperature;
        private readonly Interpolation interpolation;
        private readonly Spectrum blackbody;
        private readonly Spectrum[] basis;
        private readonly double m1, m2;
        private readonly Float maximum;
    }
}
