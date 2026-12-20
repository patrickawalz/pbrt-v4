// (not in pbrt-v4) Tests of bdpt (and of mlt, which has its subpaths) on the production volumes with the settings that make a volume
// gather light by itself: the means have to be those of volpath.

using System;
using testing;
using static pbrt.pbrt;

namespace pbrt
{
    public static unsafe class BdptVolumeTests
    {
        // A point light in fog that fills the scene (the camera is in it)
        private static string FogScene(string integrator, string volumeSettings, string medium)
        {
            return "LookAt 0 0 0  0 0 1  0 1 0\n" +
                   "Sampler \"independent\"\n" +
                   "Integrator \"" + integrator + "\" \"integer maxdepth\" 10\n" +
                   "Film \"rgb\" \"integer xresolution\" 24 \"integer yresolution\" 16 \"string filename\" \"out.exr\"\n" +
                   medium + volumeSettings + "\n" +
                   "MediumInterface \"\" \"fog\"\n" +
                   "Camera \"perspective\" \"float fov\" 60\n" +
                   "WorldBegin\n" +
                   "LightSource \"point\" \"rgb I\" [20 20 20] \"point3 from\" [0 1 3]\n";
        }

        private const string Fog = "MakeNamedMedium \"fog\" \"string type\" \"homogeneous\" \"rgb sigma_a\" [0.3 0.3 0.3] \"rgb sigma_s\" [0.6 0.6 0.6] \"float g\" 0.5 ";

        // A light inside a medium that the camera is not in: the light subpath has to start in that medium (it used to start in vacuum,
        // which gave +9% at depth 1 and -3% at depth 2)
        private static string LightInsideScene(string integrator, int maxDepth)
        {
            return "LookAt 0 -6 0  0 0 0  0 0 1\n" +
                   "Sampler \"independent\"\n" +
                   "Integrator \"" + integrator + "\" \"integer maxdepth\" " + maxDepth + "\n" +
                   "Film \"rgb\" \"integer xresolution\" 24 \"integer yresolution\" 16 \"string filename\" \"out.exr\"\n" +
                   "Camera \"perspective\" \"float fov\" 40\n" +
                   "WorldBegin\n" +
                   "MakeNamedMedium \"fog\" \"string type\" \"homogeneous\" \"rgb sigma_a\" [0.1 0.1 0.1] \"rgb sigma_s\" [0.4 0.4 0.4] \"float g\" 0\n" +
                   "AttributeBegin\nMaterial \"interface\"\nMediumInterface \"fog\" \"\"\n" +
                   "Shape \"trianglemesh\" \"point3 P\" [-1 -1 -1  1 -1 -1  1 1 -1  -1 1 -1  -1 -1 1  1 -1 1  1 1 1  -1 1 1] " +
                   "\"integer indices\" [0 2 1  0 3 2  4 5 6  4 6 7  0 1 5  0 5 4  2 3 7  2 7 6  0 7 3  0 4 7  1 2 6  1 6 5]\n" +
                   "AttributeEnd\n" +
                   "AttributeBegin\nAreaLightSource \"diffuse\" \"rgb L\" [60 60 60] \"bool twosided\" true\n" +
                   "Shape \"trianglemesh\" \"point3 P\" [0.0 -0.1 0  0.4 -0.1 0  0.4 0.3 0  0.0 0.3 0] \"integer indices\" [0 1 2 0 2 3]\nAttributeEnd\n";
        }

        [TEST("BdptVolume", "LightInsideMediumMatchesVolpath")]
        public static void BdptVolume_LightInsideMediumMatchesVolpath()
        {
            foreach (int depth in new int[] { 1, 2 })
            {
                OslRender volpath = OslRenderTools.Render("lightinside_volpath" + depth, LightInsideScene("volpath", depth), 1024, 3);
                OslRender bdpt = OslRenderTools.Render("lightinside_bdpt" + depth, LightInsideScene("bdpt", depth), 1024, 5);
                ASSERT_TRUE(volpath != null && bdpt != null);
                double expected = volpath.ChannelMeans()[1], measured = bdpt.ChannelMeans()[1];
                Console.WriteLine("[BdptVolume] light inside, depth " + depth + ": ratio " + (measured / expected).ToString("F4"));
                EXPECT_NEAR(measured / expected, 1.0, 0.04);
            }
        }

        [TEST("BdptVolume", "MixtureMuellerMatrix")]
        public static void BdptVolume_MixtureMuellerMatrix()
        {
            // Overlapping volumes: the Mueller matrix of the mixture is the matrices of the components weighted by their share
            // of the scalar phase function. Two equal Rayleigh components are one; a Rayleigh and a plain component is the
            // Rayleigh matrix scaled by the Rayleigh share, the plain component only keeps the first element.
            HGPhaseFunction rayleigh = new HGPhaseFunction(0.3f, 0.5f);
            HGPhaseFunction plain = new HGPhaseFunction(0.3f);
            Vector3f wo = Normalize(new Vector3f(0.3f, 0.2f, -0.9f));
            Vector3f wi = Normalize(new Vector3f(-0.5f, 0.6f, 0.4f));

            PolarisedLightSystem.Attenuation single;
            EXPECT_TRUE(PolarisedPathIntegrator.PhaseAttenuation(rayleigh, wo, wi, true, out single));
            PolarisedLightSystem.Attenuation twice;
            MixturePhaseFunction equal = new MixturePhaseFunction(new PhaseFunction[] { rayleigh, rayleigh }, new Float[] { 0.5f, 0.5f });
            EXPECT_TRUE(PolarisedPathIntegrator.PhaseAttenuation(equal, wo, wi, true, out twice));
            EXPECT_NEAR(twice.matrix.m00[0], single.matrix.m00[0], 1e-5f);
            EXPECT_NEAR(twice.matrix.m01[0], single.matrix.m01[0], 1e-5f);
            EXPECT_NEAR(twice.matrix.m11[0], single.matrix.m11[0], 1e-5f);
            EXPECT_NEAR(twice.matrix.m22[0], single.matrix.m22[0], 1e-5f);

            PolarisedLightSystem.Attenuation mixed;
            MixturePhaseFunction different = new MixturePhaseFunction(new PhaseFunction[] { rayleigh, plain }, new Float[] { 0.25f, 0.75f });
            EXPECT_TRUE(PolarisedPathIntegrator.PhaseAttenuation(different, wo, wi, true, out mixed));
            Float pr = 0.25f * rayleigh.p(wo, wi);
            Float pp = 0.75f * plain.p(wo, wi);
            Float share = pr / (pr + pp);
            EXPECT_NEAR(mixed.matrix.m01[0], share * single.matrix.m01[0], 1e-5f);
            EXPECT_NEAR(mixed.matrix.m11[0], share * single.matrix.m11[0], 1e-5f);
            EXPECT_NEAR(mixed.matrix.m00[0], share * single.matrix.m00[0] + (1 - share), 1e-5f);
        }

        private static void ExpectSameMean(string label, string volumeSettings, string medium, int volpathSpp, int bdptSpp)
        {
            OslRender volpath = OslRenderTools.Render("bdptvol_" + label + "_volpath", FogScene("volpath", volumeSettings, medium), volpathSpp, 3);
            OslRender bdpt = OslRenderTools.Render("bdptvol_" + label + "_bdpt", FogScene("bdpt", volumeSettings, medium), bdptSpp, 5);
            ASSERT_TRUE(volpath != null && bdpt != null);
            double expected = volpath.ChannelMeans()[1];
            double measured = bdpt.ChannelMeans()[1];
            Console.WriteLine("[BdptVolume] " + label + ": volpath " + expected.ToString("F5") + ", bdpt " + measured.ToString("F5") + ", ratio " + (measured / expected).ToString("F4"));
            EXPECT_NEAR(measured / expected, 1.0, 0.15);
        }

        // The collision before a joint pair was not told of the pair, so the paths through it were counted twice (the mean was 1.35 times)
        [TEST("BdptVolume", "MixtureValuePerWavelength")]
        public static void BdptVolume_MixtureValuePerWavelength()
        {
            // Overlapping volumes of different colour and phase function: the estimate pSpectral / pdf of a direction drawn from the mixture
            // has, for every wavelength, the mean of the exact mixture of that wavelength: the sum of the shares of the volumes there times
            // the mean of what each gives alone. (The shares of the wavelength that samples, for every wavelength, are not that.)
            HGPhaseFunction forward = new HGPhaseFunction(0.8f);
            HGPhaseFunction backward = new HGPhaseFunction(-0.7f);
            SampledSpectrum first = new SampledSpectrum(0f), second = new SampledSpectrum(0f);
            for (int c = 0; c < NSpectrumSamples; ++c)
            {
                first[c] = 0.2f + 2.3f * c / (NSpectrumSamples - 1);
                second[c] = 2.5f - 2.3f * c / (NSpectrumSamples - 1);
            }
            PhaseFunction mixture = MixturePhaseFunction.Combine(new PhaseFunction[] { forward, backward }, new SampledSpectrum[] { first, second });
            Vector3f wo = Normalize(new Vector3f(0.3f, -0.2f, 0.9f));
            RNG rng = new RNG(7);
            SampledSpectrum estimate = new SampledSpectrum(0f);
            Float meanForward = 0, meanBackward = 0;
            int count = 400000;
            for (int i = 0; i < count; ++i)
            {
                pstd.optional<PhaseFunctionSample> ps = mixture.Sample_p(wo, new Point2f(rng.Uniform<Float>(), rng.Uniform<Float>()));
                ASSERT_TRUE((bool)ps);
                estimate += mixture.pSpectral(wo, ps.value().wi) / ps.value().pdf * Dot(wo, ps.value().wi);
                meanForward += Dot(wo, forward.Sample_p(wo, new Point2f(rng.Uniform<Float>(), rng.Uniform<Float>())).value().wi);
                meanBackward += Dot(wo, backward.Sample_p(wo, new Point2f(rng.Uniform<Float>(), rng.Uniform<Float>())).value().wi);
            }
            meanForward /= count;
            meanBackward /= count;
            for (int c = 0; c < NSpectrumSamples; ++c)
            {
                Float share = first[c] / (first[c] + second[c]);
                Float expected = share * meanForward + (1 - share) * meanBackward;
                EXPECT_NEAR(estimate[c] / count, expected, 0.02);
            }
        }

        // An area light inside the fog (the pivot of the joint double scattering is a point sampled on it)
        private static string AreaScene(string integrator, string volumeSettings)
        {
            return "LookAt 0 0 0  0 0 1  0 1 0\n" +
                   "Sampler \"independent\"\n" +
                   "Integrator \"" + integrator + "\" \"integer maxdepth\" 8\n" +
                   "Film \"rgb\" \"integer xresolution\" 24 \"integer yresolution\" 16 \"string filename\" \"out.exr\"\n" +
                   Fog + volumeSettings + "\n" +
                   "MediumInterface \"\" \"fog\"\n" +
                   "Camera \"perspective\" \"float fov\" 60\n" +
                   "WorldBegin\n" +
                   "AttributeBegin\n" +
                   "  AreaLightSource \"diffuse\" \"rgb L\" [20 20 20]\n" +
                   "  MediumInterface \"fog\" \"fog\"\n" +
                   "  Shape \"bilinearmesh\" \"point3 P\" [-0.6 1 2.4  0.6 1 2.4  -0.6 1 3.6  0.6 1 3.6] \"integer indices\" [0 1 2 3]\n" +
                   "AttributeEnd\n";
        }

        // Several lights in the fog: two area lights and a point light (the pivot of the joint pairs and of the once-more share is
        // drawn on the light that the light sampler chose)
        private static string SeveralLightsScene(string integrator, string volumeSettings)
        {
            return AreaScene(integrator, volumeSettings) +
                   "AttributeBegin\n" +
                   "  AreaLightSource \"diffuse\" \"rgb L\" [12 6 3]\n" +
                   "  MediumInterface \"fog\" \"fog\"\n" +
                   "  Shape \"bilinearmesh\" \"point3 P\" [-2.4 -0.8 1.6  -1.2 -0.8 1.6  -2.4 -0.8 2.8  -1.2 -0.8 2.8] \"integer indices\" [0 1 2 3]\n" +
                   "AttributeEnd\n" +
                   "LightSource \"point\" \"rgb I\" [8 8 14] \"point3 from\" [1.5 0.5 1.5]\n";
        }

        [TEST("BdptVolume", "SeveralLightsDoubleScatteringAndOnceMore")]
        public static void BdptVolume_SeveralLightsDoubleScatteringAndOnceMore()
        {
            string settings = "\"string doublescattering\" \"mis\" \"string oncemore\" \"omnee2\"";
            OslRender reference = OslRenderTools.Render("bdptvol_lights_ref", SeveralLightsScene("volpath", ""), 1024, 3);
            OslRender volpath = OslRenderTools.Render("bdptvol_lights_volpath", SeveralLightsScene("volpath", settings), 1024, 4);
            OslRender bdpt = OslRenderTools.Render("bdptvol_lights_bdpt", SeveralLightsScene("bdpt", settings), 384, 5);
            ASSERT_TRUE(reference != null && volpath != null && bdpt != null);
            for (int c = 0; c < 3; ++c)
            {
                double expected = reference.ChannelMeans()[c];
                Console.WriteLine("[BdptVolume] several lights, channel " + c + ": reference " + expected.ToString("F5") + ", volpath " + volpath.ChannelMeans()[c].ToString("F5") +
                                  ", bdpt " + bdpt.ChannelMeans()[c].ToString("F5"));
                EXPECT_NEAR(volpath.ChannelMeans()[c] / expected, 1.0, 0.1);
                EXPECT_NEAR(bdpt.ChannelMeans()[c] / expected, 1.0, 0.15);
            }
        }

        [TEST("BdptVolume", "AreaLightDoubleScatteringAndOnceMore")]
        public static void BdptVolume_AreaLightDoubleScatteringAndOnceMore()
        {
            // Without settings, volpath is the reference; with joint double scattering and once-more, volpath and bdpt have to give the same mean
            string settings = "\"string doublescattering\" \"mis\" \"string oncemore\" \"omnee2\"";
            OslRender reference = OslRenderTools.Render("bdptvol_area_ref", AreaScene("volpath", ""), 1024, 3);
            OslRender volpath = OslRenderTools.Render("bdptvol_area_volpath", AreaScene("volpath", settings), 1024, 4);
            OslRender bdpt = OslRenderTools.Render("bdptvol_area_bdpt", AreaScene("bdpt", settings), 384, 5);
            ASSERT_TRUE(reference != null && volpath != null && bdpt != null);
            double expected = reference.ChannelMeans()[1];
            Console.WriteLine("[BdptVolume] area light: reference " + expected.ToString("F5") + ", volpath " + volpath.ChannelMeans()[1].ToString("F5") + ", bdpt " + bdpt.ChannelMeans()[1].ToString("F5"));
            EXPECT_NEAR(volpath.ChannelMeans()[1] / expected, 1.0, 0.1);
            EXPECT_NEAR(bdpt.ChannelMeans()[1] / expected, 1.0, 0.15);
        }

        // Two overlapping grids of different colour and phase function in an "aggregate2": the volume of the camera is seen through a sphere
        private static string GridAggregateScene(string tracker, string spectral)
        {
            System.Text.StringBuilder first = new System.Text.StringBuilder(), second = new System.Text.StringBuilder();
            uint state = 12345;
            for (int i = 0; i < 64; ++i)
            {
                state = state * 1664525u + 1013904223u;
                first.Append((0.5 + 0.5 * (state >> 8) / (double)(1 << 24)).ToString("F3", System.Globalization.CultureInfo.InvariantCulture) + " ");
                state = state * 1664525u + 1013904223u;
                second.Append((0.4 + 0.6 * (state >> 8) / (double)(1 << 24)).ToString("F3", System.Globalization.CultureInfo.InvariantCulture) + " ");
            }
            return "LookAt 0 0 -3  0 0 1  0 1 0\n" +
                   "Sampler \"independent\"\n" +
                   "Integrator \"volpath\" \"integer maxdepth\" 8\n" +
                   "Film \"rgb\" \"integer xresolution\" 32 \"integer yresolution\" 24 \"string filename\" \"out.exr\"\n" +
                   "MakeNamedMedium \"a\" \"string type\" \"uniformgrid\" \"integer nx\" 4 \"integer ny\" 4 \"integer nz\" 4 \"point3 p0\" [-1.5 -1.5 -1] \"point3 p1\" [0.8 1.5 1.5] \"float density\" [" + first + "] \"rgb sigma_a\" [0.2 0.1 0.4] \"rgb sigma_s\" [1.5 0.6 0.9] \"float g\" 0.7\n" +
                   "MakeNamedMedium \"b\" \"string type\" \"uniformgrid\" \"integer nx\" 4 \"integer ny\" 4 \"integer nz\" 4 \"point3 p0\" [-0.8 -1.5 -0.5] \"point3 p1\" [1.5 1.5 2] \"float density\" [" + second + "] \"rgb sigma_a\" [0.1 0.3 0.1] \"rgb sigma_s\" [0.4 1.2 1.5] \"float g\" -0.3\n" +
                   "MakeNamedMedium \"all\" \"string type\" \"aggregate2\" \"string members\" [\"a\" \"b\"] \"float threshold\" 2 \"integer maxdepth\" 4 \"string tracker\" \"" + tracker + "\" \"string spectral\" \"" + spectral + "\"\n" +
                   "MediumInterface \"\" \"\"\n" +
                   "Camera \"perspective\" \"float fov\" 50\n" +
                   "WorldBegin\n" +
                   "LightSource \"point\" \"rgb I\" [30 30 30] \"point3 from\" [0 3 -2]\n" +
                   "AttributeBegin\n  MediumInterface \"all\" \"\"\n  Material \"interface\"\n  Shape \"sphere\" \"float radius\" 2.5\nAttributeEnd\n";
        }

        [TEST("BdptVolume", "AggregateDecompositionTracking")]
        public static void BdptVolume_AggregateDecompositionTracking()
        {
            // The control component of the segments belongs to the member grids: the mean is that of the majorant tracker
            OslRender reference = OslRenderTools.Render("bdptvol_aggdec_ref", GridAggregateScene("majorant", "hero"), 1024, 3);
            OslRender decomposed = OslRenderTools.Render("bdptvol_aggdec_hero", GridAggregateScene("decomposition", "hero"), 1024, 4);
            OslRender spectral = OslRenderTools.Render("bdptvol_aggdec_spectral", GridAggregateScene("decomposition", "tracking"), 1024, 5);
            ASSERT_TRUE(reference != null && decomposed != null && spectral != null);
            for (int c = 0; c < 3; ++c)
            {
                double expected = reference.ChannelMeans()[c];
                Console.WriteLine("[BdptVolume] aggregate2 decomposition, channel " + c + ": majorant " + expected.ToString("F5") + ", decomposition " +
                                  decomposed.ChannelMeans()[c].ToString("F5") + ", with spectral tracking " + spectral.ChannelMeans()[c].ToString("F5"));
                EXPECT_NEAR(decomposed.ChannelMeans()[c] / expected, 1.0, 0.08);
                EXPECT_NEAR(spectral.ChannelMeans()[c] / expected, 1.0, 0.08);
            }
        }

        // One CDF over the collisions of a path (course section 4.3, "lightsegments" "path"): the light of the collisions between the
        // first and the last is gathered at one of them. The mean is that of gathering at every one.
        [TEST("BdptVolume", "PathSegmentsMatchAllSegments")]
        public static void BdptVolume_PathSegmentsMatchAllSegments()
        {
            OslRender all = OslRenderTools.Render("bdptvol_segments_all", FogScene("volpath", "", Fog), 1024, 3);
            OslRender path = OslRenderTools.Render("bdptvol_segments_path", FogScene("volpath", "\"string lightsegments\" \"path\"", Fog), 1024, 4);
            ASSERT_TRUE(all != null && path != null);
            for (int c = 0; c < 3; ++c)
            {
                double expected = all.ChannelMeans()[c];
                Console.WriteLine("[BdptVolume] lightsegments, channel " + c + ": all " + expected.ToString("F5") + ", path " + path.ChannelMeans()[c].ToString("F5"));
                EXPECT_NEAR(path.ChannelMeans()[c] / expected, 1.0, 0.1);
            }
        }

        [TEST("BdptVolume", "DoubleScatteringMatchesVolpath")]
        public static void DoubleScatteringMatchesVolpath()
        {
            ExpectSameMean("double_mis", "\"string doublescattering\" \"mis\"", Fog, 1024, 384);
        }

        [TEST("BdptVolume", "EquiangularMatchesVolpath")]
        public static void EquiangularMatchesVolpath()
        {
            ExpectSameMean("equiangular_mis", "\"string distancesampling\" \"mis\"", Fog, 1024, 384);
        }

        [TEST("BdptVolume", "OnceMoreMatchesVolpath")]
        public static void OnceMoreMatchesVolpath()
        {
            ExpectSameMean("oncemore", "\"string oncemore\" \"omnee2\"", Fog, 1024, 384);
        }

        // An aggregate of one volume is that volume, with whatever the volume integrator asks for ("aggregate" with settings that its own walk
        // does not know is made as "aggregate2")
        [TEST("BdptVolume", "AggregateWithSingleScatteringMatchesTheVolume")]
        public static void AggregateWithSingleScatteringMatchesTheVolume()
        {
            string member = "MakeNamedMedium \"h\" \"string type\" \"homogeneous\" \"rgb sigma_a\" [0.3 0.3 0.3] \"rgb sigma_s\" [0.6 0.6 0.6] \"float g\" 0.5 " +
                            "\"point3 p0\" [-30 -30 -30] \"point3 p1\" [30 30 30]\n";
            string aggregate = member + "MakeNamedMedium \"fog\" \"string type\" \"aggregate\" \"string members\" [\"h\"] \"float threshold\" 2 \"integer maxdepth\" 4 ";
            foreach (string settings in new string[] { "\"string scattering\" \"single\" \"string distancesampling\" \"equiangular\"", "\"string distancesampling\" \"mis\"" })
            {
                OslRender plain = OslRenderTools.Render("bdptvol_agg_plain", FogScene("volpath", settings, Fog), 512, 3);
                OslRender agg = OslRenderTools.Render("bdptvol_agg_agg", FogScene("volpath", settings, aggregate), 512, 5);
                ASSERT_TRUE(plain != null && agg != null);
                double expected = plain.ChannelMeans()[1];
                double measured = agg.ChannelMeans()[1];
                Console.WriteLine("[BdptVolume] aggregate " + settings + ": volume " + expected.ToString("F5") + ", aggregate " + measured.ToString("F5"));
                EXPECT_NEAR(measured / expected, 1.0, 0.08);
            }
        }

        private const string KernelFog = "MakeNamedMedium \"fog\" \"string type\" \"homogeneous\" \"rgb sigma_a\" [0.3 0.3 0.3] \"rgb sigma_s\" [0.6 0.6 0.6] \"float g\" 0.5 " +
                                         "\"string kernel\" \"gamma\" \"float kernelalpha\" 1.5 ";

        // A point light in kernel fog, half hidden behind a wall whose edge crosses the view: the lines of the equiangular sampling are cut by the wall
        private static string OccludedKernelFogScene(string integrator, string integratorSettings, string volumeSettings)
        {
            return "LookAt 0 0 0  0 0 1  0 1 0\n" +
                   "Sampler \"independent\"\n" +
                   "Integrator \"" + integrator + "\" \"integer maxdepth\" 6 " + integratorSettings + "\n" +
                   "Film \"rgb\" \"integer xresolution\" 24 \"integer yresolution\" 16 \"string filename\" \"out.exr\"\n" +
                   KernelFog + volumeSettings + "\n" +
                   "MediumInterface \"\" \"fog\"\n" +
                   "Camera \"perspective\" \"float fov\" 60\n" +
                   "WorldBegin\n" +
                   "LightSource \"point\" \"rgb I\" [20 20 20] \"point3 from\" [0 1 3]\n" +
                   "AttributeBegin\nMaterial \"diffuse\" \"rgb reflectance\" [0.5 0.5 0.5]\n" +
                   "Shape \"trianglemesh\" \"point3 P\" [0 -5 1.5  8 -5 1.5  8 5 1.5  0 5 1.5] \"integer indices\" [0 1 2 0 2 3]\nAttributeEnd\n";
        }

        // Line sampling of the distance (Cheng 2020) in a medium with a kernel: the points of the lines are the same estimator as the plain
        // equiangular point, with another density, so the mean does not change
        [TEST("BdptVolume", "LineEquiangularInKernelFogMatchesPlain")]
        public static void LineEquiangularInKernelFogMatchesPlain()
        {
            foreach (string integrator in new string[] { "volpath", "integralvolpath" })
            {
                string settings = "\"string distancesampling\" \"mis\"";
                OslRender plain = OslRenderTools.Render("kernelline_plain_" + integrator, OccludedKernelFogScene(integrator, "", settings), 1024, 3);
                OslRender line = OslRenderTools.Render("kernelline_line_" + integrator, OccludedKernelFogScene(integrator, "\"bool lineequiangular\" true", settings), 1024, 5);
                ASSERT_TRUE(plain != null && line != null);
                double expected = plain.ChannelMeans()[1];
                double measured = line.ChannelMeans()[1];
                Console.WriteLine("[BdptVolume] kernel fog, line equiangular, " + integrator + ": plain " + expected.ToString("F5") + ", line " + measured.ToString("F5") +
                                  ", ratio " + (measured / expected).ToString("F4"));
                EXPECT_NEAR(measured / expected, 1.0, 0.04);
            }
        }

        // Emission under a kernel: a slab of an absorbing medium that emits, seen against black, has the radiance Le (1 - ff(tau)); for the gamma
        // kernel of shape alpha the survival of the optical depth tau is (1 + tau / alpha)^-alpha
        [TEST("BdptVolume", "EmissionUnderGammaKernelMatchesAnalytic")]
        public static void EmissionUnderGammaKernelMatchesAnalytic()
        {
            foreach (string integrator in new string[] { "volpath", "integralvolpath", "integralbdpt" })
            {
                string[] kernels = new string[] { "", "\"string kernel\" \"gamma\" \"float kernelalpha\" 1.5" };
                double[] survival = new double[] { Math.Exp(-2.0), Math.Pow(1.0 + 2.0 / 1.5, -1.5) };
                OslRender[] renders = new OslRender[2];
                for (int k = 0; k < 2; ++k)
                {
                    string scene = "LookAt 0 0 -3  0 0 0  0 1 0\nCamera \"perspective\" \"float fov\" 10\nSampler \"independent\"\n" +
                                   "Integrator \"" + integrator + "\" \"integer maxdepth\" 4\n" +
                                   "Film \"rgb\" \"integer xresolution\" 8 \"integer yresolution\" 8 \"string filename\" \"out.exr\"\nWorldBegin\n" +
                                   "MakeNamedMedium \"glow\" \"string type\" \"homogeneous\" \"rgb sigma_a\" [2 2 2] \"rgb sigma_s\" [0 0 0] " +
                                   "\"spectrum Le\" [300 1 800 1] " + kernels[k] + "\n" +
                                   "AttributeBegin\nMediumInterface \"\" \"glow\"\nMaterial \"interface\"\n" +
                                   "Shape \"trianglemesh\" \"point3 P\" [-1 -1 -0.5  1 -1 -0.5  1 1 -0.5  -1 1 -0.5  -1 -1 0.5  1 -1 0.5  1 1 0.5  -1 1 0.5] " +
                                   "\"integer indices\" [0 1 2 0 2 3  4 6 5 4 7 6  0 5 1 0 4 5  2 7 3 2 6 7  0 3 7 0 7 4  1 6 2 1 5 6]\nAttributeEnd\n";
                    renders[k] = OslRenderTools.Render("kernelemission_" + integrator + k, scene, 512, 3 + k);
                    ASSERT_TRUE(renders[k] != null);
                }
                // the exponential medium is the reference for the emitted spectrum: what remains is the ratio of the two survivals
                double ratio = renders[1].ChannelMeans()[1] / renders[0].ChannelMeans()[1];
                double expected = (1.0 - survival[1]) / (1.0 - survival[0]);
                Console.WriteLine("[BdptVolume] emission under a gamma kernel, " + integrator + ": ratio " + ratio.ToString("F4") + ", expected " + expected.ToString("F4"));
                EXPECT_NEAR(ratio / expected, 1.0, 0.02);
            }
        }
    }
}
