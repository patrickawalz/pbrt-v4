// (not in pbrt-v4) blendedtransmittance_test.cs
//
// The blended transmittance of blendedtransmittance.cs (Vicini, Jakob and Kaplanyan 2021): the function and its inverse, a slab that absorbs
// (the radiance behind it is f(tau, gamma)) or emits (Le (1 - f)), the exponential limit gamma = 1 against the classical medium (a chromatic medium
// and a scattering one), and a slab whose mode varies along the ray against the march of the recursion at a much smaller step.

using System;
using testing;

namespace pbrt
{
    public static unsafe class BlendedTransmittanceTests
    {
        [TEST("BlendedTransmittance", "InverseAndDerivative")]
        public static void InverseAndDerivative()
        {
            double[] modes = { 0, 0.05, 0.3, 0.7, 0.95, 0.999, 1 };
            foreach (double gamma in modes)
            {
                for (double tau = 0; tau < 9; tau += 0.137)
                {
                    double y = BlendedTransmittance.F(tau, gamma);
                    if (y <= 0)
                    {
                        continue;
                    }
                    double back = BlendedTransmittance.FInverse(y, gamma);
                    EXPECT_NEAR(back, tau, 1e-7 * Math.Max(1, tau));
                    double h = 1e-6;
                    if (Math.Abs(tau - 2) > 1e-3)
                    {
                        double slope = -(BlendedTransmittance.F(tau + h, gamma) - BlendedTransmittance.F(tau - h, gamma)) / (2 * h);
                        EXPECT_NEAR(slope, BlendedTransmittance.G(tau, gamma), 1e-5);
                    }
                }
            }
        }

        // The transmittance of equation 24 with the variance of equation 19 for pink noise, at the distance t of the mean extinction sigma_m
        private static double PinkTransmittance(double hurst, double noise, double sigmaM, double tau)
        {
            double t = tau / sigmaM;
            double variance = noise / (Math.Exp(LogGamma(2 * hurst + 3)) * Math.Abs(Math.Sin(Math.PI * hurst))) * Math.Pow(t, 2 * hurst);
            double alpha = sigmaM * sigmaM / variance;
            return Math.Pow(1 + sigmaM * t / alpha, -alpha);
        }

        private static BlendedTransmittance MakePink(double hurst, double noise, double sigmaM)
        {
            System.Collections.Generic.List<ParsedParameter> list = new System.Collections.Generic.List<ParsedParameter>();
            ParsedParameter kernel = new ParsedParameter(new FileLoc());
            kernel.type = "string";
            kernel.name = "kernel";
            kernel.AddString("fgf");
            list.Add(kernel);
            foreach (System.Collections.Generic.KeyValuePair<string, double> item in new System.Collections.Generic.KeyValuePair<string, double>[]
            {
                new System.Collections.Generic.KeyValuePair<string, double>("fgfhurst", hurst),
                new System.Collections.Generic.KeyValuePair<string, double>("fgfnoise", noise),
                new System.Collections.Generic.KeyValuePair<string, double>("fgfextinction", sigmaM)
            })
            {
                ParsedParameter p = new ParsedParameter(new FileLoc());
                p.type = "float";
                p.name = item.Key;
                p.AddFloat((Float)item.Value);
                list.Add(p);
            }
            return BlendedTransmittance.Create(new ParameterDictionary(list, RGBColorSpace.sRGB), new Transform(), new FileLoc(), null);
        }

        [TEST("BlendedTransmittance", "PinkNoiseFunction")]
        public static void PinkNoiseFunction()
        {
            foreach (double hurst in new double[] { -0.45, -0.25, -0.1 })
            {
                BlendedTransmittance model = MakePink(hurst, 1, 1.3);
                EXPECT_NEAR(model.Density(0, 0), 1.0, 1e-12);
                for (double tau = 0.01; tau < 12; tau *= 1.37)
                {
                    double y = model.Transmittance(tau, 0);
                    EXPECT_NEAR(y, PinkTransmittance(hurst, 1, 1.3, tau), 1e-5 * y + 1e-12);
                    EXPECT_NEAR(model.TransmittanceInverse(y, 0), tau, 1e-6 * Math.Max(1, tau));
                    double h = 1e-6 * tau;
                    double slope = -(model.Transmittance(tau + h, 0) - model.Transmittance(tau - h, 0)) / (2 * h);
                    EXPECT_NEAR(slope, model.Density(tau, 0), 1e-5 + 1e-4 * slope);
                }
                // the density of the free flight integrates to one
                double total = 0, previous = 1;
                for (double tau = 0.001; tau < 40; tau *= 1.01)
                {
                    double value = model.Transmittance(tau, 0);
                    total += previous - value;
                    previous = value;
                }
                EXPECT_NEAR(total + previous, 1.0, 1e-9);
            }
        }

        [TEST("BlendedTransmittance", "PinkNoiseSlab")]
        public static void PinkNoiseSlab()
        {
            double hurst = -0.25;
            // the mean extinction of the medium at density 1 is that of its sigma_a (2) over the spectrum, 0.6 of it in the slab
            string model = "\"string kernel\" \"fgf\" \"float fgfhurst\" -0.25 \"float fgfextinction\" 1.2";
            foreach (string integrator in new string[] { "volpath", "integralvolpath" })
            {
                OslRender open = OslRenderTools.Render("pink_open_" + integrator, Slab(integrator, "MakeNamedMedium \"glow\" \"string type\" \"homogeneous\" \"rgb sigma_a\" [0 0 0] \"rgb sigma_s\" [0 0 0]", true), 256, 3);
                OslRender slab = OslRenderTools.Render("pink_slab_" + integrator, Slab(integrator, Medium(model, ""), true), 1024, 4);
                ASSERT_TRUE(open != null && slab != null);
                double measured = slab.ChannelMeans()[1] / open.ChannelMeans()[1];
                double expected = PinkTransmittance(hurst, 1, 1.2, 1.2);
                Console.WriteLine("[BlendedTransmittance] pink noise slab, " + integrator + ": " + measured.ToString("F4") + ", equation 24 " + expected.ToString("F4"));
                EXPECT_NEAR(measured, expected, 0.02);
            }
        }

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

        private static string Medium(string model, string emission)
        {
            return "MakeNamedMedium \"glow\" \"string type\" \"homogeneous\" \"rgb sigma_a\" [2 2 2] \"rgb sigma_s\" [0 0 0] \"float scale\" 0.6 " + emission + " " + model;
        }

        [TEST("BlendedTransmittance", "AbsorbingSlabHasF")]
        public static void AbsorbingSlabHasF()
        {
            double[] modes = { 0, 0.3, 0.8, 1 };
            foreach (string integrator in new string[] { "volpath", "integralvolpath" })
            {
                OslRender open = OslRenderTools.Render("blend_open_" + integrator, Slab(integrator, "MakeNamedMedium \"glow\" \"string type\" \"homogeneous\" \"rgb sigma_a\" [0 0 0] \"rgb sigma_s\" [0 0 0]", true), 256, 3);
                ASSERT_TRUE(open != null);
                for (int m = 0; m < modes.Length; ++m)
                {
                    string model = "\"string transmittancemodel\" \"blend\" \"float gamma\" " + modes[m].ToString(System.Globalization.CultureInfo.InvariantCulture);
                    OslRender slab = OslRenderTools.Render("blend_ff_" + integrator + m, Slab(integrator, Medium(model, ""), true), 512, 4 + m);
                    ASSERT_TRUE(slab != null);
                    double measured = slab.ChannelMeans()[1] / open.ChannelMeans()[1];
                    double expected = BlendedTransmittance.F(1.2, modes[m]);
                    Console.WriteLine("[BlendedTransmittance] absorbing slab, " + integrator + ", gamma " + modes[m] + ": " + measured.ToString("F4") + ", f(1.2) " + expected.ToString("F4"));
                    EXPECT_NEAR(measured, expected, 0.02);
                }
            }
        }

        [TEST("BlendedTransmittance", "EmittingSlabHasOneMinusF")]
        public static void EmittingSlabHasOneMinusF()
        {
            double[] modes = { 0, 0.3, 0.8, 1 };
            foreach (string integrator in new string[] { "volpath", "integralvolpath" })
            {
                for (int m = 0; m < modes.Length; ++m)
                {
                    string model = "\"string transmittancemodel\" \"blend\" \"float gamma\" " + modes[m].ToString(System.Globalization.CultureInfo.InvariantCulture);
                    OslRender slab = OslRenderTools.Render("blend_glow_" + integrator + m, Slab(integrator, Medium(model, "\"spectrum Le\" [300 1 800 1]"), false), 1024, 4 + m);
                    OslRender reference = OslRenderTools.Render("blend_glow_ref_" + integrator + m, Slab(integrator, Medium("", "\"spectrum Le\" [300 1 800 1]"), false), 1024, 9 + m);
                    ASSERT_TRUE(slab != null && reference != null);
                    // the exponential slab emits Le (1 - exp(-tau)) with the same Le
                    double measured = slab.ChannelMeans()[1] / reference.ChannelMeans()[1] * (1 - Math.Exp(-1.2));
                    double expected = 1 - BlendedTransmittance.F(1.2, modes[m]);
                    Console.WriteLine("[BlendedTransmittance] emitting slab, " + integrator + ", gamma " + modes[m] + ": " + measured.ToString("F4") + ", 1 - f(1.2) " + expected.ToString("F4"));
                    EXPECT_NEAR(measured, expected, 0.03);
                }
            }
        }

        private static string FogScene(string integrator, string medium)
        {
            return "LookAt 0 0 0  0 0 1  0 1 0\nSampler \"independent\"\n" +
                   "Integrator \"" + integrator + "\" \"integer maxdepth\" 6\n" +
                   "Film \"rgb\" \"integer xresolution\" 24 \"integer yresolution\" 16 \"string filename\" \"out.exr\"\n" +
                   medium + "\nMediumInterface \"\" \"fog\"\nCamera \"perspective\" \"float fov\" 60\nWorldBegin\n" +
                   "LightSource \"point\" \"rgb I\" [20 20 20] \"point3 from\" [0 1 3]\n";
        }

        // gamma = 1 is the exponential medium: the scattering of a chromatic fog by the blended volume is that of the classical one
        [TEST("BlendedTransmittance", "ExponentialModeIsTheClassicalMedium")]
        public static void ExponentialModeIsTheClassicalMedium()
        {
            string fog = "MakeNamedMedium \"fog\" \"string type\" \"homogeneous\" \"rgb sigma_a\" [0.1 0.3 0.6] \"rgb sigma_s\" [1.2 0.9 0.6] \"float g\" 0.3 ";
            foreach (string integrator in new string[] { "volpath", "integralvolpath" })
            {
                double[] plain = new double[5], blended = new double[5];
                for (int seed = 0; seed < 5; ++seed)
                {
                    OslRender a = OslRenderTools.Render("blend_plain_" + integrator, FogScene(integrator, fog), 1024, 3 + seed);
                    OslRender b = OslRenderTools.Render("blend_one_" + integrator, FogScene(integrator, fog + "\"string transmittancemodel\" \"blend\" \"float gamma\" 1"), 1024, 13 + seed);
                    ASSERT_TRUE(a != null && b != null);
                    plain[seed] = a.ChannelMeans()[0] + a.ChannelMeans()[1] + a.ChannelMeans()[2];
                    blended[seed] = b.ChannelMeans()[0] + b.ChannelMeans()[1] + b.ChannelMeans()[2];
                }
                Array.Sort(plain);
                Array.Sort(blended);
                Console.WriteLine("[BlendedTransmittance] exponential mode, " + integrator + ": plain " + plain[2].ToString("F5") + ", blended " + blended[2].ToString("F5") + ", ratio " + (blended[2] / plain[2]).ToString("F4"));
                EXPECT_NEAR(blended[2] / plain[2], 1.0, 0.04);
            }
        }

        // The mode goes from 1 to 0 along the ray (the cell centres of a grid of two): the radiance behind an absorbing slab by the march of the
        // recursion of the test at a step of 1e-4
        [TEST("BlendedTransmittance", "VaryingModeFollowsTheRecursion")]
        public static void VaryingModeFollowsTheRecursion()
        {
            string model = "\"string transmittancemodel\" \"blend\" \"float gammagrid\" [1 0] \"integer gammares\" [1 1 2] \"point3 gammap0\" [-1 -1 -0.5] \"point3 gammap1\" [1 1 0.5] \"float marchstep\" 0.02";
            double sigma = 2 * 0.6;
            // the slab is z from -0.5 to 0.5; the mode is 1 up to z = -0.25, 0 from 0.25 and linear between
            double T = 1;
            double step = 1e-4;
            for (double z = -0.5 + step / 2; z < 0.5; z += step)
            {
                double w = (z + 0.5) / 1.0 * 2 - 0.5;
                double gamma = w <= 0 ? 1 : (w >= 1 ? 0 : 1 - w);
                T = BlendedTransmittance.F(BlendedTransmittance.FInverse(T, gamma) + sigma * step, gamma);
            }
            foreach (string integrator in new string[] { "volpath", "integralvolpath" })
            {
                OslRender open = OslRenderTools.Render("blend_var_open_" + integrator, Slab(integrator, "MakeNamedMedium \"glow\" \"string type\" \"homogeneous\" \"rgb sigma_a\" [0 0 0] \"rgb sigma_s\" [0 0 0]", true), 256, 3);
                OslRender slab = OslRenderTools.Render("blend_var_" + integrator, Slab(integrator, Medium(model, ""), true), 1024, 4);
                ASSERT_TRUE(open != null && slab != null);
                double measured = slab.ChannelMeans()[1] / open.ChannelMeans()[1];
                Console.WriteLine("[BlendedTransmittance] varying mode, " + integrator + ": " + measured.ToString("F4") + ", recursion " + T.ToString("F4"));
                EXPECT_NEAR(measured, T, 0.02);
            }
        }
    }
}
