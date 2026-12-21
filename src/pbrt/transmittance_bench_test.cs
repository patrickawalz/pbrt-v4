// (not in pbrt-v4) transmittance_bench_test.cs
//
// Which tracker and transmittance estimator suit which medium: the variance and the cost of a shadow-ray estimate of the transmittance, for each pair and
// each medium, against the transmittance of the quadrature of the optical depth. The efficiency is 1 / (variance * time per estimate), the figure that decides
// the noise at equal time, relative to ratio tracking with the majorant tracker in the same medium. The estimates that are off the quadrature by more than
// four standard errors and by more than 2 per mille in some wavelength are marked biased. It runs only when PBRT_TRANSMITTANCE_BENCH is set (it takes minutes).

using System;
using System.Collections.Generic;
using System.Diagnostics;
using testing;

namespace pbrt
{
    public static unsafe class TransmittanceBenchTests
    {
        private static Float Field(Float x, Float y, Float z)
        {
            Float smooth = 0.5f + 0.5f * (Float)(Math.Sin(3.1 * x + 0.7) * Math.Sin(2.3 * y + 1.1) * Math.Cos(2.7 * z));
            Float peak = (Float)Math.Exp(-((x - .2) * (x - .2) + (y + .1) * (y + .1) + (z - .1) * (z - .1)) / .06);
            return 0.1f + 0.5f * smooth + 0.9f * peak;
        }

        private static Float[] FieldGrid(int n)
        {
            Float[] density = new Float[n * n * n];
            for (int z = 0; z < n; ++z)
            {
                for (int y = 0; y < n; ++y)
                {
                    for (int x = 0; x < n; ++x)
                    {
                        density[(z * n + y) * n + x] = Field(-1 + 2 * (x + .5f) / n, -1 + 2 * (y + .5f) / n, -1 + 2 * (z + .5f) / n);
                    }
                }
            }
            return density;
        }

        private class FieldTexture : FloatTexture
        {
            public override string ToString() { return "[ FieldTexture ]"; }
            public override Float MinValue() { return 0; }
            public override Float MaxValue() { return 1.6f; }
            public override Float Evaluate(TextureEvalContext ctx) { return Field(ctx.p.x, ctx.p.y, ctx.p.z); }
        }

        // Eight octaves of a rough field, in the range 0 to 1 (the noise textures of the scenes are of this kind: the density changes at every scale)
        private class RoughTexture : FloatTexture
        {
            public override string ToString() { return "[ RoughTexture ]"; }
            public override Float MinValue() { return 0; }
            public override Float MaxValue() { return 1; }
            public override Float Evaluate(TextureEvalContext ctx)
            {
                double sum = 0, amplitudes = 0, amplitude = 1, frequency = 1.7;
                for (int octave = 0; octave < 8; ++octave)
                {
                    double s = Math.Sin(frequency * ctx.p.x + octave) * Math.Sin(frequency * ctx.p.y + 1.3 * octave) * Math.Cos(frequency * ctx.p.z + 0.7 * octave);
                    sum += amplitude * 0.5 * (1 + s);
                    amplitudes += amplitude;
                    amplitude *= 0.7;
                    frequency *= 2;
                }
                return (Float)(sum / amplitudes);
            }
        }

        private static Medium Make(string kind, Float scale)
        {
            Allocator alloc = new Allocator();
            Bounds3f bounds = new Bounds3f(new Point3f(-1, -1, -1), new Point3f(1, 1, 1));
            RGBColorSpace space = RGBColorSpace.sRGB;
            Spectrum zero = new ConstantSpectrum(0f);
            switch (kind)
            {
            case "homogeneous grey":
                return new HomogeneousMedium(new ConstantSpectrum(0.5f), new ConstantSpectrum(0.5f), scale, zero, 0f, 0f, null);
            case "homogeneous chromatic":
                return new HomogeneousMedium(new RGBUnboundedSpectrum(space, new RGB(0.2f, 0.5f, 1.0f)), new RGBUnboundedSpectrum(space, new RGB(0.6f, 0.3f, 0.2f)),
                                             scale, zero, 0f, 0f, null);
            case "grid grey":
            {
                Float[] density = FieldGrid(16);
                return new GridMedium(bounds, new Transform(), new ConstantSpectrum(0.5f), new ConstantSpectrum(0.5f), scale, 0f,
                                      new SampledGrid<Float>(density, 16, 16, 16, alloc), default, 1, 0, zero, new SampledGrid<Float>(new Float[16 * 16 * 16], 16, 16, 16, alloc), alloc);
            }
            case "grid chromatic":
            {
                Float[] density = FieldGrid(16);
                return new GridMedium(bounds, new Transform(), new RGBUnboundedSpectrum(space, new RGB(0.2f, 0.5f, 1.0f)), new RGBUnboundedSpectrum(space, new RGB(0.6f, 0.3f, 0.2f)),
                                      scale, 0f, new SampledGrid<Float>(density, 16, 16, 16, alloc), default, 1, 0, zero,
                                      new SampledGrid<Float>(new Float[16 * 16 * 16], 16, 16, 16, alloc), alloc);
            }
            case "texture grey":
                return new TextureMedium(bounds, new Transform(), new ConstantSpectrum(0.5f), new ConstantSpectrum(0.5f), scale, 0f, new FieldTexture(), 1.0f, 1.0f, 8, 4, 0, 0.5f, null, 1.0f, null);
            case "texture chromatic":
                return new TextureMedium(bounds, new Transform(), new RGBUnboundedSpectrum(space, new RGB(0.2f, 0.5f, 1.0f)), new RGBUnboundedSpectrum(space, new RGB(0.6f, 0.3f, 0.2f)),
                                         scale, 0f, new FieldTexture(), 1.0f, 1.0f, 8, 4, 0, 0.5f, null, 1.0f, null);
            case "texture rough grey":
                return new TextureMedium(bounds, new Transform(), new ConstantSpectrum(0.5f), new ConstantSpectrum(0.5f), scale, 0f, new RoughTexture(), 1.0f, 1.0f, 8, 4, 0, 0.5f, null, 1.0f, null);
            case "texture rough chromatic":
                return new TextureMedium(bounds, new Transform(), new RGBUnboundedSpectrum(space, new RGB(0.2f, 0.5f, 1.0f)), new RGBUnboundedSpectrum(space, new RGB(0.6f, 0.3f, 0.2f)),
                                         scale, 0f, new RoughTexture(), 1.0f, 1.0f, 8, 4, 0, 0.5f, null, 1.0f, null);
            case "rgb grid":
            {
                Float[] density = FieldGrid(16);
                RGBUnboundedVoxel[] absorption = new RGBUnboundedVoxel[density.Length], scattering = new RGBUnboundedVoxel[density.Length];
                for (int i = 0; i < density.Length; ++i)
                {
                    Float d = density[i];
                    absorption[i] = RGBUnboundedVoxel.FromRGB(space, new RGB(0.2f * d, 0.5f * d, 1.0f * d));
                    scattering[i] = RGBUnboundedVoxel.FromRGB(space, new RGB(0.6f * d, 0.3f * d, 0.2f * d));
                }
                return new RGBGridMedium(bounds, new Transform(), 0,
                                         new pstd.optional<SampledGrid<RGBUnboundedVoxel>>(new SampledGrid<RGBUnboundedVoxel>(absorption, 16, 16, 16, alloc)),
                                         new pstd.optional<SampledGrid<RGBUnboundedVoxel>>(new SampledGrid<RGBUnboundedVoxel>(scattering, 16, 16, 16, alloc)),
                                         scale, default, 1, space.illuminant, alloc);
            }
            }
            return null;
        }

        private static string[] Kinds = { "homogeneous grey", "homogeneous chromatic", "grid grey", "grid chromatic", "rgb grid", "texture grey", "texture chromatic", "texture rough grey", "texture rough chromatic" };

        private class Row
        {
            public string medium, tracker, estimator;
            public double tau, seconds, variance, worstZ, relative;
            public double efficiency;
        }

        [TEST("TransmittanceBench", "TrackerEstimatorGrid")]
        public static void TransmittanceBench_TrackerEstimatorGrid()
        {
            if (Environment.GetEnvironmentVariable("PBRT_TRANSMITTANCE_BENCH") == null)
            {
                return;
            }
            string[] estimatorNames = { "ratio", "tracklength", "residual", "residuallocal", "residualtracking", "pseriescumulative", "pseriescmf", "nextflight",
                                        "nextflightratio", "unidirectional", "bidirectional", "raymarching", "analytic", "closedform" };
            SampledWavelengths lambda = SampledWavelengths.SampleVisible(0.35f);
            Ray ray = new Ray(new Point3f(-2, 0.1f, 0.05f), new Vector3f(1, 0.02f, 0.01f));
            Float tMax = 4;
            foreach (Float tau in new Float[] { 1, 4 })
            {
                foreach (string kind in Kinds)
                {
                    // The part of the ray that the medium fills (the bounds of a bounded one: its lookups outside are not zero, but the walks never go there)
                    Float t0 = 0, t1 = tMax;
                    if (!kind.StartsWith("homogeneous"))
                    {
                        t0 = (-1 - ray.o.x) / ray.d.x;
                        t1 = (1 - ray.o.x) / ray.d.x;
                        for (int axis = 1; axis < 3; ++axis)
                        {
                            Float o = axis == 1 ? ray.o.y : ray.o.z, d = axis == 1 ? ray.d.y : ray.d.z;
                            Float a = (-1 - o) / d, b = (1 - o) / d;
                            t0 = Math.Max(t0, Math.Min(a, b));
                            t1 = Math.Min(t1, Math.Max(a, b));
                        }
                    }
                    // The scale that gives the optical depth tau (the mean over the wavelengths)
                    Medium unit = Make(kind, 1);
                    int n = 20000;
                    double depthUnit = 0;
                    for (int i = 0; i < n; ++i)
                    {
                        MediumProperties mp = unit.SamplePoint(ray.Apply(t0 + (i + .5f) / n * (t1 - t0)), ray.d, lambda, 0);
                        for (int c = 0; c < NSpectrumSamples; ++c)
                        {
                            depthUnit += (mp.sigma_a[c] + mp.sigma_s[c]) / NSpectrumSamples;
                        }
                    }
                    depthUnit *= (t1 - t0) / n * Length(ray.d);
                    Medium medium = Make(kind, (Float)(tau / depthUnit));
                    SampledSpectrum reference = new SampledSpectrum(0f);
                    {
                        double[] depth = new double[NSpectrumSamples];
                        for (int i = 0; i < n; ++i)
                        {
                            MediumProperties mp = medium.SamplePoint(ray.Apply(t0 + (i + .5f) / n * (t1 - t0)), ray.d, lambda, 0);
                            for (int c = 0; c < NSpectrumSamples; ++c)
                            {
                                depth[c] += mp.sigma_a[c] + mp.sigma_s[c];
                            }
                        }
                        for (int c = 0; c < NSpectrumSamples; ++c)
                        {
                            reference[c] = (Float)Math.Exp(-depth[c] * (t1 - t0) / n * Length(ray.d));
                        }
                    }
                    List<Row> rows = new List<Row>();
                    foreach (string trackerName in new string[] { "majorant", "global" })
                    {
                        VolumeTracker tracker = trackerName == "majorant" ? new MajorantTracker() : new GlobalMajorantTracker();
                        foreach (string name in estimatorNames)
                        {
                            TransmittanceEstimator estimator = VolumeIntegrator.Transmittance(name);
                            RNG rng = new RNG(7);
                            for (int i = 0; i < 3000; ++i)
                            {
                                TextureMediumTests.ShadowEstimate(tracker, estimator, medium, ray, tMax, lambda, ref rng);
                            }
                            int count = 20000;
                            double[] sum = new double[NSpectrumSamples], sum2 = new double[NSpectrumSamples];
                            Stopwatch watch = Stopwatch.StartNew();
                            for (int i = 0; i < count; ++i)
                            {
                                SampledSpectrum T = TextureMediumTests.ShadowEstimate(tracker, estimator, medium, ray, tMax, lambda, ref rng);
                                for (int c = 0; c < NSpectrumSamples; ++c)
                                {
                                    sum[c] += T[c];
                                    sum2[c] += (double)T[c] * T[c];
                                }
                            }
                            watch.Stop();
                            Row row = new Row();
                            row.medium = kind;
                            row.tracker = trackerName;
                            row.estimator = name;
                            row.tau = tau;
                            row.seconds = watch.Elapsed.TotalSeconds / count;
                            double variance = 0, worst = 0, relative = 0;
                            for (int c = 0; c < NSpectrumSamples; ++c)
                            {
                                double mean = sum[c] / count;
                                double v = Math.Max(sum2[c] / count - mean * mean, 1e-12);
                                variance += v / NSpectrumSamples;
                                worst = Math.Max(worst, Math.Abs(mean - reference[c]) / Math.Sqrt(v / count));
                                relative = Math.Max(relative, Math.Abs(mean - reference[c]) / reference[c]);
                            }
                            row.variance = variance;
                            row.worstZ = worst;
                            row.relative = relative;
                            rows.Add(row);
                        }
                    }
                    double baseline = 0;
                    foreach (Row row in rows)
                    {
                        if (row.tracker == "majorant" && row.estimator == "ratio")
                        {
                            baseline = 1 / (row.variance * row.seconds);
                        }
                    }
                    foreach (Row row in rows)
                    {
                        row.efficiency = 1 / (row.variance * row.seconds) / baseline;
                    }
                    rows.Sort((Row a, Row b) => b.efficiency.CompareTo(a.efficiency));
                    foreach (Row row in rows)
                    {
                        Console.WriteLine("BENCH tau=" + tau + " | " + row.medium + " | " + row.tracker + " | " + row.estimator + " | eff " + row.efficiency.ToString("F2") +
                                          " | var " + row.variance.ToString("G3") + " | us " + (row.seconds * 1e6).ToString("F1") + " | z " + row.worstZ.ToString("F1") + " | rel " + row.relative.ToString("G2") +
                                          (row.worstZ > 4 && row.relative > 2e-3 ? " BIASED" : ""));
                    }
                }
            }
        }
    }
}
