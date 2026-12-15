// (not in pbrt-v4) slopespace_test.cs
//
// The slope-space integrals of specular next event estimation (slopespace.cs): the closed form of the integral of the GGX distribution of slopes
// over a triangle against a numerical quadrature, and the sampling of a triangle against its density (the mean of 1 / density is the area of the
// triangle, the mean of the distribution / density is the integral, and the density that Sample reports is the one that Density gives).

using System;
using testing;

namespace pbrt
{
    public static unsafe class SlopeSpaceTests
    {
        static double Quadrature(double x0, double y0, double x1, double y1, double x2, double y2, double alpha, int n)
        {
            double area = Math.Abs(SlopeSpace.SignedArea(x0, y0, x1, y1, x2, y2));
            double sum = 0;
            // (the midpoints of the n * n small triangles of the triangle)
            for (int i = 0; i < n; ++i)
            {
                for (int j = 0; j < n - i; ++j)
                {
                    for (int half = 0; half < 2; ++half)
                    {
                        if (half == 1 && j >= n - i - 1)
                        {
                            continue;
                        }
                        double b1 = (i + (half == 0 ? 1.0 / 3 : 2.0 / 3)) / n, b2 = (j + (half == 0 ? 1.0 / 3 : 2.0 / 3)) / n;
                        double b0 = 1 - b1 - b2;
                        sum += SlopeSpace.Distribution(b0 * x0 + b1 * x1 + b2 * x2, b0 * y0 + b1 * y1 + b2 * y2, alpha);
                    }
                }
            }
            return sum * area / ((double)n * n);
        }

        [TEST("SlopeSpace", "IntegralIsTheQuadrature")]
        public static void IntegralIsTheQuadrature()
        {
            Random random = new Random(7);
            double worst = 0;
            for (int trial = 0; trial < 60; ++trial)
            {
                double alpha = Math.Pow(10, -2.5 + 2.5 * random.NextDouble());
                // (triangles of the size of the distribution, around it or off it)
                double size = alpha * Math.Pow(10, -1 + 2 * random.NextDouble());
                double cx = alpha * 3 * (random.NextDouble() - 0.5), cy = alpha * 3 * (random.NextDouble() - 0.5);
                double x0 = cx + size * (random.NextDouble() - 0.5), y0 = cy + size * (random.NextDouble() - 0.5);
                double x1 = cx + size * (random.NextDouble() - 0.5), y1 = cy + size * (random.NextDouble() - 0.5);
                double x2 = cx + size * (random.NextDouble() - 0.5), y2 = cy + size * (random.NextDouble() - 0.5);
                double closed = SlopeSpace.Integral(x0, y0, x1, y1, x2, y2, alpha);
                double numeric = Quadrature(x0, y0, x1, y1, x2, y2, alpha, 600);
                double error = Math.Abs(closed - numeric) / Math.Max(numeric, 1e-300);
                worst = Math.Max(worst, error);
                EXPECT_LT(error, 2e-3, "trial " + trial + ": closed form " + closed + ", quadrature " + numeric + ", alpha " + alpha);
            }
            // (the whole plane: 1)
            double whole = SlopeSpace.Integral(-1e6, -1e6, 2e6, -1e6, -1e6, 2e6, 0.3);
            Console.WriteLine("slope integral: worst relative difference to the quadrature " + worst.ToString("E2") + "; a triangle that holds nearly the whole plane " +
                              whole.ToString("F6"));
            EXPECT_LT(Math.Abs(whole - 1), 1e-4);
        }

        [TEST("SlopeSpace", "SamplingHasItsDensity")]
        public static void SamplingHasItsDensity()
        {
            bool saved = SlopeSpace.projected;
            SlopeSpace.projected = false;
            SamplingCheck("uniform in the spherical triangle");
            SlopeSpace.projected = saved;
        }

        [TEST("SlopeSpace", "ProjectedSamplingHasItsDensity")]
        public static void ProjectedSamplingHasItsDensity()
        {
            bool saved = SlopeSpace.projected;
            SlopeSpace.projected = true;
            SamplingCheck("in proportion to the distribution");
            SlopeSpace.projected = saved;
        }

        static void SamplingCheck(string name)
        {
            Random random = new Random(11);
            double worstArea = 0, worstIntegral = 0;
            for (int trial = 0; trial < 30; ++trial)
            {
                double alpha = Math.Pow(10, -2.5 + 2.5 * random.NextDouble());
                double size = alpha * Math.Pow(10, -1 + 2 * random.NextDouble());
                double cx = alpha * 2 * (random.NextDouble() - 0.5), cy = alpha * 2 * (random.NextDouble() - 0.5);
                double x0 = cx + size * (random.NextDouble() - 0.5), y0 = cy + size * (random.NextDouble() - 0.5);
                double x1 = cx + size * (random.NextDouble() - 0.5), y1 = cy + size * (random.NextDouble() - 0.5);
                double x2 = cx + size * (random.NextDouble() - 0.5), y2 = cy + size * (random.NextDouble() - 0.5);
                double area = Math.Abs(SlopeSpace.SignedArea(x0, y0, x1, y1, x2, y2));
                double integral = SlopeSpace.Integral(x0, y0, x1, y1, x2, y2, alpha);
                double sumArea = 0, sumIntegral = 0, sumArea2 = 0, sumIntegral2 = 0;
                int count = 200000;
                int failed = 0;
                for (int k = 0; k < count; ++k)
                {
                    if (!SlopeSpace.Sample(x0, y0, x1, y1, x2, y2, alpha, random.NextDouble(), random.NextDouble(), out double b0, out double b1, out double b2,
                                           out double density))
                    {
                        ++failed;
                        continue;
                    }
                    double again = SlopeSpace.Density(x0, y0, x1, y1, x2, y2, alpha, b0, b1, b2);
                    EXPECT_LT(Math.Abs(again - density), 1e-9 * density);
                    double value = SlopeSpace.Distribution(b0 * x0 + b1 * x1 + b2 * x2, b0 * y0 + b1 * y1 + b2 * y2, alpha) / density;
                    sumArea += 1 / density;
                    sumArea2 += 1 / (density * density);
                    sumIntegral += value;
                    sumIntegral2 += value * value;
                }
                EXPECT_EQ(failed, 0, "samples that failed, trial " + trial);
                double meanArea = sumArea / count, meanIntegral = sumIntegral / count;
                double errorArea = Math.Sqrt(Math.Max(0, sumArea2 / count - meanArea * meanArea) / count);
                double errorIntegral = Math.Sqrt(Math.Max(0, sumIntegral2 / count - meanIntegral * meanIntegral) / count);
                worstArea = Math.Max(worstArea, Math.Abs(meanArea - area) / area);
                worstIntegral = Math.Max(worstIntegral, Math.Abs(meanIntegral - integral) / integral);
                EXPECT_LT(Math.Abs(meanArea - area), 5 * errorArea + 1e-6 * area, "trial " + trial + ": the mean of 1 / density " + meanArea + ", the area " + area);
                EXPECT_LT(Math.Abs(meanIntegral - integral), 5 * errorIntegral + 1e-6 * integral,
                          "trial " + trial + ": the mean of the distribution / density " + meanIntegral + ", the integral " + integral);
            }
            Console.WriteLine("slope sampling, " + name + ": worst relative difference of the area " + worstArea.ToString("E2") + ", of the integral " +
                              worstIntegral.ToString("E2"));
        }
    }
}
