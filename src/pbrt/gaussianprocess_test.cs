// (not in pbrt-v4) Tests of gaussianprocess.cs and gpisraymarch.cs: the covariances, the online sampler, and the adaptive ray marching.

using System;
using System.Collections.Generic;
using testing;

namespace pbrt
{
    public static unsafe class GaussianProcessTests
    {
        private static GpCovariance[] Kernels()
        {
            SdfVector iso = new SdfVector(1, 1, 1);
            SdfVector aniso = new SdfVector(1, 2.5, 0.4);
            return new GpCovariance[]
            {
                new GpSquaredExponential(1.2, 0.7, iso), new GpSquaredExponential(0.8, 1.3, aniso),
                new GpRationalQuadratic(1, 0.9, 1.5, iso), new GpRationalQuadratic(1, 0.9, 0.7, aniso),
                new GpMatern(1, 0.8, 5, iso), new GpMatern(1.1, 1.2, 7, aniso),
                new GpPeriodic(1, 1.1, 0.8, iso), new GpPeriodic(0.9, 0.7, 1.7, aniso)
            };
        }

        // The analytic covariances of values and derivatives are the finite differences of the covariance of values
        [TEST("GaussianProcess", "CovarianceDerivatives")]
        public static void CovarianceDerivatives()
        {
            double worst = 0;
            Random random = new Random(3);
            GpCovariance[] all = Kernels();
            for (int k = 0; k < all.Length; ++k)
            {
                GpCovariance c = all[k];
                for (int trial = 0; trial < 40; ++trial)
                {
                    SdfVector a = new SdfVector(random.NextDouble() - 0.5, random.NextDouble() - 0.5, random.NextDouble() - 0.5);
                    SdfVector b = new SdfVector(random.NextDouble() - 0.5, random.NextDouble() - 0.5, random.NextDouble() - 0.5) * 1.5;
                    SdfVector u = new SdfVector(random.NextDouble() - 0.5, random.NextDouble() - 0.5, random.NextDouble() - 0.5).Normalized();
                    SdfVector v = new SdfVector(random.NextDouble() - 0.5, random.NextDouble() - 0.5, random.NextDouble() - 0.5).Normalized();
                    double h = 2e-6;
                    // d/da along u of k(a, b)
                    double da = (c.Cov(GpObservation.Value(a + h * u), GpObservation.Value(b)) - c.Cov(GpObservation.Value(a - h * u), GpObservation.Value(b))) / (2 * h);
                    double analyticA = c.Cov(GpObservation.Derivative(a, u), GpObservation.Value(b));
                    // d/db along v of k(a, b)
                    double db = (c.Cov(GpObservation.Value(a), GpObservation.Value(b + h * v)) - c.Cov(GpObservation.Value(a), GpObservation.Value(b - h * v))) / (2 * h);
                    double analyticB = c.Cov(GpObservation.Value(a), GpObservation.Derivative(b, v));
                    // d2/da db
                    double dab = (c.Cov(GpObservation.Derivative(a, u), GpObservation.Value(b + h * v)) - c.Cov(GpObservation.Derivative(a, u), GpObservation.Value(b - h * v))) / (2 * h);
                    double analyticAB = c.Cov(GpObservation.Derivative(a, u), GpObservation.Derivative(b, v));
                    double scale = Math.Max(1e-3, c.ValueStdDev() * c.ValueStdDev());
                    double e1 = Math.Abs(da - analyticA) / scale, e2 = Math.Abs(db - analyticB) / scale, e3 = Math.Abs(dab - analyticAB) / scale;
                    if (Math.Max(e1, Math.Max(e2, e3)) > 1e-6)
                    {
                        Console.WriteLine("  kernel " + k + " errors " + e1 + " " + e2 + " " + e3);
                    }
                    worst = Math.Max(worst, Math.Max(e1, Math.Max(e2, e3)));
                    // (symmetry: k(a, b) = k(b, a))
                    worst = Math.Max(worst, Math.Abs(c.Cov(GpObservation.Derivative(a, u), GpObservation.Value(b)) - c.Cov(GpObservation.Value(b), GpObservation.Derivative(a, u))) / scale);
                }
                // (the covariance of the derivatives is continuous across the lag where the series of the periodic kernel stops)
                SdfVector origin = new SdfVector(0, 0, 0);
                SdfVector axis = new SdfVector(1, 0, 0);
                double lag = 1e-3 / (Math.PI * 1.7);
                double below = c.Cov(GpObservation.Derivative(origin, axis), GpObservation.Derivative(new SdfVector(0.999 * lag, 0, 0), axis));
                double above = c.Cov(GpObservation.Derivative(origin, axis), GpObservation.Derivative(new SdfVector(1.001 * lag, 0, 0), axis));
                worst = Math.Max(worst, Math.Abs(below - above) / Math.Max(1e-3, c.ValueStdDev() * c.ValueStdDev()) / 10);
            }
            Console.WriteLine("GaussianProcess: the covariances of derivatives differ from finite differences by at most " + worst);
            CHECK_LT(worst, 2e-6);
        }

        // The standard deviations that the kernels report are those of the process, of its derivative, and of its second derivative
        [TEST("GaussianProcess", "KernelScales")]
        public static void KernelScales()
        {
            double worst = 0;
            foreach (GpCovariance c in Kernels())
            {
                SdfVector u = new SdfVector(0, 0, 0);
                // (the largest over the directions: along the axis of the largest weight, which is the x or y or z axis)
                double best = 0;
                for (int axis = 0; axis < 3; ++axis)
                {
                    SdfVector d = new SdfVector(axis == 0 ? 1 : 0, axis == 1 ? 1 : 0, axis == 2 ? 1 : 0);
                    double v = c.Cov(GpObservation.Derivative(u, d), GpObservation.Derivative(u, d));
                    best = Math.Max(best, v);
                }
                double reported = c.DerivativeStdDev() * c.DerivativeStdDev();
                worst = Math.Max(worst, Math.Abs(best - reported) / reported);
                double valueVariance = c.Cov(GpObservation.Value(u), GpObservation.Value(u));
                worst = Math.Max(worst, Math.Abs(valueVariance - c.ValueStdDev() * c.ValueStdDev()) / valueVariance);
                // (the variance of the second derivative along an axis, by the finite difference of the covariance of the derivative:
                // k''''(0) = d^2/da^2 d^2/db^2 k)
                double h = 1e-2;
                for (int axis = 0; axis < 3; ++axis)
                {
                    SdfVector d = new SdfVector(axis == 0 ? 1 : 0, axis == 1 ? 1 : 0, axis == 2 ? 1 : 0);
                    double c0 = c.Cov(GpObservation.Derivative(u, d), GpObservation.Derivative(u, d));
                    double cp = c.Cov(GpObservation.Derivative(h * d, d), GpObservation.Derivative(u, d));
                    double cm = c.Cov(GpObservation.Derivative(-h * d, d), GpObservation.Derivative(u, d));
                    // (k_dd(h) ~ k_dd(0) + h^2/2 k_dd''(0): k_dd'' = -k''''... so the second derivative of the covariance of the derivatives is -Var f'')
                    double secondDerivative = (cp - 2 * c0 + cm) / (h * h);
                    double varianceOfSecond = -secondDerivative;
                    if (axis == 0 && !double.IsInfinity(c.SecondDerivativeStdDev()))
                    {
                        // The reported one is the largest over the axes
                        double reportedSecond = c.SecondDerivativeStdDev() * c.SecondDerivativeStdDev();
                        // (not larger than it, up to the finite difference)
                        CHECK_LT(varianceOfSecond, reportedSecond * 1.01 + 1e-6);
                    }
                }
            }
            Console.WriteLine("GaussianProcess: the reported standard deviations are within " + worst);
            CHECK_LT(worst, 1e-9);
        }

        // The conditioner's posterior at a point is the one of the dense formula (mean + k* K^-1 (y - mean), k - k* K^-1 k*), for a mix of
        // values and derivatives
        [TEST("GaussianProcess", "ConditionerMatchesDenseFormula")]
        public static void ConditionerMatchesDenseFormula()
        {
            GpCovariance cov = new GpSquaredExponential(1, 0.8, new SdfVector(1, 1, 1));
            GpMean mean = new GpSphereMean(new SdfVector(0.1, 0, 0), 1);
            Random random = new Random(11);
            GpConditioner conditioner = new GpConditioner(mean, cov);
            List<GpObservation> obs = new List<GpObservation>();
            List<double> ys = new List<double>();
            for (int i = 0; i < 9; ++i)
            {
                SdfVector p = new SdfVector(random.NextDouble() * 2 - 1, random.NextDouble() * 2 - 1, random.NextDouble() * 2 - 1);
                SdfVector d = new SdfVector(random.NextDouble() - 0.5, random.NextDouble() - 0.5, random.NextDouble() - 0.5).Normalized();
                GpObservation o = (i % 3 == 2) ? GpObservation.Derivative(p, d) : GpObservation.Value(p);
                double y = mean.At(o) + random.NextDouble() - 0.5;
                conditioner.Add(o, y);
                obs.Add(o);
                ys.Add(y);
            }
            int n = obs.Count;
            double[,] K = new double[n, n];
            for (int i = 0; i < n; ++i)
            {
                for (int j = 0; j < n; ++j)
                {
                    K[i, j] = cov.Cov(obs[i], obs[j]) + (i == j ? 1e-10 : 0);
                }
            }
            double worst = 0;
            for (int trial = 0; trial < 8; ++trial)
            {
                SdfVector p = new SdfVector(random.NextDouble() * 2 - 1, random.NextDouble() * 2 - 1, random.NextDouble() * 2 - 1);
                GpObservation o = (trial % 2 == 0) ? GpObservation.Value(p) : GpObservation.Derivative(p, new SdfVector(0, 0.6, 0.8));
                double[] ks = new double[n];
                double[] residual = new double[n];
                for (int i = 0; i < n; ++i)
                {
                    ks[i] = cov.Cov(obs[i], o);
                    residual[i] = ys[i] - mean.At(obs[i]);
                }
                double[] solvedResidual = Solve(K, residual);
                double[] solvedK = Solve(K, ks);
                double denseMean = mean.At(o), denseVariance = cov.Cov(o, o);
                for (int i = 0; i < n; ++i)
                {
                    denseMean += ks[i] * solvedResidual[i];
                    denseVariance -= ks[i] * solvedK[i];
                }
                conditioner.Distribution(o, out double m, out double v);
                worst = Math.Max(worst, Math.Abs(m - denseMean));
                worst = Math.Max(worst, Math.Abs(v - denseVariance));
            }
            Console.WriteLine("GaussianProcess: the online posterior differs from the dense one by " + worst);
            CHECK_LT(worst, 1e-6);
        }

        // Gaussian elimination with pivoting (the tests' dense reference)
        private static double[] Solve(double[,] matrix, double[] rhs)
        {
            int n = rhs.Length;
            double[,] a = (double[,])matrix.Clone();
            double[] b = (double[])rhs.Clone();
            for (int col = 0; col < n; ++col)
            {
                int pivot = col;
                for (int r = col + 1; r < n; ++r)
                {
                    if (Math.Abs(a[r, col]) > Math.Abs(a[pivot, col]))
                    {
                        pivot = r;
                    }
                }
                for (int c = 0; c < n; ++c)
                {
                    double t = a[col, c];
                    a[col, c] = a[pivot, c];
                    a[pivot, c] = t;
                }
                double tb = b[col];
                b[col] = b[pivot];
                b[pivot] = tb;
                for (int r = col + 1; r < n; ++r)
                {
                    double factor = a[r, col] / a[col, col];
                    for (int c = col; c < n; ++c)
                    {
                        a[r, c] -= factor * a[col, c];
                    }
                    b[r] -= factor * b[col];
                }
            }
            double[] x = new double[n];
            for (int r = n - 1; r >= 0; --r)
            {
                double sum = b[r];
                for (int c = r + 1; c < n; ++c)
                {
                    sum -= a[r, c] * x[c];
                }
                x[r] = sum / a[r, r];
            }
            return x;
        }

        // The sequential draws of values and derivatives have the joint covariance of the process
        [TEST("GaussianProcess", "SequentialSamplingHasTheJointCovariance")]
        public static void SequentialSamplingHasTheJointCovariance()
        {
            GpCovariance cov = new GpMatern(1, 0.9, 5, new SdfVector(1, 1, 1));
            GpMean mean = new GpLinearMean(new SdfVector(0.3, 0, 0), 0.2);
            GpObservation[] obs =
            {
                GpObservation.Value(new SdfVector(0, 0, 0)), GpObservation.Derivative(new SdfVector(0, 0, 0), new SdfVector(1, 0, 0)),
                GpObservation.Value(new SdfVector(0.5, 0.1, 0)), GpObservation.Derivative(new SdfVector(0.2, 0.3, 0), new SdfVector(0, 1, 0)),
                GpObservation.Value(new SdfVector(1.1, 0, 0.2))
            };
            int n = obs.Length;
            GpRandom random = new GpSystemRandom(17);
            int samples = 60000;
            double[] sum = new double[n];
            double[,] sum2 = new double[n, n];
            for (int s = 0; s < samples; ++s)
            {
                GpConditioner conditioner = new GpConditioner(mean, cov);
                double[] y = new double[n];
                for (int i = 0; i < n; ++i)
                {
                    y[i] = conditioner.Sample(obs[i], random) - mean.At(obs[i]);
                    sum[i] += y[i];
                }
                for (int i = 0; i < n; ++i)
                {
                    for (int j = 0; j < n; ++j)
                    {
                        sum2[i, j] += y[i] * y[j];
                    }
                }
            }
            double worstMean = 0, worstCov = 0;
            for (int i = 0; i < n; ++i)
            {
                worstMean = Math.Max(worstMean, Math.Abs(sum[i] / samples));
                for (int j = 0; j < n; ++j)
                {
                    worstCov = Math.Max(worstCov, Math.Abs(sum2[i, j] / samples - cov.Cov(obs[i], obs[j])));
                }
            }
            Console.WriteLine("GaussianProcess: sequential draws: mean within " + worstMean + ", covariance within " + worstCov + " of the process");
            // (the standard error of a covariance of unit-size variables is about sqrt(2 / samples) = 0.0058)
            CHECK_LT(worstMean, 0.02);
            CHECK_LT(worstCov, 0.03);
        }

        // The first crossing of a ray: the probability that there is one and the distribution of its distance, made with the adaptive
        // step, against the same march with a smaller bound of the risk of its steps
        private static void Crossings(GpMean mean, GpCovariance cov, GpMarchSettings settings, int samples, int seed, double tEnd, double startFloor,
                                      out double hitProbability, out double[] distances, out int totalPoints)
        {
            GpRandom random = new GpSystemRandom(seed);
            GpStepBounds bounds = new GpStepBounds(mean, cov, settings.eta);
            List<double> hits = new List<double>();
            totalPoints = 0;
            SdfVector origin = new SdfVector(0, 0, 0), direction = new SdfVector(1, 0, 0);
            for (int s = 0; s < samples; ++s)
            {
                GpConditioner conditioner = new GpConditioner(mean, cov);
                double v0 = conditioner.SampleAbove(GpObservation.Value(origin), startFloor, random);
                GpMarchHit hit = GpRayMarcher.March(conditioner, bounds, settings, origin, direction, 0, tEnd, v0, random);
                totalPoints += hit.points;
                if (hit.hit)
                {
                    hits.Add(hit.t);
                }
            }
            hitProbability = (double)hits.Count / samples;
            hits.Sort();
            distances = hits.ToArray();
        }

        private static double Cdf(double[] sorted, double t)
        {
            int lo = 0, hi = sorted.Length;
            while (lo < hi)
            {
                int mid = (lo + hi) / 2;
                if (sorted[mid] <= t)
                {
                    lo = mid + 1;
                }
                else
                {
                    hi = mid;
                }
            }
            return lo;
        }

        // The risk of the adaptive step: the crossings that it finds are those that a fine fixed step finds, in probability and in
        // distribution of distance (the distance CDF, not normalised: the counts of the crossings by a distance, over all the rays)
        [TEST("GaussianProcess", "AdaptiveStepMissesNoCrossings")]
        public static void AdaptiveStepMissesNoCrossings()
        {
            // A surface that the ray meets with some probability, the adaptive march (eta 1e-4) against the one with eta 1e-10: the mean 1.2 - 0.1 x is 0 at x = 12, the process of standard deviation 0.6 and length scale 0.5
            GpMean mean = new GpLinearMean(new SdfVector(-0.1, 0, 0), 1.2);
            GpCovariance[] kernels =
            {
                new GpSquaredExponential(0.6, 0.5, new SdfVector(1, 1, 1)),
                new GpMatern(0.6, 0.6, 5, new SdfVector(1, 1, 1)),
                new GpRationalQuadratic(0.6, 0.5, 2, new SdfVector(1, 1, 1))
            };
            int samples = 30000;
            double worst = 0;
            for (int k = 0; k < kernels.Length; ++k)
            {
                GpMarchSettings adaptive = new GpMarchSettings();
                GpMarchSettings reference = new GpMarchSettings();
                // (the reference is the same march with a bound of the risk of a step that is a million times smaller: the points that
                // are closer are what the step could have missed)
                reference.eta = adaptive.eta * 1e-6;
                reference.minStepFraction = adaptive.minStepFraction * 0.1;
                Crossings(mean, kernels[k], adaptive, samples, 100 + k, 6, 0, out double pa, out double[] da, out int pointsA);
                Crossings(mean, kernels[k], reference, samples, 200 + k, 6, 0, out double pr, out double[] dr, out int pointsR);
                double standardError = Math.Max(1e-4, Math.Sqrt(pr * (1 - pr) / samples + pa * (1 - pa) / samples));
                double worstCdf = 0;
                for (double t = 0.25; t < 6; t += 0.25)
                {
                    worstCdf = Math.Max(worstCdf, Math.Abs(Cdf(da, t) - Cdf(dr, t)) / samples);
                }
                Console.WriteLine("  kernel " + k + ": crossing probability adaptive " + pa + " vs fine step " + pr + " (standard error " + standardError +
                                  "), largest difference of the cumulative counts " + worstCdf + ", points per ray " + (double)pointsA / samples + " vs " + (double)pointsR / samples);
                worst = Math.Max(worst, Math.Abs(pa - pr) / standardError);
                CHECK_LT(worstCdf, 4 * Math.Sqrt(0.5 / samples));
            }
            Console.WriteLine("GaussianProcess: adaptive and fine-step crossing probabilities agree within " + worst + " standard errors");
            CHECK_LT(worst, 4);
        }

        // A standard normal, a chi-square and a gamma variate for the weight space reference
        private static double ChiSquare(GpRandom normal, int degrees)
        {
            double sum = 0;
            for (int i = 0; i < degrees; ++i)
            {
                double z = normal.Normal();
                sum += z * z;
            }
            return sum;
        }

        // (Marsaglia and Tsang; shape >= 1)
        private static double Gamma(GpRandom normal, double shape, double scale)
        {
            if (shape < 1)
            {
                return Gamma(normal, shape + 1, scale) * Math.Pow(normal.Uniform(), 1 / shape);
            }
            double d = shape - 1.0 / 3, c = 1 / Math.Sqrt(9 * d);
            while (true)
            {
                double x = normal.Normal(), v = 1 + c * x;
                if (v <= 0)
                {
                    continue;
                }
                v = v * v * v;
                double u = normal.Uniform();
                if (Math.Log(u) < 0.5 * x * x + d - d * v + d * Math.Log(v))
                {
                    return d * v * scale;
                }
            }
        }

        // The weight space view (random Fourier features, Rahimi and Recht 2007) is the reference for a stationary kernel: a realization
        // is mean + sigma sqrt(2/m) sum cos(w_i x + b_i), with w_i drawn from the spectral density of the kernel (1D along the ray).
        // kind 0: squared exponential (Gaussian density), 1: Matern 5/2 (Student t with 5 degrees, over the length scale),
        // 2: rational quadratic (a Gaussian density with a Gamma distributed precision)
        private static void WeightSpaceCrossings(int kind, double sigma, double l, double alpha, GpMean mean, int samples, int seed, double tEnd,
                                                 out double probability, out double[] distances)
        {
            Random random = new Random(seed);
            GpRandom normal = new GpSystemRandom(seed + 1);
            int features = 600;
            double dt = 0.005;
            int steps = (int)(tEnd / dt);
            List<double> hits = new List<double>();
            double[] w = new double[features];
            double[] b = new double[features];
            double[] cosines = new double[features];
            for (int s = 0; s < samples; ++s)
            {
                for (int i = 0; i < features; ++i)
                {
                    if (kind == 0)
                    {
                        w[i] = normal.Normal() / l;
                    }
                    else if (kind == 1)
                    {
                        w[i] = normal.Normal() / Math.Sqrt(ChiSquare(normal, 5) / 5) / l;
                    }
                    else
                    {
                        double precision = Gamma(normal, alpha, 1 / (alpha * l * l));
                        w[i] = normal.Normal() * Math.Sqrt(precision);
                    }
                    b[i] = 2 * Math.PI * random.NextDouble();
                }
                double scale = sigma * Math.Sqrt(2.0 / features);
                double previous = double.NaN, previousT = 0;
                for (int j = 0; j <= steps; ++j)
                {
                    double t = j * dt;
                    double g = 0;
                    for (int i = 0; i < features; ++i)
                    {
                        g += Math.Cos(w[i] * t + b[i]);
                    }
                    double f = mean.Value(new SdfVector(t, 0, 0)) + scale * g;
                    if (f <= 0)
                    {
                        // (the value at the start is not conditioned here: a realization that starts negative has its crossing at 0)
                        hits.Add(j == 0 ? 0 : previousT + previous / (previous - f) * dt);
                        break;
                    }
                    previous = f;
                    previousT = t;
                }
            }
            hits.Sort();
            distances = hits.ToArray();
            probability = (double)distances.Length / samples;
        }

        [TEST("GaussianProcess", "FirstCrossingAgainstWeightSpace")]
        public static void FirstCrossingAgainstWeightSpace()
        {
            double sigma = 0.6, l = 0.5;
            GpMean mean = new GpLinearMean(new SdfVector(-0.1, 0, 0), 1.2);
            GpCovariance[] kernels =
            {
                new GpSquaredExponential(sigma, l, new SdfVector(1, 1, 1)),
                new GpMatern(sigma, l, 5, new SdfVector(1, 1, 1)),
                new GpRationalQuadratic(sigma, l, 2, new SdfVector(1, 1, 1))
            };
            int samples = 20000;
            int refSamples = 4000;
            for (int k = 0; k < kernels.Length; ++k)
            {
                GpMarchSettings settings = new GpMarchSettings();
                Crossings(mean, kernels[k], settings, samples, 7 + k, 6, double.NegativeInfinity, out double pa, out double[] da, out int pointsA);
                WeightSpaceCrossings(k, sigma, l, 2, mean, refSamples, 31 + k, 6, out double pr, out double[] dr);
                double standardError = Math.Sqrt(pr * (1 - pr) / refSamples + pa * (1 - pa) / samples);
                double worstCdf = 0;
                for (double t = 0.25; t < 6; t += 0.25)
                {
                    worstCdf = Math.Max(worstCdf, Math.Abs(Cdf(da, t) / samples - Cdf(dr, t) / refSamples));
                }
                Console.WriteLine("GaussianProcess: kernel " + k + ": crossing probability " + pa + " (online, " + (double)pointsA / samples + " points per ray) vs " + pr +
                                  " (weight space), standard error " + standardError + ", largest difference of the cumulative distributions " + worstCdf);
                // (the weight space has 600 features: its covariance is that of the kernel to about 1/sqrt(600) = 4%, which is also the size of its bias)
                CHECK_LT(Math.Abs(pa - pr), 4 * standardError + 0.02);
                CHECK_LT(worstCdf, 4 * standardError + 0.02);
            }
        }

        private static GpisShape SphereShape(double sigma, double lengthScale, double radius)
        {
            GpisModel model = new GpisModel();
            model.mean = new GpSphereMean(new SdfVector(0, 0, 0), radius);
            model.covariance = new GpSquaredExponential(sigma, lengthScale, new SdfVector(1, 1, 1));
            model.settings = new GpMarchSettings();
            model.bounds = new GpStepBounds(model.mean, model.covariance, model.settings.eta);
            double half = radius + 8 * sigma;
            model.boxMin = new SdfVector(-half, -half, -half);
            model.boxMax = new SdfVector(half, half, half);
            model.snap = 1e-2 * model.bounds.LengthScale;
            Transform identity = new Transform();
            return new GpisShape(model, identity, identity, false);
        }

        // A surface with a small sigma is the sphere of its mean: the hits of the shape are at the distances of the sphere, to a few sigma
        [TEST("GaussianProcess", "ShapeIsTheSphereAtSmallSigma")]
        public static void ShapeIsTheSphereAtSmallSigma()
        {
            double sigma = 0.004;
            GpisShape shape = SphereShape(sigma, 0.5, 1);
            Random random = new Random(11);
            IndependentSampler sampler = new IndependentSampler(1, 5);
            double worst = 0;
            int disagreements = 0, trials = 3000;
            for (int i = 0; i < trials; ++i)
            {
                sampler.StartPixelSample(new Point2i(i, 0), 0);
                GpisRealizations.Begin(sampler);
                double a = 2 * Math.PI * random.NextDouble(), b = Math.Acos(1 - 2 * random.NextDouble());
                Vector3f toward = new Vector3f((Float)(Math.Sin(b) * Math.Cos(a)), (Float)(Math.Sin(b) * Math.Sin(a)), (Float)Math.Cos(b));
                // a ray from outside of the sphere at the distance 3, aimed at a point of the disk of radius 0.95 about the centre
                Point3f from = new Point3f(0, 0, 0) + 3 * toward;
                double aim = 0.95 * Math.Sqrt(random.NextDouble()), phi = 2 * Math.PI * random.NextDouble();
                Vector3f e1 = pbrt.Normalize(pbrt.Cross(toward, new Vector3f(0.3f, 0.5f, 0.8f)));
                Vector3f e2 = pbrt.Cross(toward, e1);
                Point3f target = new Point3f(0, 0, 0) + (Float)(aim * Math.Cos(phi)) * e1 + (Float)(aim * Math.Sin(phi)) * e2;
                Vector3f direction = pbrt.Normalize(target - from);
                double rd = pbrt.Dot(from - new Point3f(0, 0, 0), direction);
                double c = pbrt.Dot(from - new Point3f(0, 0, 0), from - new Point3f(0, 0, 0)) - 1;
                double disc = rd * rd - c;
                pstd.optional<ShapeIntersection> hit = shape.Intersect(new Ray(from, direction), pbrt.Infinity);
                bool analyticHit = disc > 0;
                if (hit && analyticHit)
                {
                    double expected = -rd - Math.Sqrt(disc);
                    worst = Math.Max(worst, Math.Abs(hit.value().tHit - expected));
                }
                else if ((bool)hit != analyticHit)
                {
                    ++disagreements;
                }
                GpisRealizations.End();
            }
            Console.WriteLine("GaussianProcess: the hits of the sphere shape differ from the sphere by at most " + worst + " (sigma " + sigma + "), " + disagreements +
                              " of " + trials + " rays hit it differently");
            CHECK_LT(worst, 12 * sigma);
            CHECK_LT(disagreements, 10);
        }

        // One realization answers the same question the same way (to the tolerance of the march): a ray that hit is hit again at the same
        // distance, a ray that missed is not hit by a second ray along it, and the test of a ray agrees with the intersection
        [TEST("GaussianProcess", "RealizationIsConsistent")]
        public static void RealizationIsConsistent()
        {
            GpisShape shape = SphereShape(0.1, 0.3, 1);
            Random random = new Random(5);
            IndependentSampler sampler = new IndependentSampler(1, 9);
            int trials = 1500, differentHit = 0, differentTest = 0;
            double worst = 0;
            for (int i = 0; i < trials; ++i)
            {
                sampler.StartPixelSample(new Point2i(i, 1), 0);
                GpisRealizations.Begin(sampler);
                Point3f from = new Point3f((Float)(random.NextDouble() * 1.6 - 0.8), (Float)(random.NextDouble() * 1.6 - 0.8), -3);
                Ray ray = new Ray(from, new Vector3f(0, 0, 1));
                pstd.optional<ShapeIntersection> first = shape.Intersect(ray, pbrt.Infinity);
                pstd.optional<ShapeIntersection> second = shape.Intersect(ray, pbrt.Infinity);
                bool visible = shape.IntersectP(ray, pbrt.Infinity);
                if ((bool)first != (bool)second)
                {
                    ++differentHit;
                }
                else if (first)
                {
                    worst = Math.Max(worst, Math.Abs(first.value().tHit - second.value().tHit));
                }
                if (visible != (bool)first)
                {
                    ++differentTest;
                }
                GpisRealizations.End();
            }
            Console.WriteLine("GaussianProcess: asked twice, " + differentHit + " of " + trials + " rays are answered differently, the hits differ by at most " + worst +
                              "; the test of the ray disagrees with the intersection for " + differentTest);
            CHECK_LT(differentHit, trials / 100);
            CHECK_LT(worst, 1e-3);
            CHECK_LT(differentTest, trials / 100);
        }
    }
}
