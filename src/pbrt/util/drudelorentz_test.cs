// (not in pbrt-v4) drudelorentz_test.cs

using System;
using System.Collections.Generic;
using testing;

namespace pbrt
{
    public static unsafe class DrudeLorentzSpectrumTests
    {
        // Silver of Rakic et al. (1998)
        private static readonly Float[] SilverOscillators =
        {
            0.065f, 0.816f, 3.886f, 0.124f, 4.481f, 0.452f, 0.011f, 8.185f, 0.065f, 0.840f, 9.083f, 0.916f, 5.646f, 20.29f, 2.419f
        };

        private static DrudeLorentzSpectrum Silver(DrudeLorentzSpectrum.Component component)
        {
            return new DrudeLorentzSpectrum(component, 1, 9.01f, 0.845f, 0.048f, SilverOscillators);
        }

        [TEST("DrudeLorentz", "SilverMatchesAnIndependentEvaluation")]
        public static void SilverMatchesAnIndependentEvaluation()
        {
            DrudeLorentzSpectrum n = Silver(DrudeLorentzSpectrum.Component.N), k = Silver(DrudeLorentzSpectrum.Component.K);
            // numpy, sqrt(eps) of the same formula
            EXPECT_NEAR(0.13611764657733086, n.Evaluate(450), 2e-5);
            EXPECT_NEAR(2.328221662145845, k.Evaluate(450), 2e-5);
            EXPECT_NEAR(0.13423116952977726, n.Evaluate(550), 2e-5);
            EXPECT_NEAR(3.172251363192936, k.Evaluate(550), 2e-5);
            EXPECT_NEAR(0.1462286455909299, n.Evaluate(650), 2e-5);
            EXPECT_NEAR(3.9366452390234783, k.Evaluate(650), 2e-5);
            // Silver reflects more than 90% of the light at normal incidence over the visible range, by Fresnel
            for (Float lambda = 450; lambda <= 750; lambda += 50)
            {
                double nn = n.Evaluate(lambda), kk = k.Evaluate(lambda);
                double reflectance = ((nn - 1) * (nn - 1) + kk * kk) / ((nn + 1) * (nn + 1) + kk * kk);
                EXPECT_TRUE(reflectance > 0.9);
            }
        }

        [TEST("DrudeLorentz", "NearTheTabulatedSilver")]
        public static void NearTheTabulatedSilver()
        {
            // The model is a fit to measurements: the table of pbrt is another measurement. They agree within the scatter of the data.
            Spectrum etaTable = pbrt.GetNamedSpectrum("metal-Ag-eta"), kTable = pbrt.GetNamedSpectrum("metal-Ag-k");
            DrudeLorentzSpectrum n = Silver(DrudeLorentzSpectrum.Component.N), k = Silver(DrudeLorentzSpectrum.Component.K);
            for (Float lambda = 500; lambda <= 700; lambda += 50)
            {
                EXPECT_NEAR(kTable.Evaluate(lambda), k.Evaluate(lambda), 0.2 * kTable.Evaluate(lambda));
                EXPECT_NEAR(etaTable.Evaluate(lambda), n.Evaluate(lambda), 0.1);
            }
        }

        [TEST("DrudeLorentz", "PlainDrudeMetalAndBound")]
        public static void PlainDrudeMetalAndBound()
        {
            // eps = 1 - wp^2 / (E (E + i G)): below the plasma energy n is small and k large, and eps is real part negative
            DrudeLorentzSpectrum n = new DrudeLorentzSpectrum(DrudeLorentzSpectrum.Component.N, 1, 9, 1, 0.05f, new Float[0]);
            DrudeLorentzSpectrum k = new DrudeLorentzSpectrum(DrudeLorentzSpectrum.Component.K, 1, 9, 1, 0.05f, new Float[0]);
            double e = 1239.8419843320026 / 600, wp = 9, g = 0.05;
            double re = 1 - wp * wp / (e * e + g * g), im = wp * wp * g / (e * (e * e + g * g));
            double magnitude = Math.Sqrt(re * re + im * im);
            EXPECT_NEAR(Math.Sqrt((magnitude + re) / 2), n.Evaluate(600), 1e-4);
            EXPECT_NEAR(Math.Sqrt((magnitude - re) / 2), k.Evaluate(600), 1e-4);
            // n and k are real and never negative, and below the bound
            foreach (DrudeLorentzSpectrum spec in new DrudeLorentzSpectrum[] { Silver(DrudeLorentzSpectrum.Component.N), Silver(DrudeLorentzSpectrum.Component.K), n, k })
            {
                for (Float lambda = 360; lambda <= 830; lambda += 1.5f)
                {
                    EXPECT_TRUE(spec.Evaluate(lambda) >= 0);
                    EXPECT_TRUE(spec.Evaluate(lambda) <= spec.MaxValue());
                }
            }
        }

        [TEST("DrudeLorentz", "ParameterTypes")]
        public static void ParameterTypes()
        {
            List<ParsedParameter> parameters = new List<ParsedParameter>();
            foreach (string type in new string[] { "drudelorentzn", "drudelorentzk" })
            {
                ParsedParameter p = new ParsedParameter(new FileLoc());
                p.type = type;
                p.name = type == "drudelorentzn" ? "eta" : "k";
                foreach (Float f in new Float[] { 1, 9.01f, 0.845f, 0.048f })
                {
                    p.AddFloat(f);
                }
                foreach (Float f in SilverOscillators)
                {
                    p.AddFloat(f);
                }
                parameters.Add(p);
            }
            TextureParameterDictionary d = new TextureParameterDictionary(new ParameterDictionary(parameters, RGBColorSpace.sRGB), new NamedTextures());
            Spectrum eta = d.GetOneSpectrum("eta", null, SpectrumType.Unbounded, new Allocator());
            Spectrum k = d.GetOneSpectrum("k", null, SpectrumType.Unbounded, new Allocator());
            EXPECT_TRUE(eta is DrudeLorentzSpectrum);
            EXPECT_NEAR(0.13423116952977726, eta.Evaluate(550), 2e-5);
            EXPECT_NEAR(3.172251363192936, k.Evaluate(550), 2e-5);
        }
    }
}
