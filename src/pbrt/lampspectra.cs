// (not in pbrt-v4) The spectra of discharge lamps, as named spectra that every light can use ("spectrum L" "lamp-hps") and as the
// spectrum of a glow discharge tube ("string gas" "highpressuresodium").
//
//   lamp-lps                  low pressure sodium: the D lines at 589.0 and 589.6 nm, a trace of 568 and 615 nm
//   lamp-hps                  high pressure sodium: the broad, self-reversed lines, a dip at 589 nm, 2060 K
//   lamp-hpm                  clear high pressure mercury: the broadened lines of mercury and a red continuum, 6100 K
//   lamp-hpm-deluxe           the same with the red phosphor of a colour corrected bulb, 3900 K
//   lamp-fluorescent-2700, -4000, -5000, -6500
//                             a fluorescent tube: the mercury lines and the tri-phosphor (BAM blue at 450 nm, LaPO4:Ce,Tb green
//                             at 543.5 nm and Y2O3:Eu red at 611 nm), with the mix of the phosphors for the colour temperature
//   lamp-mh-nasc, lamp-mh-dytl, lamp-mh-tlin
//                             metal halide: sodium and scandium (warm, 3900 K), dysprosium and thallium (5200 K), thallium and
//                             indium (the three lines of Tl 535, In 451 and Li 671 nm, 5600 K)
//
// What these are. A spectrum is a sum of Gaussians (a centre, a standard deviation, a share of the radiant power): the lines
// with the widths of their pressure broadening and the broad bands of the phosphors and halides. The centres and the narrow
// bands are the lines of the elements and the phosphors (NIST for the lines; the phosphor bands as published for BAM, LaPO4:Ce,Tb
// and Y2O3:Eu). The widths of the pressure broadened lines and the shares of the continua are not a measurement of one lamp: they
// are a fit of the typical shape of each lamp type, and the shares are set so that the colour temperature of each is the one
// above (the tests check it, and check the fluorescent tubes against the CIE illuminants F11 and F12 of the same kind). Real
// lamps of one type differ in these shares much more than the fit does.
using System;
using System.Collections.Generic;
using static pbrt.pbrt;

namespace pbrt
{
    public struct LampComponent
    {
        public LampComponent(double centre, double sigma, double share)
        {
            this.centre = centre;
            this.sigma = sigma;
            this.share = share;
        }

        // nm, nm, radiant share of the lamp (the shares of a lamp sum to one)
        public double centre, sigma, share;
    }

    public static class LampSpectra
    {
        public static readonly string[] Names =
        {
            "lamp-lps", "lamp-hps", "lamp-hpm", "lamp-hpm-deluxe",
            "lamp-fluorescent-2700", "lamp-fluorescent-4000", "lamp-fluorescent-5000", "lamp-fluorescent-6500",
            "lamp-mh-nasc", "lamp-mh-dytl", "lamp-mh-tlin",
            "led-white-6500", "led-white-5000", "led-white-4000", "led-white-3000", "led-white-2700", "led-rgb-white",
            "led-violet-405", "led-blue-450", "led-blue-470", "led-cyan-505", "led-green-525", "led-lime-565", "led-amber-595",
            "led-red-630", "led-deepred-660"
        };

        // The standard deviation of the Gaussian of a full width at half maximum
        private static double Sigma(double fwhm)
        {
            return fwhm / 2.3548200450309493;
        }

        // A white LED: a blue pump chip at 450 nm (full width 20 nm), the broad yellow phosphor (YAG:Ce, 560 nm, 106 nm wide) and, for
        // the warm whites, the red phosphor (a nitride, Eu2+, 630 nm, 85 nm wide), with their radiant shares relative to the pump
        private static LampComponent[] WhiteLed(double yellow, double red)
        {
            return new LampComponent[]
            {
                new LampComponent(450, Sigma(20), 1.0), new LampComponent(560, Sigma(106), yellow), new LampComponent(630, Sigma(85), red)
            };
        }

        // A coloured LED: one band of a peak and a full width at half maximum
        private static LampComponent[] ColourLed(double peak, double fwhm)
        {
            return new LampComponent[] { new LampComponent(peak, Sigma(fwhm), 1.0) };
        }

        // "led:525:35": an LED of a peak wavelength and a full width at half maximum (nm)
        public static bool TryParametric(string name, out LampComponent[] components)
        {
            components = null;
            string[] parts = name.Split(':');
            double peak, fwhm;
            if (parts.Length != 3 || parts[0] != "led" || !double.TryParse(parts[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out peak) ||
                !double.TryParse(parts[2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out fwhm) || !(peak > 360) || !(peak < 830) || !(fwhm > 0.5))
            {
                return false;
            }
            components = ColourLed(peak, fwhm);
            return true;
        }

        // The lines of mercury that a fluorescent tube shows through its phosphor: shares relative to the blue phosphor of 1
        private static void Mercury(List<LampComponent> list)
        {
            list.Add(new LampComponent(404.7, 1.0, 0.005));
            list.Add(new LampComponent(435.8, 1.0, 0.012));
            list.Add(new LampComponent(546.1, 1.0, 0.018));
            list.Add(new LampComponent(577.0, 1.0, 0.003));
            list.Add(new LampComponent(579.1, 1.0, 0.003));
        }

        // The tri-phosphor with the weights of its green and red relative to the blue (BAM Eu2+, LaPO4 Ce Tb, Y2O3 Eu3+)
        private static LampComponent[] Fluorescent(double green, double red)
        {
            List<LampComponent> list = new List<LampComponent>();
            Mercury(list);
            list.Add(new LampComponent(450, 22, 1.0));
            list.Add(new LampComponent(487, 2.5, 0.06 * green));
            list.Add(new LampComponent(543.5, 2.5, 0.75 * green));
            list.Add(new LampComponent(584, 2.5, 0.10 * green));
            list.Add(new LampComponent(620, 2.5, 0.05 * green));
            list.Add(new LampComponent(587, 1.7, 0.03 * red));
            list.Add(new LampComponent(593, 1.7, 0.05 * red));
            list.Add(new LampComponent(599, 1.7, 0.03 * red));
            list.Add(new LampComponent(611, 1.7, 0.80 * red));
            list.Add(new LampComponent(628, 1.7, 0.04 * red));
            list.Add(new LampComponent(631, 1.7, 0.03 * red));
            list.Add(new LampComponent(650, 2.5, 0.02 * red));
            list.Add(new LampComponent(710, 3.0, 0.02 * red));
            return list.ToArray();
        }

        // The components of a lamp by its name (the shares sum to one); false for a name that is not a lamp
        public static bool TryGet(string name, out LampComponent[] components)
        {
            LampComponent[] raw;
            switch (name)
            {
                case "lamp-lps":
                    raw = new LampComponent[]
                    {
                        new LampComponent(568.3, 0.35, 0.01), new LampComponent(589.0, 0.35, 0.55), new LampComponent(589.6, 0.35, 0.43),
                        new LampComponent(615.4, 0.35, 0.01)
                    };
                    break;
                case "lamp-hps":
                    raw = new LampComponent[]
                    {
                        new LampComponent(498, 8, 0.0098), new LampComponent(520, 20, 0.0487), new LampComponent(546, 4, 0.0146),
                        new LampComponent(566, 8, 0.2069), new LampComponent(568.3, 3, 0.039), new LampComponent(577, 4, 0.033),
                        new LampComponent(612, 9, 0.2573), new LampComponent(616, 4, 0.0741), new LampComponent(640, 25, 0.178),
                        new LampComponent(690, 30, 0.1001), new LampComponent(589, 3.5, 0.0385)
                    };
                    break;
                case "lamp-hpm":
                    raw = new LampComponent[]
                    {
                        new LampComponent(404.7, 2.5, 0.1393), new LampComponent(435.8, 2.5, 0.263), new LampComponent(491.6, 3, 0.0085),
                        new LampComponent(546.1, 2.5, 0.2135), new LampComponent(577.0, 2.5, 0.0939), new LampComponent(579.1, 2.5, 0.111),
                        new LampComponent(620, 30, 0.1195), new LampComponent(500, 40, 0.0512)
                    };
                    break;
                case "lamp-hpm-deluxe":
                    raw = new LampComponent[]
                    {
                        new LampComponent(404.7, 2.5, 0.0822), new LampComponent(435.8, 2.5, 0.1506), new LampComponent(546.1, 2.5, 0.2328),
                        new LampComponent(577.0, 2.5, 0.0959), new LampComponent(579.1, 2.5, 0.1096), new LampComponent(500, 40, 0.0548),
                        new LampComponent(619, 4, 0.116), new LampComponent(640, 30, 0.1055), new LampComponent(600, 30, 0.0527)
                    };
                    break;
                case "lamp-fluorescent-2700":
                    raw = Fluorescent(3.24054889, 3.94825064);
                    break;
                case "lamp-fluorescent-4000":
                    raw = Fluorescent(1.75994724, 1.3597906);
                    break;
                case "lamp-fluorescent-5000":
                    raw = Fluorescent(1.35752452, 0.8569768);
                    break;
                case "lamp-fluorescent-6500":
                    raw = Fluorescent(1.06814773, 0.55933095);
                    break;
                case "lamp-mh-nasc":
                    raw = new LampComponent[]
                    {
                        new LampComponent(435.8, 2, 0.0487), new LampComponent(546.1, 3, 0.0609), new LampComponent(577, 3, 0.0305),
                        new LampComponent(579, 3, 0.0305), new LampComponent(583, 3, 0.1462), new LampComponent(596, 3, 0.1462),
                        new LampComponent(470, 25, 0.1462), new LampComponent(520, 30, 0.1706), new LampComponent(570, 30, 0.1706),
                        new LampComponent(620, 30, 0.0425), new LampComponent(670.8, 2, 0.0071)
                    };
                    break;
                case "lamp-mh-dytl":
                    raw = new LampComponent[]
                    {
                        new LampComponent(435.8, 2, 0.0237), new LampComponent(546.1, 3, 0.0296), new LampComponent(577, 3, 0.0148),
                        new LampComponent(579, 3, 0.0148), new LampComponent(440, 20, 0.1275), new LampComponent(480, 25, 0.1488),
                        new LampComponent(520, 25, 0.0829), new LampComponent(560, 25, 0.0829), new LampComponent(600, 25, 0.1808),
                        new LampComponent(650, 30, 0.0904), new LampComponent(535, 2, 0.071), new LampComponent(583, 3, 0.0452),
                        new LampComponent(595, 3, 0.0452), new LampComponent(451, 2, 0.0425)
                    };
                    break;
                case "lamp-mh-tlin":
                    raw = new LampComponent[]
                    {
                        new LampComponent(435.8, 2, 0.0205), new LampComponent(546.1, 3, 0.0256), new LampComponent(577, 3, 0.0128),
                        new LampComponent(579, 3, 0.0128), new LampComponent(535, 2, 0.2046), new LampComponent(451.1, 2, 0.2244),
                        new LampComponent(410.2, 2, 0.0374), new LampComponent(583, 3, 0.1347), new LampComponent(595, 3, 0.1347),
                        new LampComponent(670.8, 2, 0.1925)
                    };
                    break;
                case "led-white-6500":
                    raw = WhiteLed(2.341902, 0.21719235);
                    break;
                case "led-white-5000":
                    raw = WhiteLed(2.94417603, 0.70925738);
                    break;
                case "led-white-4000":
                    raw = WhiteLed(3.79041265, 1.66826067);
                    break;
                case "led-white-3000":
                    raw = WhiteLed(5.80288407, 5.05588204);
                    break;
                case "led-white-2700":
                    raw = WhiteLed(6.99941017, 7.8522097);
                    break;
                case "led-rgb-white":
                    // (three chips of 460, 525 and 625 nm, 25, 35 and 20 nm wide, mixed to the white point of D65)
                    raw = new LampComponent[]
                    {
                        new LampComponent(460, Sigma(25), RgbBlue), new LampComponent(525, Sigma(35), RgbGreen), new LampComponent(625, Sigma(20), RgbRed)
                    };
                    break;
                case "led-violet-405":
                    raw = ColourLed(405, 15);
                    break;
                case "led-blue-450":
                    raw = ColourLed(450, 20);
                    break;
                case "led-blue-470":
                    raw = ColourLed(470, 22);
                    break;
                case "led-cyan-505":
                    raw = ColourLed(505, 30);
                    break;
                case "led-green-525":
                    raw = ColourLed(525, 35);
                    break;
                case "led-lime-565":
                    raw = ColourLed(565, 20);
                    break;
                case "led-amber-595":
                    raw = ColourLed(595, 15);
                    break;
                case "led-red-630":
                    raw = ColourLed(630, 18);
                    break;
                case "led-deepred-660":
                    raw = ColourLed(660, 20);
                    break;
                default:
                    components = null;
                    return false;
            }
            double total = 0;
            foreach (LampComponent c in raw)
            {
                total += c.share;
            }
            components = new LampComponent[raw.Length];
            for (int i = 0; i < raw.Length; ++i)
            {
                components[i] = new LampComponent(raw[i].centre, raw[i].sigma, raw[i].share / total);
            }
            return true;
        }

        // The lamp of a gas name of the glow discharge, with its option ("2700" of a fluorescent tube, "nasc" of a metal halide);
        // false for a name that is not a lamp
        public static bool TryGetGas(string gas, string option, out LampComponent[] components, out string error)
        {
            error = null;
            string name = null;
            if (gas == "lowpressuresodium")
            {
                name = "lamp-lps";
            }
            else if (gas == "highpressuresodium")
            {
                name = "lamp-hps";
            }
            else if (gas == "highpressuremercury")
            {
                name = option == "deluxe" ? "lamp-hpm-deluxe" : "lamp-hpm";
            }
            else if (gas == "fluorescent")
            {
                name = "lamp-fluorescent-" + (option == "" ? "4000" : option);
            }
            else if (gas == "metalhalide")
            {
                name = "lamp-mh-" + (option == "" ? "nasc" : option);
            }
            if (name == null)
            {
                components = null;
                return false;
            }
            if (!TryGet(name, out components))
            {
                error = $"\"lamp\" {option} of {gas}: unknown (fluorescent: 2700, 4000, 5000, 6500; metalhalide: nasc, dytl, tlin; highpressuremercury: deluxe).";
                return true;
            }
            return true;
        }

        // The radiant power per nm of a lamp (sum one over all wavelengths) at a wavelength
        public static double Density(LampComponent[] components, double lambda)
        {
            double sum = 0;
            foreach (LampComponent c in components)
            {
                double z = (lambda - c.centre) / c.sigma;
                if (Math.Abs(z) < 12)
                {
                    sum += c.share * Math.Exp(-0.5 * z * z) / (c.sigma * Math.Sqrt(2 * Math.PI));
                }
            }
            return sum;
        }

        // The samples (wavelength, value) of a lamp: every nm, and the lines finer, to 0.4 of their standard deviation
        public static Float[] Interleaved(LampComponent[] components)
        {
            SortedSet<double> grid = new SortedSet<double>();
            for (int l = 360; l <= 830; ++l)
            {
                grid.Add(l);
            }
            foreach (LampComponent c in components)
            {
                if (c.sigma < 2.5)
                {
                    double step = 0.4 * c.sigma;
                    for (int k = -14; k <= 14; ++k)
                    {
                        double l = c.centre + k * step;
                        if (l > 360 && l < 830)
                        {
                            grid.Add(Math.Round(l, 4));
                        }
                    }
                }
            }
            List<Float> samples = new List<Float>();
            foreach (double l in grid)
            {
                samples.Add((Float)l);
                samples.Add((Float)Density(components, l));
            }
            return samples.ToArray();
        }

        private const double RgbBlue = 1.0, RgbGreen = 1.40928741, RgbRed = 1.31309952;

        private static readonly HashSet<string> used = new HashSet<string>();

        // A scene uses the lamp as a spectrum: the film takes half of its wavelengths from the lines and the bands of the lamp
        // (spectrallines.cs), as for the glow discharge: unbiased importance sampling of the wavelength, which the narrow lines of
        // the sodium lamp need (a light of 0.7 nm of the 470 nm that the film samples would be a speckle otherwise)
        public static void NoteUse(string name)
        {
            LampComponent[] components;
            if (!(name.StartsWith("lamp-") || name.StartsWith("led-") || name.StartsWith("led:")) || !(TryGet(name, out components) || TryParametric(name, out components)))
            {
                return;
            }
            lock (used)
            {
                if (!used.Add(name))
                {
                    return;
                }
            }
            double[] centre = new double[components.Length], width = new double[components.Length], share = new double[components.Length];
            for (int i = 0; i < components.Length; ++i)
            {
                centre[i] = components[i].centre;
                width[i] = components[i].sigma;
                share[i] = components[i].share;
            }
            SpectralLineSampling.Add(centre, width, share, 0.5);
        }

        public static void Register(Dictionary<string, Spectrum> named, Allocator alloc)
        {
            foreach (string name in Names)
            {
                LampComponent[] components;
                TryGet(name, out components);
                named[name] = PiecewiseLinearSpectrum.FromInterleaved(Interleaved(components), false, alloc);
            }
        }
    }
}
