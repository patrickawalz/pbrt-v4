// (not in pbrt-v4) Tests of the lamp spectra (lampspectra.cs): the shares, the colour temperatures, the comparison of the
// fluorescent tubes with the CIE illuminants F11 and F12, the sodium lamp and the glow discharge tube that takes a lamp as its gas.

using System;
using System.Collections.Generic;
using testing;
using static pbrt.pbrt;

namespace pbrt
{
    public static unsafe class LampSpectraTests
    {
        private static double Cct(Spectrum s, out double x, out double y)
        {
            Point2f xy = SpectrumToXYZ(s).xy();
            x = xy.x;
            y = xy.y;
            double n = (x - 0.3320) / (0.1858 - y);
            return 449 * n * n * n + 3525 * n * n + 6823.3 * n + 5520.33;
        }

        // The components sum to one and the spectrum of every lamp holds that radiant power between 360 and 830 nm
        [TEST("LampSpectra", "SharesAreOne")]
        public static void SharesAreOne()
        {
            foreach (string name in LampSpectra.Names)
            {
                LampComponent[] components;
                EXPECT_TRUE(LampSpectra.TryGet(name, out components));
                double sum = 0;
                foreach (LampComponent c in components)
                {
                    sum += c.share;
                }
                double integral = GetNamedSpectrum(name).Integral(360, 830);
                Console.WriteLine($"lamp {name}: shares {sum:F6}, power in 360 to 830 nm {integral:F5}");
                EXPECT_NEAR(1.0, sum, 1e-9);
                EXPECT_NEAR(1.0, integral, 0.01);
            }
        }

        // The colour temperature that each lamp is made for
        [TEST("LampSpectra", "ColourTemperatures")]
        public static void ColourTemperatures()
        {
            string[] names = { "lamp-fluorescent-2700", "lamp-fluorescent-4000", "lamp-fluorescent-5000", "lamp-fluorescent-6500", "lamp-hps",
                               "lamp-hpm", "lamp-hpm-deluxe", "lamp-mh-nasc", "lamp-mh-dytl", "lamp-mh-tlin" };
            double[] targets = { 2700, 4000, 5000, 6500, 2060, 6100, 3900, 3900, 5200, 5600 };
            double[] tolerances = { 80, 80, 80, 150, 150, 250, 150, 200, 200, 200 };
            for (int i = 0; i < names.Length; ++i)
            {
                double x, y;
                double cct = Cct(GetNamedSpectrum(names[i]), out x, out y);
                Console.WriteLine($"lamp {names[i]}: xy {x:F4} {y:F4}, {cct:F0} K against {targets[i]}");
                EXPECT_NEAR(targets[i], cct, tolerances[i]);
            }
        }

        // The fluorescent tubes of the CIE of the same kind: F11 (4000 K, tri-phosphor) and F12 (3000 K, tri-phosphor), F10 (5000 K)
        [TEST("LampSpectra", "FluorescentAgainstCIE")]
        public static void FluorescentAgainstCIE()
        {
            string[] mine = { "lamp-fluorescent-4000", "lamp-fluorescent-2700", "lamp-fluorescent-5000" };
            string[] cie = { "stdillum-F11", "stdillum-F12", "stdillum-F10" };
            double[] tolerances = { 0.012, 0.03, 0.02 };
            for (int i = 0; i < mine.Length; ++i)
            {
                double x0, y0, x1, y1;
                Cct(GetNamedSpectrum(mine[i]), out x0, out y0);
                Cct(GetNamedSpectrum(cie[i]), out x1, out y1);
                double distance = Math.Sqrt((x0 - x1) * (x0 - x1) + (y0 - y1) * (y0 - y1));
                Console.WriteLine($"{mine[i]} xy {x0:F4} {y0:F4}, {cie[i]} xy {x1:F4} {y1:F4}: distance {distance:F4}");
                EXPECT_LT(distance, tolerances[i]);
            }
        }

        // The low pressure sodium lamp is its two lines: nearly all of its power is within 1.5 nm of 589.3 nm, and its efficacy is
        // 683 lm/W times the luminous efficiency of that wavelength
        [TEST("LampSpectra", "LowPressureSodiumIsTheDLines")]
        public static void LowPressureSodiumIsTheDLines()
        {
            Spectrum lamp = GetNamedSpectrum("lamp-lps");
            double near = lamp.Integral(587.8f, 590.8f);
            double efficacy = 683.002 * Spectra.Y().Evaluate(589.3f);
            LampComponent[] components;
            LampSpectra.TryGet("lamp-lps", out components);
            double sum = 0;
            for (double l = 360; l <= 830; l += 0.01)
            {
                sum += LampSpectra.Density(components, l) * Spectra.Y().Evaluate((Float)l) * 0.01;
            }
            Console.WriteLine($"lamp-lps: {near:F4} of the power within 1.5 nm of 589.3, efficacy {683.002 * sum:F1} lm/W against {efficacy:F1}");
            EXPECT_GT(near, 0.97);
            EXPECT_NEAR(efficacy, 683.002 * sum, 0.02 * efficacy);
        }

        // High pressure sodium is self-reversed: the spectrum has a dip at 589 nm between its two humps
        [TEST("LampSpectra", "HighPressureSodiumHasTheDip")]
        public static void HighPressureSodiumHasTheDip()
        {
            Spectrum lamp = GetNamedSpectrum("lamp-hps");
            double left = lamp.Evaluate(562), centre = lamp.Evaluate(589), right = lamp.Evaluate(607);
            Console.WriteLine($"lamp-hps: 562 nm {left:E3}, 589 nm {centre:E3}, 607 nm {right:E3}");
            EXPECT_LT(centre, 0.7 * left);
            EXPECT_LT(centre, 0.7 * right);
        }

        // A glow discharge tube with a lamp as its gas has the spectrum of the lamp
        [TEST("LampSpectra", "GlowTubeTakesTheLamp")]
        public static void GlowTubeTakesTheLamp()
        {
            string[] gases = { "fluorescent", "highpressuresodium", "lowpressuresodium", "metalhalide", "highpressuremercury" };
            string[] names = { "lamp-fluorescent-4000", "lamp-hps", "lamp-lps", "lamp-mh-nasc", "lamp-hpm" };
            for (int g = 0; g < gases.Length; ++g)
            {
                List<ParsedParameter> list = new List<ParsedParameter>();
                ParsedParameter p = new ParsedParameter(null);
                p.type = "point3";
                p.name = "P";
                foreach (float v in new float[] { -1, 0, 0, 1, 0, 0 })
                {
                    p.floats.push_back(v);
                }
                list.Add(p);
                ParsedParameter gas = new ParsedParameter(null);
                gas.type = "string";
                gas.name = "gas";
                gas.strings.push_back(gases[g]);
                list.Add(gas);
                ParameterDictionary parameters = new ParameterDictionary(list, RGBColorSpace.sRGB);
                GlowDischargeMedium medium = GlowDischargeMedium.Create(parameters, new Transform(), new FileLoc(), null);
                LampComponent[] components;
                LampSpectra.TryGet(names[g], out components);
                double sum = 0;
                for (double l = 360; l <= 830; l += 0.02)
                {
                    sum += LampSpectra.Density(components, l) * Spectra.Y().Evaluate((Float)l) * 0.02;
                }
                double expected = 683.002 * sum;
                double efficacy = medium.Lines().LuminousEfficacy();
                Console.WriteLine($"glow gas {gases[g]}: efficacy {efficacy:F1} lm/W against {expected:F1}");
                EXPECT_NEAR(expected, efficacy, 0.01 * expected);
            }
        }
        // The white LEDs have the colour temperature of their names, and the three chips of the RGB white make the white point of D65
        [TEST("LampSpectra", "WhiteLeds")]
        public static void WhiteLeds()
        {
            double[] targets = { 6500, 5000, 4000, 3000, 2700 };
            string[] names = { "led-white-6500", "led-white-5000", "led-white-4000", "led-white-3000", "led-white-2700" };
            for (int i = 0; i < names.Length; ++i)
            {
                double x, y;
                double cct = Cct(GetNamedSpectrum(names[i]), out x, out y);
                Console.WriteLine($"{names[i]}: xy {x:F4} {y:F4}, {cct:F0} K");
                EXPECT_NEAR(targets[i], cct, 60);
            }
            double xr, yr;
            Cct(GetNamedSpectrum("led-rgb-white"), out xr, out yr);
            Console.WriteLine($"led-rgb-white: xy {xr:F4} {yr:F4}");
            EXPECT_NEAR(0.3127, xr, 0.002);
            EXPECT_NEAR(0.3290, yr, 0.002);
        }

        // A coloured LED has its peak and its full width at half maximum, by name or as "led:peak:width"
        [TEST("LampSpectra", "ColourLeds")]
        public static void ColourLeds()
        {
            string[] names = { "led-violet-405", "led-blue-450", "led-cyan-505", "led-green-525", "led-lime-565", "led-amber-595", "led-red-630", "led-deepred-660" };
            double[] peaks = { 405, 450, 505, 525, 565, 595, 630, 660 };
            double[] widths = { 15, 20, 30, 35, 20, 15, 18, 20 };
            for (int i = 0; i < names.Length; ++i)
            {
                Spectrum led = GetNamedSpectrum(names[i]);
                double top = 0, topAt = 0;
                for (double l = 360; l <= 830; l += 0.1)
                {
                    double v = led.Evaluate((Float)l);
                    if (v > top)
                    {
                        top = v;
                        topAt = l;
                    }
                }
                double low = topAt, high = topAt;
                while (led.Evaluate((Float)low) > 0.5 * top)
                {
                    low -= 0.1;
                }
                while (led.Evaluate((Float)high) > 0.5 * top)
                {
                    high += 0.1;
                }
                Console.WriteLine($"{names[i]}: peak {topAt:F1}, full width {high - low:F1}");
                EXPECT_NEAR(peaks[i], topAt, 0.5);
                EXPECT_NEAR(widths[i], high - low, 0.6);
            }
            LampComponent[] parsed;
            EXPECT_TRUE(LampSpectra.TryParametric("led:525:35", out parsed));
            EXPECT_NEAR(525, parsed[0].centre, 1e-9);
            EXPECT_NEAR(35 / 2.3548200450309493, parsed[0].sigma, 1e-9);
            EXPECT_TRUE(!LampSpectra.TryParametric("led:900:35", out parsed));
        }

        // The wavelengths sampled for the lines and the bands of a lamp give its tristimulus values without a bias (the same
        // check as the one of the glow discharge gases, with wide bands)
        [TEST("LampSpectra", "BandsAreUnbiased")]
        public static void BandsAreUnbiased()
        {
            foreach (string name in new string[] { "lamp-fluorescent-4000", "lamp-hps", "lamp-mh-dytl", "led-white-3000", "led-rgb-white" })
            {
                LampComponent[] components;
                LampSpectra.TryGet(name, out components);
                List<double> centres = new List<double>(), shares = new List<double>(), widths = new List<double>();
                foreach (LampComponent c in components)
                {
                    centres.Add(c.centre);
                    shares.Add(c.share);
                    widths.Add(c.sigma);
                }
                LineSpectrum spectrum = new LineSpectrum(centres, shares, widths);
                SpectralLineSampling.Clear();
                SpectralLineSampling.Add(spectrum.centre, spectrum.width, spectrum.share, 0.5);
                double X, Y, Z;
                spectrum.Tristimulus(out X, out Y, out Z);
                RNG rng = new RNG(5);
                int count = 300000;
                double[] mean = new double[3], squares = new double[3];
                for (int i = 0; i < count; ++i)
                {
                    SampledWavelengths lambda = SpectralLineSampling.SampleVisible(rng.Uniform<Float>());
                    SampledSpectrum lines = spectrum.Sample(lambda);
                    double[] v = new double[3];
                    for (int k = 0; k < NSpectrumSamples; ++k)
                    {
                        double pdf = lambda.PDF()[k];
                        v[0] += lines[k] * Spectra.X().Evaluate(lambda[k]) / pdf / NSpectrumSamples;
                        v[1] += lines[k] * Spectra.Y().Evaluate(lambda[k]) / pdf / NSpectrumSamples;
                        v[2] += lines[k] * Spectra.Z().Evaluate(lambda[k]) / pdf / NSpectrumSamples;
                    }
                    for (int c = 0; c < 3; ++c)
                    {
                        mean[c] += v[c];
                        squares[c] += v[c] * v[c];
                    }
                }
                double[] expected = new double[] { X, Y, Z };
                for (int c = 0; c < 3; ++c)
                {
                    mean[c] /= count;
                    double error = Math.Sqrt(Math.Max(0.0, squares[c] / count - mean[c] * mean[c]) / count);
                    Console.WriteLine($"{name} component {c}: {mean[c]:F5} +- {error:F5} expected {expected[c]:F5}");
                    EXPECT_LT(Math.Abs(mean[c] - expected[c]), 4 * error + 1e-4 * expected[c]);
                }
            }
            SpectralLineSampling.Clear();
        }
    }
}
