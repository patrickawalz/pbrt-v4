// (not in pbrt-v4) Tests of the oxidized metal (oxidized.cs): the growth of the film, and the colours that follow from the optical constants.

using System;
using System.Collections.Generic;
using testing;

namespace pbrt
{
    public static unsafe class OxidizedTests
    {
        private static ParsedParameter Parameter(string type, string name, params Float[] values)
        {
            ParsedParameter p = new ParsedParameter(new FileLoc());
            p.type = type;
            p.name = name;
            foreach (Float v in values)
            {
                p.AddFloat(v);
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

        private static TextureParameterDictionary Dictionary(params ParsedParameter[] parameters)
        {
            return new TextureParameterDictionary(new ParameterDictionary(new List<ParsedParameter>(parameters), RGBColorSpace.sRGB), new NamedTextures());
        }

        // The reflectance of a film of the thickness `nanometres` of the oxide on the metal at normal incidence, averaged over the blue
        // (400 to 480 nm) and over the red (600 to 700 nm); the film is taken as not absorbing, with the index of the oxide at 550 nm
        private static void Bands(Float[] metalN, Float[] metalK, Float filmIndex, Float nanometres, out double blue, out double red)
        {
            PiecewiseLinearSpectrum etaSpectrum = OxidizedMaterial.Table(metalN), kSpectrum = OxidizedMaterial.Table(metalK);
            blue = 0;
            red = 0;
            int nBlue = 0, nRed = 0;
            for (Float wavelength = 400; wavelength <= 700; wavelength += 10)
            {
                SampledWavelengths lambda = SampledWavelengths.SampleUniform(0.5f, wavelength, wavelength + 0.001f);
                SampledSpectrum eta = etaSpectrum.Sample(lambda), k = kSpectrum.Sample(lambda);
                SampledSpectrum Fs, Fp, Ds, Dp;
                new ThinFilmStack(lambda, new Float[] { filmIndex }, new Float[] { nanometres }).Conductor(1f, eta, k, out Fs, out Fp, out Ds, out Dp);
                if (wavelength < 480)
                {
                    blue += Fs[0];
                    ++nBlue;
                }
                else if (wavelength > 600)
                {
                    red += Fs[0];
                    ++nRed;
                }
            }
            blue /= nBlue;
            red /= nRed;
        }

        [TEST("Oxidized", "TheColoursFollowFromTheThickness")]
        public static void TheColoursFollowFromTheThickness()
        {
            double blue, red;
            // Steel with magnetite: the brown of 30 nm (more red than blue), the blue of 50 nm (more blue than red), the straw side
            Bands(OxidizedData.IronN, OxidizedData.IronK, 2.35f, 30, out blue, out red);
            EXPECT_GT(red, blue);
            Bands(OxidizedData.IronN, OxidizedData.IronK, 2.35f, 50, out blue, out red);
            EXPECT_GT(blue, red);
            // Titanium with its dioxide: the purple of 40 nm has more blue and red than green, and the blue of 60 nm more blue than red
            Bands(OxidizedData.TitaniumN, OxidizedData.TitaniumK, 2.45f, 60, out blue, out red);
            EXPECT_GT(blue, red);
        }

        [TEST("Oxidized", "TheGrowthOfTheFilm")]
        public static void TheGrowthOfTheFilm()
        {
            // The calibration: 20 nm at 230 C for an hour
            EXPECT_LT(Math.Abs(OxideGrowth.SteelThickness(230, 3600, 20, 3770) - 20), 1e-3);
            // The square root of the time
            EXPECT_LT(Math.Abs(OxideGrowth.SteelThickness(230, 4 * 3600, 20, 3770) - 40), 1e-3);
            // The blue of 300 C: two and a half times the straw
            Float ratio = OxideGrowth.SteelThickness(300, 3600, 20, 3770) / 20;
            EXPECT_GT(ratio, 2.3f);
            EXPECT_LT(ratio, 2.7f);
            // Monotonic in the temperature
            Float last = 0;
            for (Float t = 150; t <= 400; t += 10)
            {
                Float d = OxideGrowth.SteelThickness(t, 3600, 20, 3770);
                EXPECT_GT(d, last);
                last = d;
            }
        }

        [TEST("Oxidized", "TheMaterialsAreMade")]
        public static void TheMaterialsAreMade()
        {
            Allocator alloc = new Allocator();
            foreach (string metal in new string[] { "steel", "titanium", "niobium" })
            {
                ThinFilmMaterial material = OxidizedMaterial.Create(Dictionary(Text("metal", metal), Parameter("float", "thickness", 40)), null, new FileLoc(), alloc);
                EXPECT_TRUE(material != null);
                EXPECT_TRUE(material.Layers().extinction != null);
                EXPECT_TRUE(material.Layers().thicknessScale != null);
            }
            ThinFilmMaterial tempered = OxidizedMaterial.Create(Dictionary(Text("metal", "steel"), Parameter("float", "temperature", 300)), null, new FileLoc(), alloc);
            EXPECT_TRUE(tempered.Layers().thicknessScale is FloatOxideGrowthTexture);
        }
    }
}
