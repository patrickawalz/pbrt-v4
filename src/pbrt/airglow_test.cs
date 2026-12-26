// (not in pbrt-v4) Tests of the airglow medium (airglow.cs): the vertical brightness in rayleighs, the longer path of a slant view through a
// curved shell (van Rhijn), the grid of majorants and the modulation.

using System;
using System.Collections.Generic;
using testing;

namespace pbrt
{
    public static unsafe class AirglowTests
    {
        private static ParsedParameter Parameter(string type, string name, params float[] values)
        {
            ParsedParameter p = new ParsedParameter(null);
            p.type = type;
            p.name = name;
            foreach (Float value in values)
            {
                p.floats.push_back(value);
            }
            return p;
        }

        // Scene unit a kilometre; a box 3000 km wide and up to 450 km
        private static AirglowMedium Sky(float waveDepth, float patchDepth)
        {
            List<ParsedParameter> list = new List<ParsedParameter>();
            list.Add(Parameter("point3", "p0", -1500, 0, -1500));
            list.Add(Parameter("point3", "p1", 1500, 450, 1500));
            list.Add(Parameter("float", "metersperunit", 1000f));
            if (waveDepth > 0)
            {
                list.Add(Parameter("float", "wavelength", 40f));
                list.Add(Parameter("float", "wavedepth", waveDepth));
            }
            if (patchDepth > 0)
            {
                list.Add(Parameter("float", "patchsize", 80f));
                list.Add(Parameter("float", "patchdepth", patchDepth));
            }
            ParameterDictionary parameters = new ParameterDictionary(list, RGBColorSpace.sRGB);
            return AirglowMedium.Create(parameters, new Transform(), new FileLoc(), null);
        }

        // Photons per square metre and second along a ray (a column) of a layer, from the origin on the ground, at a zenith angle
        private static double Column(AirglowMedium medium, int layer, double zenithDegrees)
        {
            double z = zenithDegrees * Math.PI / 180;
            Vector3f d = new Vector3f((Float)Math.Sin(z), (Float)Math.Cos(z), 0);
            double sum = 0;
            double step = 0.05;
            for (double t = 0; t < 1500; t += step)
            {
                Point3f p = new Point3f((Float)(t * d.x), (Float)(t * d.y), 0);
                sum += medium.Emissivity(layer, p) * step * 1000.0;
            }
            return sum;
        }

        // Straight up the column is the rayleighs of the layer
        [TEST("Airglow", "VerticalColumnIsTheRayleighs")]
        public static void VerticalColumnIsTheRayleighs()
        {
            AirglowMedium medium = Sky(0, 0);
            for (int k = 0; k < medium.LayerCount; ++k)
            {
                double column = Column(medium, k, 0);
                double expected = medium.GetLayer(k).rayleighs * 1e10;
                Console.WriteLine($"airglow {medium.GetLayer(k).name}: column {column:E4} against {expected:E4}");
                EXPECT_NEAR(expected, column, 2e-3 * expected);
            }
        }

        // A slant view through a thin curved shell: the path is 1 / sqrt(1 - (R/(R+h))^2 sin^2 z) times the vertical one
        [TEST("Airglow", "SlantViewFollowsVanRhijn")]
        public static void SlantViewFollowsVanRhijn()
        {
            AirglowMedium medium = Sky(0, 0);
            int k = 0;
            Console.WriteLine($"airglow slant layer {medium.GetLayer(k).name}");
            double h = medium.GetLayer(k).altitude, radius = 6371000;
            double vertical = Column(medium, k, 0);
            foreach (double degrees in new double[] { 30, 60, 75, 85 })
            {
                double s = Math.Sin(degrees * Math.PI / 180);
                double expected = vertical / Math.Sqrt(1 - (radius / (radius + h)) * (radius / (radius + h)) * s * s);
                double column = Column(medium, k, degrees);
                Console.WriteLine($"airglow zenith {degrees}: {column / vertical:F4} against {expected / vertical:F4}");
                EXPECT_NEAR(expected, column, 0.03 * expected);
            }
        }

        // The grid of majorants is on wherever a layer emits
        [TEST("Airglow", "MajorantGridCoversTheEmission")]
        public static void MajorantGridCoversTheEmission()
        {
            AirglowMedium medium = Sky(0.3f, 0.4f);
            RNG rng = new RNG(3);
            int emitting = 0, missed = 0;
            for (int i = 0; i < 300000; ++i)
            {
                Point3f p = new Point3f(Lerp(rng.Uniform<Float>(), -1500f, 1500f), Lerp(rng.Uniform<Float>(), 0f, 450f), Lerp(rng.Uniform<Float>(), -1500f, 1500f));
                bool emits = false;
                for (int k = 0; k < medium.LayerCount; ++k)
                {
                    emits |= medium.Emissivity(k, p) > 0;
                }
                if (emits)
                {
                    ++emitting;
                    if (!medium.MajorantOn(p))
                    {
                        ++missed;
                    }
                }
            }
            Console.WriteLine($"airglow: {emitting} emitting points of 300000, {missed} outside the grid");
            EXPECT_TRUE(emitting > 1000);
            EXPECT_EQ(0, missed);
        }

        // The waves and the patches have a mean of one, and the bound of the light is never below the emission
        [TEST("Airglow", "ModulationHasMeanOneAndTheBoundHolds")]
        public static void ModulationHasMeanOneAndTheBoundHolds()
        {
            AirglowMedium plain = Sky(0, 0), waves = Sky(0.4f, 0.3f);
            RNG rng = new RNG(9);
            double sumPlain = 0, sumWaves = 0;
            int count = 400000;
            for (int i = 0; i < count; ++i)
            {
                Point3f p = new Point3f(Lerp(rng.Uniform<Float>(), -1000f, 1000f), 96f - 6371f + 6371f - 0f, Lerp(rng.Uniform<Float>(), -1000f, 1000f));
                // (a point of the shell at 96 km above the sphere: lift y so that the altitude is that of the layer)
                double dx = p.x, dz = p.z;
                double yShell = Math.Sqrt((6371.0 + 96) * (6371.0 + 96) - dx * dx - dz * dz) - 6371.0;
                p = new Point3f(p.x, (Float)yShell, p.z);
                sumPlain += plain.Emissivity(0, p);
                sumWaves += waves.Emissivity(0, p);
            }
            Console.WriteLine($"airglow modulation mean: {sumWaves / sumPlain:F4}");
            EXPECT_NEAR(1.0, sumWaves / sumPlain, 0.03);
            // the bound over a box that holds the layer is at least the emission at its points
            Bounds3f unit = new Bounds3f(new Point3f(0.4f, 0.1f, 0.4f), new Point3f(0.5f, 0.3f, 0.5f));
            Float bound = waves.EmissionBoundUnit(unit);
            Point3f low = new Point3f(-1500f + 3000f * 0.4f, 450f * 0.1f, -1500f + 3000f * 0.4f), high = new Point3f(-1500f + 3000f * 0.5f, 450f * 0.3f, -1500f + 3000f * 0.5f);
            double most = 0;
            for (int i = 0; i < 20000; ++i)
            {
                Point3f p = new Point3f(Lerp(rng.Uniform<Float>(), low.x, high.x), Lerp(rng.Uniform<Float>(), low.y, high.y), Lerp(rng.Uniform<Float>(), low.z, high.z));
                double sum = 0;
                for (int k = 0; k < waves.LayerCount; ++k)
                {
                    AirglowMedium.Layer layer = waves.GetLayer(k);
                    sum += waves.Emissivity(k, p) * layer.photonEnergy * layer.spectrum.LuminousEfficacy() * 1000.0 / (4 * Math.PI * 106.856895);
                }
                most = Math.Max(most, sum);
            }
            Console.WriteLine($"airglow bound {bound:E4} against the greatest emission {most:E4}");
            EXPECT_TRUE(bound >= (Float)(most * 0.999));
        }
    }
}
