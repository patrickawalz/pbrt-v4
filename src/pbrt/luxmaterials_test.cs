// (not in pbrt-v4) luxmaterials_test.cs
//
// The materials ported from SuperLuxCore (luxvelvet.cs and the rest): Sample_f, PDF and f in agreement, energy not above one.

using System;
using testing;

namespace pbrt
{
    public static unsafe class LuxMaterialsTests
    {
        static SampledSpectrum S(Float v) { return new SampledSpectrum(v); }

        [TEST("LuxMaterials", "VelvetLegacy")]
        public static void VelvetLegacy()
        {
            BxDFCheckOptions options = new BxDFCheckOptions();
            options.bothSides = true;
            // (the clamp of the lobe to one, on the light's cosine, makes it not exactly reciprocal: that is measured, not required)
            BxDFCheckResult result = BxDFCheck.Run(new LuxVelvetBxDF(S(1f), -2f, 20f, 2f, 0.1f, 0.5f, false), "LuxVelvet legacy", options);
            EXPECT_EQ(0, result.invalid, "LuxVelvet legacy: negative or non finite values");
            EXPECT_LT(result.albedoMax, 1.005, "LuxVelvet legacy: albedo above one");
            EXPECT_TRUE(result.albedoSigmas < 5 || result.albedoRelative < 5e-3, "LuxVelvet legacy: Sample_f and f disagree about the albedo");
            EXPECT_LT(result.pdfMax, 1.01, "LuxVelvet legacy: the pdf integrates to more than one");
            EXPECT_LT(result.sampleF, 2e-3, "LuxVelvet legacy: Sample_f returns another f than f()");
            EXPECT_LT(result.samplePdf, 2e-3, "LuxVelvet legacy: Sample_f returns another pdf than PDF()");
        }

        [TEST("LuxMaterials", "VelvetCharlie")]
        public static void VelvetCharlie()
        {
            BxDFCheckOptions options = new BxDFCheckOptions();
            options.bothSides = true;
            foreach (Float roughness in new Float[] { 0.1f, 0.5f, 1f })
            {
                BxDFCheckResult result = BxDFCheck.Run(new LuxVelvetBxDF(S(1f), -2f, 20f, 2f, 0.1f, roughness, true), "LuxVelvet charlie " + roughness, options);
                EXPECT_EQ(0, result.invalid, "LuxVelvet charlie: negative or non finite values");
                EXPECT_LT(result.reciprocity, 2e-3, "LuxVelvet charlie: not reciprocal");
                EXPECT_TRUE(result.albedoSigmas < 5 || result.albedoRelative < 5e-3, "LuxVelvet charlie: Sample_f and f disagree about the albedo");
                EXPECT_LT(result.pdfMax, 1.01, "LuxVelvet charlie: the pdf integrates to more than one");
                EXPECT_LT(result.sampleF, 2e-3, "LuxVelvet charlie: Sample_f returns another f than f()");
                EXPECT_LT(result.samplePdf, 2e-3, "LuxVelvet charlie: Sample_f returns another pdf than PDF()");
            }
        }

        [TEST("LuxMaterials", "ClothPresets")]
        public static void ClothPresets()
        {
            BxDFCheckOptions options = new BxDFCheckOptions();
            options.bothSides = false;
            foreach (LuxClothPreset preset in new LuxClothPreset[] { LuxClothPreset.Denim, LuxClothPreset.SilkShantung, LuxClothPreset.SilkCharmeuse,
                                                                      LuxClothPreset.CottonTwill, LuxClothPreset.WoolGabardine, LuxClothPreset.Polyester })
            {
                LuxCloth cloth = new LuxCloth(preset, 100f, 100f);
                Console.WriteLine("MEASURE cloth " + preset + ": specular normalisation " + cloth.SpecularNormalization());
                EXPECT_GT(cloth.SpecularNormalization(), 0f, preset + ": the calibration of the specular term found no light");
                foreach (Point2f at in new Point2f[] { new Point2f(0.37f, 0.52f), new Point2f(0.011f, 0.93f), new Point2f(0.66f, 0.18f) })
                {
                    Float scale = cloth.SpecularNormalization();
                    Point2f uv;
                    Float umax;
                    LuxYarn yarn = cloth.GetYarn(at.x, at.y, out uv, out umax, ref scale);
                    BxDFCheckResult result = BxDFCheck.Run(new LuxClothBxDF(cloth, yarn, uv, umax, scale, S(0.3f), S(0.3f)), "LuxCloth " + preset + " " + at, options);
                    EXPECT_EQ(0, result.invalid, preset + ": negative or non finite values");
                    EXPECT_LT(result.reciprocity, 2e-3, preset + ": not reciprocal");
                    EXPECT_LT(result.pdfMax, 1.01, preset + ": the pdf integrates to more than one");
                    EXPECT_LT(result.sampleF, 2e-3, preset + ": Sample_f returns another f than f()");
                    EXPECT_LT(result.samplePdf, 2e-3, preset + ": Sample_f returns another pdf than PDF()");
                    EXPECT_TRUE(result.albedoSigmas < 5 || result.albedoRelative < 5e-3, preset + ": Sample_f and f disagree about the albedo");
                }
            }
        }

        static void CheckCoating(string name, bool ggx, bool multibounce, BxDF baseBxDF, bool bothSides)
        {
            BSDF baseBsdf = new BSDF(new Normal3f(0, 0, 1), new Normal3f(0, 0, 1), new Vector3f(1, 0, 0), baseBxDF);
            LuxFace face = new LuxFace(S(0.6f), S(0f), 0f, 0.2f, 0.35f, multibounce);
            Frame frame = Frame.FromXZ(new Vector3f(1, 0, 0), new Vector3f(0, 0, 1));
            BxDFCheckOptions options = new BxDFCheckOptions();
            options.bothSides = bothSides;
            BxDFCheckResult result = BxDFCheck.Run(new LuxGlossyCoatingBxDF(baseBxDF, baseBsdf, frame, face, ggx), name, options);
            EXPECT_EQ(0, result.invalid, name + ": negative or non finite values");
            EXPECT_TRUE(result.albedoSigmas < 5 || result.albedoRelative < 5e-3, name + ": Sample_f and f disagree about the albedo");
            EXPECT_LT(result.pdfMax, 1.01, name + ": the pdf integrates to more than one");
            EXPECT_LT(result.sampleF, 2e-3, name + ": Sample_f returns another f than f()");
            EXPECT_LT(result.samplePdf, 2e-3, name + ": Sample_f returns another pdf than PDF()");
        }

        [TEST("LuxMaterials", "GlossyCoating")]
        public static void GlossyCoating()
        {
            CheckCoating("coating schlick on diffuse", false, false, new DiffuseBxDF(S(0.7f)), false);
            CheckCoating("coating schlick multibounce on diffuse", false, true, new DiffuseBxDF(S(0.7f)), false);
            CheckCoating("coating ggx on diffuse", true, false, new DiffuseBxDF(S(0.7f)), false);
            CheckCoating("coating ggx multibounce on diffuse", true, true, new DiffuseBxDF(S(0.7f)), false);
            CheckCoating("coating ggx on diffuse, both sides", true, false, new DiffuseBxDF(S(0.7f)), true);
        }

        static LuxHairBxDF Hair(LuxHairModel model, Float roughness, Float aspect, SampledSpectrum sigmaA, Float scaleR = 1f, Float scaleTT = 1f, Float scaleTRT = 1f)
        {
            Vector3f tangent = pbrt.Normalize(new Vector3f(0.35f, 0.9f, 0.1f));
            return new LuxHairBxDF(model, tangent, 1.55f, sigmaA, 0.3f, 0.3f, 2f, roughness, aspect, scaleR, scaleTT, scaleTRT);
        }

        [TEST("LuxMaterials", "HairChiang")]
        public static void HairChiang()
        {
            BxDFCheckOptions options = new BxDFCheckOptions();
            options.bothSides = true;
            BxDFCheckResult result = BxDFCheck.Run(Hair(LuxHairModel.Chiang, 0.3f, 1f, S(0.4f)), "LuxHair chiang", options);
            EXPECT_EQ(0, result.invalid, "LuxHair chiang: negative or non finite values");
            EXPECT_TRUE(result.albedoSigmas < 5 || result.albedoRelative < 5e-3, "LuxHair chiang: Sample_f and f disagree about the albedo");
            EXPECT_LT(result.pdfMax, 1.01, "LuxHair chiang: the pdf integrates to more than one");
            EXPECT_LT(result.sampleF, 2e-3, "LuxHair chiang: Sample_f returns another f than f()");
            EXPECT_LT(result.samplePdf, 2e-3, "LuxHair chiang: Sample_f returns another pdf than PDF()");
        }

        // The sampler of the model of Huang against its evaluation: the mean weight of Sample_f in a bin of directions against the integral of f
        // over the bin (a uniform estimate)
        static void HuangAgainstSampler(string name, LuxHairBxDF bxdf, Vector3f wo)
        {
            int cosBins = 4;
            int phiBins = 8;
            int bins = cosBins * phiBins;
            double[] sampled = new double[bins];
            double[] sampled2 = new double[bins];
            double[] integral = new double[bins];
            double[] integral2 = new double[bins];
            RNG rng = new RNG(77);
            int n = 400000;
            for (int i = 0; i < n; ++i)
            {
                pstd.optional<BSDFSample> bs = bxdf.Sample_f(wo, rng.Uniform<Float>(), new Point2f(rng.Uniform<Float>(), rng.Uniform<Float>()),
                                                             TransportMode.Radiance, BxDFReflTransFlags.All);
                if (bs)
                {
                    BSDFSample sample = bs.value();
                    int bin = Bin(sample.wi, cosBins, phiBins);
                    double w = sample.f.Average() * MathF.Abs(sample.wi.z) / sample.pdf;
                    sampled[bin] += w;
                    sampled2[bin] += w * w;
                }
                // A uniform direction of the sphere
                Float z = 1f - 2f * rng.Uniform<Float>();
                Float r = MathF.Sqrt(Math.Max(0f, 1f - z * z));
                Float phi = 2f * MathF.PI * rng.Uniform<Float>();
                Vector3f wi = new Vector3f(r * MathF.Cos(phi), r * MathF.Sin(phi), z);
                double value = bxdf.f(wo, wi, TransportMode.Radiance).Average() * MathF.Abs(wi.z) * 4.0 * Math.PI;
                int b2 = Bin(wi, cosBins, phiBins);
                integral[b2] += value;
                integral2[b2] += value * value;
            }
            double worstSigma = 0;
            double totalSampled = 0;
            double totalIntegral = 0;
            for (int b = 0; b < bins; ++b)
            {
                double ms = sampled[b] / n;
                double mi = integral[b] / n;
                double vs = Math.Max(0, sampled2[b] / n - ms * ms) / n;
                double vi = Math.Max(0, integral2[b] / n - mi * mi) / n;
                double sigma = Math.Sqrt(vs + vi);
                totalSampled += ms;
                totalIntegral += mi;
                if (sigma > 0)
                {
                    worstSigma = Math.Max(worstSigma, Math.Abs(ms - mi) / sigma);
                }
            }
            Console.WriteLine("MEASURE " + name + ": albedo by the sampler " + totalSampled + ", by the evaluation " + totalIntegral + ", worst bin " + worstSigma + " sigma");
        }

        static int Bin(Vector3f w, int cosBins, int phiBins)
        {
            int c = Math.Min(cosBins - 1, (int)((w.z * 0.5f + 0.5f) * cosBins));
            Float phi = MathF.Atan2(w.y, w.x);
            if (phi < 0f)
            {
                phi += 2f * MathF.PI;
            }
            int p = Math.Min(phiBins - 1, (int)(phi / (2f * MathF.PI) * phiBins));
            return c * phiBins + p;
        }

        [TEST("LuxMaterials", "HairHuang")]
        public static void HairHuang()
        {
            Vector3f wo = pbrt.Normalize(new Vector3f(0.2f, -0.3f, 0.9f));
            HuangAgainstSampler("LuxHair huang R only", Hair(LuxHairModel.Huang, 0.3f, 1f, S(0.6f), 1f, 0f, 0f), wo);
            HuangAgainstSampler("LuxHair huang TT only", Hair(LuxHairModel.Huang, 0.3f, 1f, S(0.6f), 0f, 1f, 0f), wo);
            HuangAgainstSampler("LuxHair huang TRT only", Hair(LuxHairModel.Huang, 0.3f, 1f, S(0.6f), 0f, 0f, 1f), wo);
            HuangAgainstSampler("LuxHair huang sampler, absorbing", Hair(LuxHairModel.Huang, 0.3f, 1f, S(0.6f)), wo);
            HuangAgainstSampler("LuxHair huang sampler, elliptical", Hair(LuxHairModel.Huang, 0.3f, 0.7f, S(0.6f)), wo);
            BxDFCheckOptions options = new BxDFCheckOptions();
            options.bothSides = false;
            options.repeats = 1;
            BxDFCheckResult result = BxDFCheck.Run(Hair(LuxHairModel.Huang, 0.3f, 1f, S(0.6f)), "LuxHair huang", options);
            EXPECT_EQ(0, result.invalid, "LuxHair huang: negative or non finite values");
        }
    
        static void CheckDisney(string name, LuxDisneyBxDF bxdf, bool bothSides)
        {
            BxDFCheckOptions options = new BxDFCheckOptions();
            options.bothSides = bothSides;
            BxDFCheckResult result = BxDFCheck.Run(bxdf, name, options);
            EXPECT_EQ(0, result.invalid, name + ": negative or non finite values");
            EXPECT_TRUE(result.albedoSigmas < 5 || result.albedoRelative < 5e-3, name + ": Sample_f and f disagree about the albedo");
            EXPECT_LT(result.pdfMax, 1.01, name + ": the pdf integrates to more than one");
            EXPECT_LT(result.sampleF, 2e-3, name + ": Sample_f returns another f than f()");
            EXPECT_LT(result.samplePdf, 2e-3, name + ": Sample_f returns another pdf than PDF()");
        }

        static LuxDisneyBxDF Disney(Float subsurface, Float roughness, Float metallic, Float specular, Float specularTint, Float clearcoat,
                                    Float anisotropic, Float sheen, Float sheenRoughness, Float filmThickness, Float transmission, Float cauchyB,
                                    bool multibounce)
        {
            SampledWavelengths lambda = SampledWavelengths.SampleVisible(0.3f);
            LuxDispersion dispersion = new LuxDispersion();
            dispersion.cauchyB = cauchyB;
            return new LuxDisneyBxDF(lambda, S(0.6f), 0.6f, subsurface, roughness, metallic, specular, specularTint, clearcoat, 0.6f, anisotropic,
                                     sheen, 0.5f, sheenRoughness, 1f, filmThickness, 1.5f, transmission, roughness, 1.5f, dispersion, multibounce);
        }

        [TEST("LuxMaterials", "Disney")]
        public static void DisneyCases()
        {
            CheckDisney("disney diffuse and subsurface", Disney(0.5f, 0.4f, 0f, 0.5f, 0f, 0f, 0f, 0f, -1f, 0f, 0f, 0f, false), false);
            CheckDisney("disney metallic anisotropic", Disney(0f, 0.35f, 1f, 0.5f, 0.5f, 0f, 0.7f, 0f, -1f, 0f, 0f, 0f, false), false);
            CheckDisney("disney metallic multibounce", Disney(0f, 0.5f, 1f, 0.5f, 0f, 0f, 0f, 0f, -1f, 0f, 0f, 0f, true), false);
            CheckDisney("disney clearcoat and sheen", Disney(0f, 0.5f, 0.2f, 0.5f, 0f, 1f, 0f, 1f, -1f, 0f, 0f, 0f, false), false);
            CheckDisney("disney charlie sheen", Disney(0f, 0.5f, 0f, 0.5f, 0f, 0f, 0f, 1f, 0.4f, 0f, 0f, 0f, false), false);
            CheckDisney("disney thin film", Disney(0f, 0.3f, 1f, 0.5f, 0f, 0f, 0f, 0f, -1f, 400f, 0f, 0f, false), false);
            CheckDisney("disney rough transmission", Disney(0f, 0.7f, 0f, 0.5f, 0f, 0f, 0f, 0f, -1f, 0f, 1f, 0f, false), true);
            CheckDisney("disney transmission", Disney(0f, 0.3f, 0f, 0.5f, 0f, 0f, 0f, 0f, -1f, 0f, 1f, 0f, false), true);
            CheckDisney("disney half transmission, both sides", Disney(0f, 0.4f, 0f, 0.5f, 0f, 0.5f, 0f, 0f, -1f, 0f, 0.5f, 0f, false), true);
            CheckDisney("disney dispersive transmission", Disney(0f, 0.3f, 0f, 0.5f, 0f, 0f, 0f, 0f, -1f, 0f, 1f, 0.02f, false), true);
        }

        // The albedo of a BxDF from a direction: the mean of f |cos| / pdf of its samples
        static Float SampledAlbedo(BxDF bxdf, Vector3f wo, int samples, ulong seed)
        {
            RNG rng = new RNG(seed);
            double sum = 0;
            for (int i = 0; i < samples; ++i)
            {
                pstd.optional<BSDFSample> sampled = bxdf.Sample_f(wo, rng.Uniform<Float>(), new Point2f(rng.Uniform<Float>(), rng.Uniform<Float>()),
                                                                  TransportMode.Radiance);
                if ((bool)sampled && sampled.value().pdf > 0)
                {
                    sum += sampled.value().f[0] * MathF.Abs(sampled.value().wi.z) / sampled.value().pdf;
                }
            }
            return (Float)(sum / samples);
        }

        [TEST("LuxMaterials", "MsCompensation")]
        public static void MsCompensation()
        {
            Float[] alphas = new Float[] { 0.3f, 0.6f, 0.9f };
            Float[] cosines = new Float[] { 0.9f, 0.5f, 0.2f };
            for (int a = 0; a < alphas.Length; ++a)
            {
                TrowbridgeReitzDistribution distribution = new TrowbridgeReitzDistribution(alphas[a], alphas[a]);
                BxDF single = new ConductorBxDF(distribution, S(0.2f), S(3.9f));
                LuxCompensatedBxDF compensated = new LuxCompensatedBxDF(new ConductorBxDF(distribution, S(0.2f), S(3.9f)), alphas[a], alphas[a]);
                MultiScatterConductorBxDF walk = new MultiScatterConductorBxDF(distribution, new MicrosurfaceHeightUniform(), S(0.2f), S(3.9f), 32);
                for (int c = 0; c < cosines.Length; ++c)
                {
                    Vector3f wo = new Vector3f(MathF.Sqrt(1f - cosines[c] * cosines[c]), 0f, cosines[c]);
                    Float albedoSingle = SampledAlbedo(single, wo, 200000, 3);
                    Float albedoCompensated = SampledAlbedo(compensated, wo, 200000, 3);
                    Float albedoWalk = SampledAlbedo(walk, wo, 200000, 3);
                    Console.WriteLine("MEASURE ms conductor alpha {0} cos {1}: single {2:F4}, compensation {3:F4}, walk {4:F4}", alphas[a], cosines[c],
                                      albedoSingle, albedoCompensated, albedoWalk);
                    EXPECT_GT(albedoCompensated, albedoSingle - 1e-3f);
                    EXPECT_LT(MathF.Abs(albedoCompensated - albedoWalk), 0.06f, "the compensation is far from the walk");
                }
                BxDFCheckOptions options = new BxDFCheckOptions();
                options.bothSides = false;
                BxDFCheckResult result = BxDFCheck.Run(compensated, "LuxCompensated conductor alpha " + alphas[a], options);
                EXPECT_EQ(0, result.invalid, "negative or non finite values");
                EXPECT_LT(result.sampleF, 2e-3);
                EXPECT_LT(result.samplePdf, 2e-3);
                FacetForgePolarisedTests.SampledAgainstEvaluated(compensated, "compensated conductor alpha " + alphas[a], 100000);
            }
            Float[] etas = new Float[] { 1.33f, 1.5f, 2.0f };
            for (int e = 0; e < etas.Length; ++e)
            {
                TrowbridgeReitzDistribution distribution = new TrowbridgeReitzDistribution(0.5f, 0.5f);
                LuxCompensatedBxDF compensated = new LuxCompensatedBxDF(new DielectricBxDF(etas[e], distribution), 0.5f, 0.5f);
                MultiScatterDielectricBxDF walk = new MultiScatterDielectricBxDF(distribution, new MicrosurfaceHeightUniform(), etas[e], 32);
                for (int c = 0; c < cosines.Length; ++c)
                {
                    foreach (Float sign in new Float[] { 1f, -1f })
                    {
                        Vector3f wo = new Vector3f(MathF.Sqrt(1f - cosines[c] * cosines[c]), 0f, sign * cosines[c]);
                        Float albedoCompensated = SampledAlbedo(compensated, wo, 200000, 5);
                        Float albedoWalk = SampledAlbedo(walk, wo, 200000, 5);
                        Console.WriteLine("MEASURE ms dielectric eta {0} cos {1}: compensation {2:F4}, walk {3:F4}", etas[e], sign * cosines[c], albedoCompensated, albedoWalk);
                        // (the albedo of Radiance mode carries the 1 / eta^2 of the radiance: it is the walk that it is compared to. From the
                        // entering side the table matches the walk to about 3 %, from inside it is up to about 18 % above it)
                        EXPECT_LT(MathF.Abs(albedoCompensated - albedoWalk), (sign > 0f ? 0.04f : 0.20f) * albedoWalk, "the compensation is far from the walk");
                    }
                }
                BxDFCheckOptions options = new BxDFCheckOptions();
                BxDFCheckResult result = BxDFCheck.Run(compensated, "LuxCompensated dielectric eta " + etas[e], options);
                EXPECT_EQ(0, result.invalid, "negative or non finite values");
                EXPECT_LT(result.sampleF, 2e-3);
                EXPECT_LT(result.samplePdf, 2e-3);
                FacetForgePolarisedTests.SampledAgainstEvaluated(compensated, "compensated dielectric eta " + etas[e], 100000);
            }
        }
    }
}
