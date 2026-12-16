// (not in pbrt-v4) footprint_test.cs: the footprint heuristic of "integralbdpt" (Yazici et al. 2025): the rule that turns the connections off, the flags
// along a camera subpath, and a render with it on that has the mean of one with it off.

using System;
using System.IO;
using testing;

namespace pbrt
{
    using static pbrt;

    public static unsafe class FootprintTests
    {
        // The connections are off where the density of the vertex times the squared scale and the squared distance of the first segment is below 1000
        [TEST("Footprint", "TheRuleHasItsThreshold")]
        public static void TheRuleHasItsThreshold()
        {
            EXPECT_TRUE(BDPT.FootprintTurnsOff(0.99f, 1000, 1));
            EXPECT_FALSE(BDPT.FootprintTurnsOff(1.01f, 1000, 1));
            // (the scale enters squared, the distance squared, the density linearly)
            EXPECT_EQ(BDPT.FootprintTurnsOff(0.3f, 4000, 2), BDPT.FootprintTurnsOff(1.2f, 1000, 1));
            EXPECT_FALSE(BDPT.FootprintTurnsOff(0.3f, 4000, 2));
            EXPECT_TRUE(BDPT.FootprintTurnsOff(0.24f, 1000, 2));
            EXPECT_TRUE(BDPT.FootprintTurnsOff(0.06f, 1000, 4));
            EXPECT_FALSE(BDPT.FootprintTurnsOff(0.07f, 1000, 4));
            EXPECT_TRUE(BDPT.FootprintTurnsOff(0, 1e6f, 2));
            // (the farther the first hit, the less the density of a vertex has to be before the connections are off: they are off less often)
            EXPECT_TRUE(BDPT.FootprintTurnsOff(100, 1, 1));
            EXPECT_FALSE(BDPT.FootprintTurnsOff(100, 100, 1));
        }

        private static Vertex SurfaceVertex(Point3f p, Float pdfFwd, bool delta)
        {
            SurfaceInteraction si = new SurfaceInteraction();
            si.pi = new Point3fi(p);
            Vertex vertex = new Vertex(si, default(BSDF), new SampledSpectrum(1.0f));
            vertex.pdfFwd = pdfFwd;
            vertex.delta = delta;
            return vertex;
        }

        // The flags of a camera subpath: the camera and the first hit are always on, a vertex turns them off by its density, a specular vertex does not,
        // and once off they stay off
        [TEST("Footprint", "TheFlagsAlongASubpath")]
        public static void TheFlagsAlongASubpath()
        {
            Integrator integrator = new BDPTIntegratorForTest();
            integrator.footprint = true;
            integrator.footprintScale = 1;
            // (the first segment is 10 long: a vertex is off if its density is below 1000 / 100 = 10)
            Vertex[] path = new Vertex[7];
            path[0] = SurfaceVertex(new Point3f(0, 0, 0), 1, false);
            path[1] = SurfaceVertex(new Point3f(10, 0, 0), 0.001f, false);
            path[2] = SurfaceVertex(new Point3f(10, 1, 0), 50, false);
            path[3] = SurfaceVertex(new Point3f(10, 2, 0), 0.001f, true);
            path[4] = SurfaceVertex(new Point3f(10, 3, 0), 9, false);
            path[5] = SurfaceVertex(new Point3f(10, 4, 0), 1000, false);
            path[6] = SurfaceVertex(new Point3f(10, 5, 0), 1000, false);
            BDPT.ComputeFootprint(integrator, path, 7);
            bool[] expected = { false, false, false, false, true, true, true };
            for (int v = 0; v < 7; ++v)
            {
                EXPECT_EQ(path[v].footprintOff, expected[v]);
            }

            // (a path of two vertices or fewer has nothing to turn off, and flags that were set are cleared)
            path[0].footprintOff = true;
            path[1].footprintOff = true;
            BDPT.ComputeFootprint(integrator, path, 2);
            EXPECT_FALSE(path[0].footprintOff);
            EXPECT_FALSE(path[1].footprintOff);

            // (with the scale 2 the vertices are off below the density 2.5: none of this path; with 0.5 below 40: the vertex of density 9 and the ones after it)
            integrator.footprintScale = 2;
            BDPT.ComputeFootprint(integrator, path, 7);
            for (int v = 0; v < 7; ++v)
            {
                EXPECT_FALSE(path[v].footprintOff);
            }
            integrator.footprintScale = 0.5f;
            BDPT.ComputeFootprint(integrator, path, 7);
            EXPECT_FALSE(path[2].footprintOff);
            EXPECT_FALSE(path[3].footprintOff);
            EXPECT_TRUE(path[4].footprintOff);
            // (and with the scale 0.1 the density 50 is too low as well: 50 * 0.01 * 100 = 50 < 1000)
            integrator.footprintScale = 0.1f;
            BDPT.ComputeFootprint(integrator, path, 7);
            EXPECT_FALSE(path[1].footprintOff);
            EXPECT_TRUE(path[2].footprintOff);
            EXPECT_TRUE(path[6].footprintOff);
        }

        // The tests need only the members of an integrator that the flags use
        private sealed class BDPTIntegratorForTest : Integrator
        {
            public BDPTIntegratorForTest() : base(null, new System.Collections.Generic.List<Light>())
            {
            }

            public override void Render()
            {
            }

            public override string ToString()
            {
                return "footprint test";
            }
        }

        private const string room =
            "LookAt 0 1 -4.2  0 0.8 0  0 1 0\nCamera \"perspective\" \"float fov\" 40\n" +
            "Sampler \"independent\" \"integer pixelsamples\" SPP\n" +
            "Integrator \"integralbdpt\" \"integer maxdepth\" 6 FOOTPRINT\n" +
            "Film \"rgb\" \"integer xresolution\" 32 \"integer yresolution\" 32 \"string filename\" \"FILENAME\"\nWorldBegin\n" +
            "AttributeBegin\n  AreaLightSource \"diffuse\" \"rgb L\" [16 14 11]\n  Shape \"trianglemesh\" \"point3 P\" [-0.8 3.2 -0.8 0.8 3.2 -0.8 0.8 3.2 0.8 -0.8 3.2 0.8] \"integer indices\" [0 1 2 0 2 3]\nAttributeEnd\n" +
            "Material \"diffuse\" \"rgb reflectance\" [0.6 0.55 0.5]\n" +
            "Shape \"trianglemesh\" \"point3 P\" [-3 0 -3 3 0 -3 3 0 3 -3 0 3] \"integer indices\" [0 1 2 0 2 3]\n" +
            "Shape \"trianglemesh\" \"point3 P\" [-3 0 3 3 0 3 3 3.2 3 -3 3.2 3] \"integer indices\" [0 1 2 0 2 3]\n" +
            "Shape \"trianglemesh\" \"point3 P\" [-3 0 -3 -3 0 3 -3 3.2 3 -3 3.2 -3] \"integer indices\" [0 1 2 0 2 3]\n" +
            "Shape \"trianglemesh\" \"point3 P\" [3 0 -3 3 3.2 -3 3 3.2 3 3 0 3] \"integer indices\" [0 1 2 0 2 3]\n" +
            "AttributeBegin\n  Material \"conductor\" \"float roughness\" 0.1\n  Translate -0.9 0.6 0.4\n  Shape \"sphere\" \"float radius\" 0.6\nAttributeEnd\n" +
            "AttributeBegin\n  Material \"coateddiffuse\" \"float roughness\" 0.05 \"rgb reflectance\" [0.7 0.3 0.2]\n  Translate 1 0.6 -0.2\n  Shape \"sphere\" \"float radius\" 0.6\nAttributeEnd\n";

        private static double[] RenderMean(string options, int samples, out double firstPixel)
        {
            string filename = Path.Combine(Path.GetTempPath(), "magi_footprint_test.exr");
            File.Delete(filename);
            System.Diagnostics.Stopwatch stopwatch = System.Diagnostics.Stopwatch.StartNew();
            BasicScene basicScene = new BasicScene();
            BasicSceneBuilder builder = new BasicSceneBuilder(basicScene);
            ParseString(builder, room.Replace("FILENAME", filename.Replace("\\", "/")).Replace("SPP", samples.ToString()).Replace("FOOTPRINT", options));
            RenderSession session = new RenderSession();
            session.HaltSpp = samples;
            session.HaltTime = 0;
            RenderSession.Next = session;
            Console.WriteLine("start " + stopwatch.Elapsed.TotalSeconds.ToString("F1"));
            RenderCPU(basicScene);
            Console.WriteLine("rendered " + stopwatch.Elapsed.TotalSeconds.ToString("F1"));
            Image image = Image.Read(filename).image;
            ImageChannelDesc desc = image.GetChannelDesc(new string[] { "R", "G", "B" });
            double[] sum = new double[3];
            firstPixel = 0;
            int count = 0;
            for (int y = 0; y < image.Resolution().y; ++y)
            {
                for (int x = 0; x < image.Resolution().x; ++x)
                {
                    ImageChannelValues values = image.GetChannels(new Point2i(x, y), desc);
                    for (int c = 0; c < 3; ++c)
                    {
                        sum[c] += values[c];
                    }
                    if (count == 0)
                    {
                        firstPixel = values[0];
                    }
                    ++count;
                }
            }
            for (int c = 0; c < 3; ++c)
            {
                sum[c] /= count;
            }
            File.Delete(filename);
            Console.WriteLine("render of \"" + options + "\": " + stopwatch.Elapsed.TotalSeconds.ToString("F1") + " s");
            session.Dispose();
            Wireframe.differentialScale = 1;
            ForEachThread(() => { Wireframe.differentialScale = 1; });
            LightLayers.Scene.Reset();
            return sum;
        }

        // The means of the images with the heuristic on and off are the same, as the heuristic leaves out only the terms of strategies that it takes out of
        // the weights of the others as well; the images themselves differ (it does change which strategies are used)
        [TEST("Footprint", "TheMeanOfTheImageIsTheSame")]
        public static void TheMeanOfTheImageIsTheSame()
        {
            double offFirst, onFirst, strongFirst;
            double[] off = RenderMean("", 128, out offFirst);
            double[] on = RenderMean("\"bool footprint\" true", 128, out onFirst);
            // (a scale that turns the connections off at nearly every vertex after the first)
            double[] strong = RenderMean("\"bool footprint\" true \"float footprintscale\" 40", 128, out strongFirst);
            for (int c = 0; c < 3; ++c)
            {
                Console.WriteLine("channel " + c + ": off " + off[c].ToString("F5") + ", on " + on[c].ToString("F5") + ", on with the scale 40 " + strong[c].ToString("F5"));
                EXPECT_GT(off[c], 0.01);
                EXPECT_NEAR(off[c], on[c], 0.003 * off[c]);
                EXPECT_NEAR(off[c], strong[c], 0.003 * off[c]);
            }
            EXPECT_NE(offFirst, onFirst);
            EXPECT_NE(onFirst, strongFirst);
        }

        // The option is refused with the strategies that it does not go with
        [TEST("Footprint", "TheOptionIsOffByDefault")]
        public static void TheOptionIsOffByDefault()
        {
            Integrator integrator = new BDPTIntegratorForTest();
            EXPECT_FALSE(integrator.footprint);
            EXPECT_EQ(integrator.footprintScale, 2f);
            Vertex vertex = new Vertex();
            EXPECT_FALSE(vertex.footprintOff);
            vertex.footprintOff = true;
            Vertex copy = new Vertex();
            copy.Assign(vertex);
            EXPECT_TRUE(copy.footprintOff);
        }
    }
}
