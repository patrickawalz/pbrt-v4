// (not in pbrt-v4) glintslopes_test.cs
//
// The glints of a normal map in slope space (glintslopes.cs): the slopes that are sampled have the density that is evaluated; the clamped
// distribution with its estimated tail has the mean of the whole distribution; a flat map on a curved surface has the slopes of the curvature;
// and the scattering function of the "glint" material with it keeps its energy, samples what it evaluates, and has the same value with the
// clamp as without.

using System;
using testing;

namespace pbrt
{
    public static unsafe class GlintSlopesTests
    {
        private static Image Bumps(int size, double slope)
        {
            Image image = new Image(PixelFormat.Float, new Point2i(size, size), new string[] { "R", "G", "B" });
            for (int y = 0; y < size; ++y)
            {
                for (int x = 0; x < size; ++x)
                {
                    double u = 2 * Math.PI * x / size, v = 2 * Math.PI * y / size;
                    double sx = slope * (Math.Sin(3 * u + 0.7) * Math.Cos(2 * v) + 0.6 * Math.Cos(7 * u - 5 * v + 0.2) + 0.35 * Math.Sin(11 * v + 4 * u));
                    double sy = slope * (Math.Cos(2 * u - 0.4) * Math.Sin(5 * v + 1.1) + 0.6 * Math.Sin(6 * u + 8 * v) + 0.35 * Math.Cos(13 * u - 3 * v));
                    Set(image, x, y, -sx, -sy, 1);
                }
            }
            return image;
        }

        private static Image Flat(int size)
        {
            Image image = new Image(PixelFormat.Float, new Point2i(size, size), new string[] { "R", "G", "B" });
            for (int y = 0; y < size; ++y)
            {
                for (int x = 0; x < size; ++x)
                {
                    Set(image, x, y, 0, 0, 1);
                }
            }
            return image;
        }

        private static void Set(Image image, int x, int y, double nx, double ny, double nz)
        {
            double length = Math.Sqrt(nx * nx + ny * ny + nz * nz);
            image.SetChannel(new Point2i(x, y), 0, (Float)(0.5 * (nx / length + 1)));
            image.SetChannel(new Point2i(x, y), 1, (Float)(0.5 * (ny / length + 1)));
            image.SetChannel(new Point2i(x, y), 2, (Float)(0.5 * (nz / length + 1)));
        }

        // The slopes that are sampled have the density that is evaluated without a clamp (by bins of the plane of slopes), and with the clamp
        // the density with its estimated tail has, bin by bin, the integral of the density without a clamp
        [TEST("GlintSlopes", "SamplesAndTailHaveTheDensity")]
        public static void SamplesAndTailHaveTheDensity()
        {
            PositionNormalManifold manifold = new PositionNormalManifold(Bumps(64, 0.22));
            GlintFootprint[] footprints =
            {
                new GlintFootprint(20.3, 31.7, 5.5, 1.0, -1.5, 4.0),
                new GlintFootprint(62.9, 1.2, 3.0, 0.0, 0.0, 3.0),
                new GlintFootprint(40.4, 12.6, 0.3, 0.05, -0.1, 0.25),
            };
            for (int test = 0; test < 4 * footprints.Length; ++test)
            {
                GlintFootprint footprint = footprints[test % footprints.Length];
                int kind = test / footprints.Length;
                // (smooth facets; smooth facets on a curved surface; rough facets; rough facets on a curved surface)
                double alpha = kind < 2 ? 0 : 0.03;
                GlintCurvature curvature = (kind == 1 || kind == 3)
                                               ? new GlintCurvature(footprint.cx + 0.4, footprint.cy - 0.3, 0.02, 0.004, -0.006, 0.015)
                                               : new GlintCurvature(footprint.cx, footprint.cy, 0, 0, 0, 0);
                GlintSlopeQuery whole = manifold.Prepare(footprint, curvature, alpha, 1);
                GlintSlopeQuery clamped = manifold.Prepare(footprint, curvature, alpha, 0.95);
                RNG rng = new RNG(5);
                const int count = 400000, bins = 12;
                double[] sx = new double[count], sy = new double[count];
                double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
                for (int i = 0; i < count; ++i)
                {
                    manifold.SampleSlopes(whole, new Point2f(rng.Uniform<Float>(), rng.Uniform<Float>()),
                                          new Point2f(rng.Uniform<Float>(), rng.Uniform<Float>()), out sx[i], out sy[i]);
                }
                // The range of the bins: all the slopes of smooth facets, and for rough ones the slopes but for their far tail
                double[] sortedX = (double[])sx.Clone(), sortedY = (double[])sy.Clone();
                Array.Sort(sortedX);
                Array.Sort(sortedY);
                int skip = alpha > 0 ? count / 50 : 0;
                minX = sortedX[skip];
                maxX = sortedX[count - 1 - skip];
                minY = sortedY[skip];
                maxY = sortedY[count - 1 - skip];
                double padX = 0.02 * (maxX - minX), padY = 0.02 * (maxY - minY);
                minX -= padX;
                maxX += padX;
                minY -= padY;
                maxY += padY;
                double[] sampled = new double[bins * bins];
                double within = 0;
                for (int i = 0; i < count; ++i)
                {
                    if (sx[i] < minX || sx[i] >= maxX || sy[i] < minY || sy[i] >= maxY)
                    {
                        continue;
                    }
                    int bx = Math.Min((int)((sx[i] - minX) / (maxX - minX) * bins), bins - 1), by = Math.Min((int)((sy[i] - minY) / (maxY - minY) * bins), bins - 1);
                    sampled[by * bins + bx] += 1.0 / count;
                    within += 1.0 / count;
                }
                const int perBin = 1500;
                double binArea = (maxX - minX) * (maxY - minY) / (bins * bins);
                double total = 0, totalClamped = 0, totalReported = 0, worst = 0, worstTail = 0;
                for (int bin = 0; bin < bins * bins; ++bin)
                {
                    double integral = 0, squares = 0, estimate = 0, estimateSquares = 0;
                    for (int i = 0; i < perBin; ++i)
                    {
                        double hx = minX + (bin % bins + rng.Uniform<Float>()) / bins * (maxX - minX);
                        double hy = minY + (bin / bins + rng.Uniform<Float>()) / bins * (maxY - minY);
                        double value = manifold.EvaluateSlopes(whole, hx, hy, true) * binArea;
                        EXPECT_TRUE(value >= 0 && !double.IsInfinity(value));
                        integral += value / perBin;
                        squares += value * value / perBin;
                        if (alpha > 0)
                        {
                            // (the same slope: the difference is the estimate of the tail less the tail)
                            double withTail = manifold.EvaluateSlopes(clamped, hx, hy, true) * binArea;
                            double reported = manifold.EvaluateSlopes(clamped, hx, hy, false) * binArea;
                            EXPECT_TRUE(withTail >= 0 && reported > 0);
                            estimate += (withTail - value) / perBin;
                            estimateSquares += (withTail - value) * (withTail - value) / perBin;
                            totalClamped += withTail / perBin;
                            totalReported += reported / perBin;
                        }
                    }
                    total += integral;
                    double error = Math.Sqrt(Math.Max(0.0, squares - integral * integral) / perBin + sampled[bin] / count);
                    worst = Math.Max(worst, Math.Abs(sampled[bin] - integral) / (error + 2e-4));
                    if (alpha > 0)
                    {
                        double tailError = Math.Sqrt(Math.Max(0.0, estimateSquares - estimate * estimate) / perBin);
                        worstTail = Math.Max(worstTail, Math.Abs(estimate) / (tailError + 1e-5));
                    }
                }
                Console.WriteLine("footprint at " + footprint.cx + ", " + footprint.cy + ", kind " + kind + ": the density integrates to " + total + " over the bins, which hold " +
                                  within + " of the samples; the worst bin is off by " + worst + " sigma; with the clamp " + totalClamped +
                                  " (worst bin of the tail: " + worstTail + " sigma); the reported density integrates to " + totalReported);
                EXPECT_NEAR(within, total, 0.02);
                EXPECT_LT(worst, alpha > 0 ? 5.0 : 6.0);
                if (alpha > 0)
                {
                    EXPECT_NEAR(total, totalClamped, 0.01);
                    EXPECT_LT(worstTail, 5.0);
                }
            }
        }

        // A flat map on a curved surface: every texel has the slope of the curvature there, so the density of smooth facets is the footprint
        // over the determinant of the curvature, where the footprint has the slope; and that of rough facets is the same with the GGX
        // distribution of slopes over it (here by a quadrature over the footprint)
        [TEST("GlintSlopes", "FlatMapOnACurvedSurface")]
        public static void FlatMapOnACurvedSurface()
        {
            PositionNormalManifold manifold = new PositionNormalManifold(Flat(32));
            GlintFootprint footprint = new GlintFootprint(11.3, 17.6, 2.5, 0.5, -0.4, 1.75);
            double c00 = 0.02, c01 = 0.004, c10 = -0.006, c11 = 0.015;
            double ox = 11.0, oy = 18.1;
            GlintCurvature curvature = new GlintCurvature(ox, oy, c00, c01, c10, c11);
            double determinant = c00 * c11 - c01 * c10;
            GlintSlopeQuery smooth = manifold.Prepare(footprint, curvature, 0, 1);
            RNG rng = new RNG(9);
            for (int i = 0; i < 2000; ++i)
            {
                // The slope of a point of the map near the footprint
                double x = footprint.cx + 4 * (2 * rng.Uniform<Float>() - 1), y = footprint.cy + 3 * (2 * rng.Uniform<Float>() - 1);
                double hx = c00 * (x - ox) + c01 * (y - oy), hy = c10 * (x - ox) + c11 * (y - oy);
                double expected = footprint.Kernel(x, y) / Math.Abs(determinant);
                double value = manifold.EvaluateSlopes(smooth, hx, hy, true);
                // (not at the edge of the footprint, where a rounding decides)
                double s = footprint.i00 * (x - footprint.cx) + footprint.i01 * (y - footprint.cy);
                double t = footprint.i10 * (x - footprint.cx) + footprint.i11 * (y - footprint.cy);
                if (Math.Abs(Math.Abs(s) - 1) < 1e-3 || Math.Abs(Math.Abs(t) - 1) < 1e-3)
                {
                    continue;
                }
                EXPECT_NEAR(expected, value, 1e-6 * (1 + expected));
            }
            double alpha = 0.01;
            GlintSlopeQuery rough = manifold.Prepare(footprint, curvature, alpha, 1);
            for (int i = 0; i < 20; ++i)
            {
                double hx = 0.08 * (2 * rng.Uniform<Float>() - 1), hy = 0.06 * (2 * rng.Uniform<Float>() - 1);
                // (the mean over the footprint, by the midpoints of a grid over the parallelogram)
                const int n = 600;
                double sum = 0;
                for (int a = 0; a < n; ++a)
                {
                    for (int b = 0; b < n; ++b)
                    {
                        double s = -1 + (2 * a + 1.0) / n, t = -1 + (2 * b + 1.0) / n;
                        double x = footprint.cx + s * footprint.ax + t * footprint.bx, y = footprint.cy + s * footprint.ay + t * footprint.by;
                        sum += SlopeSpace.Distribution(c00 * (x - ox) + c01 * (y - oy) - hx, c10 * (x - ox) + c11 * (y - oy) - hy, alpha);
                    }
                }
                double expected = sum / ((double)n * n);
                double value = manifold.EvaluateSlopes(rough, hx, hy, true);
                EXPECT_NEAR(expected, value, 2e-3 * expected + 1e-9);
            }
        }

        private static GlintBxDF Conductor(PositionNormalManifold manifold, GlintFootprint footprint, GlintCurvature curvature, double alpha, double clamp,
                                           Float k, int bounces)
        {
            GlintBxDF bxdf = new GlintBxDF(manifold, footprint, alpha, new SampledSpectrum(1f), new SampledSpectrum(k), bounces);
            bxdf.UseSlopes(manifold.Prepare(footprint, curvature, alpha, clamp));
            return bxdf;
        }

        private static void Albedo(GlintBxDF bxdf, Vector3f wo, int count, ref RNG rng, out double albedo, out double error, out double lost)
        {
            double sum = 0, squares = 0;
            int lostCount = 0;
            for (int i = 0; i < count; ++i)
            {
                pstd.optional<BSDFSample> bs = bxdf.Sample_f(wo, rng.Uniform<Float>(), new Point2f(rng.Uniform<Float>(), rng.Uniform<Float>()),
                                                             TransportMode.Importance, BxDFReflTransFlags.All);
                if (!bs || !(bs.value().pdf > 0))
                {
                    ++lostCount;
                    continue;
                }
                BSDFSample s = bs.value();
                double value = s.f.Average() * AbsCosTheta(s.wi) / s.pdf;
                EXPECT_TRUE(value >= 0 && !double.IsInfinity(value));
                if (!s.IsSpecular())
                {
                    // (the density that a sample reports is the one that PDF gives)
                    EXPECT_NEAR(1.0, bxdf.PDF(wo, s.wi, TransportMode.Importance, BxDFReflTransFlags.All) / s.pdf, 1e-4);
                }
                sum += value;
                squares += value * value;
            }
            albedo = sum / count;
            error = Math.Sqrt(Math.Max(0.0, squares / count - albedo * albedo) / count);
            lost = (double)lostCount / count;
        }

        // The integral of f cos over the directions, by directions that are uniform over the hemisphere
        private static void Integral(GlintBxDF bxdf, Vector3f wo, int count, ref RNG rng, out double integral, out double error)
        {
            double sum = 0, squares = 0;
            for (int i = 0; i < count; ++i)
            {
                Vector3f wi = SampleUniformHemisphere(new Point2f(rng.Uniform<Float>(), rng.Uniform<Float>()));
                double value = bxdf.f(wo, wi, TransportMode.Importance).Average() * wi.z * 2 * Math.PI;
                EXPECT_TRUE(value >= 0 && !double.IsInfinity(value));
                sum += value;
                squares += value * value;
            }
            integral = sum / count;
            error = Math.Sqrt(Math.Max(0.0, squares / count - integral * integral) / count);
        }

        // The scattering function with the slope-space distribution: one facet alone is a BxDF in closed form whose Sample_f, PDF and f agree
        // (smooth facets, and rough ones without a clamp); with the walk a conductor that reflects everything loses nothing; and with the
        // clamp the samples have the same mean weight, and f (an estimate) the same integral, as without
        [TEST("GlintSlopes", "ScatteringFunction")]
        public static void ScatteringFunction()
        {
            PositionNormalManifold manifold = new PositionNormalManifold(Bumps(64, 0.22));
            GlintFootprint footprint = new GlintFootprint(20.3, 31.7, 6.5, 1.0, -1.5, 6.0);
            GlintCurvature curvature = new GlintCurvature(20.0, 32.0, 0.01, 0.002, -0.003, 0.008);
            BxDFCheckOptions options = new BxDFCheckOptions();
            options.samples = 150000;
            options.pairs = 6000;
            BxDFCheckResult smooth = BxDFCheck.Run(Conductor(manifold, footprint, curvature, 0, 1, 3.5f, 1), "slope-space glint, smooth facets", options);
            BxDFCheck.Expect(smooth, "slope-space glint, smooth facets", 5e-2, 1.005, 5, 0.5);
            // (without a clamp a query visits every triangle of the footprint: a smaller one)
            GlintFootprint small = new GlintFootprint(20.3, 31.7, 2.2, 0.4, -0.5, 2.0);
            options.samples = 40000;
            options.pairs = 2000;
            BxDFCheckResult rough = BxDFCheck.Run(Conductor(manifold, small, curvature, 0.05, 1, 3.5f, 1), "slope-space glint, rough facets", options);
            BxDFCheck.Expect(rough, "slope-space glint, rough facets", 2e-3, 1.005, 5, 0.5);

            RNG rng = new RNG(31);
            foreach (Float cosine in new Float[] { 0.95f, 0.5f, 0.2f })
            {
                Vector3f wo = new Vector3f(SafeSqrt(1 - cosine * cosine) * 0.8f, SafeSqrt(1 - cosine * cosine) * 0.6f, cosine);
                foreach (double alpha in new double[] { 0, 0.05 })
                {
                    Albedo(Conductor(manifold, small, curvature, alpha, 1, 3000f, 64), wo, 60000, ref rng, out double walk, out double walkError,
                           out double walkLost);
                    Console.WriteLine("cos " + cosine + ", roughness " + alpha + ": with the walk " + walk + " +- " + walkError + " (lost: " + walkLost + ")");
                    EXPECT_NEAR(1.0, walk, 2e-3 + walkLost);
                }
                // One facet, without the clamp and with it: the mean weight of the samples, and the integral of f
                Albedo(Conductor(manifold, small, curvature, 0.05, 1, 3000f, 1), wo, 100000, ref rng, out double whole, out double wholeError,
                       out double wholeLost);
                Albedo(Conductor(manifold, small, curvature, 0.05, 0.95, 3000f, 1), wo, 100000, ref rng, out double clamped, out double clampedError,
                       out double clampedLost);
                Integral(Conductor(manifold, small, curvature, 0.05, 1, 3000f, 1), wo, 200000, ref rng, out double wholeIntegral,
                         out double wholeIntegralError);
                Integral(Conductor(manifold, small, curvature, 0.05, 0.95, 3000f, 1), wo, 200000, ref rng, out double clampedIntegral,
                         out double clampedIntegralError);
                Console.WriteLine("cos " + cosine + ": one rough facet, by the samples " + whole + " +- " + wholeError + ", with the clamp " + clamped + " +- " +
                                  clampedError + "; by the integral of f " + wholeIntegral + " +- " + wholeIntegralError + ", with the clamp " +
                                  clampedIntegral + " +- " + clampedIntegralError);
                EXPECT_LT(Math.Abs(whole - clamped), 5 * Math.Sqrt(wholeError * wholeError + clampedError * clampedError) + 1e-4);
                EXPECT_LT(Math.Abs(wholeIntegral - clampedIntegral),
                          5 * Math.Sqrt(wholeIntegralError * wholeIntegralError + clampedIntegralError * clampedIntegralError) + 1e-4);
                EXPECT_LT(Math.Abs(whole - wholeIntegral), 5 * Math.Sqrt(wholeError * wholeError + wholeIntegralError * wholeIntegralError) + 1e-4);
            }
        }
    }
}
