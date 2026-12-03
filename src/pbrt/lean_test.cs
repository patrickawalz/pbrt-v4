// (not in pbrt-v4) lean_test.cs
//
// Tests of LEAN and LEADR mapping (lean.cs, leadr.cs, docs/lean-leadr.md): the moments filter linearly so the footprint keeps the
// spread of the normals that its mean hides, and the BRDF of the footprint of a height map is normalised, sampled and
// evaluated consistently.

using System;
using testing;

namespace pbrt
{
    public static unsafe class LeanTests
    {
        private static Image MakeStripedNormalMap(Float slope)
        {
            // Texels that alternate between the slopes +slope and -slope along x
            Image image = new Image(PixelFormat.Float, new Point2i(16, 16), new string[] { "R", "G", "B" });
            for (int y = 0; y < 16; ++y)
            {
                for (int x = 0; x < 16; ++x)
                {
                    Float sign = (x % 2 == 0) ? 1 : -1;
                    Vector3f n = pbrt.Normalize(new Vector3f(sign * slope, 0, 1));
                    image.SetChannel(new Point2i(x, y), 0, 0.5f * (n.x + 1));
                    image.SetChannel(new Point2i(x, y), 1, 0.5f * (n.y + 1));
                    image.SetChannel(new Point2i(x, y), 2, 0.5f * (n.z + 1));
                }
            }
            return image;
        }

        [TEST("Lean", "FootprintKeepsTheSpreadOfTheNormals")]
        public static void FootprintKeepsTheSpreadOfTheNormals()
        {
            LeanMap map = new LeanMap(MakeStripedNormalMap(0.5f));
            // At the centre of a texel, the footprint of the texel: the normal of the texel, no spread
            LeanSample fine = map.Lookup(new Point2f(0.5f / 16, 1 - 0.5f / 16), 0, 0, 0, 0);
            EXPECT_NEAR(0.5, fine.bx, 1e-4);
            EXPECT_NEAR(0, fine.sxx, 1e-4);
            // Over the whole map: the mean slope is zero, the covariance is the square of the slope
            LeanSample coarse = map.Lookup(new Point2f(0.5f, 0.5f), 1, 0, 0, 1);
            EXPECT_NEAR(0, coarse.bx, 1e-4);
            EXPECT_NEAR(0.25, coarse.sxx, 1e-4);
            EXPECT_NEAR(0, coarse.syy, 1e-4);
            // The averaged normal alone would be flat: the roughness added is that of the slopes
            EXPECT_NEAR(Math.Sqrt(0.01 + 0.5), LeanMap.Widen(0.1f, 2 * coarse.sxx), 1e-4);
        }

        [TEST("Lean", "LevelsDownToOneTexel")]
        public static void LevelsDownToOneTexel()
        {
            Image image = new Image(PixelFormat.Float, new Point2i(5, 3), new string[] { "R", "G", "B" });
            for (int y = 0; y < 3; ++y)
            {
                for (int x = 0; x < 5; ++x)
                {
                    image.SetChannel(new Point2i(x, y), 0, 0.5f);
                    image.SetChannel(new Point2i(x, y), 1, 0.5f);
                    image.SetChannel(new Point2i(x, y), 2, 1f);
                }
            }
            LeanMap map = new LeanMap(image);
            EXPECT_EQ(4, map.LevelCount());
            LeanSample s = map.Lookup(new Point2f(0.3f, 0.7f), 4, 0, 0, 4);
            EXPECT_NEAR(0, s.bx, 1e-5);
            EXPECT_NEAR(0, s.sxx, 1e-5);
        }

        private static LeadrBxDF MakeLeadr(double meanX, double meanY, double xx, double xy, double yy)
        {
            return new LeadrBxDF(meanX, meanY, xx, xy, yy, new SampledSpectrum(1f), new SampledSpectrum(3f));
        }

        private static Vector3f Direction(double theta, double phi)
        {
            return new Vector3f((Float)(Math.Sin(theta) * Math.Cos(phi)), (Float)(Math.Sin(theta) * Math.Sin(phi)), (Float)Math.Cos(theta));
        }

        [TEST("Leadr", "CenteredShadowingIsTheBeckmannOne")]
        public static void CenteredShadowingIsTheBeckmannOne()
        {
            double alpha = 0.4;
            LeadrBxDF bxdf = MakeLeadr(0, 0, 0.5 * alpha * alpha, 0, 0.5 * alpha * alpha);
            for (int i = 1; i < 9; ++i)
            {
                double theta = i * 0.17;
                double a = 1 / (Math.Tan(theta) * alpha);
                double lambda = 0.5 * (pbrt.Erf(a) - 1) + Math.Exp(-a * a) / (2 * a * Math.Sqrt(Math.PI));
                EXPECT_NEAR(1 / (1 + lambda), bxdf.Masking(Direction(theta, 0.7)), 1e-5);
            }
        }

        [TEST("Leadr", "VisibleNormalsAreNormalised")]
        public static void VisibleNormalsAreNormalised()
        {
            double[][] cases =
            {
                new double[] { 0, 0, 0.04, 0, 0.04 },
                new double[] { 0.3, -0.2, 0.05, 0.01, 0.02 },
                new double[] { -0.6, 0.1, 0.1, -0.02, 0.06 },
            };
            RNG rng = new RNG();
            foreach (double[] c in cases)
            {
                LeadrBxDF bxdf = MakeLeadr(c[0], c[1], c[2], c[3], c[4]);
                foreach (double theta in new double[] { 0.2, 0.8, 1.3 })
                {
                    Vector3f wo = Direction(theta, 0.4);
                    // the integral over the hemisphere of the normals, uniformly
                    double sum = 0;
                    int n = 400000;
                    for (int i = 0; i < n; ++i)
                    {
                        Vector3f wm = pbrt.SampleUniformHemisphere(new Point2f(rng.Uniform<Float>(), rng.Uniform<Float>()));
                        sum += bxdf.VisiblePdf(wo, wm) * 2 * Math.PI;
                    }
                    EXPECT_NEAR(1, sum / n, 0.04);
                }
            }
        }

        [TEST("Leadr", "SamplingMatchesTheEvaluation")]
        public static void SamplingMatchesTheEvaluation()
        {
            double[][] cases =
            {
                new double[] { 0, 0, 0.04, 0, 0.04 },
                new double[] { 0.3, -0.2, 0.05, 0.01, 0.02 },
                new double[] { -0.5, 0.2, 0.08, -0.02, 0.05 },
            };
            RNG rng = new RNG();
            foreach (double[] c in cases)
            {
                LeadrBxDF bxdf = MakeLeadr(c[0], c[1], c[2], c[3], c[4]);
                Vector3f wo = Direction(0.9, 0.3);
                double uniform = 0, sampled = 0, pdfIntegral = 0;
                int n = 600000;
                int mismatches = 0;
                for (int i = 0; i < n; ++i)
                {
                    // the albedo by uniform directions
                    Vector3f wi = pbrt.SampleUniformHemisphere(new Point2f(rng.Uniform<Float>(), rng.Uniform<Float>()));
                    uniform += bxdf.f(wo, wi, TransportMode.Radiance)[0] * wi.z * 2 * Math.PI;
                    pdfIntegral += bxdf.PDF(wo, wi, TransportMode.Radiance, BxDFReflTransFlags.All) * 2 * Math.PI;
                    // by the sampled directions
                    pstd.optional<BSDFSample> s = bxdf.Sample_f(wo, rng.Uniform<Float>(), new Point2f(rng.Uniform<Float>(), rng.Uniform<Float>()),
                                                                TransportMode.Radiance, BxDFReflTransFlags.All);
                    if (s.has_value() && s.value().pdf > 0)
                    {
                        sampled += s.value().f[0] * s.value().wi.z / s.value().pdf;
                        Float pdf = bxdf.PDF(wo, s.value().wi, TransportMode.Radiance, BxDFReflTransFlags.All);
                        Float fv = bxdf.f(wo, s.value().wi, TransportMode.Radiance)[0];
                        if (Math.Abs(pdf - s.value().pdf) > 1e-3 * s.value().pdf || Math.Abs(fv - s.value().f[0]) > 1e-3 * fv)
                        {
                            ++mismatches;
                        }
                    }
                }
                uniform /= n;
                sampled /= n;
                pdfIntegral /= n;
                EXPECT_EQ(0, mismatches);
                EXPECT_NEAR(uniform, sampled, 0.04 * Math.Max(uniform, 0.05));
                // the density of the directions that the sampling makes integrates to the share of the walks that stay above
                EXPECT_LE(pdfIntegral, 1.03);
                EXPECT_GT(pdfIntegral, 0.5);
                // a tilted mean surface has more area than the macro surface, so it takes up to the 1 / cos of the tilt more light
                EXPECT_LE(sampled, 1.03 * Math.Sqrt(1 + c[0] * c[0] + c[1] * c[1]));
            }
        }
    }
}
