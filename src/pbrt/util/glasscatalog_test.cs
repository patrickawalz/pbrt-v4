// (not in pbrt-v4) glasscatalog_test.cs

using System;
using testing;

namespace pbrt
{
    public static unsafe class GlassCatalogTests
    {
        // N-BK7 Schott coefficients
        private static readonly Float[] SchottBK7 = new Float[] { 2.2718929f, -1.0108077e-2f, 1.0592509e-2f, 2.0816965e-4f, -7.6472538e-6f, 4.9240991e-7f };
        // Least-squares fits of the BK7 Sellmeier index over 380-780 nm (maximum errors 1e-6 and 2e-5)
        private static readonly Float[] HerzbergerBK7 = new Float[] { 1.50826796f, 0.00339112819f, -3.83426797e-5f, -0.00625196566f, 0.00389648223f, -0.00201010988f };

        private static SellmeierSpectrum BK7Sellmeier()
        {
            return new SellmeierSpectrum(1.03961212f, 0.231792344f, 1.01046945f, 0.00600069867f, 0.0200179144f, 103.560653f);
        }

        [TEST("GlassCatalog", "SchottBK7HasTheCatalogIndexAtTheDLine")]
        public static void SchottBK7HasTheCatalogIndexAtTheDLine()
        {
            SchottSpectrum spectrum = new SchottSpectrum(SchottBK7);
            EXPECT_NEAR(1.5168, spectrum.Evaluate(587.56f), 2e-4);
            EXPECT_TRUE(spectrum.Evaluate(450f) > spectrum.Evaluate(650f));
        }

        [TEST("GlassCatalog", "SchottAgreesWithSellmeier")]
        public static void SchottAgreesWithSellmeier()
        {
            SchottSpectrum schott = new SchottSpectrum(SchottBK7);
            SellmeierSpectrum sellmeier = BK7Sellmeier();
            for (Float lambda = 400; lambda <= 700; lambda += 25)
            {
                EXPECT_NEAR(sellmeier.Evaluate(lambda), schott.Evaluate(lambda), 2e-4);
            }
        }

        [TEST("GlassCatalog", "HerzbergerAndConradyFitTheSameGlass")]
        public static void HerzbergerAndConradyFitTheSameGlass()
        {
            HerzbergerSpectrum herzberger = new HerzbergerSpectrum(HerzbergerBK7);
            ConradySpectrum conrady = new ConradySpectrum(1.49733059f, 0.0102224008f, 0.000322163f);
            SellmeierSpectrum sellmeier = BK7Sellmeier();
            for (Float lambda = 400; lambda <= 700; lambda += 25)
            {
                EXPECT_NEAR(sellmeier.Evaluate(lambda), herzberger.Evaluate(lambda), 1e-4);
                EXPECT_NEAR(sellmeier.Evaluate(lambda), conrady.Evaluate(lambda), 1e-3);
            }
        }

        [TEST("GlassCatalog", "ClosedFormIntegralsMatchQuadrature")]
        public static void ClosedFormIntegralsMatchQuadrature()
        {
            Spectrum[] spectra = new Spectrum[] { new HerzbergerSpectrum(HerzbergerBK7), new ConradySpectrum(1.49733059f, 0.0102224008f, 0.000322163f) };
            foreach (Spectrum spectrum in spectra)
            {
                double closed = spectrum.Integral(400, 700);
                double reference = 0;
                int steps = 30000;
                for (int i = 0; i < steps; ++i)
                {
                    reference += spectrum.Evaluate(400 + (i + 0.5f) * 300f / steps) * 300.0 / steps;
                }
                EXPECT_NEAR(reference, closed, reference * 1e-5);
            }
        }

        [TEST("GlassCatalog", "MaxValueAndParameterTypes")]
        public static void MaxValueAndParameterTypes()
        {
            SchottSpectrum schott = new SchottSpectrum(SchottBK7);
            EXPECT_TRUE(schott.MaxValue() >= schott.Evaluate(pbrt.Lambda_min));
            EXPECT_TRUE(ParametricSpectra.IsType("schott"));
            EXPECT_TRUE(ParametricSpectra.IsType("herzberger"));
            EXPECT_TRUE(ParametricSpectra.IsType("conrady"));
        }
    }
}
