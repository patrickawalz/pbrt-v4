// (not in pbrt-v4) freepathkernel_test.cs
//
// The designed free flights of freepathkernel.cs (Bitterli et al. 2018, section 4.1 and Algorithm 1):
//   - the relations of Figure 4 between pp, pf, fp and ff, and that the draws of fp and pp have those distributions;
//   - a slab that absorbs, seen against an emitter, has the radiance ff(tau); a slab that emits has Le mean (1 - ff(tau));
//   - the sum of exponentials, which is also a mean of exponentials (the scale mixture "deltasum" of kernelmedium.cs, with the weights of
//     the free flight w_i = v_i s_i at the rates s_i), is the same medium by both: the scattering, and the glow of a medium that scatters, are
//     the same by "volpath", "integralvolpath" and "integralbdpt";
//   - the optical depth of a medium that varies (a grid, whose density is linear between its samples).

using System;
using System.Collections.Generic;
using testing;

namespace pbrt
{
    public static unsafe class FreePathKernelTests
    {
        private static ParsedParameter FloatList(string name, params Float[] values)
        {
            ParsedParameter p = new ParsedParameter(new FileLoc());
            p.type = "float";
            p.name = name;
            for (int i = 0; i < values.Length; ++i)
            {
                p.AddFloat(values[i]);
            }
            return p;
        }

        private static ParsedParameter Text(string name, string value)
        {
            ParsedParameter p = new ParsedParameter(new FileLoc());
            p.type = "string";
            p.name = name;
            p.AddString(value);
            return p;
        }

        private static ParsedParameter Whole(string name, int value)
        {
            ParsedParameter p = new ParsedParameter(new FileLoc());
            p.type = "integer";
            p.name = name;
            p.AddInt(value);
            return p;
        }

        private static FreePathKernel Make(params ParsedParameter[] parameters)
        {
            return FreePathKernel.Create(new ParameterDictionary(new List<ParsedParameter>(parameters), RGBColorSpace.sRGB), new FileLoc());
        }

        // The designs: name, kernel
        private static List<KeyValuePair<string, FreePathKernel>> Designs()
        {
            List<KeyValuePair<string, FreePathKernel>> designs = new List<KeyValuePair<string, FreePathKernel>>();
            designs.Add(new KeyValuePair<string, FreePathKernel>("delta", Make(Text("freeflight", "delta"), FloatList("freeflightmean", 0.75f))));
            designs.Add(new KeyValuePair<string, FreePathKernel>("deltasum", Make(Text("freeflight", "deltasum"), FloatList("freeflightimpulses", 0.4f, 0.9f, 1.3f, 1.5f))));
            designs.Add(new KeyValuePair<string, FreePathKernel>("uniform", Make(Text("freeflight", "uniform"), FloatList("freeflightmin", 0.25f), FloatList("freeflightmax", 1.5f))));
            designs.Add(new KeyValuePair<string, FreePathKernel>("linear", Make(Text("freeflight", "linear"), FloatList("freeflightmax", 3))));
            designs.Add(new KeyValuePair<string, FreePathKernel>("exponentials", Make(Text("freeflight", "exponentials"), FloatList("freeflightrates", 0.5f, 3), FloatList("freeflightweights", 0.4f, 0.6f))));
            designs.Add(new KeyValuePair<string, FreePathKernel>("erlang2", Make(Text("freeflight", "erlang"), FloatList("freeflightrate", 3))));
            designs.Add(new KeyValuePair<string, FreePathKernel>("erlang4", Make(Text("freeflight", "erlang"), Whole("freeflightshape", 4), FloatList("freeflightrate", 5))));
            return designs;
        }

        sealed class Draws : VolumeServices
        {
            public Draws(ulong seed) { rng = new RNG(seed); }

            public override bool GetNearestHit(Ray ray, out Point3f P, out Float distance, out VolumeGeometry g)
            {
                g = null;
                P = ray.o;
                distance = Float.PositiveInfinity;
                return false;
            }

            public override Float GenerateRandomNumber() { return rng.Uniform<Float>(); }

            public override bool GenerateLightSample(VolumeContext ctx, MediumInteraction point, PhaseFunction phase, out Vector3f wi, out SampledSpectrum L,
                                                     out SampledSpectrum beamTransmittance, out SampledSpectrum beamR)
            {
                wi = default;
                L = default;
                beamTransmittance = default;
                beamR = default;
                return false;
            }

            public override bool GenerateLightSample(VolumeContext ctx, MediumInteraction point, out Vector3f wi, out SampledSpectrum L)
            {
                wi = default;
                L = default;
                return false;
            }
        }

        // pf is the integral of pp from tau on, fp is pf over the mean and ff the integral of fp from tau on: the relations of Figure 4
        [TEST("FreePathKernel", "RelationsOfTheTransportFunctions")]
        public static void RelationsOfTheTransportFunctions()
        {
            foreach (KeyValuePair<string, FreePathKernel> design in Designs())
            {
                FreePathKernel kernel = design.Value;
                EXPECT_NEAR(kernel.Pf(0), 1.0, 1e-12);
                EXPECT_NEAR(kernel.Ff(0), 1.0, 1e-12);
                // ff' = -fp, by differences away from the corners of the piecewise functions
                int checkedPoints = 0;
                for (double tau = 0.0371; tau < 3.2; tau += 0.1163)
                {
                    double h = 1e-5;
                    double slope = -(kernel.Ff(tau + h) - kernel.Ff(tau - h)) / (2 * h);
                    if (Math.Abs(kernel.Fp(tau + h) - kernel.Fp(tau - h)) > 1e-3)
                    {
                        continue;
                    }
                    EXPECT_NEAR(slope, kernel.Fp(tau), 1e-4);
                    if (!kernel.Atomic)
                    {
                        double slopePf = -(kernel.Pf(tau + h) - kernel.Pf(tau - h)) / (2 * h);
                        EXPECT_NEAR(slopePf, kernel.Pp(tau), 1e-4);
                    }
                    ++checkedPoints;
                }
                EXPECT_GT(checkedPoints, 10);
                // the mean is the integral of pf, and of pp tau where pp has a density
                double integral = 0;
                int steps = 400000;
                double upper = 40;
                for (int i = 0; i < steps; ++i)
                {
                    integral += kernel.Pf((i + 0.5) * upper / steps) * upper / steps;
                }
                EXPECT_NEAR(integral, kernel.mean, 2e-4 * Math.Max(1, kernel.mean));
                Console.WriteLine("[FreePathKernel] " + design.Key + ": mean " + kernel.mean.ToString("F4") + ", ff(1) " + kernel.Ff(1).ToString("F4") + ", pf(1) " + kernel.Pf(1).ToString("F4"));
            }
        }

        // The draws of the free flight from a surface have the survival ff, and those of a free flight from a scatterer have pf
        [TEST("FreePathKernel", "DrawsHaveTheirDistributions")]
        public static void DrawsHaveTheirDistributions()
        {
            foreach (KeyValuePair<string, FreePathKernel> design in Designs())
            {
                FreePathKernel kernel = design.Value;
                Draws rs = new Draws(5);
                int count = 400000;
                double[] marks = { 0.1, 0.3, 0.6, 1.0, 1.7, 2.5 };
                int[] fpBeyond = new int[marks.Length], ppBeyond = new int[marks.Length];
                for (int n = 0; n < count; ++n)
                {
                    double fromSurface = kernel.SampleFp(rs);
                    int atom;
                    double fromCollision = kernel.SamplePp(rs, out atom);
                    for (int k = 0; k < marks.Length; ++k)
                    {
                        if (fromSurface > marks[k])
                        {
                            ++fpBeyond[k];
                        }
                        if (fromCollision > marks[k])
                        {
                            ++ppBeyond[k];
                        }
                    }
                }
                for (int k = 0; k < marks.Length; ++k)
                {
                    EXPECT_NEAR((double)fpBeyond[k] / count, kernel.Ff(marks[k]), 4e-3);
                    EXPECT_NEAR((double)ppBeyond[k] / count, kernel.Pf(marks[k]), 4e-3);
                }
            }
        }

        // A slab of an absorbing medium in front of an emitter, or of an emitting medium against black. The kernel is that of the slab: tau = sigma d.
        private static string Slab(string integrator, string medium, bool emitterBehind)
        {
            string scene = "LookAt 0 0 -3  0 0 0  0 1 0\nCamera \"perspective\" \"float fov\" 10\nSampler \"independent\"\n" +
                           "Integrator \"" + integrator + "\" \"integer maxdepth\" 4\n" +
                           "Film \"rgb\" \"integer xresolution\" 8 \"integer yresolution\" 8 \"string filename\" \"out.exr\"\nWorldBegin\n" + medium + "\n" +
                           "AttributeBegin\nMediumInterface \"\" \"glow\"\nMaterial \"interface\"\n" +
                           "Shape \"trianglemesh\" \"point3 P\" [-1 -1 -0.5  1 -1 -0.5  1 1 -0.5  -1 1 -0.5  -1 -1 0.5  1 -1 0.5  1 1 0.5  -1 1 0.5] " +
                           "\"integer indices\" [0 1 2 0 2 3  4 6 5 4 7 6  0 5 1 0 4 5  2 7 3 2 6 7  0 3 7 0 7 4  1 6 2 1 5 6]\nAttributeEnd\n";
            if (emitterBehind)
            {
                scene += "AttributeBegin\nAreaLightSource \"diffuse\" \"rgb L\" [1 1 1]\n" +
                         "Shape \"trianglemesh\" \"point3 P\" [-3 -3 2  3 -3 2  3 3 2  -3 3 2] \"integer indices\" [0 2 1 0 3 2]\nAttributeEnd\n";
            }
            return scene;
        }

        private static string Medium(string design, string extra, string emission)
        {
            return "MakeNamedMedium \"glow\" \"string type\" \"homogeneous\" \"rgb sigma_a\" [2 2 2] \"rgb sigma_s\" [0 0 0] " + emission + " " + design + " " + extra;
        }

        private static readonly string[] DesignText =
        {
            "\"string freeflight\" \"delta\" \"float freeflightmean\" 0.75",
            "\"string freeflight\" \"deltasum\" \"float freeflightimpulses\" [0.4 0.9 1.3 1.5]",
            "\"string freeflight\" \"uniform\" \"float freeflightmin\" 0.25 \"float freeflightmax\" 1.5",
            "\"string freeflight\" \"linear\" \"float freeflightmax\" 3",
            "\"string freeflight\" \"exponentials\" \"float freeflightrates\" [0.5 3] \"float freeflightweights\" [0.4 0.6]",
            "\"string freeflight\" \"erlang\" \"float freeflightrate\" 3",
            "\"string freeflight\" \"erlang\" \"integer freeflightshape\" 4 \"float freeflightrate\" 5"
        };

        // tau = 0.6 and 2: sigma 2 over a slab of depth one is tau = 2; the sigma of 0.6 is given to the scene below
        [TEST("FreePathKernel", "AbsorbingSlabHasFf")]
        public static void AbsorbingSlabHasFf()
        {
            List<KeyValuePair<string, FreePathKernel>> designs = Designs();
            foreach (string integrator in new string[] { "volpath", "integralvolpath", "integralbdpt" })
            {
                OslRender open = OslRenderTools.Render("freepath_open_" + integrator, Slab(integrator, "MakeNamedMedium \"glow\" \"string type\" \"homogeneous\" \"rgb sigma_a\" [0 0 0] \"rgb sigma_s\" [0 0 0]", true), 256, 3);
                ASSERT_TRUE(open != null);
                double reference = open.ChannelMeans()[1];
                for (int d = 0; d < designs.Count; ++d)
                {
                    FreePathKernel kernel = designs[d].Value;
                    // sigma 2 over the depth 1, and the same through the scale of the medium 0.6 (tau = 1.2)
                    OslRender slab = OslRenderTools.Render("freepath_ff_" + integrator + d, Slab(integrator, Medium(DesignText[d], "\"float scale\" 0.6", ""), true), 512, 4 + d);
                    ASSERT_TRUE(slab != null);
                    double measured = slab.ChannelMeans()[1] / reference;
                    Console.WriteLine("[FreePathKernel] absorbing slab, " + integrator + ", " + designs[d].Key + ": " + measured.ToString("F4") + ", ff(1.2) " + kernel.Ff(1.2).ToString("F4"));
                    EXPECT_NEAR(measured, kernel.Ff(1.2), 0.02);
                }
            }
        }

        // The slab that emits: Le over mean (1 - ff(tau)) over sigma ... the integral of sigma_a Le pf(sigma t) over the depth is Le mean (1 - ff(tau))
        [TEST("FreePathKernel", "EmittingSlabHasPf")]
        public static void EmittingSlabHasPf()
        {
            List<KeyValuePair<string, FreePathKernel>> designs = Designs();
            foreach (string integrator in new string[] { "volpath", "integralvolpath", "integralbdpt" })
            {
                OslRender exponential = OslRenderTools.Render("freepath_glow_exp_" + integrator, Slab(integrator, Medium("", "\"float scale\" 0.6", "\"spectrum Le\" [300 1 800 1]"), false), 512, 3);
                ASSERT_TRUE(exponential != null);
                double expected0 = 1 - Math.Exp(-1.2);
                for (int d = 0; d < designs.Count; ++d)
                {
                    FreePathKernel kernel = designs[d].Value;
                    OslRender slab = OslRenderTools.Render("freepath_glow_" + integrator + d, Slab(integrator, Medium(DesignText[d], "\"float scale\" 0.6", "\"spectrum Le\" [300 1 800 1]"), false), 1024, 4 + d);
                    ASSERT_TRUE(slab != null);
                    double ratio = slab.ChannelMeans()[1] / exponential.ChannelMeans()[1];
                    double expected = kernel.mean * (1 - kernel.Ff(1.2)) / expected0;
                    Console.WriteLine("[FreePathKernel] emitting slab, " + integrator + ", " + designs[d].Key + ": ratio to the exponential " + ratio.ToString("F4") + ", expected " + expected.ToString("F4"));
                    EXPECT_NEAR(ratio / expected, 1.0, 0.03);
                }
            }
        }

        // The medium that scatters, lit by a point light in it, the camera in it
        private static string FogScene(string integrator, string medium)
        {
            return "LookAt 0 0 0  0 0 1  0 1 0\nSampler \"independent\"\n" +
                   "Integrator \"" + integrator + "\" \"integer maxdepth\" 6\n" +
                   "Film \"rgb\" \"integer xresolution\" 24 \"integer yresolution\" 16 \"string filename\" \"out.exr\"\n" +
                   medium + "\nMediumInterface \"\" \"fog\"\nCamera \"perspective\" \"float fov\" 60\nWorldBegin\n" +
                   "LightSource \"point\" \"rgb I\" [20 20 20] \"point3 from\" [0 1 3]\n";
        }

        // A mean of exponentials is a sum of exponentials: scales s_i with weights v_i of mean 1 are the rates s_i with the weights v_i s_i of the free flight
        private const string FogCommon = "MakeNamedMedium \"fog\" \"string type\" \"homogeneous\" \"rgb sigma_a\" [0.3 0.3 0.3] \"rgb sigma_s\" [0.9 0.9 0.9] \"float g\" 0.3 ";
        private const string ByScales = "\"string kernel\" \"deltasum\" \"float kernelscales\" [0.5 1.75] \"float kernelweights\" [0.6 0.4] ";
        private const string ByFreeFlight = "\"string freeflight\" \"exponentials\" \"float freeflightrates\" [0.5 1.75] \"float freeflightweights\" [0.3 0.7] ";

        private static void ExpectSameMean(string label, string integrator, string emission, int spp)
        {
            // (a point light in the fog gives rare large samples to the paths from the camera: the median of five seeds)
            double[] byScales = new double[5], byFlights = new double[5];
            for (int seed = 0; seed < 5; ++seed)
            {
                OslRender scales = OslRenderTools.Render("freepath_scales_" + label, FogScene(integrator, FogCommon + ByScales + emission), spp, 3 + seed);
                OslRender flights = OslRenderTools.Render("freepath_flights_" + label, FogScene(integrator, FogCommon + ByFreeFlight + emission), spp, 13 + seed);
                ASSERT_TRUE(scales != null && flights != null);
                byScales[seed] = scales.ChannelMeans()[1];
                byFlights[seed] = flights.ChannelMeans()[1];
            }
            Array.Sort(byScales);
            Array.Sort(byFlights);
            double expected = byScales[2], measured = byFlights[2];
            Console.WriteLine("[FreePathKernel] " + label + ": by scales " + expected.ToString("F5") + ", by free flight " + measured.ToString("F5") + ", ratio " + (measured / expected).ToString("F4"));
            EXPECT_NEAR(measured / expected, 1.0, 0.04);
        }

        [TEST("FreePathKernel", "SumOfExponentialsIsTheScaleMixtureVolpath")]
        public static void SumOfExponentialsIsTheScaleMixtureVolpath()
        {
            ExpectSameMean("volpath", "volpath", "", 1024);
        }

        [TEST("FreePathKernel", "SumOfExponentialsIsTheScaleMixtureIntegralVolpath")]
        public static void SumOfExponentialsIsTheScaleMixtureIntegralVolpath()
        {
            ExpectSameMean("integralvolpath", "integralvolpath", "", 1024);
        }

        [TEST("FreePathKernel", "SumOfExponentialsIsTheScaleMixtureBdpt")]
        public static void SumOfExponentialsIsTheScaleMixtureBdpt()
        {
            ExpectSameMean("integralbdpt", "integralbdpt", "", 1024);
        }

        // The glow of a medium that also scatters: what the glow of the medium does at the points that the path scatters at
        [TEST("FreePathKernel", "GlowOfAScatteringMediumIsTheSame")]
        public static void GlowOfAScatteringMediumIsTheSame()
        {
            foreach (string integrator in new string[] { "volpath", "integralvolpath", "integralbdpt" })
            {
                ExpectSameMean("glow_" + integrator, integrator, "\"spectrum Le\" [300 2 800 2] ", 1024);
            }
        }

        // The optical depth of a grid whose density rises along the ray: the slab by the designed kernel against the optical depth of the ramp
        [TEST("FreePathKernel", "OpticalDepthOfAGradedSlab")]
        public static void OpticalDepthOfAGradedSlab()
        {
            // density samples 0.5 and 3.5 along z of the unit cube: linear between z = 0.25 and 0.75, constant beyond
            string medium = "MakeNamedMedium \"glow\" \"string type\" \"uniformgrid\" \"integer nx\" 1 \"integer ny\" 1 \"integer nz\" 2 \"float density\" [0.5 3.5] " +
                            "\"rgb sigma_a\" [1 1 1] \"rgb sigma_s\" [0 0 0] \"string freeflight\" \"erlang\" \"float freeflightrate\" 3 ";
            string scene = "LookAt 0.5 0.5 -3  0.5 0.5 0  0 1 0\nCamera \"orthographic\" \"float screenwindow\" [-0.02 0.02 -0.02 0.02]\nSampler \"independent\"\n" +
                           "Integrator \"integralvolpath\" \"integer maxdepth\" 4\n" +
                           "Film \"rgb\" \"integer xresolution\" 8 \"integer yresolution\" 8 \"string filename\" \"out.exr\"\nWorldBegin\n" + medium + "\n" +
                           "AttributeBegin\nMediumInterface \"\" \"glow\"\nMaterial \"interface\"\n" +
                           "Shape \"trianglemesh\" \"point3 P\" [-0.5 -0.5 -0.2  1.5 -0.5 -0.2  1.5 1.5 -0.2  -0.5 1.5 -0.2  -0.5 -0.5 1.2  1.5 -0.5 1.2  1.5 1.5 1.2  -0.5 1.5 1.2] " +
                           "\"integer indices\" [0 1 2 0 2 3  4 6 5 4 7 6  0 5 1 0 4 5  2 7 3 2 6 7  0 3 7 0 7 4  1 6 2 1 5 6]\nAttributeEnd\n" +
                           "AttributeBegin\nAreaLightSource \"diffuse\" \"rgb L\" [1 1 1]\n" +
                           "Shape \"trianglemesh\" \"point3 P\" [-3 -3 2  3 -3 2  3 3 2  -3 3 2] \"integer indices\" [0 2 1 0 3 2]\nAttributeEnd\n";
            string open = scene.Replace("\"float density\" [0.5 3.5]", "\"float density\" [0 0]");
            string exponential = scene.Replace(" \"string freeflight\" \"erlang\" \"float freeflightrate\" 3", "");
            OslRender reference = OslRenderTools.Render("freepath_graded_open", open, 128, 3);
            OslRender byExponential = OslRenderTools.Render("freepath_graded_exp", exponential, 2048, 5);
            OslRender graded = OslRenderTools.Render("freepath_graded", scene, 8192, 4);
            ASSERT_TRUE(reference != null && graded != null && byExponential != null);
            // the optical depth of the grid, from the exponential medium: T = exp(-tau)
            double tau = -Math.Log(byExponential.ChannelMeans()[1] / reference.ChannelMeans()[1]);
            FreePathKernel kernel = Make(Text("freeflight", "erlang"), FloatList("freeflightrate", 3));
            double measured = graded.ChannelMeans()[1] / reference.ChannelMeans()[1];
            Console.WriteLine("[FreePathKernel] graded slab: " + measured.ToString("F5") + ", ff(" + tau.ToString("F4") + ") " + kernel.Ff(tau).ToString("F5"));
            EXPECT_NEAR(measured / kernel.Ff(tau), 1.0, 0.06);
        }
    }
}
