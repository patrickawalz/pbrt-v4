// (not in pbrt-v4) gaussianprocess.cs: Gaussian processes for Gaussian process implicit surfaces (GPIS).
//
//   Seyb, d'Eon, Bitterli and Jarosz, "From microfacets to participating media: A unified theory of light transport with stochastic
//   geometry" (SIGGRAPH 2024), the function-space sampler, the kernel catalogue and the means;
//   Zhou, Seyb and Zhao, "Adaptive Ray Marching for Rendering Gaussian Process Implicit Surfaces" (SIGGRAPH 2026), the online sampler
//   (sequential conditioning with an incremental Cholesky factor) and the adaptive step of the ray marching.
//
// A process GP(mu, k) gives each point a value f(x), and each direction at a point a derivative. An observation is either: the value at a
// point, or the derivative at a point along a direction. The covariances between observations are the analytic derivatives of the kernel.
// The sign convention is that of both papers: f > 0 is outside, a surface is where f crosses 0, and the mean of a shape is its signed distance.
//
// The sampler (GpConditioner) is the online one: it holds the observations so far with the Cholesky factor of their covariance, and each
// new observation is drawn from its Gaussian distribution given the ones before (O(n^2) to add the n-th), so that a realization is made
// only where the light path asks for it, and every later value of the path is consistent with every earlier one.
//
// Where this differs from the code of the paper (and why):
//   - the covariances are analytic (the code differentiates the kernels with automatic differentiation of the scalar type);
//   - a realization along a ray is not made of a fixed number of points that restart the conditioning every 32 samples: the marching
//     (GpRayMarcher) adds points one at a time, each conditioned on all the points before it, with the step that is the largest for
//     which the probability of missing a zero crossing is at most eta (the supplemental document of the adaptive ray marching paper is
//     not available: Q_eta and C_eta are derived here from the expected number of crossings, Rice's formula, see GpStepBounds);
//   - the derivative at an intersection is the slope of the realization over the final bracket of the root solve, which has been refined
//     to a width that is a fraction of the length scale (the code takes the slope over one step of the grid), and the normal is then
//     drawn from the process conditioned on everything, the whole gradient and not only its component along the ray.
//
// The kernels: squared exponential, rational quadratic, Matern 5/2 and 7/2, periodic, thin plate. The Matern 3/2 kernel has no second
// derivative of the process, so the bound of the step cannot be made for it: it is not offered (the code of the paper has the general
// Matern with Bessel functions; the half-integer orders 5/2 and 7/2 are those that are smooth enough).

using System;
using System.Collections.Generic;

namespace pbrt
{
    // GpRandom Definition: uniform and normal variates
    public abstract class GpRandom
    {
        public abstract double Uniform();

        private bool hasSpare;
        private double spare;

        // (Box-Muller)
        public double Normal()
        {
            if (hasSpare)
            {
                hasSpare = false;
                return spare;
            }
            double u1 = Uniform();
            double u2 = Uniform();
            double radius = Math.Sqrt(-2 * Math.Log(1 - u1));
            double angle = 2 * Math.PI * u2;
            spare = radius * Math.Sin(angle);
            hasSpare = true;
            return radius * Math.Cos(angle);
        }
    }

    // The numbers of a System.Random (the tests)
    public sealed class GpSystemRandom : GpRandom
    {
        public GpSystemRandom(int seed)
        {
            random = new Random(seed);
        }

        public override double Uniform()
        {
            return random.NextDouble();
        }

        private readonly Random random;
    }

    // The numbers of the sampler of the integrator
    public sealed class GpSamplerRandom : GpRandom
    {
        public GpSamplerRandom(Sampler sampler)
        {
            this.sampler = sampler;
        }

        public override double Uniform()
        {
            return Math.Min(0.9999999999, (double)sampler.Get1D());
        }

        private readonly Sampler sampler;
    }

    // GpObservation Definition: the value at a point, or the derivative at a point along a direction
    public readonly struct GpObservation
    {
        public GpObservation(SdfVector p, bool derivative, SdfVector direction)
        {
            this.p = p;
            this.derivative = derivative;
            this.direction = direction;
        }

        public static GpObservation Value(SdfVector p)
        {
            return new GpObservation(p, false, new SdfVector(0, 0, 0));
        }

        public static GpObservation Derivative(SdfVector p, SdfVector direction)
        {
            return new GpObservation(p, true, direction);
        }

        public readonly SdfVector p;
        public readonly bool derivative;
        public readonly SdfVector direction;
    }

    // GpMean Definition
    public abstract class GpMean
    {
        public abstract double Value(SdfVector p);

        public abstract SdfVector Gradient(SdfVector p);

        // The Lipschitz constant of the mean (a bound of the length of its gradient)
        public abstract double Lipschitz();

        // A bound of the Hessian (the largest eigenvalue in size) of the mean over the box [lower, upper]; infinite where there is none
        // (the second order bound of the march of the shape of sparse convolution noise then falls back to the first order one)
        public virtual double HessianBound(SdfVector lower, SdfVector upper)
        {
            return double.PositiveInfinity;
        }

        public double At(in GpObservation o)
        {
            return o.derivative ? SdfVector.Dot(Gradient(o.p), o.direction) : Value(o.p);
        }
    }

    public sealed class GpConstantMean : GpMean
    {
        public GpConstantMean(double offset)
        {
            this.offset = offset;
        }

        public override double Value(SdfVector p)
        {
            return offset;
        }

        public override SdfVector Gradient(SdfVector p)
        {
            return new SdfVector(0, 0, 0);
        }

        public override double Lipschitz()
        {
            return 0;
        }

        public override double HessianBound(SdfVector lower, SdfVector upper)
        {
            return 0;
        }

        private readonly double offset;
    }

    // The signed distance to a sphere (Seyb's "spherical" mean)
    public sealed class GpSphereMean : GpMean
    {
        public GpSphereMean(SdfVector center, double radius)
        {
            this.center = center;
            this.radius = radius;
        }

        public override double Value(SdfVector p)
        {
            return (p - center).Length() - radius;
        }

        public override SdfVector Gradient(SdfVector p)
        {
            SdfVector d = p - center;
            double length = d.Length();
            return length > 0 ? d / length : new SdfVector(0, 0, 1);
        }

        public override double Lipschitz()
        {
            return 1;
        }

        // (the Hessian of the distance to a point has the eigenvalues 1 / distance and 0: the distance to the nearest point of the box)
        public override double HessianBound(SdfVector lower, SdfVector upper)
        {
            double dx = Math.Max(0, Math.Max(lower.x - center.x, center.x - upper.x));
            double dy = Math.Max(0, Math.Max(lower.y - center.y, center.y - upper.y));
            double dz = Math.Max(0, Math.Max(lower.z - center.z, center.z - upper.z));
            double distance = Math.Sqrt(dx * dx + dy * dy + dz * dz);
            return distance > 0 ? 1 / distance : double.PositiveInfinity;
        }

        private readonly SdfVector center;
        private readonly double radius;
    }

    // normal . p + offset (Seyb's "linear" mean: a half space, and with a kernel that has no correlation along the normal, a height field)
    public sealed class GpLinearMean : GpMean
    {
        public GpLinearMean(SdfVector normal, double offset)
        {
            this.normal = normal;
            this.offset = offset;
        }

        public override double Value(SdfVector p)
        {
            return SdfVector.Dot(normal, p) + offset;
        }

        public override SdfVector Gradient(SdfVector p)
        {
            return normal;
        }

        public override double Lipschitz()
        {
            return normal.Length();
        }

        public override double HessianBound(SdfVector lower, SdfVector upper)
        {
            return 0;
        }

        private readonly SdfVector normal;
        private readonly double offset;
    }

    // Any signed distance function of Magi as the mean (Seyb's "procedural" and mesh signed distance means)
    public sealed class GpSdfMean : GpMean
    {
        // lipschitzFactor: what the Lipschitz bound of the field is multiplied by, for a field whose bound is not proven
        public GpSdfMean(SdfNode node, double scale, double lipschitzFactor)
        {
            this.node = node;
            this.scale = scale;
            lipschitz = Math.Abs(scale) * lipschitzFactor * node.Lipschitz();
        }

        public override double Value(SdfVector p)
        {
            return scale * node.Evaluate(p);
        }

        public override SdfVector Gradient(SdfVector p)
        {
            return scale * node.AnalyticGradient(p, 1e-5);
        }

        public override double Lipschitz()
        {
            return lipschitz;
        }

        private readonly SdfNode node;
        private readonly double scale;
        private readonly double lipschitz;
    }

    // GpCovariance Definition
    public abstract class GpCovariance
    {
        // The covariance of two observations
        public abstract double Cov(in GpObservation a, in GpObservation b);

        // The variance of a value, of a derivative along a unit direction, and of the second derivative along it (stationary bounds: the
        // largest over the space)
        public abstract double ValueStdDev();

        public abstract double DerivativeStdDev();

        // Infinite where the process has no second derivative
        public abstract double SecondDerivativeStdDev();

        public double Variance(in GpObservation a)
        {
            return Cov(a, a);
        }
    }

    // StationaryGpCovariance Definition: k(x, y) = kappa(s), s = sum of aniso_i (x_i - y_i)^2
    public abstract class StationaryGpCovariance : GpCovariance
    {
        protected StationaryGpCovariance(SdfVector aniso)
        {
            this.aniso = aniso;
        }

        // kappa and its first and second derivatives with respect to s
        protected abstract void Kappa(double s, out double k0, out double k1, out double k2);

        public override double Cov(in GpObservation a, in GpObservation b)
        {
            SdfVector d = a.p - b.p;
            double s = aniso.x * d.x * d.x + aniso.y * d.y * d.y + aniso.z * d.z * d.z;
            Kappa(s, out double k0, out double k1, out double k2);
            if (!a.derivative && !b.derivative)
            {
                return k0;
            }
            // (the gradient of s with respect to x is 2 aniso d)
            SdfVector gs = new SdfVector(2 * aniso.x * d.x, 2 * aniso.y * d.y, 2 * aniso.z * d.z);
            if (a.derivative && !b.derivative)
            {
                return k1 * SdfVector.Dot(gs, a.direction);
            }
            if (!a.derivative && b.derivative)
            {
                return -k1 * SdfVector.Dot(gs, b.direction);
            }
            double uv = aniso.x * a.direction.x * b.direction.x + aniso.y * a.direction.y * b.direction.y + aniso.z * a.direction.z * b.direction.z;
            return -(2 * k1 * uv + k2 * SdfVector.Dot(gs, a.direction) * SdfVector.Dot(gs, b.direction));
        }

        // The scale of a unit direction: sum of aniso_i u_i^2
        private double AlongUnit()
        {
            // (the largest over the directions: the largest weight)
            return Math.Max(aniso.x, Math.Max(aniso.y, aniso.z));
        }

        public override double ValueStdDev()
        {
            Kappa(0, out double k0, out double k1, out double k2);
            return Math.Sqrt(k0);
        }

        public override double DerivativeStdDev()
        {
            Kappa(0, out double k0, out double k1, out double k2);
            return Math.Sqrt(Math.Max(0, -2 * AlongUnit() * k1));
        }

        public override double SecondDerivativeStdDev()
        {
            Kappa(0, out double k0, out double k1, out double k2);
            if (double.IsInfinity(k2) || double.IsNaN(k2))
            {
                return double.PositiveInfinity;
            }
            return Math.Sqrt(Math.Max(0, 12 * AlongUnit() * AlongUnit() * k2));
        }

        protected readonly SdfVector aniso;
    }

    // exp(-s / 2 l^2): the kernel of the radial basis functions
    public sealed class GpSquaredExponential : StationaryGpCovariance
    {
        public GpSquaredExponential(double sigma, double lengthScale, SdfVector aniso) : base(aniso)
        {
            variance = sigma * sigma;
            l2 = lengthScale * lengthScale;
        }

        protected override void Kappa(double s, out double k0, out double k1, out double k2)
        {
            k0 = variance * Math.Exp(-s / (2 * l2));
            k1 = -k0 / (2 * l2);
            k2 = k0 / (4 * l2 * l2);
        }

        private readonly double variance, l2;
    }

    // (1 + s / 2 a l^2)^-a
    public sealed class GpRationalQuadratic : StationaryGpCovariance
    {
        public GpRationalQuadratic(double sigma, double lengthScale, double a, SdfVector aniso) : base(aniso)
        {
            variance = sigma * sigma;
            l2 = lengthScale * lengthScale;
            this.a = a;
        }

        protected override void Kappa(double s, out double k0, out double k1, out double k2)
        {
            double u = 1 + s / (2 * a * l2);
            k0 = variance * Math.Pow(u, -a);
            k1 = -variance / (2 * l2) * Math.Pow(u, -a - 1);
            k2 = variance * (a + 1) / (4 * a * l2 * l2) * Math.Pow(u, -a - 2);
        }

        private readonly double variance, l2, a;
    }

    // The Matern kernels of order 5/2 and 7/2 (r = sqrt(s) / l)
    public sealed class GpMatern : StationaryGpCovariance
    {
        public GpMatern(double sigma, double lengthScale, int twiceOrder, SdfVector aniso) : base(aniso)
        {
            if (twiceOrder != 5 && twiceOrder != 7)
            {
                throw new ArgumentException("The Matern kernel is offered for the orders 5/2 and 7/2 (3/2 has no second derivative of the process)");
            }
            variance = sigma * sigma;
            l = lengthScale;
            this.twiceOrder = twiceOrder;
        }

        protected override void Kappa(double s, out double k0, out double k1, out double k2)
        {
            double r = Math.Sqrt(Math.Max(0, s)) / l;
            double l2 = l * l;
            if (twiceOrder == 5)
            {
                double a = Math.Sqrt(5.0);
                double e = Math.Exp(-a * r);
                k0 = variance * (1 + a * r + 5 * r * r / 3) * e;
                k1 = -5 * variance * (1 + a * r) * e / (6 * l2);
                k2 = 25 * variance * e / (12 * l2 * l2);
            }
            else
            {
                double a = Math.Sqrt(7.0);
                double e = Math.Exp(-a * r);
                k0 = variance * (1 + a * r + 14 * r * r / 5 + 7 * a * r * r * r / 15) * e;
                k1 = -7 * variance * (3 + 3 * a * r + 7 * r * r) * e / (30 * l2);
                k2 = 49 * variance * (1 + a * r) * e / (60 * l2 * l2);
            }
        }

        private readonly double variance, l;
        private readonly int twiceOrder;
    }

    // exp(-2 sin^2(pi w sqrt(s)) / l^2): the periodic kernel (w the frequency)
    public sealed class GpPeriodic : StationaryGpCovariance
    {
        public GpPeriodic(double sigma, double lengthScale, double frequency, SdfVector aniso) : base(aniso)
        {
            variance = sigma * sigma;
            l2 = lengthScale * lengthScale;
            w = frequency;
        }

        protected override void Kappa(double s, out double k0, out double k1, out double k2)
        {
            double pw = Math.PI * w;
            if (s < 1e-6 / (pw * pw))
            {
                // (the series of exp(-A s + B s^2): the derivatives by r are not defined at 0)
                double A = 2 * pw * pw / l2;
                double B = 2 * pw * pw * pw * pw / (3 * l2);
                k0 = variance * Math.Exp(-A * s + B * s * s);
                double g = -A + 2 * B * s;
                k1 = k0 * g;
                k2 = k0 * (g * g + 2 * B);
                return;
            }
            double r = Math.Sqrt(s);
            double sin = Math.Sin(pw * r), cos = Math.Cos(pw * r);
            k0 = variance * Math.Exp(-2 * sin * sin / l2);
            // g(r) = -2 sin^2(pw r) / l^2; g_r = -2 pw sin(2 pw r) / l^2; g_rr = -4 pw^2 cos(2 pw r) / l^2
            double gr = -2 * pw * Math.Sin(2 * pw * r) / l2;
            double grr = -4 * pw * pw * Math.Cos(2 * pw * r) / l2;
            double kr = k0 * gr;
            double krr = k0 * (gr * gr + grr);
            k1 = kr / (2 * r);
            k2 = (krr - kr / r) / (4 * s);
        }

        private readonly double variance, l2, w;
    }

    // 2 s^(3/2) - 3 R s + R^3, for distances up to R: the thin plate kernel. It has no second derivative of the process, so the bound of
    // the step is not available and the marching uses its smallest step (see GpRayMarcher).
    public sealed class GpThinPlate : StationaryGpCovariance
    {
        public GpThinPlate(double sigma, double radius, SdfVector aniso) : base(aniso)
        {
            variance = sigma * sigma;
            R = radius;
        }

        protected override void Kappa(double s, out double k0, out double k1, out double k2)
        {
            double root = Math.Sqrt(Math.Max(s, 1e-24));
            k0 = variance * (2 * s * root - 3 * R * s + R * R * R);
            k1 = variance * (3 * root - 3 * R);
            k2 = double.PositiveInfinity;
        }

        private readonly double variance, R;
    }

    // GpConditioner Definition: the online sampler. Observations with their values, the Cholesky factor of their covariance, and
    // the new observation drawn from its distribution given the ones before.
    public sealed class GpConditioner
    {
        public GpConditioner(GpMean mean, GpCovariance covariance)
        {
            this.mean = mean;
            this.covariance = covariance;
            observations = new List<GpObservation>();
            factor = new List<double[]>();
            whitened = new List<double>();
            jitter = 1e-10 * covariance.ValueStdDev() * covariance.ValueStdDev() + 1e-300;
        }

        public GpMean Mean { get { return mean; } }

        public GpCovariance Covariance { get { return covariance; } }

        public int Count { get { return observations.Count; } }

        public GpObservation Observation(int i)
        {
            return observations[i];
        }

        // A copy: the shadow rays of a path are made with the history of the path without changing it
        public GpConditioner Clone()
        {
            GpConditioner copy = new GpConditioner(mean, covariance);
            copy.observations.AddRange(observations);
            for (int i = 0; i < factor.Count; ++i)
            {
                copy.factor.Add((double[])factor[i].Clone());
            }
            copy.whitened.AddRange(whitened);
            return copy;
        }

        // beta = L^-1 k(X, o), returned together with the mean and variance of o given the observations
        public void Predict(in GpObservation o, double[] beta, out double predictedMean, out double predictedVariance)
        {
            int n = observations.Count;
            double kk = covariance.Cov(o, o);
            double m = mean.At(o);
            double bb = 0, bz = 0;
            for (int i = 0; i < n; ++i)
            {
                double sum = covariance.Cov(observations[i], o);
                double[] row = factor[i];
                for (int j = 0; j < i; ++j)
                {
                    sum -= row[j] * beta[j];
                }
                beta[i] = sum / row[i];
                bb += beta[i] * beta[i];
                bz += beta[i] * whitened[i];
            }
            predictedMean = m + bz;
            predictedVariance = Math.Max(0, kk - bb);
            lastVariance = kk;
            lastBetaSquared = bb;
        }

        private double lastVariance, lastBetaSquared;

        // Add an observation with a given value (a point of the path that is known: a vertex has f = 0)
        public void Add(in GpObservation o, double value)
        {
            double[] beta = new double[observations.Count + 1];
            Predict(o, beta, out double predictedMean, out double predictedVariance);
            Commit(o, beta, predictedMean, predictedVariance, value);
        }

        private void Commit(in GpObservation o, double[] beta, double predictedMean, double predictedVariance, double value)
        {
            int n = observations.Count;
            // (the diagonal of the factor: the variance given the others, with the jitter that keeps the factor definite where the point
            // is determined by the others: a point added twice, or a point that the others fix)
            double diagonal2 = Math.Max(predictedVariance, 0) + jitter;
            double diagonal = Math.Sqrt(diagonal2);
            double[] row = new double[n + 1];
            for (int j = 0; j < n; ++j)
            {
                row[j] = beta[j];
            }
            row[n] = diagonal;
            factor.Add(row);
            observations.Add(o);
            whitened.Add((value - predictedMean) / diagonal);
        }

        // Draw an observation given the ones before it, and keep it
        public double Sample(in GpObservation o, GpRandom random)
        {
            double[] beta = new double[observations.Count + 1];
            Predict(o, beta, out double predictedMean, out double predictedVariance);
            double value = predictedMean + Math.Sqrt(predictedVariance) * random.Normal();
            Commit(o, beta, predictedMean, predictedVariance, value);
            return value;
        }

        // The value at a point drawn above a floor (a start in free space: the process is known to be outside), by the inverse of the
        // truncated normal; kept
        public double SampleAbove(in GpObservation o, double floor, GpRandom random)
        {
            double[] beta = new double[observations.Count + 1];
            Predict(o, beta, out double predictedMean, out double predictedVariance);
            double sigma = Math.Sqrt(predictedVariance);
            double value;
            if (sigma < 1e-12)
            {
                value = Math.Max(predictedMean, floor);
            }
            else
            {
                double a = (floor - predictedMean) / sigma;
                double lower = GpMath.NormalCdf(a);
                double u = lower + (1 - lower) * random.Uniform();
                value = predictedMean + sigma * GpMath.NormalQuantile(Math.Min(u, 1 - 1e-15));
                value = Math.Max(value, floor);
            }
            Commit(o, beta, predictedMean, predictedVariance, value);
            return value;
        }

        // The distribution of an observation given the ones before it (nothing is kept)
        public void Distribution(in GpObservation o, out double predictedMean, out double predictedVariance)
        {
            double[] beta = new double[observations.Count + 1];
            Predict(o, beta, out predictedMean, out predictedVariance);
        }

        private readonly GpMean mean;
        private readonly GpCovariance covariance;
        private readonly List<GpObservation> observations;
        private readonly List<double[]> factor;
        // (z = L^-1 (y - mu), one entry for each observation)
        private readonly List<double> whitened;
        private readonly double jitter;
    }

    public static class GpMath
    {
        public static double NormalCdf(double x)
        {
            return 0.5 * (1 + Erf(x / Math.Sqrt(2)));
        }

        public static double NormalTail(double x)
        {
            return 0.5 * Erfc(x / Math.Sqrt(2));
        }

        // The inverse of the standard normal distribution (Acklam's rational approximation, refined by one step of Newton)
        public static double NormalQuantile(double p)
        {
            if (p <= 0)
            {
                return double.NegativeInfinity;
            }
            if (p >= 1)
            {
                return double.PositiveInfinity;
            }
            double[] a = { -3.969683028665376e+01, 2.209460984245205e+02, -2.759285104469687e+02, 1.383577518672690e+02, -3.066479806614716e+01, 2.506628277459239e+00 };
            double[] b = { -5.447609879822406e+01, 1.615858368580409e+02, -1.556989798598866e+02, 6.680131188771972e+01, -1.328068155288572e+01 };
            double[] c = { -7.784894002430293e-03, -3.223964580411365e-01, -2.400758277161838e+00, -2.549732539343734e+00, 4.374664141464968e+00, 2.938163982698783e+00 };
            double[] d = { 7.784695709041462e-03, 3.224671290700398e-01, 2.445134137142996e+00, 3.754408661907416e+00 };
            double low = 0.02425, high = 1 - low;
            double x;
            if (p < low)
            {
                double q = Math.Sqrt(-2 * Math.Log(p));
                x = (((((c[0] * q + c[1]) * q + c[2]) * q + c[3]) * q + c[4]) * q + c[5]) / ((((d[0] * q + d[1]) * q + d[2]) * q + d[3]) * q + 1);
            }
            else if (p <= high)
            {
                double q = p - 0.5, r = q * q;
                x = (((((a[0] * r + a[1]) * r + a[2]) * r + a[3]) * r + a[4]) * r + a[5]) * q / (((((b[0] * r + b[1]) * r + b[2]) * r + b[3]) * r + b[4]) * r + 1);
            }
            else
            {
                double q = Math.Sqrt(-2 * Math.Log(1 - p));
                x = -(((((c[0] * q + c[1]) * q + c[2]) * q + c[3]) * q + c[4]) * q + c[5]) / ((((d[0] * q + d[1]) * q + d[2]) * q + d[3]) * q + 1);
            }
            double e = NormalCdf(x) - p;
            double u = e * Math.Sqrt(2 * Math.PI) * Math.Exp(x * x / 2);
            return x - u / (1 + x * u / 2);
        }

        public static double Erf(double x)
        {
            return pbrt.Erf(x);
        }

        public static double Erfc(double x)
        {
            return pbrt.Erfc(x);
        }
    }
}
