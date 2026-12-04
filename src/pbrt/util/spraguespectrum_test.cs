// (not in pbrt-v4) spraguespectrum_test.cs

using System;
using System.Collections.Generic;
using testing;

namespace pbrt
{
    public static unsafe class SpragueSpectrumTests
    {
        private static Float[] Samples(int n, Func<double, double> f)
        {
            Float[] v = new Float[n];
            for (int i = 0; i < n; ++i)
            {
                v[i] = (Float)f(i);
            }
            return v;
        }

        [TEST("SpragueSpectrum", "InterpolatesAndReproducesQuarticsInside")]
        public static void InterpolatesAndReproducesQuarticsInside()
        {
            int n = 14;
            Func<double, double> quartic = (double x) => 0.3 + 0.1 * x - 0.02 * x * x + 0.003 * x * x * x - 0.0001 * x * x * x * x;
            SpragueSpectrum spec = new SpragueSpectrum(400, 10, Samples(n, quartic), false);
            for (int i = 0; i < n; ++i)
            {
                EXPECT_NEAR(quartic(i), spec.Evaluate(400 + 10 * i), 1e-5);
            }
            // The intervals with six samples around them (not the first two and the last two, where the ends are completed)
            Random random = new Random(2);
            for (int k = 0; k < 300; ++k)
            {
                double x = 2 + random.NextDouble() * (n - 1 - 4);
                EXPECT_NEAR(quartic(x), spec.Evaluate((Float)(400 + 10 * x)), 2e-5);
            }
        }

        [TEST("SpragueSpectrum", "LinearDataIsExactEverywhereAndTheEndsAreCompleted")]
        public static void LinearDataIsExactEverywhereAndTheEndsAreCompleted()
        {
            Func<double, double> line = (double x) => 0.1 + 0.07 * x;
            SpragueSpectrum spec = new SpragueSpectrum(500, 5, Samples(9, line), false);
            for (Float lambda = 500; lambda <= 540; lambda += 0.37f)
            {
                EXPECT_NEAR(line((lambda - 500) / 5.0), spec.Evaluate(lambda), 2e-6);
            }
            EXPECT_EQ(0.0f, spec.Evaluate(499.9f));
            EXPECT_EQ(0.0f, spec.Evaluate(540.1f));
            SpragueSpectrum extended = new SpragueSpectrum(500, 5, Samples(9, line), true);
            EXPECT_NEAR(line(0), extended.Evaluate(450), 1e-6);
            EXPECT_NEAR(line(8), extended.Evaluate(600), 1e-6);
        }

        [TEST("SpragueSpectrum", "ContinuousToTheSecondDerivative")]
        public static void ContinuousToTheSecondDerivative()
        {
            Random random = new Random(4);
            Float[] v = new Float[12];
            for (int i = 0; i < v.Length; ++i)
            {
                v[i] = (Float)random.NextDouble();
            }
            SpragueSpectrum spec = new SpragueSpectrum(0, 1, v, false);
            double h = 1e-2;
            for (int knot = 3; knot <= 8; ++knot)
            {
                double below = spec.Evaluate((Float)(knot - h)), at = spec.Evaluate(knot), above = spec.Evaluate((Float)(knot + h));
                double below2 = spec.Evaluate((Float)(knot - 2 * h)), above2 = spec.Evaluate((Float)(knot + 2 * h));
                // One sided derivatives of the two polynomials agree within the error of the finite differences
                double left = (3 * at - 4 * below + below2) / (2 * h), right = (-3 * at + 4 * above - above2) / (2 * h);
                EXPECT_NEAR(left, right, 5e-3);
                double leftSecond = (2 * at - 5 * below + 4 * below2 - spec.Evaluate((Float)(knot - 3 * h))) / (h * h);
                double rightSecond = (2 * at - 5 * above + 4 * above2 - spec.Evaluate((Float)(knot + 3 * h))) / (h * h);
                EXPECT_NEAR(leftSecond, rightSecond, 0.5);
            }
        }

        [TEST("SpragueSpectrum", "IntegralAndMaxValue")]
        public static void IntegralAndMaxValue()
        {
            Random random = new Random(9);
            Float[] v = new Float[16];
            for (int i = 0; i < v.Length; ++i)
            {
                v[i] = (Float)(0.2 + 0.7 * random.NextDouble());
            }
            foreach (bool extend in new bool[] { false, true })
            {
                SpragueSpectrum spec = new SpragueSpectrum(400, 20, v, extend);
                for (int k = 0; k < 30; ++k)
                {
                    double a = 360 + random.NextDouble() * 400, b = a + random.NextDouble() * (780 - a);
                    int n = 40000;
                    double sum = 0;
                    for (int i = 0; i < n; ++i)
                    {
                        sum += spec.Evaluate((Float)(a + (i + 0.5) * (b - a) / n));
                    }
                    EXPECT_NEAR(sum * (b - a) / n, spec.Integral((Float)a, (Float)b), 2e-4 * Math.Max(1.0, Math.Abs(sum * (b - a) / n)));
                }
                double scanned = 0;
                for (double lambda = 360; lambda <= 780; lambda += 0.01)
                {
                    scanned = Math.Max(scanned, spec.Evaluate((Float)lambda));
                }
                EXPECT_TRUE(spec.MaxValue() >= scanned - 1e-6);
                EXPECT_TRUE(spec.MaxValue() <= scanned * 1.02 + 1e-4);
            }
        }

        [TEST("SpragueSpectrum", "ParameterType")]
        public static void ParameterType()
        {
            ParsedParameter p = new ParsedParameter(new FileLoc());
            p.type = "sprague";
            p.name = "reflectance";
            foreach (Float f in new Float[] { 400, 500, 0.1f, 0.2f, 0.4f, 0.5f, 0.45f, 0.3f })
            {
                p.AddFloat(f);
            }
            TextureParameterDictionary d = new TextureParameterDictionary(new ParameterDictionary(new List<ParsedParameter>() { p }, RGBColorSpace.sRGB), new NamedTextures());
            Spectrum s = d.GetOneSpectrum("reflectance", null, SpectrumType.Albedo, new Allocator());
            EXPECT_TRUE(s is SpragueSpectrum);
            EXPECT_NEAR(0.4f, s.Evaluate(440), 1e-5);
            EXPECT_NEAR(0.3f, s.Evaluate(500), 1e-5);
        }
    }
}
