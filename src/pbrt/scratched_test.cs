// (not in pbrt-v4) Tests of the scratched metal (scratched.cs): the energy, the colour of the depth, the streak across the scratches, the sampling.

using System;
using testing;
using static pbrt.pbrt;

namespace pbrt
{
    public static unsafe class ScratchedTests
    {
        private static void Check(bool condition, string message)
        {
            EXPECT_TRUE(condition);
        }

        private static ScratchedBxDF Make(SampledWavelengths lambda, double depth, double spreadDegrees, double coverage)
        {
            ScratchClasses classes = ScratchClasses.Create(1500, 0.2, depth, 0.0, coverage, 4, spreadDegrees * Math.PI / 180);
            classes.brushAngle = 0;
            classes.minimumFrequency = 2 * Math.PI / 2000000.0;
            SampledSpectrum eta = new SampledSpectrum(1.0f), k = new SampledSpectrum(6f);
            return new ScratchedBxDF(lambda, eta, k, classes);
        }

        // the streak is across the scratches: light arriving along x (the scratches go along x) leaves along the mirror direction spread in y
        [TEST("Scratched", "TheStreakIsAcrossTheScratches")]
        public static void TheStreakIsAcrossTheScratches()
        {
            SampledWavelengths lambda = SampledWavelengths.SampleUniform(0.5f, 500f, 503f);
            ScratchedBxDF bxdf = Make(lambda, 300, 3, 0.4);
            Vector3f wo = Normalize(new Vector3f(0.3f, 0f, 0.9f));
            Float along = 0, across = 0;
            for (int i = 1; i <= 30; ++i)
            {
                Float d = 0.004f * i;
                Vector3f a = Normalize(new Vector3f(-0.3f + d, 0f, 0.9f)), b = Normalize(new Vector3f(-0.3f, d, 0.9f));
                along += bxdf.f(wo, a, TransportMode.Radiance)[0];
                across += bxdf.f(wo, b, TransportMode.Radiance)[0];
            }
            EXPECT_GT(across, 3 * along);
        }

        // the mirror weight follows the depth: depth lambda / 4 at normal incidence is dark, lambda / 2 is bright
        [TEST("Scratched", "DepthColoursTheMirror")]
        public static void DepthColoursTheMirror()
        {
            SampledWavelengths lambda = SampledWavelengths.SampleUniform(0.5f, 500f, 503f);
            Vector3f wo = new Vector3f(0f, 0f, 1f);
            Float quarter = 0, half = 0;
            for (int pass = 0; pass < 2; ++pass)
            {
                ScratchedBxDF bxdf = Make(lambda, pass == 0 ? 500.0 / 8 : 500.0 / 4, 3, 0.5);
                pstd.optional<BSDFSample> s = bxdf.Sample_f(wo, 0f, new Point2f(0.5f, 0.5f), TransportMode.Radiance, BxDFReflTransFlags.All);
                Float value = (bool)s ? s.value().f[0] : 0;
                if (pass == 0)
                {
                    quarter = value;
                }
                else
                {
                    half = value;
                }
            }
            EXPECT_GT(quarter, half);
        }

        // the sampled weights average to the integral of f cos over the hemisphere (the diffracted part), and the density integrates to the share
        [TEST("Scratched", "SamplingMatchesTheEvaluation")]
        public static void SamplingMatchesTheEvaluation()
        {
            SampledWavelengths lambda = SampledWavelengths.SampleUniform(0.5f, 480f, 483f);
            ScratchedBxDF bxdf = Make(lambda, 250, 5, 0.3);
            Vector3f wo = Normalize(new Vector3f(0.2f, 0.1f, 0.9f));
            RNG rng = new RNG(7);
            int n = 200000;
            double sampled = 0;
            for (int i = 0; i < n; ++i)
            {
                // the diffracted lobe only: uc above the mirror share
                pstd.optional<BSDFSample> s = bxdf.Sample_f(wo, rng.Uniform<Float>(), new Point2f(rng.Uniform<Float>(), rng.Uniform<Float>()), TransportMode.Radiance, BxDFReflTransFlags.All);
                if ((bool)s && s.value().pdf > 0 && !s.value().IsSpecular())
                {
                    sampled += s.value().f[0] * Math.Abs(s.value().wi.z) / s.value().pdf;
                }
            }
            sampled /= n;
            // a uniform estimate of the same thing
            double uniform = 0;
            int m = 400000;
            for (int i = 0; i < m; ++i)
            {
                Vector3f wi = SampleUniformHemisphere(new Point2f(rng.Uniform<Float>(), rng.Uniform<Float>()));
                // f without the mirror: PDF is not used
                uniform += bxdf.f(wo, wi, TransportMode.Radiance)[0] * wi.z / UniformHemispherePDF();
            }
            uniform /= m;
            // the sampled estimate carries the weight (1 - p) / (1 - p) = 1 of the lobe, the two should agree
            EXPECT_NEAR((Float)(sampled / Math.Max(uniform, 1e-12)), 1f, 0.15f);
        }

        [TEST("Scratched", "TheLobeIsBelowTheEnergy")]
        public static void TheLobeIsBelowTheEnergy()
        {
            SampledWavelengths lambda = SampledWavelengths.SampleUniform(0.5f, 550f, 553f);
            ScratchedBxDF bxdf = Make(lambda, 300, 5, 0.5);
            Vector3f wo = Normalize(new Vector3f(0.2f, 0.1f, 0.9f));
            RNG rng = new RNG(3);
            double sum = 0;
            int m = 400000;
            for (int i = 0; i < m; ++i)
            {
                Vector3f wi = SampleUniformHemisphere(new Point2f(rng.Uniform<Float>(), rng.Uniform<Float>()));
                sum += bxdf.f(wo, wi, TransportMode.Radiance)[0] * wi.z / UniformHemispherePDF();
            }
            sum /= m;
            EXPECT_LT((Float)sum, 1f);
            EXPECT_GT((Float)sum, 0f);
        }
    }
}
