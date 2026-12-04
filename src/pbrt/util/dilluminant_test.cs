// (not in pbrt-v4) dilluminant_test.cs

using System;
using testing;

namespace pbrt
{
    public static unsafe class DIlluminantSpectrumTests
    {
        [TEST("DIlluminantSpectrum", "MatchesSpectraD")]
        public static void MatchesSpectraD()
        {
            foreach (Float temperature in new Float[] { 4000, 5000, 6500, 7500, 10000 })
            {
                DenselySampledSpectrum reference = Spectra.D(temperature, null);
                DIlluminantSpectrum spec = new DIlluminantSpectrum(temperature);
                // At the tabulated wavelengths, where the interpolations are the same, and Spectra.D is in single precision
                // Spectra.D is densely sampled from 360 nm
                for (int lambda = 360; lambda <= 830; lambda += 5)
                {
                    EXPECT_NEAR(reference.Evaluate(lambda), spec.Evaluate(lambda), 1e-4 * Math.Max(1.0, reference.Evaluate(lambda)));
                }
                // Between them, where Spectra.D is sampled at the nearest nanometre: bounded by the slope of the table
                for (int lambda = 365; lambda <= 825; lambda += 5)
                {
                    EXPECT_NEAR(reference.Evaluate(lambda), spec.Evaluate(lambda), 0.05 * Math.Max(1.0, reference.Evaluate(lambda)));
                }
            }
        }

        [TEST("DIlluminantSpectrum", "MatchesStandardD65")]
        public static void MatchesStandardD65()
        {
            // The standard table is of the CCT 6504 K, which is the temperature 6500 K of the radiation constants of Spectra.D
            Spectrum d65 = pbrt.GetNamedSpectrum("stdillum-D65");
            DIlluminantSpectrum spec = new DIlluminantSpectrum(6500);
            for (int lambda = 380; lambda <= 780; lambda += 5)
            {
                // Both are relative: the ratio to the value at 560 nm
                EXPECT_NEAR(d65.Evaluate(lambda) / d65.Evaluate(560), spec.Evaluate(lambda) / spec.Evaluate(560), 1e-3);
            }
        }

        [TEST("DIlluminantSpectrum", "IntegralAndMaxValueAreExact")]
        public static void IntegralAndMaxValueAreExact()
        {
            foreach (DIlluminantSpectrum.Interpolation interpolation in new DIlluminantSpectrum.Interpolation[]
                { DIlluminantSpectrum.Interpolation.Linear, DIlluminantSpectrum.Interpolation.Cubic })
            {
                foreach (Float temperature in new Float[] { 3000, 4500, 6500, 12000 })
                {
                    DIlluminantSpectrum spec = new DIlluminantSpectrum(temperature, interpolation);
                    Random random = new Random(3);
                    for (int k = 0; k < 20; ++k)
                    {
                        double a = 290 + random.NextDouble() * 500;
                        double b = a + random.NextDouble() * (850 - a);
                        int n = 100000;
                        double sum = 0;
                        for (int i = 0; i < n; ++i)
                        {
                            sum += spec.Evaluate((Float)(a + (i + 0.5) * (b - a) / n));
                        }
                        double expected = sum * (b - a) / n;
                        // The blackbody below 4000 K is evaluated with the single precision FastExp, which is good to a few 1e-4 of the exact integral
                        double tolerance = temperature < 4000 ? 1e-3 : 1e-5;
                        EXPECT_NEAR(expected, spec.Integral((Float)a, (Float)b), tolerance * Math.Max(1.0, Math.Abs(expected)));
                    }
                    double maximum = 0;
                    for (double lambda = 290; lambda <= 840; lambda += 0.05)
                    {
                        maximum = Math.Max(maximum, spec.Evaluate((Float)lambda));
                    }
                    if (temperature < 4000)
                    {
                        // The blackbody is of the peak 1, which is outside the range scanned
                        EXPECT_TRUE(maximum <= spec.MaxValue());
                    }
                    else
                    {
                        EXPECT_NEAR(maximum, spec.MaxValue(), 1e-3 * maximum);
                    }
                }
            }
        }

        [TEST("DIlluminantSpectrum", "BelowFourThousandIsBlackbody")]
        public static void BelowFourThousandIsBlackbody()
        {
            DIlluminantSpectrum spec = new DIlluminantSpectrum(3000);
            BlackbodySpectrum bb = new BlackbodySpectrum(3000 * 1.4388f / 1.4380f);
            for (int lambda = 400; lambda <= 700; lambda += 25)
            {
                EXPECT_NEAR(bb.Evaluate(lambda), spec.Evaluate(lambda), 1e-6);
            }
        }
    }
}
