// (not in pbrt-v4) lightunits_test.cs
//
// Tests of the physical units of the lights (lightunits.cs) and of the IES luminaires (iesprofile.cs), each against an independent
// computation: the luminous flux of a profile against the closed form of the distribution it holds, the symmetry of the tables, the
// photometric types A and B against type C for the same rotationally symmetric luminaire, the flux that a power gives (spot, point,
// luminaire with an IES file) against the numerical integral of the intensity of the light, and the area light with an IES file against the
// integral of its radiance times the cosine.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using testing;

namespace pbrt
{
    public static unsafe partial class LightUnitsTests
    {
        // ------------------------------------------------------------------------------------------------------------------------------
        // IES text

        private static string Number(double v)
        {
            return v.ToString("R", CultureInfo.InvariantCulture);
        }

        private static string BuildIes(int type, double[] vertical, double[] horizontal, Func<double, double, double> candela,
                                       string tilt = "TILT=NONE", string separator = " ", string header = "IESNA:LM-63-2002",
                                       double multiplier = 1, double ballast = 1)
        {
            StringBuilder sb = new StringBuilder();
            if (header != null)
                sb.Append(header + "\n");
            sb.Append("[TEST] unit test\n[MANUFAC] nobody\n[MORE] at all\n");
            sb.Append(tilt + "\n");
            sb.Append("1" + separator + "-1" + separator + Number(multiplier) + separator + vertical.Length + separator + horizontal.Length +
                      separator + type + separator + "2" + separator + "0.1" + separator + "0.1" + separator + "0.05\n");
            sb.Append(Number(ballast) + separator + "1" + separator + "10\n");
            sb.Append(string.Join(separator, Array.ConvertAll(vertical, Number)) + "\n");
            sb.Append(string.Join(separator, Array.ConvertAll(horizontal, Number)) + "\n");
            foreach (double h in horizontal)
            {
                double[] row = new double[vertical.Length];
                for (int i = 0; i < vertical.Length; ++i)
                    row[i] = candela(h, vertical[i]);
                sb.Append(string.Join(separator, Array.ConvertAll(row, Number)) + "\n");
            }
            return sb.ToString();
        }

        private static double[] Range(double from, double to, double step)
        {
            List<double> list = new List<double>();
            for (double a = from; a <= to + 1e-9; a += step)
                list.Add(a);
            return list.ToArray();
        }

        private static IesProfile Parse(string text)
        {
            return IesProfile.Parse(text, "test", null);
        }

        private static Vector3f Direction(double thetaDegrees, double phiDegrees)
        {
            double t = thetaDegrees * Math.PI / 180;
            double p = phiDegrees * Math.PI / 180;
            return new Vector3f((Float)(Math.Sin(t) * Math.Cos(p)), (Float)(Math.Sin(t) * Math.Sin(p)), (Float)Math.Cos(t));
        }

        // ------------------------------------------------------------------------------------------------------------------------------
        // The profile

        [TEST("LightUnits", "IesLambertianFluxAndMeans")]
        public static void IesLambertianFluxAndMeans()
        {
            const double I0 = 800;
            IesProfile profile = Parse(BuildIes(1, Range(0, 90, 2.5), new double[] { 0 }, (h, v) => I0 * Math.Cos(v * Math.PI / 180)));
            // The flux of a cosine distribution is pi I0, the cosine-weighted mean of I0 cos is 2 I0 / 3
            EXPECT_NEAR(profile.Flux / (Math.PI * I0), 1.0, 2e-3);
            EXPECT_NEAR(profile.CosineWeightedMean / (2 * I0 / 3), 1.0, 2e-3);
            EXPECT_NEAR(profile.MaxCandela / I0, 1.0, 1e-3);
            EXPECT_NEAR(profile.Candela(Direction(30, 123)) / (I0 * Math.Cos(30 * Math.PI / 180)), 1.0, 1e-4);
            // nothing below the horizon: the table ends at 90 degrees
            EXPECT_EQ(profile.Candela(Direction(120, 10)), 0.0);
            EXPECT_EQ(profile.Candela(Direction(180, 10)), 0.0);
        }

        [TEST("LightUnits", "IesUniformSphereFlux")]
        public static void IesUniformSphereFlux()
        {
            // The multiplier and the ballast factor scale the candela
            IesProfile profile = Parse(BuildIes(1, Range(0, 180, 10), new double[] { 0 }, (h, v) => 100, multiplier: 2, ballast: 0.5));
            EXPECT_NEAR(profile.Flux / (4 * Math.PI * 100), 1.0, 1e-3);
            EXPECT_NEAR(profile.Candela(Direction(77, 200)), 100.0, 1e-4);
        }

        [TEST("LightUnits", "IesTypeCSymmetries")]
        public static void IesTypeCSymmetries()
        {
            double[] vertical = Range(0, 180, 30);
            // the four quadrants: planes 0, 45, 90
            Func<double, double, double> f = (h, v) => 100 + h + v;
            IesProfile quadrant = Parse(BuildIes(1, vertical, new double[] { 0, 45, 90 }, f));
            double at0 = quadrant.Candela(Direction(60, 0));
            EXPECT_NEAR(at0, f(0, 60), 1e-4);
            EXPECT_NEAR(quadrant.Candela(Direction(60, 180)), at0, 1e-4);
            EXPECT_NEAR(quadrant.Candela(Direction(60, 90)), f(90, 60), 1e-4);
            EXPECT_NEAR(quadrant.Candela(Direction(60, 270)), f(90, 60), 1e-4);
            EXPECT_NEAR(quadrant.Candela(Direction(60, 135)), f(45, 60), 1e-4);
            EXPECT_NEAR(quadrant.Candela(Direction(60, 315)), f(45, 60), 1e-4);
            EXPECT_NEAR(quadrant.Candela(Direction(60, 22.5)), f(22.5, 60), 1e-4);

            // the two halves about the plane 0-180: planes 0, 90, 180
            IesProfile halves = Parse(BuildIes(1, vertical, new double[] { 0, 90, 180 }, f));
            EXPECT_NEAR(halves.Candela(Direction(60, 270)), f(90, 60), 1e-4);
            EXPECT_NEAR(halves.Candela(Direction(60, 300)), f(60, 60), 1e-4);
            EXPECT_NEAR(halves.Candela(Direction(60, 135)), f(135, 60), 1e-4);

            // the two halves about the plane 90-270: planes 90, 180, 270
            IesProfile other = Parse(BuildIes(1, vertical, new double[] { 90, 180, 270 }, f));
            EXPECT_NEAR(other.Candela(Direction(60, 180)), f(180, 60), 1e-4);
            EXPECT_NEAR(other.Candela(Direction(60, 0)), f(180, 60), 1e-4);
            EXPECT_NEAR(other.Candela(Direction(60, 45)), f(135, 60), 1e-4);
            EXPECT_NEAR(other.Candela(Direction(60, 315)), f(225, 60), 1e-4);

            // all the planes
            IesProfile full = Parse(BuildIes(1, vertical, Range(0, 360, 45), f));
            EXPECT_NEAR(full.Candela(Direction(60, 100)), f(100, 60), 1e-4);
            EXPECT_NEAR(full.Candela(Direction(60, 350)), f(350, 60), 1e-4);

            // planes that do not close the circle: the gap is interpolated between the last and the first plane
            IesProfile gap = Parse(BuildIes(1, vertical, new double[] { 0, 120, 240 }, f));
            EXPECT_NEAR(gap.Candela(Direction(60, 300)), 0.5 * (f(240, 60) + f(0, 60)), 1e-4);
        }

        [TEST("LightUnits", "IesTypesAandBMatchTypeCForTheSameLuminaire")]
        public static void IesTypesAandBMatchTypeCForTheSameLuminaire()
        {
            // A luminaire that is the same around its axis: the intensity depends on the angle to the axis only, a smooth function of it
            Func<double, double> g = (thetaDegrees) => 500 * Math.Pow(Math.Cos(thetaDegrees * Math.PI / 180), 3);
            double[] angles = Range(-90, 90, 2.5);
            IesProfile typeC = Parse(BuildIes(1, Range(0, 90, 2.5), new double[] { 0 }, (h, v) => g(v)));
            // type B: H toward x and V the elevation about x: cos(theta) = cos H cos V; type A: V toward y, H about y: the same
            Func<double, double, double> table = (h, v) =>
            {
                double c = Math.Cos(h * Math.PI / 180) * Math.Cos(v * Math.PI / 180);
                return g(Math.Acos(Math.Max(-1, Math.Min(1, c))) * 180 / Math.PI);
            };
            IesProfile typeB = Parse(BuildIes(2, angles, angles, table));
            IesProfile typeA = Parse(BuildIes(3, angles, angles, table));
            RNG rng = new RNG(7);
            double worst = 0;
            for (int i = 0; i < 400; ++i)
            {
                Float u0 = rng.Uniform<Float>(), u1 = rng.Uniform<Float>();
                // the front hemisphere, not too close to the horizon where the cube of the cosine is small and the angles are far from the grid
                double theta = Math.Acos(0.2 + 0.8 * u0) * 180 / Math.PI;
                Vector3f w = Direction(theta, 360 * u1);
                double reference = typeC.Candela(w);
                double b = typeB.Candela(w);
                double a = typeA.Candela(w);
                worst = Math.Max(worst, Math.Max(Math.Abs(a - reference), Math.Abs(b - reference)) / 500);
            }
            Console.WriteLine("the largest difference of the types A and B from type C, in the units of the peak: " + worst.ToString("G3", CultureInfo.InvariantCulture));
            EXPECT_LT(worst, 3e-3);
            // and the flux of the front hemisphere is the one of the cube of the cosine: 2 pi I0 / 4
            EXPECT_NEAR(typeB.Flux / (2 * Math.PI * 500 / 4), 1.0, 5e-3);
            EXPECT_NEAR(typeA.Flux / (2 * Math.PI * 500 / 4), 1.0, 5e-3);
            // nothing leaves behind the plane of the opening
            EXPECT_EQ(typeB.Candela(Direction(120, 30)), 0.0);
            EXPECT_EQ(typeA.Candela(Direction(120, 30)), 0.0);
        }

        [TEST("LightUnits", "IesTypesAandBAreMirroredWhenGivenOneHalf")]
        public static void IesTypesAandBAreMirroredWhenGivenOneHalf()
        {
            Func<double, double, double> f = (h, v) => 100 + 2 * Math.Abs(h) + 3 * Math.Abs(v);
            IesProfile half = Parse(BuildIes(2, Range(0, 90, 15), Range(0, 90, 15), f));
            IesProfile full = Parse(BuildIes(2, Range(-90, 90, 15), Range(-90, 90, 15), f));
            RNG rng = new RNG(3);
            for (int i = 0; i < 200; ++i)
            {
                Float u0 = rng.Uniform<Float>(), u1 = rng.Uniform<Float>();
                Vector3f w = Direction(Math.Acos(0.1 + 0.9 * u0) * 180 / Math.PI, 360 * u1);
                EXPECT_NEAR(half.Candela(w), full.Candela(w), 1e-6);
            }
        }

        [TEST("LightUnits", "IesFilesInTheShapesOfTheYears")]
        public static void IesFilesInTheShapesOfTheYears()
        {
            Func<double, double, double> f = (h, v) => 10 + v;
            double[] vertical = { 0, 45, 90 };
            double[] horizontal = { 0 };
            string reference = BuildIes(1, vertical, horizontal, f);
            double expected = Parse(reference).Flux;

            // the numbers separated by commas
            EXPECT_NEAR(Parse(BuildIes(1, vertical, horizontal, f, separator: ", ")).Flux, expected, 1e-4);
            // the 1986 files have no IESNA line
            EXPECT_NEAR(Parse(BuildIes(1, vertical, horizontal, f, header: null)).Flux, expected, 1e-4);
            // the 1991 header
            EXPECT_NEAR(Parse(BuildIes(1, vertical, horizontal, f, header: "IESNA91")).Flux, expected, 1e-4);
            // Windows line ends and a byte order mark
            EXPECT_NEAR(Parse("\uFEFF" + reference.Replace("\n", "\r\n")).Flux, expected, 1e-4);
            // the tilt that comes with the file: the lamp geometry, the count of angles, the angles and their multipliers
            EXPECT_NEAR(Parse(BuildIes(1, vertical, horizontal, f, tilt: "TILT=INCLUDE\n1\n3\n0 45 90\n1 0.9 0.8")).Flux, expected, 1e-4);
            // a tilt file that is not there changes nothing
            EXPECT_NEAR(Parse(BuildIes(1, vertical, horizontal, f, tilt: "TILT=NOTHERE.TLT")).Flux, expected, 1e-4);
            // a tilt file that is
            IesProfile withFile = IesProfile.Parse(BuildIes(1, vertical, horizontal, f, tilt: "TILT=LAMP.TLT"), "test",
                                                   (string name) => name == "LAMP.TLT" ? "TILT=\n1\n2\n0 90\n1 1\n" : null);
            EXPECT_NEAR(withFile.Flux, expected, 1e-4);
            // the keywords, with the continuation
            IesProfile keywords = Parse(reference);
            EXPECT_EQ(keywords.keywords["MANUFAC"], "nobody at all");
            EXPECT_EQ(keywords.keywords["TEST"], "unit test");
            EXPECT_EQ(keywords.version, "LM-63-2002");
            // a ballast factor of 0 is a factor that the file does not use
            EXPECT_NEAR(Parse(BuildIes(1, vertical, horizontal, f, ballast: 0)).Flux, expected, 1e-4);
            // a negative candela is a mistake of the file and does not take light away
            IesProfile negative = Parse(BuildIes(1, vertical, horizontal, (h, v) => v == 45 ? -5 : 10));
            EXPECT_GT(negative.Flux, 0);
            EXPECT_NEAR(negative.Candela(Direction(45, 0)), 0.0, 1e-4);
        }

        [TEST("LightUnits", "IesBadFilesAreErrorsWithTheirReason")]
        public static void IesBadFilesAreErrorsWithTheirReason()
        {
            Func<double, double, double> f = (h, v) => 10;
            string good = BuildIes(1, new double[] { 0, 45, 90 }, new double[] { 0 }, f);
            EXPECT_TRUE(Throws("not an IES file", () => Parse("this is not\na photometric file\n1 2 3\n")));
            EXPECT_TRUE(Throws("the table needs", () => Parse(good.Substring(0, good.Length - 8))));
            EXPECT_TRUE(Throws("not increasing", () => Parse(BuildIes(1, new double[] { 0, 90, 45 }, new double[] { 0 }, f))));
            EXPECT_TRUE(Throws("not increasing", () => Parse(BuildIes(1, new double[] { 0, 45, 90 }, new double[] { 0, 90, 90 }, f))));
            EXPECT_TRUE(Throws("photometric type", () => Parse(BuildIes(7, new double[] { 0, 45, 90 }, new double[] { 0 }, f))));
            EXPECT_TRUE(Throws("multiplier", () => Parse(BuildIes(1, new double[] { 0, 45, 90 }, new double[] { 0 }, f, multiplier: 0))));
            EXPECT_TRUE(Throws("incomplete", () => Parse("IESNA:LM-63-2002\nTILT=NONE\n1 2 3\n")));
            EXPECT_TRUE(Throws("cannot be read", () => IesProfile.Load("/nonexistent/none.ies")));
        }

        private static bool Throws(string fragment, Action action)
        {
            try
            {
                action();
            }
            catch (IesFormatException e)
            {
                if (e.Message.Contains(fragment))
                    return true;
                Console.WriteLine("the message \"" + e.Message + "\" does not hold \"" + fragment + "\"");
                return false;
            }
            Console.WriteLine("nothing was thrown for \"" + fragment + "\"");
            return false;
        }

        // ------------------------------------------------------------------------------------------------------------------------------
        // The units of the lights

        private static ParsedParameter Parameter(string type, string name, params Float[] values)
        {
            ParsedParameter p = new ParsedParameter(new FileLoc());
            p.type = type;
            p.name = name;
            foreach (Float v in values)
                p.AddFloat(v);
            return p;
        }

        private static ParsedParameter BoolParameter(string name, bool value)
        {
            ParsedParameter p = new ParsedParameter(new FileLoc());
            p.type = "bool";
            p.name = name;
            p.AddBool(value);
            return p;
        }

        private static ParsedParameter StringParameter(string name, string value)
        {
            ParsedParameter p = new ParsedParameter(new FileLoc());
            p.type = "string";
            p.name = name;
            p.AddString(value);
            return p;
        }

        private static ParameterDictionary Dictionary(params ParsedParameter[] parameters)
        {
            return new ParameterDictionary(new List<ParsedParameter>(parameters), RGBColorSpace.sRGB);
        }

        private static LightEmission Emission(params ParsedParameter[] parameters)
        {
            return LightUnits.Read(Dictionary(parameters), "I", RGBColorSpace.sRGB.illuminant, RGBColorSpace.sRGB, new Allocator());
        }

        [TEST("LightUnits", "PowerEfficacyAndNormalizeByColor")]
        public static void PowerEfficacyAndNormalizeByColor()
        {
            // 100 W at 20 lm/W is 2000 lm, with the SuperLuxCore names as well
            LightEmission a = Emission(Parameter("float", "power", 100), Parameter("float", "efficacy", 20));
            EXPECT_NEAR(a.luminousFlux, 2000, 1e-3);
            LightEmission b = Emission(Parameter("float", "power", 100), Parameter("float", "efficiency", 20));
            EXPECT_NEAR(b.luminousFlux, 2000, 1e-3);
            // a power without an efficacy is the power in lumens
            EXPECT_NEAR(Emission(Parameter("float", "power", 350)).luminousFlux, 350, 1e-3);
            // no power, no flux
            EXPECT_EQ(Emission(Parameter("float", "efficacy", 20)).luminousFlux, -1.0f);

            // the colour changes the hue of a light that has a power and not its luminance
            ParsedParameter red = Parameter("rgb", "I", 1, 0.2f, 0.1f);
            LightEmission coloured = Emission(red, Parameter("float", "power", 100), Parameter("float", "efficacy", 20));
            EXPECT_NEAR(coloured.scale * LightUnits.FullPhotometric(coloured.spectrum), 1.0, 1e-4);
            // and with "normalizebycolor" false the colour scales the emission as in pbrt: the luminance of the colour is less than the white's
            ParsedParameter off = BoolParameter("normalizebycolor", false);
            LightEmission raw = Emission(red, off, Parameter("float", "power", 100), Parameter("float", "efficacy", 20));
            double luminance = raw.scale * LightUnits.FullPhotometric(raw.spectrum);
            EXPECT_LT(luminance, 0.8);
            EXPECT_GT(luminance, 0.1);
            // without a power the colour is not normalised either
            LightEmission plain = Emission(red);
            EXPECT_NEAR(plain.scale * LightUnits.FullPhotometric(plain.spectrum), luminance, 1e-4);

            // the gain multiplies, the scale too
            LightEmission gained = Emission(red, Parameter("float", "power", 100), Parameter("float", "gain", 3), Parameter("float", "scale", 0.5f));
            EXPECT_NEAR(gained.scale * LightUnits.FullPhotometric(gained.spectrum), 1.5, 1e-4);
            // a colour as gain: a grey gain is a gain
            LightEmission grey = Emission(red, Parameter("float", "power", 100), Parameter("rgb", "gain", 2, 2, 2));
            EXPECT_NEAR(grey.scale * LightUnits.FullPhotometric(grey.spectrum), 2.0, 0.02);

            // a temperature: the blackbody of that temperature; without a power it keeps the luminance of its spectrum (LuxRender), with one
            // the luminance of the whole spectrum is divided out
            LightEmission warm = Emission(Parameter("float", "temperature", 3000), Parameter("float", "power", 100));
            EXPECT_NEAR(warm.scale * LightUnits.FullPhotometric(warm.spectrum), 1.0, 1e-4);
            EXPECT_GT(warm.spectrum.Evaluate(650), warm.spectrum.Evaluate(450) * 3);
        }

        private static double Luminous(SampledSpectrum s)
        {
            return s[0];
        }

        // The integral of the intensity over the sphere, for the wavelengths of `lambda`, by a midpoint rule in the angles
        private static double Integrate(Func<Vector3f, double> intensity, int thetaSteps = 720, int phiSteps = 360)
        {
            double sum = 0;
            for (int i = 0; i < thetaSteps; ++i)
            {
                double theta = Math.PI * (i + 0.5) / thetaSteps;
                double row = 0;
                for (int j = 0; j < phiSteps; ++j)
                {
                    double phi = 2 * Math.PI * (j + 0.5) / phiSteps;
                    row += intensity(new Vector3f((Float)(Math.Sin(theta) * Math.Cos(phi)), (Float)(Math.Sin(theta) * Math.Sin(phi)), (Float)Math.Cos(theta)));
                }
                sum += row * Math.Sin(theta) * (Math.PI / thetaSteps) * (2 * Math.PI / phiSteps);
            }
            return sum;
        }

        [TEST("LightUnits", "PointAndSpotLightsEmitTheFluxOfTheirPower")]
        public static void PointAndSpotLightsEmitTheFluxOfTheirPower()
        {
            SampledWavelengths lambda = SampledWavelengths.SampleVisible(0.3f);
            FileLoc loc = new FileLoc();
            Allocator alloc = new Allocator();
            ParsedParameter[] power = { Parameter("float", "power", 60), Parameter("float", "efficacy", 15) };

            PointLight point = PointLight.Create(new Transform(), null, Dictionary(power), RGBColorSpace.sRGB, loc, alloc);
            double pointFlux = Luminous(point.Phi(lambda));

            foreach (string falloff in new string[] { "smoothstep", "power4" })
            {
                ParsedParameter[] spotParameters =
                {
                    power[0], power[1], Parameter("float", "coneangle", 35), Parameter("float", "conedeltaangle", 12),
                    StringParameter("falloff", falloff)
                };
                SpotLight spot = SpotLight.Create(new Transform(), null, Dictionary(spotParameters), RGBColorSpace.sRGB, loc, alloc);
                // the flux of the spot is the one of the point light of the same power: both are 900 lm
                EXPECT_NEAR(Luminous(spot.Phi(lambda)) / pointFlux, 1.0, 2e-4);
                // and it is the integral of its intensity
                double integral = Integrate((Vector3f w) => Luminous(spot.I(w, lambda)));
                EXPECT_NEAR(integral / pointFlux, 1.0, 3e-3);
            }

            // with the compensation of the cosine the flux that the light reports is the flux that it emits
            ParsedParameter compensated = BoolParameter("cosinecompensation", true);
            SpotLight compensatedSpot = SpotLight.Create(new Transform(), null,
                                                         Dictionary(power[0], power[1], Parameter("float", "coneangle", 40), Parameter("float", "conedeltaangle", 10), compensated),
                                                         RGBColorSpace.sRGB, loc, alloc);
            double emitted = Integrate((Vector3f w) => Luminous(compensatedSpot.I(w, lambda)));
            EXPECT_NEAR(emitted / Luminous(compensatedSpot.Phi(lambda)), 1.0, 3e-3);
            EXPECT_GT(Luminous(compensatedSpot.Phi(lambda)), pointFlux);
        }

        private static string WriteIes(string text)
        {
            string path = Path.Combine(Path.GetTempPath(), "magi_test_" + Guid.NewGuid().ToString("N") + ".ies");
            File.WriteAllText(path, text);
            return path;
        }

        [TEST("LightUnits", "IesLuminaireEmitsItsPowerAndItsProfile")]
        public static void IesLuminaireEmitsItsPowerAndItsProfile()
        {
            SampledWavelengths lambda = SampledWavelengths.SampleVisible(0.3f);
            FileLoc loc = new FileLoc();
            Allocator alloc = new Allocator();
            // an asymmetric luminaire: a beam toward +x of the profile, to see that the axis and the profile are where they should be
            Func<double, double, double> f = (h, v) => v <= 60 ? 400 * Math.Cos(v * Math.PI / 180) * (1 + 0.5 * Math.Cos(h * Math.PI / 180)) : 0;
            string path = WriteIes(BuildIes(1, Range(0, 90, 2.5), Range(0, 360, 15), f));
            try
            {
                ParsedParameter[] power = { Parameter("float", "power", 40), Parameter("float", "efficacy", 25) };
                PointLight reference = PointLight.Create(new Transform(), null, Dictionary(power), RGBColorSpace.sRGB, loc, alloc);
                double referenceFlux = Luminous(reference.Phi(lambda));

                // "point" with an "iesfile" is the luminaire (the dispatcher of Light.Create sends it to the goniometric light)
                GoniometricLight luminaire = GoniometricLight.Create(new Transform(), null,
                                                                     Dictionary(power[0], power[1], StringParameter("iesfile", path)), RGBColorSpace.sRGB, loc, alloc);
                EXPECT_NEAR(Luminous(luminaire.Phi(lambda)) / referenceFlux, 1.0, 1e-3);
                // the integral of the intensity over the sphere of the frame of the profile (the nadir of the file is +z of it)
                double integral = Integrate((Vector3f w) => Luminous(luminaire.I(w, lambda)));
                EXPECT_NEAR(integral / referenceFlux, 1.0, 5e-3);
                // the beam: the intensity at the nadir is more than the intensity to the side, and nothing goes behind it
                double down = Luminous(luminaire.I(new Vector3f(0, 0, 1), lambda));
                double side = Luminous(luminaire.I(Vector3f_Normalized(0.8f, 0, 0.6f), lambda));
                EXPECT_GT(down, side);
                EXPECT_EQ(Luminous(luminaire.I(new Vector3f(0, 0, -1), lambda)), 0.0);

                // without a power the candela of the file are the intensity: the ratios of the intensities are the ratios of the profile
                GoniometricLight absolute = GoniometricLight.Create(new Transform(), null, Dictionary(StringParameter("iesfile", path)), RGBColorSpace.sRGB, loc, alloc);
                IesProfile profile = IesProfile.Load(path);
                Vector3f oblique = Vector3f_Normalized(0.8f, 0.1f, 0.6f);
                EXPECT_NEAR(Luminous(absolute.I(new Vector3f(0, 0, 1), lambda)) / Luminous(absolute.I(oblique, lambda)),
                            profile.Candela(0, 0, 1) / profile.Candela(oblique), 1e-4);
                EXPECT_NEAR(Luminous(absolute.Phi(lambda)) / (profile.Flux * Luminous(absolute.I(new Vector3f(0, 0, 1), lambda)) / profile.Candela(0, 0, 1)), 1.0, 1e-3);
                // "iesnormalize": the mean of the intensity over the sphere is the one of a 1 cd point light
                GoniometricLight normalised = GoniometricLight.Create(new Transform(), null,
                                                                      Dictionary(StringParameter("iesfile", path), BoolParameter("iesnormalize", true)), RGBColorSpace.sRGB, loc, alloc);
                PointLight unit = PointLight.Create(new Transform(), null, Dictionary(), RGBColorSpace.sRGB, loc, alloc);
                EXPECT_NEAR(Luminous(normalised.Phi(lambda)) / Luminous(unit.Phi(lambda)), 1.0, 1e-3);
            }
            finally
            {
                File.Delete(path);
            }
        }

        private static Shape MakeTriangle()
        {
            Point3f[] p = { new Point3f(0, 0, 0), new Point3f(1, 0, 0), new Point3f(0, 1, 0) };
            TriangleMesh mesh = new TriangleMesh(new Transform(), false, new pstd.vector<int>(new int[] { 0, 1, 2 }), new pstd.vector<Point3f>(p),
                                                 new pstd.vector<Vector3f>(), new pstd.vector<Normal3f>(), new pstd.vector<Point2f>(), new pstd.vector<int>(),
                                                 new Allocator());
            return Triangle.CreateTriangles(mesh, new Allocator())[0];
        }

        [TEST("LightUnits", "AreaLightWithAnIesFileKeepsItsPowerAndShapesTheRadiance")]
        public static void AreaLightWithAnIesFileKeepsItsPowerAndShapesTheRadiance()
        {
            SampledWavelengths lambda = SampledWavelengths.SampleVisible(0.3f);
            FileLoc loc = new FileLoc();
            Allocator alloc = new Allocator();
            Shape shape = MakeTriangle();
            // a luminaire that is not the same all around, and that has light below the horizon of the surface (it is cut off by the surface)
            Func<double, double, double> f = (h, v) => 300 * Math.Pow(Math.Cos(Math.Min(v, 89) * Math.PI / 180), 1.5) * (1 + 0.6 * Math.Sin(h * Math.PI / 180));
            string path = WriteIes(BuildIes(1, Range(0, 180, 2.5), Range(0, 360, 15), f));
            try
            {
                ParsedParameter[] power = { Parameter("float", "power", 30), Parameter("float", "efficacy", 12), Parameter("rgb", "L", 1, 0.7f, 0.3f) };
                PointLight reference = PointLight.Create(new Transform(), null, Dictionary(power[0], power[1], Parameter("rgb", "I", 1, 0.7f, 0.3f)), RGBColorSpace.sRGB, loc, alloc);
                double flux = Luminous(reference.Phi(lambda));

                DiffuseAreaLight lambertian = DiffuseAreaLight.Create(new Transform(), null, Dictionary(power), RGBColorSpace.sRGB, loc, alloc, shape, null);
                DiffuseAreaLight luminaire = DiffuseAreaLight.Create(new Transform(), null, Dictionary(power[0], power[1], power[2], StringParameter("iesfile", path)),
                                                                     RGBColorSpace.sRGB, loc, alloc, shape, null);
                // the power is the luminous flux, with the colour of the light or not
                EXPECT_NEAR(Luminous(lambertian.Phi(lambda)) / flux, 1.0, 1e-3);
                double areaFlux = Luminous(luminaire.Phi(lambda));
                EXPECT_NEAR(areaFlux / Luminous(lambertian.Phi(lambda)), 1.0, 1e-4);

                // the radiance times the cosine over the hemisphere, times the area, is the flux that the light reports
                Normal3f n = new Normal3f(0, 0, 1);
                Point3f pt = new Point3f(0.25f, 0.25f, 0);
                double area = 0.5;
                Func<DiffuseAreaLight, double> emitted = (DiffuseAreaLight light) =>
                {
                    double sum = 0;
                    const int thetaSteps = 360;
                    const int phiSteps = 360;
                    for (int i = 0; i < thetaSteps; ++i)
                    {
                        double theta = 0.5 * Math.PI * (i + 0.5) / thetaSteps;
                        double row = 0;
                        for (int j = 0; j < phiSteps; ++j)
                        {
                            double phi = 2 * Math.PI * (j + 0.5) / phiSteps;
                            Vector3f w = new Vector3f((Float)(Math.Sin(theta) * Math.Cos(phi)), (Float)(Math.Sin(theta) * Math.Sin(phi)), (Float)Math.Cos(theta));
                            row += Luminous(light.L(pt, n, new Point2f(0.5f, 0.5f), w, lambda, 0));
                        }
                        sum += row * Math.Cos(theta) * Math.Sin(theta) * (0.5 * Math.PI / thetaSteps) * (2 * Math.PI / phiSteps);
                    }
                    return sum * area;
                };
                EXPECT_NEAR(emitted(luminaire) / areaFlux, 1.0, 5e-3);
                EXPECT_NEAR(emitted(lambertian) / areaFlux, 1.0, 5e-3);

                // the radiance is not the same in all directions: the luminaire is brighter toward its maximum than the Lambertian light is
                Vector3f up = new Vector3f(0, 0, 1);
                EXPECT_GT(Luminous(luminaire.L(pt, n, new Point2f(0.5f, 0.5f), up, lambda, 0)), Luminous(lambertian.L(pt, n, new Point2f(0.5f, 0.5f), up, lambda, 0)));
                // and the other side of a two-sided surface is the luminaire turned around the reference axis (x): (x, y, z) -> (x, -y, -z)
                DiffuseAreaLight twoSided = DiffuseAreaLight.Create(new Transform(), null,
                                                                    Dictionary(power[0], power[1], power[2], StringParameter("iesfile", path), BoolParameter("twosided", true)),
                                                                    RGBColorSpace.sRGB, loc, alloc, shape, null);
                Vector3f oblique = Vector3f_Normalized(0.5f, 0.2f, 0.7f);
                Vector3f below = new Vector3f(oblique.x, oblique.y, -oblique.z);
                Vector3f turned = new Vector3f(oblique.x, -oblique.y, oblique.z);
                Normal3f nBelow = new Normal3f(0, 0, -1);
                EXPECT_NEAR(Luminous(twoSided.L(pt, n, new Point2f(0.5f, 0.5f), turned, lambda, 0)),
                            Luminous(twoSided.L(pt, nBelow, new Point2f(0.5f, 0.5f), below, lambda, 0)), 1e-3 * Luminous(twoSided.L(pt, n, new Point2f(0.5f, 0.5f), turned, lambda, 0)));
                // (and it is not the plain mirror of the profile: the luminaire is not the same on both sides of its axis)
                EXPECT_GT(std.abs(Luminous(twoSided.L(pt, n, new Point2f(0.5f, 0.5f), oblique, lambda, 0)) - Luminous(twoSided.L(pt, n, new Point2f(0.5f, 0.5f), turned, lambda, 0))), 1e-2);
            }
            finally
            {
                File.Delete(path);
            }
        }

        // A narrow downlight is dark for 41% of the directions of the cosine-weighted density that the light subpath of bdpt samples; the
        // light subpath that starts with no radiance used to take the connections of the camera subpath to the light (next event estimation)
        // with it, and bdpt came out about 41% too dark where the light is seen directly. volpath is the reference.
        [TEST("LightUnits", "BdptAgreesWithVolpathForADarkOutsideTheBeam")]
        public static void BdptAgreesWithVolpathForADarkOutsideTheBeam()
        {
            double[] vertical = new double[37];
            for (int i = 0; i < vertical.Length; ++i)
                vertical[i] = 2.5 * i;
            string path = Path.Combine(Path.GetTempPath(), "bdptdarkoutside_" + Environment.ProcessId + ".ies");
            File.WriteAllText(path, BuildIes(1, vertical, new double[] { 0 }, (h, v) => v <= 45 ? 1000 * Math.Pow(Math.Cos(v * Math.PI / 180), 40) : 0));
            try
            {
                double[] means = new double[2];
                string[] integrators = new string[] { "volpath", "bdpt" };
                for (int i = 0; i < 2; ++i)
                {
                    string scene = "LookAt 0 0 1.6  0 0 0  0 1 0\nCamera \"perspective\" \"float fov\" 6\n" +
                                   "Integrator \"" + integrators[i] + "\" \"integer maxdepth\" 1\nSampler \"independent\"\n" +
                                   "Film \"rgb\" \"integer xresolution\" 16 \"integer yresolution\" 16 \"string filename\" \"out.exr\"\nWorldBegin\n" +
                                   "AttributeBegin\n  Material \"diffuse\" \"rgb reflectance\" [0.5 0.5 0.5]\n" +
                                   "  Shape \"trianglemesh\" \"integer indices\" [0 1 2 0 2 3] \"point3 P\" [-3 -3 0 3 -3 0 3 3 0 -3 3 0] \"normal N\" [0 0 1 0 0 1 0 0 1 0 0 1]\nAttributeEnd\n" +
                                   "AttributeBegin\n  Translate 0 0 2.6\n  ReverseOrientation\n  AreaLightSource \"diffuse\" \"rgb L\" [1 1 1] \"float power\" 1000 \"string iesfile\" \"" + path.Replace("\\", "/") + "\"\n" +
                                   "  Shape \"disk\" \"float radius\" 0.2\nAttributeEnd\n";
                    OslRender render = OslRenderTools.Render("lightunits_darkoutside_" + integrators[i], scene, 128, 3);
                    ASSERT_TRUE(render != null);
                    means[i] = render.ChannelMeans()[1];
                }
                Console.WriteLine("[LightUnits] IES area light seen directly: volpath " + means[0].ToString("F3") + ", bdpt " + means[1].ToString("F3"));
                EXPECT_GT(means[0], 1);
                EXPECT_NEAR(means[1] / means[0], 1.0, 0.02);
            }
            finally
            {
                File.Delete(path);
            }
        }

        // ------------------------------------------------------------------------------------------------------------------------------
        // EULUMDAT

        private static string BuildLdt(int symmetry, int planeCount, int gammaCount, double gammaStep, double flux, Func<double, double, double> klm,
                                       bool commas = false, bool allAngles = true, int lampSets = 1)
        {
            double planeStep = 360.0 / planeCount;
            int dataPlanes = symmetry == 0 ? planeCount : symmetry == 1 ? 1 : symmetry == 4 ? planeCount / 4 + 1 : planeCount / 2 + 1;
            Func<double, string> n = (double v) => commas ? Number(v).Replace('.', ',') : Number(v);
            StringBuilder sb = new StringBuilder();
            sb.Append("Test company\n1\n" + symmetry + "\n" + (symmetry == 1 ? 1 : planeCount) + "\n" + n(planeStep) + "\n" + gammaCount + "\n" + n(gammaStep) + "\n");
            sb.Append("report 1\nTest luminaire\nnumber\nfile.ldt\ndate\n300\n300\n100\n0\n0\n0\n0\n0\n0\n80\n90\n1\n0\n" + lampSets + "\n");
            for (int i = 0; i < lampSets; ++i)
                sb.Append("1\nLED\n" + n(flux / lampSets) + "\n3000\n80\n" + n(20) + "\n");
            for (int i = 0; i < 10; ++i)
                sb.Append("0.5\n");
            double[] planeAngles = new double[dataPlanes];
            for (int k = 0; k < dataPlanes; ++k)
                planeAngles[k] = symmetry == 3 ? (270 + k * planeStep) % 360 : symmetry == 1 ? 0 : k * planeStep;
            int listed = allAngles ? (symmetry == 1 ? 1 : planeCount) : dataPlanes;
            for (int i = 0; i < listed; ++i)
                sb.Append(n(allAngles && symmetry != 0 && listed == planeCount ? i * planeStep : planeAngles[i]) + "\n");
            for (int g = 0; g < gammaCount; ++g)
                sb.Append(n(g * gammaStep) + "\n");
            for (int k = 0; k < dataPlanes; ++k)
                for (int g = 0; g < gammaCount; ++g)
                    sb.Append(n(klm(planeAngles[k], g * gammaStep)) + "\n");
            return sb.ToString();
        }

        [TEST("LightUnits", "EulumdatFilesOfTheFiveSymmetries")]
        public static void EulumdatFilesOfTheFiveSymmetries()
        {
            // The luminous intensity in cd per klm, with the symmetry of each indicator: none, about the vertical axis, about C0 to C180, about C90 to C270, both
            Func<double, double, double> radial = (double c, double g) => 1000 * Math.Pow(Math.Cos(g * Math.PI / 180), 2);
            Func<double, double>[] azimuth =
            {
                (double c) => 1 + 0.4 * Math.Cos(c * Math.PI / 180) + 0.3 * Math.Sin(c * Math.PI / 180),
                (double c) => 1,
                (double c) => 1 + 0.4 * Math.Cos(c * Math.PI / 180),
                (double c) => 1 + 0.4 * Math.Sin(c * Math.PI / 180),
                (double c) => 1 + 0.4 * Math.Pow(Math.Cos(c * Math.PI / 180), 2),
            };
            Random random = new Random(7);
            for (int symmetry = 0; symmetry <= 4; ++symmetry)
            {
                foreach (bool commas in new bool[] { false, true })
                {
                    foreach (bool allAngles in new bool[] { true, false })
                    {
                        Func<double, double, double> klm = (double c, double g) => radial(c, g) * azimuth[symmetry](c);
                        double flux = 2400;
                        IesProfile profile = Parse(BuildLdt(symmetry, 24, 19, 5, flux, klm, commas, allAngles, lampSets: 2));
                        double worst = 0;
                        for (int i = 0; i < 400; ++i)
                        {
                            double c = random.NextDouble() * 360;
                            double g = random.NextDouble() * 88;
                            double cr = c * Math.PI / 180, gr = g * Math.PI / 180;
                            double got = profile.Candela(Math.Sin(gr) * Math.Cos(cr), Math.Sin(gr) * Math.Sin(cr), Math.Cos(gr));
                            double expected = klm(c, g) * flux / 1000;
                            worst = Math.Max(worst, Math.Abs(got - expected));
                        }
                        Console.WriteLine("[LightUnits] EULUMDAT symmetry " + symmetry + (commas ? ", decimal commas" : "") + (allAngles ? "" : ", only the angles of the planes") +
                                          ": worst difference " + worst.ToString("F3") + " cd of " + (1000 * flux / 1000 * 1.7).ToString("F0"));
                        EXPECT_LT(worst, 0.01 * 1000 * flux / 1000 * 1.7);
                        double peakAzimuth = 0;
                        for (int degrees = 0; degrees < 360; ++degrees)
                            peakAzimuth = Math.Max(peakAzimuth, azimuth[symmetry](degrees));
                        EXPECT_NEAR(profile.MaxCandela / (1000 * flux / 1000 * peakAzimuth), 1.0, 0.02);
                    }
                }
            }
        }

        [TEST("LightUnits", "EulumdatBadFilesAreErrorsWithTheirReason")]
        public static void EulumdatBadFilesAreErrorsWithTheirReason()
        {
            Func<double, double, double> klm = (double c, double g) => 1000;
            string good = BuildLdt(0, 8, 5, 10, 1000, klm);
            Parse(good);
            // A table that is one number short
            string[] lines = good.Split('\n');
            string shortOne = string.Join("\n", lines, 0, lines.Length - 2) + "\n";
            try
            {
                Parse(shortOne);
                ADD_FAILURE("a table with a number missing was read");
            }
            catch (IesFormatException e)
            {
                EXPECT_TRUE(e.Message.Contains("numbers"));
            }
            try
            {
                Parse(good.Replace("\n10\n20\n", "\n10\nabc\n"));
            }
            catch (IesFormatException e)
            {
                EXPECT_TRUE(e.Message.Contains("not a number"));
            }
        }

        [TEST("LightUnits", "LM632019HeaderIsRead")]
        public static void LM632019HeaderIsRead()
        {
            Func<double, double, double> uniform = (double h, double v) => 100;
            string text = BuildIes(1, Range(0, 180, 30), new double[] { 0 }, uniform, header: "IES:LM-63-2019");
            text = text.Replace("[TEST] unit test", "[TEST] unit test\n[_PRIVATE] a keyword of the maker\n[FILEGENINFO] 1.00010 computer simulation");
            IesProfile profile = Parse(text);
            EXPECT_TRUE(profile.version.Contains("LM-63-2019"));
            EXPECT_NEAR(profile.Flux, 4 * Math.PI * 100, 1e-3 * 4 * Math.PI * 100);
        }

        private static Vector3f Vector3f_Normalized(Float x, Float y, Float z)
        {
            Float length = std.sqrt(x * x + y * y + z * z);
            return new Vector3f(x / length, y / length, z / length);
        }

        [TEST("LightUnits", "TemperatureIsTheBlackbodyOfLuxRender")]
        public static void TemperatureIsTheBlackbodyOfLuxRender()
        {
            // a light without a power is the spectrum of the blackbody (Planck's law, largest value 1 in 380 to 720 nm) with the luminance
            // 683 sum(y B) of LuxRender; "temperature.normalize" true divides it by 89159.6; a power divides out the luminance whatever the
            // temperature is
            foreach (double temperature in new double[] { 1500, 2700, 4000, 6500, 10000 })
            {
                double peak = 0;
                for (double lambda = 380; lambda <= 720; lambda += 0.01)
                    peak = Math.Max(peak, pbrt.Blackbody((Float)lambda, (Float)temperature));
                double expected = 0;
                for (int lambda = 360; lambda <= 830; ++lambda)
                    expected += Spectra.Y().Evaluate(lambda) * pbrt.Blackbody(lambda, (Float)temperature) / peak;
                expected *= 683;

                LightEmission raw = Emission(Parameter("float", "temperature", (Float)temperature));
                double luminance = raw.scale * pbrt.InnerProduct(Spectra.Y(), raw.spectrum);
                EXPECT_NEAR(luminance / expected, 1.0, 2e-3);

                LightEmission normalised = Emission(Parameter("float", "temperature", (Float)temperature), BoolParameter("temperature.normalize", true));
                EXPECT_NEAR(raw.scale / normalised.scale, 89159.6, 89159.6 * 1e-4);

                LightEmission targeted = Emission(Parameter("float", "temperature", (Float)temperature), Parameter("float", "power", 100));
                EXPECT_NEAR(targeted.scale * pbrt.InnerProduct(Spectra.Y(), targeted.spectrum), 1.0, 1e-3);
            }
        }

        // the luminous flux of a beam (every ray carries the power): the mean of the luminance of the weights of the rays
        private static double BeamFlux(LaserLight2 light)
        {
            RNG rng = new RNG(5);
            double sum = 0;
            int n = 6000;
            for (int i = 0; i < n; ++i)
            {
                SampledWavelengths lambda = SampledWavelengths.SampleVisible(rng.Uniform<Float>());
                pstd.optional<LightLeSample> sample = light.SampleLe(new Point2f(rng.Uniform<Float>(), rng.Uniform<Float>()),
                                                                     new Point2f(rng.Uniform<Float>(), rng.Uniform<Float>()), ref lambda, 0);
                LightLeSample les = sample.value();
                sum += (double)les.L.y(lambda) / ((double)les.pdfPos * les.pdfDir) * CIE_Y_integral;
            }
            return sum / n;
        }

        private static LaserLight2 MakeBeam(params ParsedParameter[] list)
        {
            return LaserLight2.Create(new Transform(), null, new TextureParameterDictionary(Dictionary(list), new NamedTextures()), RGBColorSpace.sRGB,
                                      new FileLoc(), new Allocator());
        }

        [TEST("LightUnits", "LasersTakeEfficacyAndNormalizeByColour")]
        public static void LasersTakeEfficacyAndNormalizeByColour()
        {
            // a beam with a power in watts and an efficacy has their product in lumens; a colour changes the hue and not the flux
            double white = BeamFlux(MakeBeam(Parameter("float", "power", 2), Parameter("float", "efficacy", 100)));
            EXPECT_NEAR(white / 200.0, 1.0, 2e-2);
            double coloured = BeamFlux(MakeBeam(Parameter("float", "power", 2), Parameter("float", "efficacy", 100), Parameter("rgb", "L", 1, 0.2f, 0.1f)));
            EXPECT_NEAR(coloured / white, 1.0, 3e-2);
            double unnormalised = BeamFlux(MakeBeam(Parameter("float", "power", 2), Parameter("float", "efficacy", 100), Parameter("rgb", "L", 1, 0.2f, 0.1f),
                                                    BoolParameter("normalizebycolor", false)));
            EXPECT_TRUE(unnormalised / white < 0.6);
            // without an efficacy the power is lumens, as before
            EXPECT_NEAR(BeamFlux(MakeBeam(Parameter("float", "power", 200))) / white, 1.0, 2e-2);

            // the spectral line: power x efficacy lumens is the radiant power of a line of that wavelength
            ParsedParameter[] line = { Parameter("float", "power", 0.5f), Parameter("float", "efficacy", 200), Parameter("float", "wavelength", 555) };
            LaserLight lit = LaserLight.Create(new Transform(), null, Dictionary(line), new FileLoc(), new Allocator());
            LaserLight radiant = LaserLight.Create(new Transform(), null, Dictionary(Parameter("float", "power", 100.0f / 683.002f),
                                                                                     Parameter("float", "wavelength", 555)), new FileLoc(), new Allocator());
            EXPECT_NEAR(lit.Irradiance(new Point3f(0, 0, 1)) / radiant.Irradiance(new Point3f(0, 0, 1)), 1.0, 2e-3);
        }

        [TEST("LightUnits", "GainNormalizeDividesTheColourByItsLuminance")]
        public static void GainNormalizeDividesTheColourByItsLuminance()
        {
            // without a power: absent keeps the one-nit normalisation of the photometric spectrum, an explicit true divides the colour by its full luminance
            ParsedParameter colour = Parameter("rgb", "I", 1, 0.3f, 0.1f);
            LightEmission absent = Emission(colour);
            LightEmission off = Emission(colour, BoolParameter("gain.normalize", false));
            LightEmission on = Emission(colour, BoolParameter("gain.normalize", true));
            EXPECT_NEAR(off.scale / absent.scale, 1.0, 1e-6);
            Float full = LightUnits.FullPhotometric(on.spectrum);
            Float photometric = SpectrumToPhotometric(on.spectrum);
            EXPECT_NEAR((on.scale / off.scale) / (photometric / full), 1.0, 1e-4);
        }

        [TEST("LightUnits", "AreaLightDefaultPowerIsOptional")]
        public static void AreaLightDefaultPowerIsOptional()
        {
            ParameterDictionary none = Dictionary(Parameter("rgb", "L", 1, 1, 1));
            EXPECT_TRUE(LightUnits.Read(none, "L", null, RGBColorSpace.sRGB, new Allocator()).luminousFlux < 0);
            // 100 W and 17 lm/W, each by itself
            EXPECT_NEAR(LightUnits.Read(none, "L", null, RGBColorSpace.sRGB, new Allocator(), 100, 17).luminousFlux, 1700.0, 1e-3);
            ParameterDictionary powerOnly = Dictionary(Parameter("float", "power", 50));
            EXPECT_NEAR(LightUnits.Read(powerOnly, "L", null, RGBColorSpace.sRGB, new Allocator(), 100, 17).luminousFlux, 850.0, 1e-3);
            ParameterDictionary both = Dictionary(Parameter("float", "power", 50), Parameter("float", "efficacy", 20));
            EXPECT_NEAR(LightUnits.Read(both, "L", null, RGBColorSpace.sRGB, new Allocator(), 100, 17).luminousFlux, 1000.0, 1e-3);
            // without the defaults a power alone is lumens
            EXPECT_NEAR(LightUnits.Read(powerOnly, "L", null, RGBColorSpace.sRGB, new Allocator()).luminousFlux, 50.0, 1e-3);
        }
    }
}
