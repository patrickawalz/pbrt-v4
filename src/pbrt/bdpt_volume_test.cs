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
    }
}
