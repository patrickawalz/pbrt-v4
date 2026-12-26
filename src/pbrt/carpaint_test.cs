// (not in pbrt-v4) Tests of the car paint presets of the pearlescent material (CarPaintPreset in materials.cs): the flake colours that the coating thickness gives.

using System;
using testing;
using static pbrt.pbrt;

namespace pbrt
{
    public static unsafe class CarPaintTests
    {
        private static double Flake(string name, double wavelength)
        {
            CarPaintPreset preset = CarPaintPreset.Find(name, default);
            PearlescentStack stack = new PearlescentStack();
            stack.containerEta = preset.containerEta;
            stack.coatingEta = preset.coatingEta;
            stack.coatingAbbe = 9;
            stack.coatingThickness = preset.coatingThickness;
            stack.substrateEta = preset.substrateEta;
            stack.substrateAbbe = 63;
            stack.substrateThickness = preset.substrateThickness;
            stack.substrateDeviation = preset.substrateDeviation;
            return Pearlescent.Reflectance(1, wavelength, stack);
        }

        [TEST("CarPaint", "MicaColoursFollowTheCoating")]
        public static void MicaColoursFollowTheCoating()
        {
            // gold (90 nm of TiO2) loses the blue and keeps the red, blue (135 nm) the other way, green (155 nm) peaks between, silver is nearly flat
            EXPECT_GT((float)(Flake("mica-gold", 620) / Flake("mica-gold", 470)), 1.5f);
            EXPECT_GT((float)(Flake("mica-blue", 470) / Flake("mica-blue", 620)), 1.3f);
            EXPECT_GT((float)Flake("mica-green", 540), 1.2f * (float)Flake("mica-green", 450));
            EXPECT_GT((float)Flake("mica-green", 540), 1.2f * (float)Flake("mica-green", 650));
            EXPECT_LT((float)Flake("mica-red", 600), 0.8f * (float)Flake("mica-red", 450));
            double low = Flake("mica-silver", 450), high = Flake("mica-silver", 650);
            Console.WriteLine("mica-silver 450 nm " + low + ", 650 nm " + high);
            EXPECT_LT((float)(Math.Max(low, high) / Math.Min(low, high)), 1.6f);
        }

        private static double Contrast(string name, double deviation)
        {
            CarPaintPreset preset = CarPaintPreset.Find(name, default);
            double best = 0;
            for (double wavelength = 420; wavelength < 680; wavelength += 5)
            {
                PearlescentStack stack = new PearlescentStack();
                stack.containerEta = preset.containerEta;
                stack.coatingEta = preset.coatingEta;
                stack.coatingAbbe = 9;
                stack.coatingThickness = preset.coatingThickness;
                stack.substrateEta = preset.substrateEta;
                stack.substrateAbbe = 63;
                stack.substrateThickness = preset.substrateThickness;
                stack.substrateDeviation = deviation;
                double r = Pearlescent.Reflectance(1, wavelength, stack);
                best = Math.Max(best, r);
            }
            double least = 1;
            for (double wavelength = 420; wavelength < 680; wavelength += 5)
            {
                PearlescentStack stack = new PearlescentStack();
                stack.containerEta = preset.containerEta;
                stack.coatingEta = preset.coatingEta;
                stack.coatingAbbe = 9;
                stack.coatingThickness = preset.coatingThickness;
                stack.substrateEta = preset.substrateEta;
                stack.substrateAbbe = 63;
                stack.substrateThickness = preset.substrateThickness;
                stack.substrateDeviation = deviation;
                least = Math.Min(least, Pearlescent.Reflectance(1, wavelength, stack));
            }
            return (best - least) / (best + least);
        }

        [TEST("CarPaint", "AUniformSubstrateKeepsItsFringes")]
        public static void AUniformSubstrateKeepsItsFringes()
        {
            // the spread of the thickness of the substrate washes out its fringes: the narrow spread of the Xirallic flake keeps more colour than the spread of the mica flake
            double narrow = Contrast("xirallic-blue", 8), wide = Contrast("xirallic-blue", 60);
            Console.WriteLine("xirallic-blue fringe contrast: spread 8 nm " + narrow + ", spread 60 nm " + wide);
            EXPECT_GT((float)narrow, (float)wide);
        }

        [TEST("CarPaint", "PresetsAreKnown")]
        public static void PresetsAreKnown()
        {
            foreach (string name in new string[] { "", "mica-silver", "mica-gold", "mica-red", "mica-blue", "mica-green", "xirallic-silver", "xirallic-copper", "xirallic-blue", "silica-green" })
            {
                EXPECT_TRUE(CarPaintPreset.Find(name, default) != null);
            }
        }
    }
}
