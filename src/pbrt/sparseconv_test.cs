// (not in pbrt-v4) Tests of sparseconv.cs, sparseconvnoise.cs and scgpis.cs: the covariance of the noise, its gradient, the bounds and the march.

using System;
using System.Collections.Generic;
using testing;

namespace pbrt
{
    public static unsafe class SparseConvTests
    {
        private static ScProcess Make(ScKernel kernel, ScMatrix3 map, double kernelScale, int impulses, ScWeights weights, GpMean mean)
        {
            return new ScProcess(mean, new ScCovariance(kernel, 1, map, kernelScale), impulses, weights);
        }

        private static ScProcess SquaredExponential(double lengthScale, int impulses, ScWeights weights, SdfVector aniso)
        {
            ScMatrix3 map = ScMatrix3.Diagonal(Math.Sqrt(aniso.x), Math.Sqrt(aniso.y), Math.Sqrt(aniso.z)).Scaled(Math.Sqrt(2) / lengthScale);
            return Make(new ScSquaredExponentialKernel(), map, 4, impulses, weights, new GpConstantMean(0));
        }

        // The empirical covariance of the noise over many seeds is the covariance of the kernel (squared exponential, with an anisotropy), for both weights
        [TEST("SparseConv", "NoiseCovariance")]
        public static void NoiseCovariance()
        {
            double lengthScale = 0.5;
            SdfVector aniso = new SdfVector(1, 2.0, 0.5);
            double worst = 0;
            foreach (ScWeights weights in new ScWeights[] { ScWeights.Bernoulli, ScWeights.Normal })
            {
                ScProcess process = SquaredExponential(lengthScale, 24, weights, aniso);
                SdfVector origin = new SdfVector(0.3, -0.2, 0.7);
                SdfVector[] offsets = { new SdfVector(0, 0, 0), new SdfVector(0.3, 0, 0), new SdfVector(0, 0.35, 0), new SdfVector(0, 0, 0.6), new SdfVector(0.4, 0.2, -0.3) };
                int count = 6000;
                double[] sums = new double[offsets.Length];
                for (uint seed = 1; seed <= count; ++seed)
                {
                    double v0 = process.Value(origin, seed);
                    for (int i = 0; i < offsets.Length; ++i)
                    {
                        sums[i] += v0 * process.Value(origin + offsets[i], seed);
                    }
                }
                for (int i = 0; i < offsets.Length; ++i)
                {
                    SdfVector d = offsets[i];
                    double s = aniso.x * d.x * d.x + aniso.y * d.y * d.y + aniso.z * d.z * d.z;
                    double expected = Math.Exp(-s / (2 * lengthScale * lengthScale));
                    double measured = sums[i] / count;
                    double error = Math.Abs(measured - expected);
                    Console.WriteLine("  " + weights + " offset " + i + " covariance " + measured + " expected " + expected);
                    worst = Math.Max(worst, error);
                }
            }
            // (the statistical error of 6000 products is about 0.02; the truncation and the finite density of impulses are below that)
            CHECK_LT(worst, 0.07);
        }

        // The variance of a component of the gradient is sigma^2 / l^2 for the squared exponential kernel (the second derivative of the covariance at 0)
        [TEST("SparseConv", "GradientVariance")]
        public static void GradientVariance()
        {
            double lengthScale = 0.4;
            ScProcess process = SquaredExponential(lengthScale, 24, ScWeights.Bernoulli, new SdfVector(1, 1, 1));
            double sum = 0, sumY = 0;
            int count = 6000;
            for (uint seed = 1; seed <= count; ++seed)
            {
                SdfVector gradient;
                process.Noise(new SdfVector(0.1, 0.2, 0.3), seed, out gradient);
                sum += gradient.x * gradient.x;
                sumY += gradient.y * gradient.y;
            }
            double expected = 1 / (lengthScale * lengthScale);
            Console.WriteLine("  gradient variance " + sum / count + " " + sumY / count + " expected " + expected);
            CHECK_LT(Math.Abs(sum / count - expected) / expected, 0.08);
            CHECK_LT(Math.Abs(sumY / count - expected) / expected, 0.08);
        }

        // The Matern kernel of order 5/2: the covariance is the Matern covariance, and the gradient variance is 5 / (3 l^2)
        [TEST("SparseConv", "MaternCovariance")]
        public static void MaternCovariance()
        {
            double lengthScale = 0.5;
            ScProcess process = Make(new ScMaternKernel(2.5, lengthScale), ScMatrix3.Identity, 3, 24, ScWeights.Bernoulli, new GpConstantMean(0));
            SdfVector origin = new SdfVector(0.3, -0.2, 0.7);
            double[] distances = { 0.0, 0.25, 0.5, 1.0 };
            int count = 5000;
            double[] sums = new double[distances.Length];
            double gradientSum = 0;
            for (uint seed = 1; seed <= count; ++seed)
            {
                SdfVector gradient;
                double v0 = process.Noise(origin, seed, out gradient);
                gradientSum += gradient.z * gradient.z;
                for (int i = 0; i < distances.Length; ++i)
                {
                    sums[i] += v0 * process.Noise(origin + new SdfVector(0, 0, distances[i]), seed, out _);
                }
            }
            ScMaternKernel reference = new ScMaternKernel(2.5, lengthScale);
            double worst = 0;
            for (int i = 0; i < distances.Length; ++i)
            {
                double expected = reference.Covariance(distances[i]);
                Console.WriteLine("  matern distance " + distances[i] + " covariance " + sums[i] / count + " expected " + expected);
                worst = Math.Max(worst, Math.Abs(sums[i] / count - expected));
            }
            double expectedGradient = reference.GradientVariance();
            Console.WriteLine("  matern gradient variance " + gradientSum / count + " expected " + expectedGradient);
            CHECK_LT(worst, 0.08);
            CHECK_LT(Math.Abs(gradientSum / count - expectedGradient) / expectedGradient, 0.12);
        }

        // The analytic gradient is the gradient of the value (central differences), for every kernel and for the non-stationary fields
        [TEST("SparseConv", "GradientIsDerivative")]
        public static void GradientIsDerivative()
        {
            List<ScProcess> processes = new List<ScProcess>();
            processes.Add(SquaredExponential(0.3, 8, ScWeights.Bernoulli, new SdfVector(1, 1.5, 0.7)));
            processes.Add(Make(new ScMaternKernel(2.5, 0.3), ScMatrix3.Diagonal(1, 1.2, 0.8), 3, 8, ScWeights.Normal, new GpConstantMean(0)));
            processes.Add(Make(new ScGaborAnisotropicKernel(3, 4, new SdfVector(1, 1, 0)), ScMatrix3.Identity, 3, 8, ScWeights.Bernoulli, new GpConstantMean(0)));
            processes.Add(Make(new ScGaborIsotropicKernel(3, 4), ScMatrix3.Identity, 3, 8, ScWeights.Bernoulli, new GpConstantMean(0)));
            ScProcess scaled = SquaredExponential(0.3, 8, ScWeights.Bernoulli, new SdfVector(1, 1, 1));
            scaled.covariance.lengthScaleField = new ScRampField(1, 4, new SdfVector(-1, 0, 0), new SdfVector(1, 0, 0), 2);
            scaled.covariance.amplitudeField = new ScRampField(0.5, 1.5, new SdfVector(0, -1, 0), new SdfVector(0, 1, 0), 2);
            processes.Add(scaled);
            Random random = new Random(5);
            double worst = 0;
            for (int k = 0; k < processes.Count; ++k)
            {
                ScProcess process = processes[k];
                for (int trial = 0; trial < 60; ++trial)
                {
                    SdfVector p = new SdfVector(random.NextDouble() - 0.5, random.NextDouble() - 0.5, random.NextDouble() - 0.5);
                    uint seed = (uint)random.Next(1, 1000000);
                    SdfVector gradient;
                    process.Evaluate(p, seed, out gradient);
                    double h = 1e-6;
                    SdfVector fd = new SdfVector((process.Value(p + new SdfVector(h, 0, 0), seed) - process.Value(p - new SdfVector(h, 0, 0), seed)) / (2 * h),
                                                 (process.Value(p + new SdfVector(0, h, 0), seed) - process.Value(p - new SdfVector(0, h, 0), seed)) / (2 * h),
                                                 (process.Value(p + new SdfVector(0, 0, h), seed) - process.Value(p - new SdfVector(0, 0, h), seed)) / (2 * h));
                    double error = (gradient - fd).Length() / Math.Max(1, gradient.Length());
                    worst = Math.Max(worst, error);
                    if (error > 1e-4)
                    {
                        Console.WriteLine("  process " + k + " gradient " + gradient.x + " " + gradient.y + " " + gradient.z + " fd " + fd.x + " " + fd.y + " " + fd.z);
                    }
                }
            }
            Console.WriteLine("  worst relative error " + worst);
            CHECK_LT(worst, 1e-4);
        }

        // The bound of the gradient over a segment is a bound: the gradient never exceeds it, along many segments, stationary and not
        [TEST("SparseConv", "SegmentBoundHolds")]
        public static void SegmentBoundHolds()
        {
            List<ScProcess> processes = new List<ScProcess>();
            processes.Add(Make(new ScSquaredExponentialKernel(), ScMatrix3.Diagonal(5, 4, 6), 4, 6, ScWeights.Normal, new GpSphereMean(new SdfVector(0, 0, 0), 0.7)));
            processes.Add(Make(new ScMaternKernel(2.5, 0.3), ScMatrix3.Identity, 3, 6, ScWeights.Bernoulli, new GpConstantMean(0)));
            ScProcess scaled = Make(new ScSquaredExponentialKernel(), ScMatrix3.Diagonal(5, 5, 5), 4, 6, ScWeights.Bernoulli, new GpSphereMean(new SdfVector(0, 0, 0), 0.7));
            scaled.covariance.lengthScaleField = new ScRampField(1, 3, new SdfVector(-1, 0, 0), new SdfVector(1, 0, 0), 2);
            scaled.covariance.amplitudeField = new ScRampField(0.5, 1.5, new SdfVector(0, -1, 0), new SdfVector(0, 1, 0), 2);
            processes.Add(scaled);
            processes.Add(Make(new ScGaborAnisotropicKernel(3.3, 5, new SdfVector(1, 0, 0)), ScMatrix3.Identity, 3, 16, ScWeights.Bernoulli, new GpSphereMean(new SdfVector(0, 0, 0), 0.7)));
            Random random = new Random(9);
            int violations = 0;
            double tightest = 0;
            for (int k = 0; k < processes.Count; ++k)
            {
                ScProcess process = processes[k];
                for (int trial = 0; trial < 80; ++trial)
                {
                    SdfVector a = new SdfVector(random.NextDouble() - 0.5, random.NextDouble() - 0.5, random.NextDouble() - 0.5);
                    SdfVector b = a + 0.3 * new SdfVector(random.NextDouble() - 0.5, random.NextDouble() - 0.5, random.NextDouble() - 0.5);
                    uint seed = (uint)random.Next(1, 1000000);
                    double bound = process.SegmentLipschitz(a, b, seed);
                    for (int i = 0; i <= 40; ++i)
                    {
                        SdfVector gradient;
                        process.Evaluate(a + (b - a) * (i / 40.0), seed, out gradient);
                        double length = gradient.Length();
                        tightest = Math.Max(tightest, length / bound);
                        if (length > bound)
                        {
                            ++violations;
                        }
                    }
                }
            }
            Console.WriteLine("  largest gradient over bound " + tightest + ", violations " + violations);
            CHECK_EQ(violations, 0);
            // The bound of the Hessian: the second derivative along a direction never exceeds it
            int hessianViolations = 0;
            double hessianTightest = 0;
            int[] stationary = new int[] { 0, 1, 3 };
            foreach (int k in stationary)
            {
                ScProcess process = processes[k];
                for (int trial = 0; trial < 80; ++trial)
                {
                    SdfVector a = new SdfVector(random.NextDouble() - 0.5, random.NextDouble() - 0.5, random.NextDouble() - 0.5);
                    SdfVector b = a + 0.3 * new SdfVector(random.NextDouble() - 0.5, random.NextDouble() - 0.5, random.NextDouble() - 0.5);
                    uint seed = (uint)random.Next(1, 1000000);
                    double bound = process.SegmentHessian(a, b, seed);
                    if (double.IsInfinity(bound))
                    {
                        continue;
                    }
                    for (int i = 0; i <= 20; ++i)
                    {
                        SdfVector p = a + (b - a) * (i / 20.0);
                        SdfVector u = new SdfVector(random.NextDouble() - 0.5, random.NextDouble() - 0.5, random.NextDouble() - 0.5).Normalized();
                        double h = 2e-4;
                        double second = (process.Value(p + h * u, seed) - 2 * process.Value(p, seed) + process.Value(p - h * u, seed)) / (h * h);
                        hessianTightest = Math.Max(hessianTightest, Math.Abs(second) / bound);
                        if (Math.Abs(second) > bound * 1.001)
                        {
                            ++hessianViolations;
                        }
                    }
                }
            }
            Console.WriteLine("  largest second derivative over bound " + hessianTightest + ", violations " + hessianViolations);
            CHECK_EQ(hessianViolations, 0);
        }

        // The first zero that the march finds is the first zero of a dense scan of the ray, in a process with a mean (a sphere) and noise
        [TEST("SparseConv", "MarchFindsFirstZero")]
        public static void MarchFindsFirstZero()
        {
            ScGpisModel model = new ScGpisModel();
            model.lengthScale = 0.28;
            model.rootTolerance = 1e-4;
            model.step = 0.125;
            model.block = 0.28;
            model.maxSteps = 20000;
            model.rigorous = true;
            ScCovariance covariance = new ScCovariance(new ScSquaredExponentialKernel(), 0.06, ScMatrix3.Diagonal(5, 5, 5), 4);
            ScProcess noisy = new ScProcess(new GpSphereMean(new SdfVector(0, 0, 0), 0.6), covariance, 8, ScWeights.Bernoulli);
            model.process = noisy;
            Random random = new Random(21);
            int rays = 0, mismatches = 0, hits = 0;
            double worstPosition = 0;
            for (int trial = 0; trial < 300; ++trial)
            {
                double theta = Math.Acos(1 - 2 * random.NextDouble()), phi = 2 * Math.PI * random.NextDouble();
                SdfVector direction = new SdfVector(-Math.Sin(theta) * Math.Cos(phi), -Math.Sin(theta) * Math.Sin(phi), -Math.Cos(theta));
                SdfVector origin = new SdfVector(0.9 * Math.Sin(theta) * Math.Cos(phi) + 0.2 * random.NextDouble(), 0.9 * Math.Sin(theta) * Math.Sin(phi) + 0.2 * random.NextDouble(),
                                                 0.9 * Math.Cos(theta));
                uint seed = (uint)random.Next(1, 1000000);
                double tEnd = 1.8;
                // (a dense scan of the sign: steps of a thousandth of the length scale)
                double scanned = -1;
                double previous = noisy.Value(origin, seed);
                double dt = 1e-4;
                for (double t = dt; t <= tEnd; t += dt)
                {
                    double v = noisy.Value(origin + t * direction, seed);
                    if (previous * v <= 0)
                    {
                        scanned = t - dt / 2;
                        break;
                    }
                    previous = v;
                }
                model.secondOrder = (trial % 2) == 1;
                ScMarchHit hit = ScRayMarcher.March(model, seed, origin, direction, 0, tEnd, true);
                ++rays;
                if (hit.hit != (scanned >= 0))
                {
                    ++mismatches;
                    Console.WriteLine("  ray " + trial + " march hit " + hit.hit + " scan " + scanned + " at " + hit.t);
                    continue;
                }
                if (hit.hit)
                {
                    ++hits;
                    worstPosition = Math.Max(worstPosition, Math.Abs(hit.t - scanned));
                }
            }
            Console.WriteLine("  rays " + rays + " with a zero " + hits + ", mismatches " + mismatches + ", worst distance to the scan " + worstPosition);
            CHECK_EQ(mismatches, 0);
            CHECK_LT(worstPosition, 2e-4);
        }

        // A ray that leaves a hit does not hit it again, and finds the next zero: a ray that crosses the surface and goes through the middle leaves it at the other side
        [TEST("SparseConv", "LeavingASurface")]
        public static void LeavingASurface()
        {
            ScCovariance covariance = new ScCovariance(new ScSquaredExponentialKernel(), 0.04, ScMatrix3.Diagonal(5, 5, 5), 4);
            ScProcess process = new ScProcess(new GpSphereMean(new SdfVector(0, 0, 0), 0.6), covariance, 8, ScWeights.Bernoulli);
            ScGpisModel model = new ScGpisModel();
            model.process = process;
            model.lengthScale = 0.28;
            model.rootTolerance = 1e-4;
            model.block = 0.28;
            model.maxSteps = 20000;
            model.rigorous = true;
            int failures = 0;
            for (uint seed = 1; seed <= 40; ++seed)
            {
                SdfVector origin = new SdfVector(0, 0, 1.2), direction = new SdfVector(0, 0, -1);
                ScMarchHit first = ScRayMarcher.March(model, seed, origin, direction, 0, 3, true);
                if (!first.hit)
                {
                    ++failures;
                    continue;
                }
                SdfVector p = origin + first.t * direction;
                ScMarchHit second = ScRayMarcher.March(model, seed, p, direction, 0, 3, true);
                // (through the ball: out of its other side, about 1.2 away)
                if (!second.hit || second.t < 0.8 || second.t > 1.6)
                {
                    ++failures;
                    Console.WriteLine("  seed " + seed + " second hit " + second.hit + " at " + second.t);
                }
            }
            CHECK_EQ(failures, 0);
        }

        // (not a check: the cost of an evaluation, of a bound and of a march)
        [TEST("SparseConv", "Cost")]
        public static void Cost()
        {
            ScCovariance covariance = new ScCovariance(new ScSquaredExponentialKernel(), 0.07, ScMatrix3.Diagonal(4.7, 4.7, 4.7), 4);
            ScProcess process = new ScProcess(new GpSphereMean(new SdfVector(0, 0, 0), 1), covariance, 8, ScWeights.Bernoulli);
            System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();
            double sum = 0;
            int n = 20000;
            for (int i = 0; i < n; ++i)
            {
                SdfVector g;
                sum += process.Evaluate(new SdfVector(0.9 + 1e-4 * i, 0.1, 0.2), (uint)(i % 7 + 1), out g);
            }
            double evaluate = watch.Elapsed.TotalMilliseconds / n * 1000;
            watch.Restart();
            for (int i = 0; i < n; ++i)
            {
                SdfVector a = new SdfVector(0.9 + 1e-4 * i, 0.1, 0.2);
                sum += process.SegmentLipschitz(a, a + new SdfVector(0.06, 0, 0), (uint)(i % 7 + 1));
            }
            double bound = watch.Elapsed.TotalMilliseconds / n * 1000;
            Console.WriteLine("  evaluate " + evaluate + " us, segment bound " + bound + " us (" + sum + ")");
        }

        private static ScGpisModel EnsembleModel(ScKernel kernel)
        {
            ScGpisModel model = new ScGpisModel();
            model.lengthScale = 0.28;
            model.rootTolerance = 1e-4;
            model.step = 0.125;
            model.block = 0.28;
            model.maxSteps = 20000;
            model.rigorous = true;
            ScCovariance covariance = new ScCovariance(kernel, 0.06, ScMatrix3.Diagonal(5, 4, 6), 4);
            model.process = new ScProcess(new GpSphereMean(new SdfVector(0, 0, 0), 0.6), covariance, 8, ScWeights.Bernoulli);
            return model;
        }

        // The realization conditioned on the value and the gradient of a point has exactly them there, and the gradient of its correction is the derivative of it
        [TEST("SparseConv", "ConditionedField")]
        public static void ConditionedField()
        {
            double worstValue = 0, worstGradient = 0, worstDerivative = 0;
            foreach (ScKernel kernel in new ScKernel[] { new ScSquaredExponentialKernel(), new ScMaternKernel(2.5, 1.0) })
            {
                ScGpisModel model = EnsembleModel(kernel);
                CHECK_EQ(ScConditioning.Supports(model.process), true);
                Random random = new Random(5);
                for (int trial = 0; trial < 40; ++trial)
                {
                    uint seed = (uint)random.Next(1, 100000);
                    SdfVector origin = new SdfVector(0.6, 0, 0) + 0.05 * new SdfVector(random.NextDouble(), random.NextDouble(), random.NextDouble());
                    SdfVector target = new SdfVector(random.NextDouble() - 0.5, random.NextDouble() - 0.5, random.NextDouble() - 0.5) * 2;
                    ScConditioning conditioning = ScConditioning.Create(model.process, seed, origin, target);
                    SdfVector gradient;
                    double value = model.process.EvaluateConditioned(origin, seed, conditioning, out gradient);
                    worstValue = Math.Max(worstValue, Math.Abs(value));
                    worstGradient = Math.Max(worstGradient, (gradient - target).Length());
                    SdfVector p = origin + 0.1 * new SdfVector(random.NextDouble() - 0.5, random.NextDouble() - 0.5, random.NextDouble() - 0.5);
                    SdfVector g;
                    model.process.EvaluateConditioned(p, seed, conditioning, out g);
                    double h = 1e-5;
                    SdfVector fd = new SdfVector(
                        (model.process.EvaluateConditioned(p + new SdfVector(h, 0, 0), seed, conditioning, out gradient) - model.process.EvaluateConditioned(p - new SdfVector(h, 0, 0), seed, conditioning, out gradient)) / (2 * h),
                        (model.process.EvaluateConditioned(p + new SdfVector(0, h, 0), seed, conditioning, out gradient) - model.process.EvaluateConditioned(p - new SdfVector(0, h, 0), seed, conditioning, out gradient)) / (2 * h),
                        (model.process.EvaluateConditioned(p + new SdfVector(0, 0, h), seed, conditioning, out gradient) - model.process.EvaluateConditioned(p - new SdfVector(0, 0, h), seed, conditioning, out gradient)) / (2 * h));
                    worstDerivative = Math.Max(worstDerivative, (fd - g).Length() / Math.Max(1, g.Length()));
                }
            }
            Console.WriteLine("  value " + worstValue + ", gradient " + worstGradient + ", finite difference " + worstDerivative);
            CHECK_LT(worstValue, 1e-9);
            CHECK_LT(worstGradient, 1e-7);
            CHECK_LT(worstDerivative, 1e-5);
        }

        // The density of the ensemble of the gradient integrates to 1 over the directions, and its samples follow it; CPNEE puts its samples in the cone with the density that it reports
        [TEST("SparseConv", "EnsembleDensity")]
        public static void EnsembleDensity()
        {
            ScGpisModel model = EnsembleModel(new ScSquaredExponentialKernel());
            SdfVector direction = new SdfVector(-1, 0.1, 0.05).Normalized();
            SdfVector position = new SdfVector(0.6, 0, 0);
            SdfVector gradient = new SdfVector(1.0, 0.1, -0.1);
            ScEnsembleHit hit = ScEnsembleHit.Create(model, position, direction, gradient);
            SdfVector wo = -direction;
            Random random = new Random(3);
            // (the integral of the density over the sphere, by uniform directions)
            int count = 400000;
            double integral = 0;
            for (int i = 0; i < count; ++i)
            {
                double z = 1 - 2 * random.NextDouble(), phi = 2 * Math.PI * random.NextDouble(), r = Math.Sqrt(Math.Max(0, 1 - z * z));
                SdfVector wi = new SdfVector(r * Math.Cos(phi), r * Math.Sin(phi), z);
                integral += hit.DirectionPdf(wo, wi) * 4 * Math.PI;
            }
            integral /= count;
            // (the samples: the mean of 1/pdf over them is the measure of the support, and the density at them is the one the sampler reports)
            double worstPdf = 0;
            int valid = 0;
            for (int i = 0; i < 2000; ++i)
            {
                SdfVector wi, g;
                double pdf;
                if (hit.Sample(wo, random.NextDouble(), random.NextDouble(), out wi, out pdf, out g))
                {
                    ++valid;
                    worstPdf = Math.Max(worstPdf, Math.Abs(pdf - hit.DirectionPdf(wo, wi)) / pdf);
                }
            }
            Console.WriteLine("  integral " + integral + ", valid " + valid + ", pdf mismatch " + worstPdf);
            CHECK_LT(Math.Abs(integral - 1), 0.03);
            CHECK_LT(worstPdf, 1e-6);

            // CPNEE: the samples are in the cone, the reported density is the one of CpneePdf, and 1/density averages to the solid angle of the part of the cone that is reachable
            SdfVector axis = new SdfVector(0.3, 0.2, 0.9).Normalized();
            double cosHalf = Math.Cos(0.25);
            int inside = 0, drawn = 0;
            double worstCp = 0;
            for (int i = 0; i < 20000; ++i)
            {
                SdfVector wi;
                double pdf;
                if (hit.CpneeSample(wo, axis, cosHalf, random.NextDouble(), random.NextDouble(), out wi, out pdf))
                {
                    ++drawn;
                    if (SdfVector.Dot(wi, axis) >= cosHalf - 1e-9)
                    {
                        ++inside;
                    }
                    worstCp = Math.Max(worstCp, Math.Abs(pdf - hit.CpneePdf(wo, wi, axis, cosHalf)) / pdf);
                }
            }
            Console.WriteLine("  cpnee drawn " + drawn + ", inside " + inside + ", pdf mismatch " + worstCp);
            CHECK_EQ(inside, drawn);
            CHECK_LT(worstCp, 1e-5);
        }

        // CPNEE is unbiased for the integral of a function over the cone that the ensemble reaches: the mean of g / density over its samples is the integral that uniform sampling
        // of the cone finds (with the directions that the ensemble cannot reach counting 0)
        [TEST("SparseConv", "CpneeUnbiased")]
        public static void CpneeUnbiased()
        {
            ScGpisModel model = EnsembleModel(new ScSquaredExponentialKernel());
            SdfVector direction = new SdfVector(-1, 0.1, 0.05).Normalized();
            ScEnsembleHit hit = ScEnsembleHit.Create(model, new SdfVector(0.6, 0, 0), direction, new SdfVector(1.0, 0.1, -0.1));
            SdfVector wo = -direction;
            Random random = new Random(11);
            double worst = 0;
            foreach (double reach in new double[] { 0.25, 0.6, 1.0 })
            {
                // (a cone aimed at the reflection of wo about the mean normal, widening)
                SdfVector n = new SdfVector(1.0, 0.1, -0.1).Normalized();
                SdfVector reflected = 2 * SdfVector.Dot(wo, n) * n - wo;
                SdfVector axis = (reflected + new SdfVector(0.1, 0.2, 0) * reach).Normalized();
                double cosHalf = Math.Cos(reach * 0.3);
                int count = 400000;
                double cpnee = 0, uniform = 0;
                SdfVector tangent = SdfVector.Cross(axis, Math.Abs(axis.x) < 0.9 ? new SdfVector(1, 0, 0) : new SdfVector(0, 1, 0)).Normalized();
                SdfVector bitangent = SdfVector.Cross(axis, tangent);
                for (int i = 0; i < count; ++i)
                {
                    SdfVector wi;
                    double pdf;
                    if (hit.CpneeSample(wo, axis, cosHalf, random.NextDouble(), random.NextDouble(), out wi, out pdf))
                    {
                        cpnee += (1 + wi.x * wi.x + 0.5 * wi.y) / pdf;
                    }
                    double cosine = 1 - random.NextDouble() * (1 - cosHalf), phi = 2 * Math.PI * random.NextDouble(), sine = Math.Sqrt(Math.Max(0, 1 - cosine * cosine));
                    SdfVector w = cosine * axis + sine * (Math.Cos(phi) * tangent + Math.Sin(phi) * bitangent);
                    if (hit.DirectionPdf(wo, w) > 0)
                    {
                        uniform += (1 + w.x * w.x + 0.5 * w.y) * 2 * Math.PI * (1 - cosHalf);
                    }
                }
                cpnee /= count;
                uniform /= count;
                double error = Math.Abs(cpnee - uniform) / Math.Max(uniform, 1e-9);
                Console.WriteLine("  cone " + reach + ": cpnee " + cpnee + ", uniform " + uniform);
                worst = Math.Max(worst, uniform > 1e-4 ? error : 0);
            }
            CHECK_LT(worst, 0.05);
        }
    }
}
