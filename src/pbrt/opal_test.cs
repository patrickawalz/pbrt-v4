// (not in pbrt-v4) Tests of the opal (opal.cs): the wavelength of the Bragg mirror of a domain and its shift with the angle, its saturation,
// the mirror and the energy of the layer of a domain, and the energy of the whole stone with a white body (no light is lost).

using System;
using System.Collections.Generic;
using testing;
using static pbrt.pbrt;

namespace pbrt
{
    public static unsafe class OpalTests
    {
        private static Float NA() { return (Float)Math.Sqrt(0.90 * 1.46 * 1.46 + 0.10 * 1.33 * 1.33); }
        private static Float NB() { return (Float)Math.Sqrt(0.58 * 1.46 * 1.46 + 0.42 * 1.33 * 1.33); }
        private static Float Host() { return (Float)Math.Sqrt(0.74 * 1.46 * 1.46 + 0.26 * 1.33 * 1.33); }

        private static ThinFilmStack Film(SampledWavelengths lambda, Float diameter, int cells)
        {
            Float d = 0.8165f * diameter;
            ThinFilmStack film = new ThinFilmStack(lambda, new Float[] { NA(), NB() }, new Float[] { 0.5f * d, 0.5f * d });
            film.repeat = cells;
            return film;
        }

        // The peak of the reflectance in wavelength, at the angle theta of the ray (in the host) to the normal of the planes, against the Bragg
        // condition lambda = 2 sum t_i sqrt(n_i^2 - n_host^2 sin^2 theta)
        [TEST("Opal", "BraggPeakAndItsShift")]
        public static void BraggPeakAndItsShift()
        {
            Float diameter = 240;
            Float d = 0.8165f * diameter;
            foreach (double degrees in new double[] { 0, 25, 45 })
            {
                double s = Math.Sin(degrees * Math.PI / 180), cosine = Math.Cos(degrees * Math.PI / 180), h = Host();
                double expected = 2 * 0.5 * d * (Math.Sqrt(NA() * NA() - h * h * s * s) + Math.Sqrt(NB() * NB() - h * h * s * s));
                double best = 0, bestR = 0;
                for (int k = 0; k < 400; ++k)
                {
                    SampledWavelengths lambda = SampledWavelengths.SampleVisible((k + 0.5f) / 400f);
                    ThinFilmStack film = Film(lambda, diameter, 100);
                    film.Embedded((Float)cosine, Host(), out SampledSpectrum Fs, out SampledSpectrum Fp, out SampledSpectrum _, out SampledSpectrum _, out SampledSpectrum _,
                                  out SampledSpectrum _, out SampledSpectrum _, out SampledSpectrum _);
                    for (int c = 0; c < NSpectrumSamples; ++c)
                    {
                        double r = 0.5 * (Fs[c] + Fp[c]);
                        if (r > bestR)
                        {
                            bestR = r;
                            best = lambda[c];
                        }
                    }
                }
                Console.WriteLine($"opal {degrees} degrees: peak {best:F1} nm (Bragg {expected:F1}) with {bestR:F3}");
                EXPECT_NEAR(expected, best, 0.015 * expected);
                if (degrees == 0)
                {
                    EXPECT_GT(bestR, 0.85);
                }
            }
        }

        private static OpalDomainBxDF Domain(SampledWavelengths lambda, Vector3f axis, Float weight)
        {
            ThinFilmStack[] films = new ThinFilmStack[5];
            for (int k = 0; k < 5; ++k)
            {
                films[k] = Film(lambda, 240 * (1 + 0.03f * (k - 2) * 0.5f), 20);
            }
            return new OpalDomainBxDF(films, Host(), axis, weight);
        }

        [TEST("Opal", "DomainMirrorsAboutThePlanes")]
        public static void DomainMirrorsAboutThePlanes()
        {
            SampledWavelengths lambda = SampledWavelengths.SampleVisible(0.5f);
            Vector3f axis = Normalize(new Vector3f(0.3f, -0.2f, 0.9f));
            OpalDomainBxDF layer = Domain(lambda, axis, 1);
            RNG rng = new RNG(5);
            int reflected = 0;
            for (int i = 0; i < 400; ++i)
            {
                Vector3f wo = Normalize(new Vector3f(rng.Uniform<Float>() - 0.5f, rng.Uniform<Float>() - 0.5f, 0.2f + rng.Uniform<Float>()));
                pstd.optional<BSDFSample> r = layer.Sample_f(wo, 0.0f, new Point2f(0.5f, 0.5f), TransportMode.Radiance, BxDFReflTransFlags.All);
                pstd.optional<BSDFSample> t = layer.Sample_f(wo, 0.9999f, new Point2f(0.5f, 0.5f), TransportMode.Radiance, BxDFReflTransFlags.All);
                EXPECT_TRUE((bool)t);
                EXPECT_NEAR(1, t.value().wi.x / -wo.x + 0 * t.value().wi.y, 1e-4);
                if ((bool)r && r.value().wi.z * wo.z > 0 && (r.value().flags & BxDFFlags.Reflection) != 0)
                {
                    ++reflected;
                    Vector3f wi = r.value().wi;
                    // the half vector is the axis, and the mirror is its own inverse
                    Vector3f h = Normalize(wo + wi);
                    EXPECT_NEAR(1, Math.Abs(Dot(h, axis)), 1e-4);
                    pstd.optional<BSDFSample> back = layer.Sample_f(wi, 0.0f, new Point2f(0.5f, 0.5f), TransportMode.Radiance, BxDFReflTransFlags.All);
                    EXPECT_TRUE((bool)back);
                    EXPECT_NEAR(0, Length(back.value().wi - wo), 1e-4);
                    // energy: reflectance and transmittance of the layer are one
                    SampledSpectrum sum = r.value().f * AbsCosTheta(r.value().wi) / (r.value().pdf > 0 ? 1 : 1);
                    for (int c = 0; c < NSpectrumSamples; ++c)
                    {
                        double R = r.value().f[c] * AbsCosTheta(r.value().wi);
                        double T = t.value().f[c] * AbsCosTheta(t.value().wi);
                        EXPECT_NEAR(1, R + T, 1e-3);
                    }
                }
            }
            EXPECT_GT(reflected, 100);
        }

        // A stone whose body reflects everything and with a domain that does not absorb returns all the light that it gets
        [TEST("Opal", "WhiteStoneLosesNothing")]
        public static void WhiteStoneLosesNothing()
        {
            SampledWavelengths lambda = SampledWavelengths.SampleVisible(0.31f);
            Vector3f axis = Normalize(new Vector3f(0.25f, 0.1f, 0.95f));
            foreach (float cosine in new float[] { 0.95f, 0.6f, 0.3f })
            {
                LayerMedium[] media = new LayerMedium[2];
                for (int i = 0; i < 2; ++i)
                {
                    media[i].thickness = 1;
                    media[i].albedo = new SampledSpectrum(0f);
                    media[i].sigmaA = new SampledSpectrum(0f);
                }
                BxDF[] layers = new BxDF[] { new DielectricBxDF(Host(), new TrowbridgeReitzDistribution(0, 0)), Domain(lambda, axis, 1), new DiffuseBxDF(new SampledSpectrum(1f)) };
                LayerStackBxDF stack = new LayerStackBxDF(layers, media, 200, 1, true);
                Vector3f wo = new Vector3f((Float)Math.Sqrt(1 - cosine * cosine), 0, cosine);
                RNG rng = new RNG(11);
                int count = 200000;
                double[] total = new double[NSpectrumSamples];
                for (int i = 0; i < count; ++i)
                {
                    pstd.optional<BSDFSample> bs = stack.Sample_f(wo, rng.Uniform<Float>(), new Point2f(rng.Uniform<Float>(), rng.Uniform<Float>()), TransportMode.Radiance,
                                                                  BxDFReflTransFlags.All);
                    if (bs && bs.value().pdf > 0)
                    {
                        for (int c = 0; c < NSpectrumSamples; ++c)
                        {
                            total[c] += bs.value().f[c] * AbsCosTheta(bs.value().wi) / bs.value().pdf / count;
                        }
                    }
                }
                for (int c = 0; c < NSpectrumSamples; ++c)
                {
                    Console.WriteLine($"white opal cos {cosine}, {lambda[c]:F0} nm: albedo {total[c]:F4}");
                    EXPECT_NEAR(1, total[c], 0.03);
                }
            }
        }

        [TEST("Opal", "BandWidthByCells")]
        public static void BandWidthByCells()
        {
            foreach (int cells in new int[] { 10, 20, 40, 100 })
            {
                double peak = 0;
                double[] r = new double[1600];
                for (int k = 0; k < 400; ++k)
                {
                    SampledWavelengths lambda = SampledWavelengths.SampleVisible((k + 0.5f) / 400f);
                    ThinFilmStack film = Film(lambda, 240, cells);
                    film.Embedded(1f, Host(), out SampledSpectrum Fs, out SampledSpectrum Fp, out SampledSpectrum _, out SampledSpectrum _, out SampledSpectrum _, out SampledSpectrum _,
                                  out SampledSpectrum _, out SampledSpectrum _);
                    for (int c = 0; c < NSpectrumSamples; ++c)
                    {
                        int bin = (int)((lambda[c] - 360) / 0.25);
                        if (bin >= 0 && bin < 1600) { r[bin] = 0.5 * (Fs[c] + Fp[c]); }
                        peak = Math.Max(peak, 0.5 * (Fs[c] + Fp[c]));
                    }
                }
                double width = 0;
                for (int i = 0; i < 1600; ++i) { if (r[i] > 0.5 * peak) { width += 0.25; } }
                Console.WriteLine($"cells {cells}: peak {peak:F3} width at half {width:F1} nm (sampled)");
            }
        }

        // Five mirrors with the spacings of the polydispersity give a band of 25 nm and more, with the reflectance of the sum of their shares
        [TEST("Opal", "PolydispersityWidensTheBand")]
        public static void PolydispersityWidensTheBand()
        {
            double[] r = new double[1600];
            double peak = 0;
            for (int k = 0; k < 2000; ++k)
            {
                SampledWavelengths lambda = SampledWavelengths.SampleVisible((k + 0.5f) / 2000f);
                OpalDomainBxDF layer = Domain(lambda, new Vector3f(0, 0, 1), 1);
                pstd.optional<BSDFSample> bs = layer.Sample_f(new Vector3f(0, 0, 1), 0f, new Point2f(0.5f, 0.5f), TransportMode.Radiance, BxDFReflTransFlags.All);
                if (!bs)
                {
                    continue;
                }
                for (int c = 0; c < NSpectrumSamples; ++c)
                {
                    int bin = (int)((lambda[c] - 360) / 0.25);
                    double v = bs.value().f[c] * AbsCosTheta(bs.value().wi);
                    if (bin >= 0 && bin < 1600 && (bs.value().flags & BxDFFlags.Reflection) != 0)
                    {
                        r[bin] = Math.Max(r[bin], v);
                        peak = Math.Max(peak, v);
                    }
                }
            }
            double width = 0;
            for (int i = 0; i < 1600; ++i)
            {
                if (r[i] > 0.5 * peak)
                {
                    width += 0.25;
                }
            }
            Console.WriteLine($"opal domain: peak {peak:F3}, width at half maximum {width:F1} nm");
            EXPECT_GT(width, 25);
            EXPECT_GT(peak, 0.3);
        }
    }
}
