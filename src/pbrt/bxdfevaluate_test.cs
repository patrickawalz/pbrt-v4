// (not in pbrt-v4) bxdfevaluate_test.cs
//
// The reverse density that comes with a sample (LuxRender's pdfBack) must equal the density of the separate PDF call for the opposite
// direction, and a sample that does not ask for it must be the same sample.

using System;
using testing;

namespace pbrt
{
    public static unsafe class BxDFEvaluateTests
    {
        static void CheckSampleReverseDensity(BxDF bxdf, string name)
        {
            RNG rng = new RNG(11);
            int checkedSamples = 0;
            for (int i = 0; i < 4000; ++i)
            {
                Vector3f wo = Normalize(new Vector3f(rng.Uniform<Float>() - 0.5f, rng.Uniform<Float>() - 0.5f, 0.1f + rng.Uniform<Float>()));
                if (rng.Uniform<Float>() < 0.5f)
                    wo.z = -wo.z;
                Float uc = rng.Uniform<Float>();
                Point2f u = new Point2f(rng.Uniform<Float>(), rng.Uniform<Float>());
                Float sampledReverse = -1;
                pstd.optional<BSDFSample> bs = bxdf.Sample_f(wo, uc, u, TransportMode.Radiance, BxDFReflTransFlags.All, &sampledReverse);
                pstd.optional<BSDFSample> plain = bxdf.Sample_f(wo, uc, u, TransportMode.Radiance, BxDFReflTransFlags.All);
                EXPECT_EQ((bool)bs, (bool)plain);
                if (!bs)
                    continue;
                EXPECT_EQ(bs.value().wi.x, plain.value().wi.x);
                EXPECT_EQ(bs.value().pdf, plain.value().pdf);
                Float expected = bxdf.PDF(bs.value().wi, wo, TransportMode.Importance, BxDFReflTransFlags.All);
                EXPECT_NEAR(sampledReverse, expected, 1e-3f * (1 + expected), name + " pdfReverse");
                ++checkedSamples;
            }
            EXPECT_GT(checkedSamples, 1000);
        }

        [TEST("BxDFEvaluate", "RoughConductorReverse")]
        public static void BxDFEvaluate_RoughConductorReverse()
        {
            CheckSampleReverseDensity(new ConductorBxDF(new TrowbridgeReitzDistribution(0.4f, 0.2f), new SampledSpectrum(0.2f), new SampledSpectrum(3.9f)),
                                      "RoughConductor");
        }

        [TEST("BxDFEvaluate", "RoughDielectricReverse")]
        public static void BxDFEvaluate_RoughDielectricReverse()
        {
            CheckSampleReverseDensity(new DielectricBxDF(1.5f, new TrowbridgeReitzDistribution(0.3f, 0.2f)), "RoughDielectric");
        }

        [TEST("BxDFEvaluate", "ThinFilmReverse")]
        public static void BxDFEvaluate_ThinFilmReverse()
        {
            SampledWavelengths lambda = SampledWavelengths.SampleVisible(0.37f);
            CheckSampleReverseDensity(new ThinFilmBxDF(lambda, new Float[] { 2.1f }, new Float[] { 300 }, 1.5f, new SampledSpectrum(1f),
                                                       new SampledSpectrum(0f), false, new TrowbridgeReitzDistribution(0.3f, 0.3f)),
                                      "ThinFilmDielectric");
            CheckSampleReverseDensity(new ThinFilmBxDF(lambda, new Float[] { 1.5f }, new Float[] { 400 }, 1.5f, new SampledSpectrum(0.2f),
                                                       new SampledSpectrum(3.9f), true, new BeckmannDistribution(0.3f, 0.3f)),
                                      "ThinFilmConductor");
        }

        [TEST("BxDFEvaluate", "TintedReverse")]
        public static void BxDFEvaluate_TintedReverse()
        {
            CheckSampleReverseDensity(new AnyBxDF(new DielectricBxDF(1.5f, new TrowbridgeReitzDistribution(0.3f, 0.3f))), "Any");
        }

        [TEST("BxDFEvaluate", "DefaultReverse")]
        public static void BxDFEvaluate_DefaultReverse()
        {
            CheckSampleReverseDensity(new DiffuseBxDF(new SampledSpectrum(0.5f)), "Diffuse");
            CheckSampleReverseDensity(new NormalizedFresnelBxDF(1.5f), "NormalizedFresnel");
            CheckSampleReverseDensity(new DiffuseTransmissionBxDF(new SampledSpectrum(0.3f), new SampledSpectrum(0.5f)), "DiffuseTransmission");
        }
    }
}
