// (not in pbrt-v4) texturemedium_test.cs

using System;
using testing;

namespace pbrt
{
    public static unsafe class TextureMediumTests
    {
        // A smooth texture without an analytic gradient, and the same with one
        private class WaveTexture : FloatTexture
        {
            public override string ToString() { return "[ WaveTexture ]"; }
            public override Float MinValue() { return -.5f; }
            public override Float MaxValue() { return .5f; }
            public override Float Evaluate(TextureEvalContext ctx) { return .5f * (Float)Math.Sin(4 * ctx.p.x - 2 * ctx.p.z); }
        }

        private class WaveTextureWithGradient : WaveTexture
        {
            public override Vector3f Gradient(TextureEvalContext ctx)
            {
                Float c = .5f * (Float)Math.Cos(4 * ctx.p.x - 2 * ctx.p.z);
                return new Vector3f(4 * c, 0, -2 * c);
            }
        }

        static TextureMedium MakeMedium(FloatTexture texture, int majorantRes, int hierarchyDepth = 0)
        {
            Bounds3f box = new Bounds3f(new Point3f(-1, 0, -1), new Point3f(1, 2, 1));
            return new TextureMedium(box, new Transform(), new ConstantSpectrum(0.5f), new ConstantSpectrum(1.5f), 1.0f, 0.3f,
                                     texture, 0.6f, 1.0f, majorantRes, 4, hierarchyDepth, 0.5f, null, 1.0f, null);
        }

        [TEST("TextureMedium", "MajorantsCoverDensity")]
        public static void TextureMedium_MajorantsCoverDensity()
        {
            TextureMapping3D map = new PointTransformMapping(new Transform());
            FloatTexture[] textures = new FloatTexture[] { new FBmTexture(map, 6, .5f), new WaveTexture(),
                                                           new WrinkledTexture(map, 4, .6f) };
            RNG rng = new RNG(5);
            foreach (FloatTexture texture in textures)
            {
                int res = 8;
                TextureMedium medium = MakeMedium(texture, res);
                for (int i = 0; i < 5000; ++i)
                {
                    Point3f u = new Point3f(rng.Uniform<Float>(), rng.Uniform<Float>(), rng.Uniform<Float>());
                    Point3f p = new Point3f(-1 + 2 * u.x, 2 * u.y, -1 + 2 * u.z);
                    int x = std.min((int)(u.x * res), res - 1), y = std.min((int)(u.y * res), res - 1),
                        z = std.min((int)(u.z * res), res - 1);
                    Bounds3f voxel = new Bounds3f(new Point3f((Float)x / res, (Float)y / res, (Float)z / res),
                                                  new Point3f((Float)(x + 1) / res, (Float)(y + 1) / res, (Float)(z + 1) / res));
                    EXPECT_LE(medium.Density(p), medium.MaxDensity(voxel) + 1e-5f);
                }
            }
        }

        [TEST("TextureMedium", "RatioTrackingMatchesQuadrature")]
        public static void TextureMedium_RatioTrackingMatchesQuadrature()
        {
            RatioTrackingMatchesQuadrature(0);
        }

        [TEST("TextureMedium", "HierarchicalRatioTrackingMatchesQuadrature")]
        public static void TextureMedium_HierarchicalRatioTrackingMatchesQuadrature()
        {
            RatioTrackingMatchesQuadrature(2);
        }

        [TEST("TextureMedium", "HierarchicalMajorantsCoverDensity")]
        public static void TextureMedium_HierarchicalMajorantsCoverDensity()
        {
            TextureMapping3D map = new PointTransformMapping(new Transform());
            TextureMedium medium = MakeMedium(new FBmTexture(map, 6, .5f), 4, 2);
            SampledWavelengths lambda = SampledWavelengths.SampleVisible(0.5f);
            RNG rng = new RNG(9);
            int segments = 0;
            for (int i = 0; i < 300; ++i)
            {
                Point3f o = new Point3f(-2, 2 * rng.Uniform<Float>(), -1 + 2 * rng.Uniform<Float>());
                Vector3f d = Normalize(new Vector3f(1, -.3f + .6f * rng.Uniform<Float>(), -.3f + .6f * rng.Uniform<Float>()));
                Ray ray = new Ray(o, d);
                ScratchBuffer buf = new ScratchBuffer();
                RayMajorantIterator iterator = medium.SampleRay(ray, 5, lambda, buf);
                for (pstd.optional<RayMajorantSegment> seg = iterator.Next(); seg; seg = iterator.Next())
                {
                    ++segments;
                    for (int k = 0; k < 8; ++k)
                    {
                        Float t = seg.value().tMin + (k + .5f) / 8 * (seg.value().tMax - seg.value().tMin);
                        MediumProperties mp = medium.SamplePoint(ray.Apply(t), lambda);
                        EXPECT_LE(mp.sigma_a[0] + mp.sigma_s[0], seg.value().sigma_maj[0] * (1 + 1e-4f) + 1e-5f);
                    }
                }
            }
            EXPECT_GT(segments, 300);
        }

        // A narrow peak on a low base: the densities of the lookups are far over a majorant that starts from a few scouting lookups
        private class PeakTexture : FloatTexture
        {
            public override string ToString() { return "[ PeakTexture ]"; }
            public override Float MinValue() { return 0; }
            public override Float MaxValue() { return 12; }
            public override Float Evaluate(TextureEvalContext ctx)
            {
                Float x = ctx.p.x - .13f, y = ctx.p.y - 1.1f, z = ctx.p.z + .07f;
                return 10 * (Float)Math.Exp(-(x * x + y * y + z * z) / .03f);
            }
        }

        // Progressive null-tracking without clamping is unbiased in every pass, even with majorants that are far too small: the
        // signed ratio tracking of a ray through the peak, with the majorants learned from the passes before, has the mean of the
        // quadrature of the optical depth
        [TEST("TextureMedium", "ProgressiveSignedRatioTrackingUnbiased")]
        public static void TextureMedium_ProgressiveSignedRatioTrackingUnbiased()
        {
            ProgressiveRatioTrackingMean(1, 1);
        }

        // (UPNT2) The same with majorants that fall: the majorant of a voxel follows the mean density of the lookups of a pass more than the
        // largest, and falls by half a pass at most; the mean of the passes is still the quadrature
        [TEST("TextureMedium", "ProgressiveShrinkingMajorantsUnbiased")]
        public static void TextureMedium_ProgressiveShrinkingMajorantsUnbiased()
        {
            ProgressiveRatioTrackingMean(0.5f, 0.5f);
        }

        private static void ProgressiveRatioTrackingMean(Float decay, Float fraction)
        {
            TextureMedium.ClearProgressive();
            TextureMedium medium = MakeMedium(new PeakTexture(), 8);
            medium.SetProgressive(0.2f, 2, 1.25f);
            SampledWavelengths lambda = SampledWavelengths.SampleVisible(0.5f);
            Ray ray = new Ray(new Point3f(-2, 1.05f, 0.0f), new Vector3f(1, 0.02f, 0.01f));
            Float tMax = 4;
            int n = 80000;
            double depth = 0;
            for (int i = 0; i < n; ++i)
            {
                MediumProperties mp = medium.SamplePoint(ray.Apply((i + .5f) / n * tMax), lambda);
                depth += mp.sigma_a[0] + mp.sigma_s[0];
            }
            double reference = Math.Exp(-depth * tMax / n * Length(ray.d));
            // (the lookups of the quadrature are not passes: forget what they found)
            TextureMedium fresh = MakeMedium(new PeakTexture(), 8);
            TextureMedium.ClearProgressive();
            fresh.SetProgressive(0.2f, 2, 1.25f, decay, fraction);

            RNG rng = new RNG(17);
            int passes = 60, perPass = 3000;
            double sum = 0, sum2 = 0;
            for (int pass = 0; pass < passes; ++pass)
            {
                double passSum = 0;
                for (int i = 0; i < perPass; ++i)
                {
                    Float T_ray = 1;
                    pbrt.SampleT_maj(ray, fresh, tMax / 1, rng.Uniform<Float>(), ref rng, lambda,
                                     (Point3f p, MediumProperties mp, SampledSpectrum sigma_maj, SampledSpectrum T_maj) =>
                                     {
                                         T_ray *= (sigma_maj[0] - mp.sigma_a[0] - mp.sigma_s[0]) / sigma_maj[0];
                                         return T_ray != 0;
                                     });
                    passSum += T_ray;
                }
                passSum /= perPass;
                sum += passSum;
                sum2 += passSum * passSum;
                TextureMedium.EndProgressivePass();
            }
            double mean = sum / passes, stderr = Math.Sqrt(Math.Max(sum2 / passes - mean * mean, 0) / passes);
            EXPECT_LT(Math.Abs(mean - reference), 4 * stderr + 1e-3);
            EXPECT_LT(reference, 0.6);
            TextureMedium.ClearProgressive();
        }

        // (UPNT3) The medium learns the smallest and the mean density of its voxels (the control of decomposition tracking and of residual
        // ratio tracking, with a signed residual); the means of the passes are still the quadrature of the optical depth. mode 0: the walk of
        // decomposition tracking with ratio weights, mode 1: residual ratio tracking with the mean as the control.
        [TEST("TextureMedium", "ProgressiveLearnedControlUnbiased")]
        public static void TextureMedium_ProgressiveLearnedControlUnbiased()
        {
            ProgressiveLearnedControlMean(0);
            ProgressiveLearnedControlMean(1);
        }

        private static void ProgressiveLearnedControlMean(int mode)
        {
            TextureMedium.ClearProgressive();
            TextureMedium medium = MakeMedium(new PeakTexture(), 8);
            SampledWavelengths lambda = SampledWavelengths.SampleVisible(0.5f);
            Ray ray = new Ray(new Point3f(-2, 1.05f, 0.0f), new Vector3f(1, 0.02f, 0.01f));
            Float tMax = 4;
            int n = 80000;
            double depth = 0;
            for (int i = 0; i < n; ++i)
            {
                MediumProperties mp = medium.SamplePoint(ray.Apply((i + .5f) / n * tMax), lambda);
                depth += mp.sigma_a[0] + mp.sigma_s[0];
            }
            double reference = Math.Exp(-depth * tMax / n * Length(ray.d));
            TextureMedium fresh = MakeMedium(new PeakTexture(), 8);
            TextureMedium.ClearProgressive();
            fresh.SetProgressive(0.2f, 2, 1.25f, 0.5f, 0.5f, true);
            EXPECT_TRUE(fresh.LearnsControl());

            DecompositionTracker tracker = new DecompositionTracker();
            LocalResidualEstimator estimator = new LocalResidualEstimator(false);
            RNG rng = new RNG(29);
            int passes = 60, perPass = 3000;
            double sum = 0, sum2 = 0;
            for (int pass = 0; pass < passes; ++pass)
            {
                double passSum = 0;
                for (int i = 0; i < perPass; ++i)
                {
                    if (mode == 0)
                    {
                        Float T_ray = 1;
                        tracker.SampleT_maj(ray, fresh, tMax / 1, rng.Uniform<Float>(), ref rng, lambda,
                                            (Point3f p, MediumProperties mp, SampledSpectrum sigma_maj, SampledSpectrum T_maj) =>
                                            {
                                                T_ray *= (sigma_maj[0] - mp.sigma_a[0] - mp.sigma_s[0]) / sigma_maj[0];
                                                return T_ray != 0;
                                            });
                        passSum += T_ray;
                    }
                    else
                    {
                        SampledSpectrum T_ray = new SampledSpectrum(1f), r_l = new SampledSpectrum(1f), r_u = new SampledSpectrum(1f);
                        estimator.TryEstimate(ray, fresh, tMax / 1, ref rng, lambda, ref T_ray, ref r_l, ref r_u);
                        passSum += T_ray[0];
                    }
                }
                passSum /= perPass;
                sum += passSum;
                sum2 += passSum * passSum;
                TextureMedium.EndProgressivePass();
            }
            double mean = sum / passes, stderr = Math.Sqrt(Math.Max(sum2 / passes - mean * mean, 0) / passes);
            EXPECT_LT(Math.Abs(mean - reference), 4 * stderr + 1e-3);
            EXPECT_LT(reference, 0.6);
            TextureMedium.ClearProgressive();
        }

        // One shadow-ray estimate of the transmittance with the estimator, as Track() makes it (the closed form, the estimator's own walk, or the walk of the
        // tracker with its steps)
        public static SampledSpectrum ShadowEstimate(VolumeTracker tracker, TransmittanceEstimator estimator, Medium medium, Ray ray, Float tMax, SampledWavelengths lambda, ref RNG rng)
        {
            SampledSpectrum T_ray = new SampledSpectrum(1f), r_l = new SampledSpectrum(1f), r_u = new SampledSpectrum(1f);
            SampledSpectrum T_closed;
            if (estimator.TryClosedForm(ray, medium, tMax, lambda, out T_closed))
            {
                return T_closed;
            }
            if (estimator.TryEstimate(ray, medium, tMax, ref rng, lambda, ref T_ray, ref r_l, ref r_u))
            {
                return T_ray;
            }
            Float firstStep = rng.Uniform<Float>();
            RNG walk = rng;
            SampledSpectrum T_maj = tracker.ForTransmittance().SampleT_maj(ray, medium, tMax, firstStep, ref walk, lambda,
                (Point3f p, MediumProperties mp, SampledSpectrum sigma_maj, SampledSpectrum T_maj_) =>
                {
                    SampledSpectrum sigma_n = MediumEvents.NullCoefficient(mp, sigma_maj, mp.sigma_a, mp.sigma_s);
                    estimator.Step(ref T_ray, ref r_l, ref r_u, T_maj_, sigma_maj, sigma_n, ref walk);
                    return (bool)T_ray;
                });
            rng = walk;
            if (!T_ray)
            {
                return T_ray;
            }
            estimator.Finish(ref T_ray, ref r_l, ref r_u, T_maj);
            return T_ray;
        }

        // Which transmittance estimators are exact for a medium whose majorants are learned and whose density can be above them (and, with learncontrol,
        // below its control): the mean of the passes against the quadrature of the optical depth. Prints a line for each estimator.
        [TEST("TextureMedium", "ProgressiveEstimatorAudit")]
        public static void TextureMedium_ProgressiveEstimatorAudit()
        {
            ProgressiveEstimatorAudit(false);
        }

        // The same for the first pass alone, whose majorants are the scouting ones and far below the density of the peak, and with many more estimates: a
        // bias of an estimator that does not take a density above the majorant is not diluted by the passes that learned it
        [TEST("TextureMedium", "ProgressiveEstimatorAuditFirstPass")]
        public static void TextureMedium_ProgressiveEstimatorAuditFirstPass()
        {
            ProgressiveEstimatorAudit(true);
        }

        private static void ProgressiveEstimatorAudit(bool firstPassOnly)
        {
            string[] names = { "ratio", "tracklength", "residual", "residuallocal", "residualtracking", "pseriescumulative", "pseriescmf",
                               "nextflight", "nextflightratio", "unidirectional", "bidirectional", "raymarching", "analytic", "closedform" };
            foreach (Float offsetY in new Float[] { 1.35f, 1.55f })
            foreach (bool control in new bool[] { false, true })
            {
                foreach (string name in names)
                {
                    TextureMedium.ClearProgressive();
                    TextureMedium reference = MakeMedium(new PeakTexture(), 8);
                    SampledWavelengths lambda = SampledWavelengths.SampleVisible(0.5f);
                    Ray ray = new Ray(new Point3f(-2, offsetY, 0.0f), new Vector3f(1, 0.0f, 0.01f));
                    Float tMax = 4;
                    int n = 80000;
                    double depth = 0;
                    for (int i = 0; i < n; ++i)
                    {
                        MediumProperties mp = reference.SamplePoint(ray.Apply((i + .5f) / n * tMax), lambda);
                        depth += mp.sigma_a[0] + mp.sigma_s[0];
                    }
                    double quadrature = Math.Exp(-depth * tMax / n * Length(ray.d));
                    TextureMedium.ClearProgressive();
                    TextureMedium medium = MakeMedium(new PeakTexture(), 8);
                    if (control)
                    {
                        medium.SetProgressive(0.2f, 2, 1.25f, 0.5f, 0.5f, true);
                    }
                    else
                    {
                        medium.SetProgressive(0.2f, 2, 1.25f);
                    }
                    TransmittanceEstimator estimator = VolumeIntegrator.Transmittance(name);
                    RNG rng = new RNG(31);
                    int passes = firstPassOnly ? 1 : 60, perPass = firstPassOnly ? 480000 : 8000;
                    int perPassUsed = perPass;
                    double sum = 0, sum2 = 0, estimateVariance = 0;
                    for (int pass = 0; pass < passes; ++pass)
                    {
                        double passSum = 0;
                        double estimateSum2 = 0;
                        for (int i = 0; i < perPass; ++i)
                        {
                            double estimate = ShadowEstimate(new MajorantTracker(), estimator, medium, ray, tMax, lambda, ref rng)[0];
                            passSum += estimate;
                            estimateSum2 += estimate * estimate;
                        }
                        passSum /= perPass;
                        estimateVariance = estimateSum2 / perPass - passSum * passSum;
                        sum += passSum;
                        sum2 += passSum * passSum;
                        TextureMedium.EndProgressivePass();
                    }
                    double mean = sum / passes, stderr = firstPassOnly ? Math.Sqrt(Math.Max(estimateVariance, 0) / perPassUsed) : Math.Sqrt(Math.Max(sum2 / passes - mean * mean, 0) / passes);
                    Console.WriteLine((firstPassOnly ? "AUDIT1 y=" : "AUDIT y=") + offsetY + " control=" + control + " " + name + ": mean " + mean.ToString("F5") + " +- " + stderr.ToString("G3") + " quadrature " + quadrature.ToString("F5") +
                                      " z " + ((mean - quadrature) / Math.Max(stderr, 1e-9)).ToString("F2"));
                    if (firstPassOnly)
                    {
                        // The estimators that "progressive" takes are exact (to the quadrature of the test, 0.2 per mille of the transmittance); the two that it refuses are not
                        if (name == "residualtracking" && offsetY < 1.4f || name == "nextflight" && offsetY < 1.4f)
                        {
                            EXPECT_GT(Math.Abs(mean - quadrature), 8 * stderr);
                        }
                        else if (name != "residualtracking" && name != "nextflight")
                        {
                            EXPECT_LT(Math.Abs(mean - quadrature), 4 * stderr + 2e-3 * quadrature);
                        }
                    }
                    TextureMedium.ClearProgressive();
                }
            }
        }

        // (EscalatedWalk) Ratio tracking whose majorant goes up after a collision whose density is above it, with the majorants
        // of a progressive medium that is far below the density of the peak: the mean is still the quadrature
        [TEST("TextureMedium", "ProgressiveEscalatedWalkUnbiased")]
        public static void TextureMedium_ProgressiveEscalatedWalkUnbiased()
        {
            TextureMedium.ClearProgressive();
            TextureMedium medium = MakeMedium(new PeakTexture(), 8);
            SampledWavelengths lambda = SampledWavelengths.SampleVisible(0.5f);
            Ray ray = new Ray(new Point3f(-2, 1.05f, 0.0f), new Vector3f(1, 0.02f, 0.01f));
            Float tMax = 4;
            int n = 80000;
            double depth = 0;
            for (int i = 0; i < n; ++i)
            {
                MediumProperties mp = medium.SamplePoint(ray.Apply((i + .5f) / n * tMax), lambda);
                depth += mp.sigma_a[0] + mp.sigma_s[0];
            }
            double reference = Math.Exp(-depth * tMax / n * Length(ray.d));
            TextureMedium fresh = MakeMedium(new PeakTexture(), 8);
            TextureMedium.ClearProgressive();
            fresh.SetProgressive(0.02f, 0, 1.25f);

            RNG rng = new RNG(31);
            int passes = 60, perPass = 4000;
            double sum = 0, sum2 = 0;
            for (int pass = 0; pass < passes; ++pass)
            {
                double passSum = 0;
                for (int i = 0; i < perPass; ++i)
                {
                    Float T_ray = 1;
                    EscalatedWalk.SampleT_maj(ray, fresh, tMax / 1, rng.Uniform<Float>(), ref rng, lambda, 1.5f,
                                              (Point3f p, MediumProperties mp, SampledSpectrum sigma_maj, SampledSpectrum T_maj) =>
                                              {
                                                  T_ray *= (sigma_maj[0] - mp.sigma_a[0] - mp.sigma_s[0]) / sigma_maj[0];
                                                  return T_ray != 0;
                                              });
                    passSum += T_ray;
                }
                passSum /= perPass;
                sum += passSum;
                sum2 += passSum * passSum;
                TextureMedium.EndProgressivePass();
            }
            double mean = sum / passes, stderr = Math.Sqrt(Math.Max(sum2 / passes - mean * mean, 0) / passes);
            EXPECT_LT(Math.Abs(mean - reference), 4 * stderr + 1e-3);
            EXPECT_LT(reference, 0.6);
            TextureMedium.ClearProgressive();
        }

        // Two progressive media inside one another (a combined medium): the sum keeps the signed null coefficient, so the walk is still unbiased
        [TEST("TextureMedium", "ProgressiveCompositeSignedRatioTrackingUnbiased")]
        public static void TextureMedium_ProgressiveCompositeSignedRatioTrackingUnbiased()
        {
            TextureMedium.ClearProgressive();
            SampledWavelengths lambda = SampledWavelengths.SampleVisible(0.5f);
            Ray ray = new Ray(new Point3f(-2, 1.05f, 0.0f), new Vector3f(1, 0.02f, 0.01f));
            Float tMax = 4;
            TextureMedium quadratureA = MakeMedium(new PeakTexture(), 8);
            TextureMedium quadratureB = MakeMedium(new PeakTexture(), 8);
            CompositeMedium quadrature = new CompositeMedium(new Medium[] { quadratureA, quadratureB }, new int[] { 0, 0 });
            int n = 80000;
            double depth = 0;
            for (int i = 0; i < n; ++i)
            {
                MediumProperties mp = quadrature.SamplePoint(ray.Apply((i + .5f) / n * tMax), lambda);
                depth += mp.sigma_a[0] + mp.sigma_s[0];
            }
            double reference = Math.Exp(-depth * tMax / n * Length(ray.d));
            TextureMedium.ClearProgressive();
            TextureMedium a = MakeMedium(new PeakTexture(), 8);
            TextureMedium b = MakeMedium(new PeakTexture(), 8);
            a.SetProgressive(0.1f, 2, 1.25f);
            b.SetProgressive(0.1f, 2, 1.25f);
            CompositeMedium combined = new CompositeMedium(new Medium[] { a, b }, new int[] { 0, 0 });

            RNG rng = new RNG(23);
            int passes = 60, perPass = 3000;
            double sum = 0, sum2 = 0;
            for (int pass = 0; pass < passes; ++pass)
            {
                double passSum = 0;
                for (int i = 0; i < perPass; ++i)
                {
                    Float T_ray = 1;
                    pbrt.SampleT_maj(ray, combined, tMax / 1, rng.Uniform<Float>(), ref rng, lambda,
                                     (Point3f p, MediumProperties mp, SampledSpectrum sigma_maj, SampledSpectrum T_maj) =>
                                     {
                                         SampledSpectrum sigma_n = MediumEvents.NullCoefficient(mp, sigma_maj, mp.sigma_a, mp.sigma_s);
                                         T_ray *= sigma_n[0] / sigma_maj[0];
                                         return T_ray != 0;
                                     });
                    passSum += T_ray;
                }
                passSum /= perPass;
                sum += passSum;
                sum2 += passSum * passSum;
                TextureMedium.EndProgressivePass();
            }
            double mean = sum / passes, stderr = Math.Sqrt(Math.Max(sum2 / passes - mean * mean, 0) / passes);
            EXPECT_LT(Math.Abs(mean - reference), 4 * stderr + 1e-3);
            EXPECT_LT(reference, 0.5);
            TextureMedium.ClearProgressive();
        }

        private static Vector3f Normalize(Vector3f v) { return pbrt.Normalize(v); }

        private static void RatioTrackingMatchesQuadrature(int hierarchyDepth)
        {
            TextureMapping3D map = new PointTransformMapping(new Transform());
            TextureMedium medium = MakeMedium(new FBmTexture(map, 5, .5f), 8, hierarchyDepth);
            SampledWavelengths lambda = SampledWavelengths.SampleVisible(0.5f);
            Ray ray = new Ray(new Point3f(-2, 1.1f, 0.15f), new Vector3f(1, 0.05f, 0.02f));
            Float tMax = 4;

            // Quadrature of the optical depth
            int n = 40000;
            double depth = 0;
            for (int i = 0; i < n; ++i)
            {
                MediumProperties mp = medium.SamplePoint(ray.Apply((i + .5f) / n * tMax), lambda);
                depth += mp.sigma_a[0] + mp.sigma_s[0];
            }
            double reference = Math.Exp(-depth * tMax / n * Length(ray.d));

            RNG rng = new RNG(11);
            int samples = 40000;
            double sum = 0, sum2 = 0;
            for (int i = 0; i < samples; ++i)
            {
                Float T_ray = 1;
                pbrt.SampleT_maj(ray, medium, tMax / 1, rng.Uniform<Float>(), ref rng, lambda,
                                 (Point3f p, MediumProperties mp, SampledSpectrum sigma_maj, SampledSpectrum T_maj) =>
                                 {
                                     T_ray *= std.max<Float>(0, sigma_maj[0] - mp.sigma_a[0] - mp.sigma_s[0]) / sigma_maj[0];
                                     return T_ray > 0;
                                 });
                sum += T_ray;
                sum2 += T_ray * T_ray;
            }
            double mean = sum / samples, stderr = Math.Sqrt(Math.Max(sum2 / samples - mean * mean, 0) / samples);
            EXPECT_LT(Math.Abs(mean - reference), 4 * stderr + 1e-3);
            EXPECT_LT(reference, 0.95);  // the ray goes through enough medium to matter
        }

        private static double Length(Vector3f v) { return Math.Sqrt(v.x * v.x + v.y * v.y + v.z * v.z); }
    }
}
