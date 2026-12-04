// (not in pbrt-v4) powerlawspectrum_test.cs

using System;
using System.Collections.Generic;
using testing;

namespace pbrt
{
    public static unsafe class PowerLawSpectrumTests
    {
        [TEST("PowerLawSpectrum", "ValueAndBound")]
        public static void ValueAndBound()
        {
            PowerLawSpectrum rayleigh = new PowerLawSpectrum(0.2f, 4, 550);
            EXPECT_NEAR(0.2, rayleigh.Evaluate(550), 1e-6);
            // Blue light is scattered (440 / 550)^-4 = 2.44 times as much as green
            EXPECT_NEAR(0.2 * Math.Pow(440.0 / 550, -4), rayleigh.Evaluate(440), 1e-5);
            PowerLawSpectrum rising = new PowerLawSpectrum(1, -2, 550);
            PowerLawSpectrum flat = new PowerLawSpectrum(0.3f, 0, 550);
            EXPECT_NEAR(0.3, flat.Evaluate(400), 1e-6);
            foreach (PowerLawSpectrum spec in new PowerLawSpectrum[] { rayleigh, rising, flat })
            {
                for (Float l = 360; l <= 830; l += 5)
                {
                    EXPECT_TRUE(spec.Evaluate(l) <= spec.MaxValue() * (1 + 1e-6f));
                }
            }
        }

        [TEST("PowerLawSpectrum", "IntegralIsExact")]
        public static void IntegralIsExact()
        {
            foreach (Float exponent in new Float[] { 4, 2.5f, 1, 0, -1.5f })
            {
                PowerLawSpectrum spec = new PowerLawSpectrum(0.7f, exponent, 550);
                Random random = new Random(5);
                for (int k = 0; k < 20; ++k)
                {
                    double a = 360 + random.NextDouble() * 400, b = a + random.NextDouble() * (830 - a);
                    int n = 100000;
                    double sum = 0;
                    for (int i = 0; i < n; ++i)
                    {
                        sum += spec.Evaluate((Float)(a + (i + 0.5) * (b - a) / n));
                    }
                    double expected = sum * (b - a) / n;
                    EXPECT_NEAR(expected, spec.Integral((Float)a, (Float)b), 1e-5 * Math.Max(1.0, Math.Abs(expected)));
                }
            }
            EXPECT_EQ(0.0, new PowerLawSpectrum(1, 4, 550).Integral(600, 500));
        }

        [TEST("PowerLawSpectrum", "ParameterType")]
        public static void ParameterType()
        {
            ParsedParameter p = new ParsedParameter(new FileLoc());
            p.type = "powerlaw";
            p.name = "sigma_s";
            p.AddFloat(0.15f);
            p.AddFloat(4);
            TextureParameterDictionary d = new TextureParameterDictionary(new ParameterDictionary(new List<ParsedParameter>() { p }, RGBColorSpace.sRGB), new NamedTextures());
            Spectrum s = d.GetOneSpectrum("sigma_s", null, SpectrumType.Unbounded, new Allocator());
            EXPECT_TRUE(s is PowerLawSpectrum);
            EXPECT_NEAR(0.15, s.Evaluate(550), 1e-6);
        }
    }
}
