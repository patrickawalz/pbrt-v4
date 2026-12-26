// (not in pbrt-v4) Tests of the flame medium (flame.cs): the grid of majorants, the thick limit (Kirchhoff) and the luminance table.

using System;
using System.Collections.Generic;
using testing;

namespace pbrt
{
    public static unsafe class FlameTests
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

        private static FlameMedium Flame(float sootAbsorption, float sootScale, float blue)
        {
            List<ParsedParameter> list = new List<ParsedParameter>();
            list.Add(Parameter("float", "height", 0.04f));
            list.Add(Parameter("float", "radius", 0.005f));
            list.Add(Parameter("float", "temperature", 1500f));
            list.Add(Parameter("float", "sootabsorption", sootAbsorption));
            list.Add(Parameter("float", "sootscale", sootScale));
            list.Add(Parameter("float", "blueemission", blue));
            ParameterDictionary parameters = new ParameterDictionary(list, RGBColorSpace.sRGB);
            return FlameMedium.Create(parameters, new Transform(), new FileLoc(), null);
        }

        private static SampledWavelengths At(float nanometres)
        {
            Float[] wavelengths = new Float[NSpectrumSamples];
            Float[] densities = new Float[NSpectrumSamples];
            for (int i = 0; i < NSpectrumSamples; ++i)
            {
                wavelengths[i] = nanometres + i;
                densities[i] = 1f;
            }
            return SampledWavelengths.FromSamples(wavelengths, densities);
        }

        // The absorption is never above the majorant of its voxel, at any wavelength of the visible range, in the soot and in the blue shell
        [TEST("Flame", "MajorantBoundsTheAbsorption")]
        public static void MajorantBoundsTheAbsorption()
        {
            foreach (float blue in new float[] { 0f, 4000f })
            {
                FlameMedium medium = Flame(120f, 1f, blue);
                RNG rng = new RNG(4);
                int inside = 0, violations = 0;
                SampledWavelengths violet = At(360), green = At(550), red = At(800);
                for (int i = 0; i < 400000; ++i)
                {
                    Point3f p = new Point3f(Lerp(rng.Uniform<Float>(), -0.008f, 0.008f), Lerp(rng.Uniform<Float>(), -0.002f, 0.044f), Lerp(rng.Uniform<Float>(), -0.008f, 0.008f));
                    double fv, t, b;
                    medium.Field(p, out fv, out t, out b);
                    if (!(fv > 0 || b > 0))
                    {
                        continue;
                    }
                    ++inside;
                    Float majorant = medium.Majorant(p);
                    foreach (SampledWavelengths lambda in new SampledWavelengths[] { violet, green, red })
                    {
                        MediumProperties mp = medium.SamplePoint(p, lambda);
                        for (int k = 0; k < NSpectrumSamples; ++k)
                        {
                            if (mp.sigma_a[k] > majorant * 1.000001f)
                            {
                                ++violations;
                            }
                        }
                    }
                }
                Console.WriteLine($"flame blue {blue}: {inside} points with soot or blue, {violations} above the majorant");
                EXPECT_TRUE(inside > 1000);
                EXPECT_EQ(0, violations);
            }
        }

        // A very thick flame radiates as a blackbody: the radiance along a ray through the axis is the Planck radiance at the temperature
        // there, between the hottest and the coolest of the soot
        [TEST("Flame", "ThickFlameRadiatesAsABlackbody")]
        public static void ThickFlameRadiatesAsABlackbody()
        {
            FlameMedium medium = Flame(1e6f, 1f, 0f);
            SampledWavelengths lambda = At(600);
            double radiance = 0, transmittance = 1, step = 2e-5;
            for (double z = -0.008; z < 0.008; z += step)
            {
                MediumProperties mp = medium.SamplePoint(new Point3f(0, 0.016f, (Float)z), lambda);
                double sigma = mp.sigma_a[0];
                if (sigma > 0)
                {
                    radiance += transmittance * (1 - Math.Exp(-sigma * step)) * mp.Le[0];
                    transmittance *= Math.Exp(-sigma * step);
                }
            }
            double hottest = 683.002e-9 * pbrt.Blackbody(600f, 1500f), coolest = 683.002e-9 * pbrt.Blackbody(600f, 1500f * 0.7f * 0.88f);
            Console.WriteLine($"flame thick: radiance {radiance:E4}, between {coolest:E4} and {hottest:E4}");
            EXPECT_TRUE(radiance > coolest && radiance <= hottest * 1.0001);
            EXPECT_TRUE(transmittance < 1e-6);
        }

        // The table of luminance of the soot at a temperature is the integral that defines it
        [TEST("Flame", "LuminanceTableIsTheIntegral")]
        public static void LuminanceTableIsTheIntegral()
        {
            FlameMedium medium = Flame(120f, 1f, 0f);
            Point3f p = new Point3f(0, 0.016f, 0);
            double fv, t, b;
            medium.Field(p, out fv, out t, out b);
            double sum = 0;
            for (double l = 360; l <= 830; l += 1)
            {
                sum += 550.0 / l * pbrt.Blackbody((Float)l, (Float)t) * 1e-9 * Spectra.Y().Evaluate((Float)l);
            }
            double expected = fv * medium.SootK * 683.002 * sum / 106.856895;
            Float bound = medium.EmissionForPower(p, At(550), 0f)[0];
            Console.WriteLine($"flame luminance: table {bound:E4} against the integral {expected:E4}");
            EXPECT_NEAR(expected, bound, 5e-3 * expected);
        }
    }
}
