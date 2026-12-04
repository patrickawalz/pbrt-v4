// spectrum_test.cpp

using System;
using testing;

namespace pbrt
{
    public static unsafe class SpectrumTests
    {
        [TEST("Spectrum", "Blackbody")]
        public static void Spectrum_Blackbody()
        {
            // Relative error.
            Func<Float, Float, Float> err = (Float val, Float refv) => std.abs(val - refv) / refv;

            // Planck's law.
            // A few values via
            // http://www.spectralcalc.com/blackbody_calculator/blackbody.php
            // lambda, T, expected radiance
            Float[][] v = {
                new Float[] { 483, 6000, 3.1849e13f },
                new Float[] { 600, 6000, 2.86772e13f },
                new Float[] { 500, 3700, 1.59845e12f },
                new Float[] { 600, 4500, 7.46497e12f },
            };
            int n = v.Length;
            for (int i = 0; i < n; ++i)
            {
                Float lambda = v[i][0], T = v[i][1], LeExpected = v[i][2];
                EXPECT_LT(err(Blackbody(lambda, T), LeExpected), .001);
            }

            // Use Wien's displacement law to compute maximum wavelength for a few
            // temperatures, then confirm that the value returned by Blackbody() is
            // consistent with this.
            foreach (Float T in new Float[] { 2700, 3000, 4500, 5600, 6000 })
            {
                Float lambdaMax = (Float)(2.8977721e-3 / T * 1e9);
                Float[] lambda = { (Float)(.99 * lambdaMax), lambdaMax, (Float)(1.01 * lambdaMax) };
                EXPECT_LT(Blackbody(lambda[0], T), Blackbody(lambda[1], T));
                EXPECT_GT(Blackbody(lambda[1], T), Blackbody(lambda[2], T));
            }
        }

        [TEST("Spectrum", "XYZ")]
        public static void Spectrum_XYZ()
        {
            {
                // Make sure the integral of all matching function sample values is
                // basically one in x, y, and z.
                Float xx = 0, yy = 0, zz = 0;
                for (Float lambda = 360; lambda < 831; ++lambda)
                {
                    xx += Spectra.X().Evaluate(lambda);
                    yy += Spectra.Y().Evaluate(lambda);
                    zz += Spectra.Z().Evaluate(lambda);
                }
                const Float CIE_Y_integral = 106.856895f;
                xx /= CIE_Y_integral;
                yy /= CIE_Y_integral;
                zz /= CIE_Y_integral;
                EXPECT_LT(std.abs(1 - xx), .005, xx.ToString());
                EXPECT_LT(std.abs(1 - yy), .005, yy.ToString());
                EXPECT_LT(std.abs(1 - zz), .005, zz.ToString());
            }
            {
                // Make sure the xyz of a constant spectrum are basically one.
                Float[] xyzSum = new Float[3];
                int n = 100;
                foreach (Float u in new Stratified1D(n))
                {
                    SampledWavelengths lambda = SampledWavelengths.SampleUniform(u, 360, 830);
                    XYZ xyz = new SampledSpectrum(1f).ToXYZ(lambda);
                    for (int c = 0; c < 3; ++c)
                        xyzSum[c] += xyz[c];
                }
                for (int c = 0; c < 3; ++c)
                    xyzSum[c] /= n;

                EXPECT_LT(std.abs(1 - xyzSum[0]), .035, xyzSum[0].ToString());
                EXPECT_LT(std.abs(1 - xyzSum[1]), .035, xyzSum[1].ToString());
                EXPECT_LT(std.abs(1 - xyzSum[2]), .035, xyzSum[2].ToString());
            }
        }

        [TEST("Spectrum", "MaxValue")]
        public static void Spectrum_MaxValue()
        {
            EXPECT_EQ(2.5, new ConstantSpectrum(2.5f).MaxValue());

            EXPECT_EQ((Float)10.1,
                      new PiecewiseLinearSpectrum(
                          new Float[] { 300, 380, 510, 662, 700 },
                          new Float[] { 1.5f, 2.6f, 10.1f, 5.3f, 7.7f })
                          .MaxValue());

            EXPECT_GT(new BlackbodySpectrum(5000).MaxValue(), .9999);
            EXPECT_LT(new BlackbodySpectrum(5000).MaxValue(), 1.0001);

            BlackbodySpectrum bb = new BlackbodySpectrum(5000);
            EXPECT_GT(new DenselySampledSpectrum(bb).MaxValue(), .9999);
            EXPECT_LT(new DenselySampledSpectrum(bb).MaxValue(), 1.0001);

            RNG rng = new RNG();
            for (int i = 0; i < 20; ++i)
            {
                Float b = rng.Uniform<Float>(), g = rng.Uniform<Float>(), r = rng.Uniform<Float>();
                RGB rgb = new RGB(r, g, b);
                RGBAlbedoSpectrum sr = new RGBAlbedoSpectrum(RGBColorSpace.sRGB, rgb);
                Float m = sr.MaxValue() * 1.00001f;
                for (Float lambda = 360; lambda < 830; lambda += .92f)
                    EXPECT_LE(sr.Evaluate(lambda), m);

                RGBUnboundedSpectrum su = new RGBUnboundedSpectrum(RGBColorSpace.sRGB, 10f * rgb);
                m = su.MaxValue() * 1.00001f;
                for (Float lambda = 360; lambda < 830; lambda += .92f)
                    EXPECT_LE(su.Evaluate(lambda), m);

                RGBIlluminantSpectrum si = new RGBIlluminantSpectrum(RGBColorSpace.sRGB, rgb);
                m = si.MaxValue() * 1.00001f;
                for (Float lambda = 360; lambda < 830; lambda += .92f)
                    EXPECT_LE(si.Evaluate(lambda), m);
            }
        }

        [TEST("Spectrum", "SamplingPdfY")]
        public static void Spectrum_SamplingPdfY()
        {
            // Make sure we can integrate the y matching curve correctly
            Float ysum = 0;
            int n = 1000;
            foreach (Float u in new Stratified1D(n))
            {
                Float lambda = SampleVisibleWavelengths(u);
                Float pdf = VisibleWavelengthsPDF(lambda);
                if (pdf > 0)
                    ysum += Spectra.Y().Evaluate(lambda) / pdf;
            }
            Float yint = ysum / n;

            EXPECT_LT(std.abs((yint - CIE_Y_integral) / CIE_Y_integral), 1e-3,
                      yint + " vs. " + CIE_Y_integral);
        }

        [TEST("Spectrum", "SamplingPdfXYZ")]
        public static void Spectrum_SamplingPdfXYZ()
        {
            // Make sure we can integrate the sum of the x+y+z matching curves correctly
            Float impSum = 0, unifSum = 0;
            int n = 10000;
            foreach (Float u in new Stratified1D(n))
            {
                {
                    // Uniform
                    Float lambdaU = Lerp(u, Lambda_min, Lambda_max);
                    Float pdfU = 1f / (Lambda_max - Lambda_min);
                    unifSum +=
                        (Spectra.X().Evaluate(lambdaU) + Spectra.Y().Evaluate(lambdaU) + Spectra.Z().Evaluate(lambdaU)) /
                        pdfU;
                }

                Float lambda = SampleVisibleWavelengths(u);
                Float pdf = VisibleWavelengthsPDF(lambda);
                if (pdf > 0)
                    impSum +=
                        (Spectra.X().Evaluate(lambda) + Spectra.Y().Evaluate(lambda) + Spectra.Z().Evaluate(lambda)) /
                        pdf;
            }
            Float impInt = impSum / n, unifInt = unifSum / n;

            EXPECT_LT(std.abs((impInt - unifInt) / unifInt), 1e-3,
                      impInt + " vs. " + unifInt);
        }
    
        private sealed class SineSpectrum : Spectrum
        {
            public override Float Evaluate(Float lambda) { return (Float)(1.5 + Math.Sin(lambda * 0.05)); }
            public override Float MaxValue() { return 2.5f; }
            public override SampledSpectrum Sample(SampledWavelengths lambda) { return new SampledSpectrum(0); }
            public override string ToString() { return "sine"; }
        }

        private static double Reference(Spectrum spec, double a, double b)
        {
            int n = 200000;
            double sum = 0;
            for (int i = 0; i < n; ++i)
            {
                sum += spec.Evaluate((Float)(a + (i + 0.5) * (b - a) / n));
            }
            return sum * (b - a) / n;
        }

        private static void CheckRanges(Spectrum spec, double tolerance, double low, double high)
        {
            Random random = new Random(11);
            for (int k = 0; k < 40; ++k)
            {
                double a = low + random.NextDouble() * (high - low);
                double b = a + random.NextDouble() * (high - a);
                double expected = Reference(spec, a, b);
                EXPECT_NEAR(expected, spec.Integral((Float)a, (Float)b), tolerance * Math.Max(1, Math.Abs(expected)));
                if (b - a > 1e-3)
                {
                    EXPECT_NEAR(expected / (b - a), spec.Average((Float)a, (Float)b), tolerance);
                }
            }
        }

        [TEST("SpectrumIntegral", "DefaultNumericPath")]
        public static void DefaultNumericPath()
        {
            CheckRanges(new SineSpectrum(), 1e-4, 360, 830);
            EXPECT_EQ(0.0, new SineSpectrum().Integral(500, 500));
            EXPECT_EQ(0.0, new SineSpectrum().Integral(600, 500));
            // As Mitsuba's average: an empty or reversed range is 0
            EXPECT_EQ(0.0f, new SineSpectrum().Average(500, 500));
            EXPECT_EQ(0.0f, new SineSpectrum().Average(600, 500));
        }

        [TEST("SpectrumIntegral", "ClosedFormsMatchNumericReference")]
        public static void ClosedFormsMatchNumericReference()
        {
            CheckRanges(new ConstantSpectrum(0.7f), 1e-4, 360, 830);

            Float[] l = { 400, 430, 480, 560, 570, 700 };
            Float[] v = { 0.1f, 0.8f, 0.3f, 0.9f, 0.2f, 0.5f };
            // Beyond the samples the linear spectrum is zero: ranges that stick out of them are included
            CheckRanges(new PiecewiseLinearSpectrum(l, v), 1e-3, 380, 720);
            CheckRanges(new PiecewiseCubicSpectrum(l, v, false), 1e-3, 380, 720);
            CheckRanges(new PiecewiseCubicSpectrum(l, v, true), 1e-3, 380, 720);
            Float[] r = { 0.2f, 0.5f, 0.4f, 0.9f, 0.6f, 0.3f, 0.7f, 0.1f };
            CheckRanges(new RegularCubicSpectrum(400, 20, r, false), 1e-3, 380, 580);
            CheckRanges(new RegularCubicSpectrum(400, 20, r, true), 1e-3, 380, 580);

            CheckRanges(new GaussianSpectrum(550, 40, 0.8f, 0.1f), 1e-4, 360, 830);
            CheckRanges(new EdgeSpectrum(580, 15, 0.1f, 0.9f), 1e-4, 360, 830);
            CheckRanges(new CauchySpectrum(1.5f, 0.004f, 0.0001f), 1e-4, 360, 830);
            // LuxCore's default frequency, and a curve that oscillates faster than the 5 nm panels of a fixed rule would resolve
            CheckRanges(new FrequencySpectrum(0.03f, 0.5f, 1), 1e-4, 360, 830);
            CheckRanges(new FrequencySpectrum(0.4f, 1.3f, 0.8f), 1e-3, 360, 830);
            CheckRanges(new FrequencySpectrum(0, 0.7f, 0.9f), 1e-4, 360, 830);
        }

        [TEST("SpectrumIntegral", "DenselySampledIsAStepFunction")]
        public static void DenselySampledIsAStepFunction()
        {
            DenselySampledSpectrum dense = new DenselySampledSpectrum(new PiecewiseLinearSpectrum(
                new Float[] { 360, 600, 830 }, new Float[] { 0.2f, 0.9f, 0.4f }));
            CheckRanges(dense, 1e-3, 355, 835);
        }

        [TEST("SpectrumIntegral", "RegularEqualsIrregularCubic")]
        public static void RegularEqualsIrregularCubic()
        {
            Float[] l = new Float[8];
            Float[] r = { 0.2f, 0.5f, 0.4f, 0.9f, 0.6f, 0.3f, 0.7f, 0.1f };
            for (int i = 0; i < 8; ++i)
            {
                l[i] = 400 + 20 * i;
            }
            PiecewiseCubicSpectrum irregular = new PiecewiseCubicSpectrum(l, r, true);
            RegularCubicSpectrum regular = new RegularCubicSpectrum(400, 20, r, true);
            EXPECT_NEAR(irregular.Integral(390, 570), regular.Integral(390, 570), 1e-4);
            EXPECT_NEAR(irregular.Integral(420, 430), regular.Integral(420, 430), 1e-4);
        }

        [TEST("SpectrumIntegral", "BlackbodyClosedForm")]
        public static void BlackbodyClosedForm()
        {
            foreach (Float temperature in new Float[] { 2000, 2856, 5500, 6504, 10000 })
            {
                BlackbodySpectrum bb = new BlackbodySpectrum(temperature);
                double visible = bb.Integral(360, 830);
                double expected = Reference(bb, 360, 830);
                EXPECT_NEAR(1.0, visible / expected, 1e-3);
                // Evaluate uses the single precision FastExp, which is good to a few 1e-4, the closed form is of the exact Planck law
                CheckRanges(bb, 1e-3, 300, 2000);
            }
            // Stefan-Boltzmann: the radiance integrates to sigma T^4 / pi, and the spectrum is normalised to its peak
            double T = 5000;
            double h = 6.62606957e-34, kb = 1.3806488e-23, c = 299792458, sigma = 5.670373e-8;
            double lambdaPeak = 2.8977721e-3 / T;
            double peak = 2 * h * c * c / Math.Pow(lambdaPeak, 5) / (Math.Exp(h * c / (lambdaPeak * kb * T)) - 1);
            double expectedTotal = sigma * Math.Pow(T, 4) / Math.PI / peak * 1e9;
            EXPECT_NEAR(1.0, new BlackbodySpectrum((Float)T).Integral(1, 1e7f) / expectedTotal, 2e-3);
        }
    }
}
