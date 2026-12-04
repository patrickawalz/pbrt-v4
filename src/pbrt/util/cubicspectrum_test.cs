// (not in pbrt-v4) cubicspectrum_test.cs

using System;
using testing;

namespace pbrt
{
    public static unsafe class CubicSpectrumTests
    {
        private static double Polynomial(double lambda)
        {
            double u = (lambda - 400) / 300;
            return 0.3 + 0.8 * u - 1.1 * u * u + 0.9 * u * u * u;
        }

        private static Float[] Knots(int count, Random random, bool geometric)
        {
            Float[] knots = new Float[count];
            double position = 400;
            for (int i = 0; i < count; ++i)
            {
                knots[i] = (Float)position;
                // Spacings from 1 nm to hundreds of nm, in the worst order for an elimination without a pivot
                position += geometric ? Math.Pow(1.6, i % 12) : 5 + 20 * random.NextDouble();
            }
            return knots;
        }

        [TEST("CubicSpectrum", "ReproducesCubicsOnIrregularKnots")]
        public static void ReproducesCubicsOnIrregularKnots()
        {
            Random random = new Random(5);
            foreach (bool geometric in new bool[] { false, true })
            {
                foreach (int count in new int[] { 4, 5, 9, 40 })
                {
                    Float[] l = Knots(count, random, geometric);
                    double first = l[0], last = l[count - 1];
                    // The polynomial is of the normalised wavelength over the range of the knots
                    Float[] v = new Float[count];
                    for (int i = 0; i < count; ++i)
                    {
                        v[i] = (Float)Polynomial(400 + 300 * (l[i] - first) / (last - first));
                    }
                    PiecewiseCubicSpectrum spec = new PiecewiseCubicSpectrum(l, v, false);
                    for (int k = 0; k < 400; ++k)
                    {
                        Float lambda = (Float)(first + random.NextDouble() * (last - first));
                        double expected = Polynomial(400 + 300 * (lambda - first) / (last - first));
                        EXPECT_NEAR(expected, spec.Evaluate(lambda), 3e-4);
                    }
                }
            }
        }

        [TEST("CubicSpectrum", "FewSamplesAreAParabolaALineAConstant")]
        public static void FewSamplesAreAParabolaALineAConstant()
        {
            Float[] l3 = { 400, 430, 500 };
            Float[] v3 = new Float[3];
            for (int i = 0; i < 3; ++i)
            {
                v3[i] = (Float)(0.2 + 0.001 * (l3[i] - 400) - 0.00001 * (l3[i] - 400) * (l3[i] - 400));
            }
            PiecewiseCubicSpectrum parabola = new PiecewiseCubicSpectrum(l3, v3, false);
            for (Float lambda = 400; lambda <= 500; lambda += 7)
            {
                EXPECT_NEAR(0.2 + 0.001 * (lambda - 400) - 0.00001 * (lambda - 400) * (lambda - 400), parabola.Evaluate(lambda), 1e-5);
            }
            PiecewiseCubicSpectrum line = new PiecewiseCubicSpectrum(new Float[] { 400, 500 }, new Float[] { 1, 3 }, false);
            EXPECT_NEAR(2.0, line.Evaluate(450), 1e-6);
            PiecewiseCubicSpectrum constant = new PiecewiseCubicSpectrum(new Float[] { 450 }, new Float[] { 0.7f }, false);
            EXPECT_NEAR(0.7, constant.Evaluate(450), 1e-6);
            EXPECT_EQ(0, constant.Evaluate(500));
        }

        [TEST("CubicSpectrum", "InterpolatesTheSamplesAndHasTheEdgesOfTheCaller")]
        public static void InterpolatesTheSamplesAndHasTheEdgesOfTheCaller()
        {
            Float[] l = { 400, 410, 435, 470, 480, 520 };
            Float[] v = { 0.1f, 0.9f, 0.4f, 0.5f, 0.05f, 0.3f };
            PiecewiseCubicSpectrum zero = new PiecewiseCubicSpectrum(l, v, false);
            PiecewiseCubicSpectrum extended = new PiecewiseCubicSpectrum(l, v, true);
            for (int i = 0; i < l.Length; ++i)
            {
                EXPECT_NEAR(v[i], zero.Evaluate(l[i]), 1e-6);
                EXPECT_NEAR(v[i], extended.Evaluate(l[i]), 1e-6);
            }
            EXPECT_EQ(0, zero.Evaluate(399));
            EXPECT_EQ(0, zero.Evaluate(521));
            EXPECT_NEAR(0.1, extended.Evaluate(300), 1e-6);
            EXPECT_NEAR(0.3, extended.Evaluate(800), 1e-6);
        }

        [TEST("CubicSpectrum", "RegularIsTheIrregularOnTheSameGrid")]
        public static void RegularIsTheIrregularOnTheSameGrid()
        {
            Random random = new Random(9);
            int count = 81;
            Float[] l = new Float[count];
            Float[] v = new Float[count];
            for (int i = 0; i < count; ++i)
            {
                l[i] = 380 + 5 * i;
                v[i] = (Float)(0.5 + 0.4 * Math.Sin(i * 0.37) * Math.Exp(-i * 0.01));
            }
            PiecewiseCubicSpectrum irregular = new PiecewiseCubicSpectrum(l, v, true);
            RegularCubicSpectrum regular = new RegularCubicSpectrum(380, 5, v, true);
            for (int k = 0; k < 2000; ++k)
            {
                Float lambda = (Float)(370 + 450 * random.NextDouble());
                EXPECT_NEAR(irregular.Evaluate(lambda), regular.Evaluate(lambda), 2e-5);
            }
            EXPECT_NEAR(irregular.MaxValue(), regular.MaxValue(), 1e-5);
        }

        // The tabulated CIE Y function at 1 nm, from the samples at every step nm: the error of the cubic against the linear
        [TEST("CubicSpectrum", "CIEYFromCoarseSamplesBeatsLinear")]
        public static void CIEYFromCoarseSamplesBeatsLinear()
        {
            DenselySampledSpectrum y = Spectra.Y();
            foreach (int step in new int[] { 5, 10, 20 })
            {
                int count = (830 - 360) / step + 1;
                Float[] l = new Float[count];
                Float[] v = new Float[count];
                for (int i = 0; i < count; ++i)
                {
                    l[i] = 360 + step * i;
                    v[i] = y.Evaluate(l[i]);
                }
                PiecewiseLinearSpectrum linear = new PiecewiseLinearSpectrum(l, v);
                PiecewiseCubicSpectrum cubic = new PiecewiseCubicSpectrum(l, v, false);
                RegularCubicSpectrum regular = new RegularCubicSpectrum(360, step, v, false);
                double linearError = 0, cubicError = 0, regularError = 0;
                for (int nm = 360; nm <= 360 + step * (count - 1); ++nm)
                {
                    double reference = y.Evaluate(nm);
                    linearError = Math.Max(linearError, Math.Abs(linear.Evaluate(nm) - reference));
                    cubicError = Math.Max(cubicError, Math.Abs(cubic.Evaluate(nm) - reference));
                    regularError = Math.Max(regularError, Math.Abs(regular.Evaluate(nm) - reference));
                }
                Console.WriteLine($"CIE Y from every {step} nm: max error linear {linearError:E3}, not-a-knot cubic {cubicError:E3}, regular cubic {regularError:E3}");
                EXPECT_LT(cubicError, linearError);
                EXPECT_NEAR(cubicError, regularError, 1e-5);
            }
        }

        [TEST("CubicSpectrum", "MaxValueIsTheMaximumOfTheCubic")]
        public static void MaxValueIsTheMaximumOfTheCubic()
        {
            // A step rings: the cubic is above the samples
            Float[] v = { 0, 0, 0, 0, 1, 1, 1, 1 };
            RegularCubicSpectrum regular = new RegularCubicSpectrum(400, 10, v, false);
            double dense = 0;
            for (double lambda = 400; lambda <= 470; lambda += 0.01)
            {
                dense = Math.Max(dense, regular.Evaluate((Float)lambda));
            }
            EXPECT_GT(dense, 1.0);
            EXPECT_GE(regular.MaxValue(), dense - 1e-6);
            EXPECT_NEAR(dense, regular.MaxValue(), 2e-3);

            Float[] l = { 400, 410, 425, 440, 445, 470, 520, 530 };
            PiecewiseCubicSpectrum irregular = new PiecewiseCubicSpectrum(l, v, false);
            dense = 0;
            for (double lambda = 400; lambda <= 530; lambda += 0.01)
            {
                dense = Math.Max(dense, irregular.Evaluate((Float)lambda));
            }
            EXPECT_GE(irregular.MaxValue(), dense - 1e-6);
            EXPECT_NEAR(dense, irregular.MaxValue(), 2e-3);
        }

        [TEST("CubicSpectrum", "SampleIsEvaluate")]
        public static void SampleIsEvaluate()
        {
            Float[] l = { 380, 420, 480, 560, 640, 720, 780 };
            Float[] v = { 0.2f, 0.4f, 0.9f, 0.5f, 0.3f, 0.6f, 0.1f };
            PiecewiseCubicSpectrum spec = new PiecewiseCubicSpectrum(l, v, true);
            SampledWavelengths swl = SampledWavelengths.SampleVisible(0.3f);
            SampledSpectrum s = spec.Sample(swl);
            for (int i = 0; i < NSpectrumSamples; ++i)
            {
                EXPECT_EQ(spec.Evaluate(swl[i]), s[i]);
            }
        }

        // A step and a narrow peak: the plain spline rings (and goes below zero), the limited one stays between the samples of each interval
        [TEST("CubicSpectrum", "MonotoneLimiterDoesNotRing")]
        public static void MonotoneLimiterDoesNotRing()
        {
            Float[] v = new Float[] { 0, 0, 0, 1, 1, 1, 0, 0, 0.3f, 0.3f, 0, 0 };
            Float[] l = new Float[v.Length];
            for (int i = 0; i < v.Length; ++i)
            {
                l[i] = 400 + 20 * i;
            }
            PiecewiseCubicSpectrum plain = new PiecewiseCubicSpectrum(l, v, false);
            PiecewiseCubicSpectrum limited = new PiecewiseCubicSpectrum(l, v, false, true);
            RegularCubicSpectrum regularLimited = new RegularCubicSpectrum(400, 20, v, false, true);
            double lowestPlain = 0;
            for (Float lambda = 400; lambda <= l[v.Length - 1]; lambda += 0.25f)
            {
                lowestPlain = Math.Min(lowestPlain, plain.Evaluate(lambda));
                int i = Math.Min((int)((lambda - 400) / 20), v.Length - 2);
                Float low = Math.Min(v[i], v[i + 1]), high = Math.Max(v[i], v[i + 1]);
                EXPECT_TRUE(limited.Evaluate(lambda) >= low - 1e-5f);
                EXPECT_TRUE(limited.Evaluate(lambda) <= high + 1e-5f);
                EXPECT_NEAR(limited.Evaluate(lambda), regularLimited.Evaluate(lambda), 1e-5);
            }
            EXPECT_TRUE(lowestPlain < -0.01);
            EXPECT_TRUE(limited.MaxValue() <= 1 + 1e-5);
            // It still interpolates the samples, and it is continuous
            for (int i = 0; i < v.Length; ++i)
            {
                EXPECT_NEAR(v[i], limited.Evaluate(l[i]), 1e-6);
            }
        }

        // Smooth monotone data: the limiter leaves the not-a-knot spline alone where its slopes are within bounds
        [TEST("CubicSpectrum", "MonotoneLimiterKeepsSmoothData")]
        public static void MonotoneLimiterKeepsSmoothData()
        {
            Float[] l = new Float[12];
            Float[] v = new Float[12];
            for (int i = 0; i < 12; ++i)
            {
                l[i] = 400 + 25 * i;
                v[i] = (Float)(0.1 + 0.8 * (1 - Math.Exp(-i * 0.25)));
            }
            PiecewiseCubicSpectrum plain = new PiecewiseCubicSpectrum(l, v, false);
            PiecewiseCubicSpectrum limited = new PiecewiseCubicSpectrum(l, v, false, true);
            for (Float lambda = 400; lambda <= 675; lambda += 1)
            {
                EXPECT_NEAR(plain.Evaluate(lambda), limited.Evaluate(lambda), 2e-3);
            }
        }
    }
}
