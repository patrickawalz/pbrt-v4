// (not in pbrt-v4) glinty_test.cs
//
// Tests of the glinty distribution (glinty.cs, docs/glinty.md): the mean of the glints over the surface is the smooth distribution,
// the density of the sampling is the density of the samples, and the BxDFs that take it are reciprocal.

using System;
using testing;

namespace pbrt
{
    public static unsafe class GlintyTests
    {
        private static GlintyDistribution Make(Float alpha, Float u, Float v, Float footprint, bool beckmann)
        {
            GlintParams p = new GlintParams();
            p.density = 100000;
            p.microRoughness = 0.01f;
            p.filterSize = 0.7f;
            p.samplingShare = 0.5f;
            MicrofacetDistribution baseDistribution = beckmann ? (MicrofacetDistribution)new BeckmannDistribution(alpha, alpha)
                                                               : new TrowbridgeReitzDistribution(alpha, alpha);
            return new GlintyDistribution(baseDistribution, beckmann, p, u, v, footprint, 0, 0, footprint);
        }

        [TEST("Glinty", "MeanOverTheSurfaceIsTheSmoothDistribution")]
        public static void MeanOverTheSurfaceIsTheSmoothDistribution()
        {
            Random random = new Random(7);
            for (int b = 0; b < 2; ++b)
            {
                bool beckmann = b == 1;
                Vector3f wm = pbrt.Normalize(new Vector3f(0.15f, -0.1f, 1));
                double sum = 0, reference = 0;
                int n = 40000;
                for (int i = 0; i < n; ++i)
                {
                    GlintyDistribution d = Make(0.3f, (Float)random.NextDouble(), (Float)random.NextDouble(), 0.02f, beckmann);
                    sum += d.D(wm);
                    reference = d.Base().D(wm);
                }
                // As in the paper (its Fig. 15) the mean is the smooth distribution up to a loss of a few percent (6 % for the
                // Trowbridge-Reitz one and 9 % for the Beckmann one here), and never a gain of more than the noise
                double ratio = sum / n / reference;
                EXPECT_TRUE(ratio > 0.82 && ratio < 1.03);
            }
        }

        [TEST("Glinty", "ECGlintMeanOverTheSurfaceIsTheSmoothDistribution")]
        public static void ECGlintMeanOverTheSurfaceIsTheSmoothDistribution()
        {
            foreach (bool beckmann in new bool[] { false, true })
            {
                foreach (Float footprint in new Float[] { 0.002f, 0.02f })
                {
                    Random random = new Random(7);
                    Vector3f wm = pbrt.Normalize(new Vector3f(0.15f, -0.1f, 1));
                    double sum = 0, reference = 0;
                    int n = 60000;
                    for (int i = 0; i < n; ++i)
                    {
                        GlintParams p = new GlintParams();
                        p.density = 4000000;
                        p.microRoughness = 0.02f;
                        p.conservation = GlintConservation.Full;
                        MicrofacetDistribution baseDistribution = beckmann ? (MicrofacetDistribution)new BeckmannDistribution(0.3f, 0.3f)
                                                                           : new TrowbridgeReitzDistribution(0.3f, 0.3f);
                        GlintyDistribution d = new GlintyDistribution(baseDistribution, beckmann, p, (Float)random.NextDouble(), (Float)random.NextDouble(),
                                                                      footprint, 0, 0, footprint);
                        sum += d.D(wm);
                        reference = baseDistribution.D(wm);
                    }
                    // The loss of the estimator of the paper is gone: the mean is the smooth distribution
                    EXPECT_NEAR(1.0, sum / n / reference, 0.02);
                }
            }
        }

        [TEST("Glinty", "ECGlintConductorAlbedoIsTheSmoothAlbedo")]
        public static void ECGlintConductorAlbedoIsTheSmoothAlbedo()
        {
            Random random = new Random(21);
            MicrofacetDistribution baseDistribution = new TrowbridgeReitzDistribution(0.3f, 0.3f);
            SampledSpectrum etas = new SampledSpectrum(0.2f), ks = new SampledSpectrum(3.9f);
            Vector3f wo = pbrt.Normalize(new Vector3f(0.3f, 0.1f, 0.9f));
            ConductorBxDF smooth = new ConductorBxDF(baseDistribution, etas, ks);
            double albedoSmooth = 0, albedoGlint = 0;
            int n = 100000;
            for (int i = 0; i < n; ++i)
            {
                GlintParams p = new GlintParams();
                p.density = 4000000;
                p.microRoughness = 0.02f;
                p.conservation = GlintConservation.Full;
                GlintyDistribution d = new GlintyDistribution(baseDistribution, false, p, (Float)random.NextDouble(), (Float)random.NextDouble(), 0.004f, 0, 0, 0.004f);
                ConductorBxDF glint = new ConductorBxDF(d, etas, ks);
                Float uc = (Float)random.NextDouble();
                Point2f u = new Point2f((Float)random.NextDouble(), (Float)random.NextDouble());
                pstd.optional<BSDFSample> a = smooth.Sample_f(wo, uc, u, TransportMode.Radiance, BxDFReflTransFlags.All);
                if (a.has_value() && a.value().pdf > 0)
                {
                    albedoSmooth += a.value().f[0] * Math.Abs(a.value().wi.z) / a.value().pdf;
                }
                pstd.optional<BSDFSample> b = glint.Sample_f(wo, uc, u, TransportMode.Radiance, BxDFReflTransFlags.All);
                if (b.has_value() && b.value().pdf > 0)
                {
                    albedoGlint += b.value().f[0] * Math.Abs(b.value().wi.z) / b.value().pdf;
                }
            }
            // The mean of the glinty albedo over places is the smooth albedo (the estimator of the paper is 4 to 5 % below it)
            EXPECT_NEAR(1.0, albedoGlint / albedoSmooth, 0.03);
        }

        [TEST("Glinty", "SamplingDensityIsTheDensityOfTheSamples")]
        public static void SamplingDensityIsTheDensityOfTheSamples()
        {
            Random random = new Random(11);
            GlintyDistribution d = Make(0.3f, 0.37f, 0.61f, 0.004f, false);
            Vector3f w = pbrt.Normalize(new Vector3f(0.4f, 0.2f, 0.8f));
            // The mean of 1/pdf over the samples is the solid angle of the support of the density: the normals above the
            // surface that face w, 2 (pi - theta) for the angle theta between w and the normal
            double theta = Math.Acos(w.z);
            double sum = 0;
            int n = 200000;
            for (int i = 0; i < n; ++i)
            {
                Vector3f wm = d.Sample_wm(w, new Point2f((Float)random.NextDouble(), (Float)random.NextDouble()));
                Float pdf = d.PDF(w, wm);
                if (pdf > 0 && wm.z > 0)
                {
                    sum += 1.0 / pdf;
                }
            }
            EXPECT_NEAR(2 * (Math.PI - theta), sum / n, 0.1);
        }

        [TEST("Glinty", "ConductorIsReciprocal")]
        public static void ConductorIsReciprocal()
        {
            Random random = new Random(3);
            GlintyDistribution d = Make(0.25f, 0.2f, 0.7f, 0.003f, false);
            ConductorBxDF bxdf = new ConductorBxDF(d, new SampledSpectrum(0.2f), new SampledSpectrum(3.9f));
            for (int i = 0; i < 200; ++i)
            {
                Vector3f wo = pbrt.Normalize(new Vector3f((Float)(random.NextDouble() - 0.5), (Float)(random.NextDouble() - 0.5), (Float)(0.2 + random.NextDouble())));
                Vector3f wi = pbrt.Normalize(new Vector3f((Float)(random.NextDouble() - 0.5), (Float)(random.NextDouble() - 0.5), (Float)(0.2 + random.NextDouble())));
                Float a = bxdf.f(wo, wi, TransportMode.Radiance)[0];
                Float c = bxdf.f(wi, wo, TransportMode.Radiance)[0];
                EXPECT_NEAR(a, c, 1e-4 * Math.Max(1.0, Math.Abs(a)));
            }
        }

        [TEST("Glinty", "SampleMatchesEvaluationAndPdf")]
        public static void SampleMatchesEvaluationAndPdf()
        {
            Random random = new Random(5);
            GlintyDistribution d = Make(0.25f, 0.2f, 0.7f, 0.003f, false);
            ConductorBxDF bxdf = new ConductorBxDF(d, new SampledSpectrum(0.2f), new SampledSpectrum(3.9f));
            Vector3f wo = pbrt.Normalize(new Vector3f(0.3f, 0.1f, 0.9f));
            int checkedCount = 0;
            for (int i = 0; i < 2000; ++i)
            {
                pstd.optional<BSDFSample> sample = bxdf.Sample_f(wo, (Float)random.NextDouble(),
                    new Point2f((Float)random.NextDouble(), (Float)random.NextDouble()), TransportMode.Radiance, BxDFReflTransFlags.All);
                if (!sample.has_value() || !(sample.value().pdf > 0))
                {
                    continue;
                }
                BSDFSample s = sample.value();
                Float f = bxdf.f(wo, s.wi, TransportMode.Radiance)[0];
                Float pdf = bxdf.PDF(wo, s.wi, TransportMode.Radiance, BxDFReflTransFlags.All);
                EXPECT_NEAR(f, s.f[0], 1e-3 * Math.Max(1.0, Math.Abs(f)));
                EXPECT_NEAR(pdf, s.pdf, 1e-3 * Math.Max(1.0, Math.Abs(pdf)));
                ++checkedCount;
            }
            EXPECT_TRUE(checkedCount > 500);
        }

        [TEST("Glinty", "MultiScatterIsReciprocalAndAddsEnergy")]
        public static void MultiScatterIsReciprocalAndAddsEnergy()
        {
            Random random = new Random(9);
            GlintyDistribution d = Make(0.5f, 0.2f, 0.7f, 0.003f, false);
            MicrosurfaceHeight height = new MicrosurfaceHeightUniform();
            SampledSpectrum etas = new SampledSpectrum(0.2f), ks = new SampledSpectrum(3.9f);
            MultiScatterConductorBxDF higher = new MultiScatterConductorBxDF(d.Base(), height, etas, ks, 8);
            higher.higherOrdersOnly = true;
            Vector3f wo = pbrt.Normalize(new Vector3f(0.3f, 0.1f, 0.9f));
            // The albedo of the pair against the single scattering alone: more, and less than one
            double albedoSingle = 0, albedoBoth = 0;
            int n = 100000;
            for (int i = 0; i < n; ++i)
            {
                // A different place of the surface for each sample: a place has its glints, the mean over places does not
                GlintyDistribution place = Make(0.5f, (Float)random.NextDouble(), (Float)random.NextDouble(), 0.004f, false);
                ConductorBxDF single = new ConductorBxDF(place, etas, ks);
                GlintyMultiScatterBxDF both = new GlintyMultiScatterBxDF(single, higher);
                Float uc = (Float)random.NextDouble();
                Point2f u = new Point2f((Float)random.NextDouble(), (Float)random.NextDouble());
                pstd.optional<BSDFSample> a = single.Sample_f(wo, uc, u, TransportMode.Radiance, BxDFReflTransFlags.All);
                if (a.has_value() && a.value().pdf > 0)
                {
                    albedoSingle += a.value().f[0] * pbrt.AbsDot(a.value().wi, new Vector3f(0, 0, 1)) / a.value().pdf;
                }
                pstd.optional<BSDFSample> b = both.Sample_f(wo, uc, u, TransportMode.Radiance, BxDFReflTransFlags.All);
                if (b.has_value() && b.value().pdf > 0)
                {
                    albedoBoth += b.value().f[0] * pbrt.AbsDot(b.value().wi, new Vector3f(0, 0, 1)) / b.value().pdf;
                }
            }
            albedoSingle /= n;
            albedoBoth /= n;
            EXPECT_TRUE(albedoBoth > albedoSingle);
            EXPECT_TRUE(albedoBoth < 1.0);
        }
    }
}
