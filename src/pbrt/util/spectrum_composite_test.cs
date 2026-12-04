// (not in pbrt-v4) spectrum_composite_test.cs

using System;
using System.Collections.Generic;
using testing;

namespace pbrt
{
    public static unsafe class CompositeSpectrumTests
    {
        private static ParsedParameter Numbers(string type, string name, params Float[] values)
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

        private static ParsedParameter Names(string type, string name, params string[] values)
        {
            ParsedParameter p = new ParsedParameter(new FileLoc());
            p.type = type;
            p.name = name;
            foreach (string v in values)
            {
                p.AddString(v);
            }
            return p;
        }

        private static TextureParameterDictionary Dictionary(params ParsedParameter[] parameters)
        {
            return new TextureParameterDictionary(new ParameterDictionary(new List<ParsedParameter>(parameters), RGBColorSpace.sRGB), new NamedTextures());
        }

        [TEST("CompositeSpectrum", "EvaluateSampleAndBounds")]
        public static void EvaluateSampleAndBounds()
        {
            GaussianSpectrum blue = new GaussianSpectrum(450, 12, 1, 0);
            GaussianSpectrum yellow = new GaussianSpectrum(570, 55, 0.6f, 0.05f);
            SumSpectrum sum = new SumSpectrum(new Spectrum[] { blue, yellow }, new Float[] { 0.7f, 1.5f });
            ScaledSpectrum scaled = new ScaledSpectrum(blue, 2.5f);
            ProductSpectrum product = new ProductSpectrum(blue, yellow);
            LerpSpectrum lerp = new LerpSpectrum(blue, yellow, 0.25f);
            SampledWavelengths lambda = SampledWavelengths.SampleVisible(0.37f);
            for (Float l = 360; l <= 830; l += 2.5f)
            {
                EXPECT_NEAR(0.7f * blue.Evaluate(l) + 1.5f * yellow.Evaluate(l), sum.Evaluate(l), 1e-6);
                EXPECT_NEAR(2.5f * blue.Evaluate(l), scaled.Evaluate(l), 1e-6);
                EXPECT_NEAR(blue.Evaluate(l) * yellow.Evaluate(l), product.Evaluate(l), 1e-7);
                EXPECT_NEAR(0.75f * blue.Evaluate(l) + 0.25f * yellow.Evaluate(l), lerp.Evaluate(l), 1e-6);
                EXPECT_TRUE(sum.Evaluate(l) <= sum.MaxValue() + 1e-6);
                EXPECT_TRUE(scaled.Evaluate(l) <= scaled.MaxValue() + 1e-6);
                EXPECT_TRUE(product.Evaluate(l) <= product.MaxValue() + 1e-6);
                EXPECT_TRUE(lerp.Evaluate(l) <= lerp.MaxValue() + 1e-6);
            }
            // The sampled spectrum is the spectrum at the sampled wavelengths
            SampledSpectrum s = sum.Sample(lambda), p = product.Sample(lambda), c = scaled.Sample(lambda), m = lerp.Sample(lambda);
            for (int i = 0; i < pbrt.NSpectrumSamples; ++i)
            {
                EXPECT_NEAR(sum.Evaluate(lambda[i]), s[i], 1e-5);
                EXPECT_NEAR(product.Evaluate(lambda[i]), p[i], 1e-6);
                EXPECT_NEAR(scaled.Evaluate(lambda[i]), c[i], 1e-5);
                EXPECT_NEAR(lerp.Evaluate(lambda[i]), m[i], 1e-5);
            }
        }

        [TEST("CompositeSpectrum", "IntegralIsTheSumOfTheClosedForms")]
        public static void IntegralIsTheSumOfTheClosedForms()
        {
            GaussianSpectrum blue = new GaussianSpectrum(450, 12, 1, 0);
            EdgeSpectrum edge = new EdgeSpectrum(580, 15, 0.1f, 0.9f);
            SumSpectrum sum = new SumSpectrum(new Spectrum[] { blue, edge }, new Float[] { 0.7f, 1.5f });
            ScaledSpectrum scaled = new ScaledSpectrum(edge, 2.5f);
            LerpSpectrum lerp = new LerpSpectrum(blue, edge, 0.25f);
            EXPECT_NEAR(0.7 * blue.Integral(400, 700) + 1.5 * edge.Integral(400, 700), sum.Integral(400, 700), 1e-5);
            EXPECT_NEAR(2.5 * edge.Integral(400, 700), scaled.Integral(400, 700), 1e-5);
            EXPECT_NEAR(0.75 * blue.Integral(400, 700) + 0.25 * edge.Integral(400, 700), lerp.Integral(400, 700), 1e-5);
            // And the numeric integral of the sum
            double sumNumeric = 0;
            int n = 100000;
            for (int i = 0; i < n; ++i)
            {
                sumNumeric += sum.Evaluate((Float)(400 + (i + 0.5) * 300 / n));
            }
            EXPECT_NEAR(sumNumeric * 300 / n, sum.Integral(400, 700), 1e-3);
            EXPECT_EQ(0.0, sum.Integral(600, 500));
            // The product has no closed form: the adaptive quadrature of the default
            ProductSpectrum product = new ProductSpectrum(blue, edge);
            double productNumeric = 0;
            for (int i = 0; i < n; ++i)
            {
                productNumeric += product.Evaluate((Float)(400 + (i + 0.5) * 100 / n));
            }
            EXPECT_NEAR(productNumeric * 100 / n, product.Integral(400, 500), 1e-4);
        }

        [TEST("CompositeSpectrum", "ParameterTypes")]
        public static void ParameterTypes()
        {
            Allocator alloc = new Allocator();
            TextureParameterDictionary d = Dictionary(Numbers("gaussian", "a", 450, 12, 1), Numbers("gaussian", "b", 570, 55, 0.6f), Numbers("longpass", "c", 580, 15),
                                                      Names("sum", "led", "a", "b"), Numbers("float", "ledweights", 0.7f, 1.5f),
                                                      Names("scaled", "dim", "a"), Numbers("float", "dimscale", 0.5f),
                                                      Names("product", "filtered", "a", "c"),
                                                      Names("lerp", "mix", "a", "b"), Numbers("float", "mixt", 0.25f));
            Spectrum led = d.GetOneSpectrum("led", null, SpectrumType.Illuminant, alloc);
            EXPECT_TRUE(led is SumSpectrum);
            EXPECT_NEAR(0.7 * 1 + 1.5 * 0.6 * Math.Exp(-0.5 * Math.Pow((450 - 570) / 55.0, 2)), led.Evaluate(450), 1e-4);
            Spectrum dim = d.GetOneSpectrum("dim", null, SpectrumType.Illuminant, alloc);
            EXPECT_NEAR(0.5, dim.Evaluate(450), 1e-5);
            Spectrum filtered = d.GetOneSpectrum("filtered", null, SpectrumType.Illuminant, alloc);
            EXPECT_NEAR(1 * 0.0, filtered.Evaluate(450), 0.003);
            Spectrum mix = d.GetOneSpectrum("mix", null, SpectrumType.Illuminant, alloc);
            EXPECT_NEAR(0.75 * 1 + 0.25 * 0.6 * Math.Exp(-0.5 * Math.Pow((450 - 570) / 55.0, 2)), mix.Evaluate(450), 1e-4);
        }
    }
}
