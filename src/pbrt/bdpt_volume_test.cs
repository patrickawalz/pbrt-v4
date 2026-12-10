// (not in pbrt-v4) Tests of bdpt (and of mlt, which has its subpaths) on the production volumes with the settings that make a volume
// gather light by itself: the means have to be those of volpath.

using System;
using testing;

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
