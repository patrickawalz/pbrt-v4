// (not in pbrt-v4) linespectra_test.cs

using System;
using System.Collections.Generic;
using testing;

namespace pbrt
{
    public static unsafe class LineSpectraTests
    {
        [TEST("LineSpectra", "FaddeevaMatchesScipy")]
        public static void FaddeevaMatchesScipy()
        {
            // scipy.special.wofz
            double[,] reference =
            {
                { 0.0, 0.5, 0.6156903441929258, 0.0 },
                { 1.0, 0.5, 0.35490033286757783, 0.3428717191311008 },
                { 3.0, 0.2, 0.015626770455552136, 0.19966856321866638 },
                { 0.5, 2.0, 0.2452759902263585, 0.0515214783436358 },
                { 10.0, 0.01, 5.728711622490079e-05, 0.05670533605480961 },
                { 0.0, 0.0, 1.0, 0.0 }
            };
            for (int i = 0; i < reference.GetLength(0); ++i)
            {
                double re, im;
                Faddeeva.Evaluate(reference[i, 0], reference[i, 1], out re, out im);
                EXPECT_NEAR(reference[i, 2], re, 1e-10);
                EXPECT_NEAR(reference[i, 3], im, 1e-10);
            }
        }

        [TEST("LineSpectra", "LorentzianShapeAndExactIntegral")]
        public static void LorentzianShapeAndExactIntegral()
        {
            LorentzianSpectrum line = new LorentzianSpectrum(589, 12.5f, 0.8f);
            EXPECT_NEAR(0.8, line.Evaluate(589), 1e-6);
            // The half of the peak at half of the full width
            EXPECT_NEAR(0.4, line.Evaluate(589 + 6.25f), 1e-5);
            EXPECT_NEAR(0.4, line.Evaluate(589 - 6.25f), 1e-5);
            Random random = new Random(1);
            for (int k = 0; k < 20; ++k)
            {
                double a = 360 + random.NextDouble() * 400, b = a + random.NextDouble() * (830 - a);
                int n = 100000;
                double sum = 0;
                for (int i = 0; i < n; ++i)
                {
                    sum += line.Evaluate((Float)(a + (i + 0.5) * (b - a) / n));
                }
                EXPECT_NEAR(sum * (b - a) / n, line.Integral((Float)a, (Float)b), 1e-5 * Math.Max(1.0, sum * (b - a) / n));
            }
            // The area of the whole line is scale pi gamma
            EXPECT_NEAR(0.8 * Math.PI * 6.25, line.Integral(-1e6f, 1e6f), 1e-2);
        }

        [TEST("LineSpectra", "VoigtLimitsAndValues")]
        public static void VoigtLimitsAndValues()
        {
            VoigtSpectrum voigt = new VoigtSpectrum(560, 3.5f, 3.5f, 1);
            EXPECT_NEAR(1.0, voigt.Evaluate(560), 1e-6);
            // scipy: wofz((x + i gamma) / (sigma sqrt 2)).real over the value at 0
            EXPECT_NEAR(0.9261123394350534, voigt.Evaluate(562), 1e-6);
            EXPECT_NEAR(0.6349294617243082, voigt.Evaluate(565), 1e-6);
            EXPECT_NEAR(0.23047987528251254, voigt.Evaluate(570), 1e-6);
            EXPECT_NEAR(0.02134801442306931, voigt.Evaluate(590), 1e-6);
            // The limits: the Gaussian for a width of 0, the Lorentzian for a sigma of 0
            VoigtSpectrum gaussian = new VoigtSpectrum(560, 5, 0, 1);
            GaussianSpectrum reference = new GaussianSpectrum(560, 5, 1, 0);
            VoigtSpectrum lorentz = new VoigtSpectrum(560, 0, 4, 1);
            LorentzianSpectrum lorentzReference = new LorentzianSpectrum(560, 8, 1);
            for (Float l = 520; l <= 600; l += 1.7f)
            {
                // GaussianSpectrum evaluates with the single precision FastExp, good to a few 1e-5 of the value
                EXPECT_NEAR(reference.Evaluate(l), gaussian.Evaluate(l), 1e-4);
                EXPECT_NEAR(lorentzReference.Evaluate(l), lorentz.Evaluate(l), 1e-6);
                EXPECT_TRUE(voigt.Evaluate(l) <= voigt.MaxValue() * (1 + 1e-6f));
            }
            // The integral, by the default, is the area of the profile of the peak 1: sqrt(2 pi) sigma for the Gaussian
            EXPECT_NEAR(Math.Sqrt(2 * Math.PI) * 5, gaussian.Integral(400, 720), 1e-3);
        }

        [TEST("LineSpectra", "ParameterTypes")]
        public static void ParameterTypes()
        {
            ParsedParameter a = new ParsedParameter(new FileLoc()), b = new ParsedParameter(new FileLoc());
            a.type = "lorentzian";
            a.name = "line";
            foreach (Float f in new Float[] { 589, 12.5f, 0.9f })
            {
                a.AddFloat(f);
            }
            b.type = "voigt";
            b.name = "mercury";
            foreach (Float f in new Float[] { 546, 3.5f, 3.5f })
            {
                b.AddFloat(f);
            }
            TextureParameterDictionary d = new TextureParameterDictionary(new ParameterDictionary(new List<ParsedParameter>() { a, b }, RGBColorSpace.sRGB), new NamedTextures());
            Spectrum line = d.GetOneSpectrum("line", null, SpectrumType.Illuminant, new Allocator());
            Spectrum mercury = d.GetOneSpectrum("mercury", null, SpectrumType.Illuminant, new Allocator());
            EXPECT_TRUE(line is LorentzianSpectrum);
            EXPECT_TRUE(mercury is VoigtSpectrum);
            EXPECT_NEAR(0.9, line.Evaluate(589), 1e-6);
            EXPECT_NEAR(1.0, mercury.Evaluate(546), 1e-6);
        }
    }
}
