// (not in pbrt-v4) sparseconv.cs
//
// Sparse convolution noise as a Gaussian process (Xu, Bitterli, d'Eon and Jarosz, "Practical Gaussian Process Implicit Surfaces with Sparse
// Convolutions", SIGGRAPH Asia 2025; the reference code is their Tungsten fork, src/core/math/SparseConvolutionNoise.cpp and GPFunctions.cpp).
//
// The noise psi(p) = sum_i w_i h(p - s_i) is the convolution of a sparse random impulse process with a compact kernel h (Algorithm 1 of the
// paper). The impulses are generated on the fly: a grid has a cell as wide as the support of the kernel, every cell has a fixed number of
// impulses at random places with random weights, and a cell is seeded by a hash of its index and of the seed of the realization, so a
// realization is a function of the position and of the seed alone: psi(p, seed) is evaluated anywhere, in any order, at O(1) cost, together
// with its exact gradient. With the weights of unit variance and the division by sqrt(lambda int h^2) the covariance of psi is the
// autocorrelation of h (equation 10 of the paper), and psi converges to the Gaussian process of that covariance as the number of impulses grows.
//
// What is here, of what the code of the paper has:
//   - the isotropic space (the "isotropic_3D_sampling" of the code): the world is mapped by a matrix M into the space where the kernel is
//     isotropic, the noise is made there and the gradient is mapped back by M^T, which gives the anisotropic squared exponential kernels;
//   - the kernels with a splatting kernel: squared exponential, Matern with the orders 1/2, 3/2 and 5/2, Gabor (isotropic and anisotropic);
//   - the weights of the released code (Bernoulli, plus or minus one) or those of Algorithm 1 of the paper (normal), a fixed number of
//     impulses per cell (Tavernier et al. 2019, as the code does);
//   - the non-stationary squared exponential kernel with a length scale, an amplitude and an anisotropy matrix that depend on the position
//     (the "procedural non-stationary" covariance of the code), evaluated in the world space, with the multi-resolution noise of Lagae et al. 2011
//     for the fields that vary in the scale only.
//
// Where this differs from the code (and why):
//   - the gradient of a non-stationary field is the gradient of the field that is defined, that is with the derivatives of the length scale, of
//     the amplitude and of the normalisation (central differences of the value, with a step that is a small fraction of the kernel): the code takes
//     the gradient of the splat kernel only, which is not the gradient of its value where the fields vary, and so would bias the normals;
//   - the default radius of the support of the squared exponential kernel is four standard deviations of the splat (the code: three), the
//     truncation of the kernel changes the covariance by a relative amount of the order of exp(-radius^2 / 4);
//   - the Matern kernels have a support that is a multiple of their length scale (the code: three units of length, whatever the scale);
//   - the bounds of the ray march are rigorous (see ScGpisShape): they are made of the weights that the realization actually has.

using System;
using System.Collections.Generic;

namespace pbrt
{
    // ScMatrix3 Definition: a 3x3 matrix of doubles
    public readonly struct ScMatrix3
    {
        public readonly double m00, m01, m02, m10, m11, m12, m20, m21, m22;

        public ScMatrix3(double m00, double m01, double m02, double m10, double m11, double m12, double m20, double m21, double m22)
        {
            this.m00 = m00;
            this.m01 = m01;
            this.m02 = m02;
            this.m10 = m10;
            this.m11 = m11;
            this.m12 = m12;
            this.m20 = m20;
            this.m21 = m21;
            this.m22 = m22;
        }

        public static ScMatrix3 Identity
        {
            get { return new ScMatrix3(1, 0, 0, 0, 1, 0, 0, 0, 1); }
        }

        public static ScMatrix3 Diagonal(double x, double y, double z)
        {
            return new ScMatrix3(x, 0, 0, 0, y, 0, 0, 0, z);
        }

        public SdfVector Multiply(SdfVector v)
        {
            return new SdfVector(m00 * v.x + m01 * v.y + m02 * v.z, m10 * v.x + m11 * v.y + m12 * v.z, m20 * v.x + m21 * v.y + m22 * v.z);
        }

        public SdfVector MultiplyTranspose(SdfVector v)
        {
            return new SdfVector(m00 * v.x + m10 * v.y + m20 * v.z, m01 * v.x + m11 * v.y + m21 * v.z, m02 * v.x + m12 * v.y + m22 * v.z);
        }

        public ScMatrix3 Transpose()
        {
            return new ScMatrix3(m00, m10, m20, m01, m11, m21, m02, m12, m22);
        }

        public ScMatrix3 Multiply(ScMatrix3 b)
        {
            return new ScMatrix3(m00 * b.m00 + m01 * b.m10 + m02 * b.m20, m00 * b.m01 + m01 * b.m11 + m02 * b.m21, m00 * b.m02 + m01 * b.m12 + m02 * b.m22,
                                 m10 * b.m00 + m11 * b.m10 + m12 * b.m20, m10 * b.m01 + m11 * b.m11 + m12 * b.m21, m10 * b.m02 + m11 * b.m12 + m12 * b.m22,
                                 m20 * b.m00 + m21 * b.m10 + m22 * b.m20, m20 * b.m01 + m21 * b.m11 + m22 * b.m21, m20 * b.m02 + m21 * b.m12 + m22 * b.m22);
        }

        public ScMatrix3 Scaled(double s)
        {
            return new ScMatrix3(m00 * s, m01 * s, m02 * s, m10 * s, m11 * s, m12 * s, m20 * s, m21 * s, m22 * s);
        }

        public double Determinant()
        {
            return m00 * (m11 * m22 - m12 * m21) - m01 * (m10 * m22 - m12 * m20) + m02 * (m10 * m21 - m11 * m20);
        }

        public ScMatrix3 Inverse()
        {
            double det = Determinant();
            if (det == 0)
            {
                throw new ArgumentException("A singular matrix has no inverse.");
            }
            double inv = 1 / det;
            return new ScMatrix3((m11 * m22 - m12 * m21) * inv, (m02 * m21 - m01 * m22) * inv, (m01 * m12 - m02 * m11) * inv,
                                 (m12 * m20 - m10 * m22) * inv, (m00 * m22 - m02 * m20) * inv, (m02 * m10 - m00 * m12) * inv,
                                 (m10 * m21 - m11 * m20) * inv, (m01 * m20 - m00 * m21) * inv, (m00 * m11 - m01 * m10) * inv);
        }

        // An upper bound of the largest singular value (the Frobenius norm)
        public double NormBound()
        {
            return Math.Sqrt(m00 * m00 + m01 * m01 + m02 * m02 + m10 * m10 + m11 * m11 + m12 * m12 + m20 * m20 + m21 * m21 + m22 * m22);
        }
    }

    // ScRandom Definition: a PCG32 generator, seeded by a hash (the impulses of a cell)
    public struct ScRandom
    {
        private ulong state;
        private const ulong Increment = 1442695040888963407UL;

        public ScRandom(ulong seed)
        {
            state = 0;
            Step();
            state += seed;
            Step();
        }

        private void Step()
        {
            state = state * 6364136223846793005UL + Increment;
        }

        public uint NextUInt()
        {
            ulong old = state;
            Step();
            uint xorShifted = (uint)(((old >> 18) ^ old) >> 27);
            int rotation = (int)(old >> 59);
            return (xorShifted >> rotation) | (xorShifted << ((-rotation) & 31));
        }

        // A float in [0, 1) with 24 bits
        public double Next()
        {
            return (NextUInt() >> 8) * (1.0 / 16777216.0);
        }

        public double NextNormal()
        {
            double u1 = Next(), u2 = Next();
            return Math.Sqrt(-2 * Math.Log(1 - u1)) * Math.Cos(2 * Math.PI * u2);
        }

        public static ulong Hash(uint a, uint b, uint c, uint seed)
        {
            ulong h = 0x9e3779b97f4a7c15UL;
            h = Mix(h ^ a);
            h = Mix(h ^ ((ulong)b << 21) ^ b);
            h = Mix(h ^ ((ulong)c << 42) ^ c);
            h = Mix(h ^ ((ulong)seed * 0xff51afd7ed558ccdUL));
            return h;
        }

        private static ulong Mix(ulong h)
        {
            h ^= h >> 33;
            h *= 0xff51afd7ed558ccdUL;
            h ^= h >> 33;
            h *= 0xc4ceb9fe1a85ec53UL;
            h ^= h >> 33;
            return h;
        }
    }

    public enum ScWeights
    {
        Bernoulli,
        Normal
    }

    // ScKernel Definition: the splatting kernel h of a covariance, in the space where it is isotropic. Value and Gradient are those of h at the offset x.
    public abstract class ScKernel
    {
        public abstract double Value(SdfVector x);

        public abstract SdfVector Gradient(SdfVector x);

        // The integral of h^2 over the space (the normalisation of the noise)
        public abstract double IntegralSquared();

        // The largest length of the gradient of h, and the largest eigenvalue size of its Hessian (infinity where they are not bounded)
        public abstract double MaximumGradient();

        // The largest length of the gradient of h at the distances of at least rMin from the impulse (for the bound of a segment: the impulses that are far from it
        // count for less); the largest of all where the kernel has no such closed form
        public virtual double MaximumGradientBeyond(double rMin)
        {
            return MaximumGradient();
        }

        public abstract double MaximumHessian();

        // The largest eigenvalue in size of the Hessian of h at the distances of at least rMin from the impulse (infinite where it is not bounded)
        public virtual double MaximumHessianBeyond(double rMin)
        {
            return double.PositiveInfinity;
        }

        // The radius of the support of the splat, in the units of the space of the kernel, for a number of the units of its scale
        public abstract double Radius(double kernelScale);

        // The value of a radial kernel at the radius of its support, which is subtracted so that the truncated kernel is continuous (0 where the
        // kernel is not radial or is singular: the cut is then not continuous)
        public virtual double Edge(double radius)
        {
            return 0;
        }

        // The autocovariance of the unit noise at the distance r in the kernel space (the covariance that the noise has), by numerical integration
        // in the tests; the analytic one where there is one
        public abstract double Covariance(double distance);

        // The second derivative of the covariance at 0 (the variance of one component of the gradient of the unit noise)
        public abstract double GradientVariance();

        // The first and second derivative of the covariance along the distance (NaN where the kernel has no closed form of them), and the largest of
        // each in size: what the conditioning of a realization on the value and the gradient at a point needs (the ensemble of the next event estimation)
        public virtual double CovarianceDerivative(double distance)
        {
            return double.NaN;
        }

        public virtual double CovarianceSecondDerivative(double distance)
        {
            return double.NaN;
        }

        public virtual double CovarianceDerivativeMaximum()
        {
            return double.NaN;
        }

        public virtual double CovarianceSecondDerivativeMaximum()
        {
            return double.NaN;
        }

        // The largest value of r^power exp(-c r^2) for r >= rMin (the profile rises up to r = sqrt(power / (2 c)) and falls after it)
        protected static double GaussianPowerBeyond(int power, double c, double rMin)
        {
            double start = Math.Max(rMin, 0);
            double peak = power == 0 ? 0 : Math.Sqrt(power / (2 * c));
            double r = Math.Max(start, peak);
            return Math.Pow(r, power) * Math.Exp(-c * r * r);
        }

        // The largest value of a radial profile on [0, radius] (to bound a kernel that has no closed form of its maxima)
        protected static double RadialMaximum(Func<double, double> profile, double radius)
        {
            double best = 0;
            int steps = 20000;
            for (int i = 0; i <= steps; ++i)
            {
                best = Math.Max(best, Math.Abs(profile(radius * i / steps)));
            }
            return best * 1.02;
        }
    }

    // exp(-|x|^2 / 2): its autocorrelation is exp(-|x|^2 / 4) (times a constant), which is the squared exponential covariance with the length scale
    // sqrt(2) after the isotropic space has been scaled by the length scale over sqrt(2)
    public sealed class ScSquaredExponentialKernel : ScKernel
    {
        public override double Value(SdfVector x)
        {
            return Math.Exp(-0.5 * x.LengthSquared());
        }

        public override SdfVector Gradient(SdfVector x)
        {
            return -Math.Exp(-0.5 * x.LengthSquared()) * x;
        }

        public override double IntegralSquared()
        {
            return Math.Pow(Math.PI, 1.5);
        }

        public override double MaximumGradient()
        {
            return Math.Exp(-0.5);
        }

        // (the eigenvalues of the Hessian of exp(-r^2 / 2) are (r^2 - 1) exp(-r^2 / 2) along the radius and -exp(-r^2 / 2) across it)
        public override double MaximumHessianBeyond(double rMin)
        {
            double across = Math.Exp(-0.5 * rMin * rMin);
            double along = rMin >= Math.Sqrt(3) ? (rMin * rMin - 1) * Math.Exp(-0.5 * rMin * rMin) : 2 * Math.Exp(-1.5);
            return rMin < 1 ? 1 : Math.Max(across, along);
        }

        // (r exp(-r^2 / 2) rises until r = 1 and falls after it)
        public override double MaximumGradientBeyond(double rMin)
        {
            return rMin >= 1 ? rMin * Math.Exp(-0.5 * rMin * rMin) : Math.Exp(-0.5);
        }

        public override double MaximumHessian()
        {
            return 1;
        }

        public override double Radius(double kernelScale)
        {
            return kernelScale;
        }

        public override double Edge(double radius)
        {
            return Math.Exp(-0.5 * radius * radius);
        }

        public override double Covariance(double distance)
        {
            return Math.Exp(-0.25 * distance * distance);
        }

        public override double GradientVariance()
        {
            return 0.5;
        }

        // c(r) = exp(-r^2 / 4): c' = -r / 2 c, c'' = (r^2 / 4 - 1 / 2) c; the largest |c'| is at r = sqrt 2 and the largest |c''| at 0
        public override double CovarianceDerivative(double distance)
        {
            return -0.5 * distance * Math.Exp(-0.25 * distance * distance);
        }

        public override double CovarianceSecondDerivative(double distance)
        {
            return (0.25 * distance * distance - 0.5) * Math.Exp(-0.25 * distance * distance);
        }

        public override double CovarianceDerivativeMaximum()
        {
            return 0.5 * Math.Sqrt(2) * Math.Exp(-0.5);
        }

        public override double CovarianceSecondDerivativeMaximum()
        {
            return 0.5;
        }
    }

    // The Matern kernels as a convolution of white noise: the order 1/2 (exp(-a r) / r), 3/2 (K0(a r)) and 5/2 (exp(-a r)) with a = sqrt(2 nu) / l
    public sealed class ScMaternKernel : ScKernel
    {
        public ScMaternKernel(double order, double lengthScale)
        {
            if (order != 0.5 && order != 1.5 && order != 2.5)
            {
                throw new ArgumentException("The Matern kernel is offered for the orders 1/2, 3/2 and 5/2.");
            }
            this.order = order;
            this.lengthScale = lengthScale;
            rate = Math.Sqrt(2 * order) / lengthScale;
        }

        public double Order { get { return order; } }

        public double LengthScale { get { return lengthScale; } }

        public override double Value(SdfVector x)
        {
            double r = x.Length();
            if (order == 0.5)
            {
                return Math.Exp(-rate * r) / r;
            }
            if (order == 1.5)
            {
                return ScSpecial.BesselK0(rate * r);
            }
            return Math.Exp(-rate * r);
        }

        public override SdfVector Gradient(SdfVector x)
        {
            double r = x.Length();
            if (!(r > 0))
            {
                return new SdfVector(0, 0, 0);
            }
            double radial;
            if (order == 0.5)
            {
                radial = -Math.Exp(-rate * r) * (1 / (r * r) + rate / r);
            }
            else if (order == 1.5)
            {
                radial = -rate * ScSpecial.BesselK1(rate * r);
            }
            else
            {
                radial = -rate * Math.Exp(-rate * r);
            }
            return (radial / r) * x;
        }

        // int h^2: 2 pi / a for order 1/2; (pi / a)^3 / 24 times a constant for 3/2 and pi / (a^3 ...) for 5/2 (the constants of the code, in the units of l)
        public override double IntegralSquared()
        {
            if (order == 0.5)
            {
                return 2 * Math.PI * lengthScale;
            }
            if (order == 1.5)
            {
                return Math.Pow(Math.PI * lengthScale, 3) / (24 * Math.Sqrt(3));
            }
            return Math.PI * Math.Pow(lengthScale, 3) / (5 * Math.Sqrt(5));
        }

        public override double MaximumGradient()
        {
            if (order == 2.5)
            {
                return rate;
            }
            return double.PositiveInfinity;
        }

        public override double MaximumGradientBeyond(double rMin)
        {
            return order == 2.5 ? rate * Math.Exp(-rate * rMin) : double.PositiveInfinity;
        }

        // (exp(-a r): a^2 exp(-a r) along the radius and a exp(-a r) / r across it)
        public override double MaximumHessianBeyond(double rMin)
        {
            if (order != 2.5 || !(rMin > 0))
            {
                return double.PositiveInfinity;
            }
            return Math.Max(rate * rate, rate / rMin) * Math.Exp(-rate * rMin);
        }

        public override double MaximumHessian()
        {
            return double.PositiveInfinity;
        }

        public override double Radius(double kernelScale)
        {
            return 2 * kernelScale * lengthScale / Math.Sqrt(2 * order);
        }

        public override double Edge(double radius)
        {
            return order == 2.5 ? Math.Exp(-rate * radius) : 0;
        }

        public override double Covariance(double distance)
        {
            double s = Math.Sqrt(2 * order) * distance / lengthScale;
            if (s < 1e-12)
            {
                return 1;
            }
            if (order == 0.5)
            {
                return Math.Exp(-s);
            }
            if (order == 1.5)
            {
                return (1 + s) * Math.Exp(-s);
            }
            return (1 + s + s * s / 3) * Math.Exp(-s);
        }

        public override double GradientVariance()
        {
            if (order == 0.5)
            {
                return double.PositiveInfinity;
            }
            if (order == 1.5)
            {
                return double.PositiveInfinity;
            }
            return 5.0 / (3 * lengthScale * lengthScale);
        }

        // For the order 5/2, c(r) = (1 + t + t^2 / 3) exp(-t) with t = sqrt 5 r / l: c' = -sqrt 5 / l (t / 3) (1 + t) exp(-t) (largest in size at t = (1 + sqrt 5) / 2),
        // c'' = -5 / (3 l^2) (1 + t - t^2) exp(-t) (largest in size at 0)
        public override double CovarianceDerivative(double distance)
        {
            if (order != 2.5)
            {
                return double.NaN;
            }
            double t = Math.Sqrt(5) * distance / lengthScale;
            return -Math.Sqrt(5) / lengthScale * (t / 3) * (1 + t) * Math.Exp(-t);
        }

        public override double CovarianceSecondDerivative(double distance)
        {
            if (order != 2.5)
            {
                return double.NaN;
            }
            double t = Math.Sqrt(5) * distance / lengthScale;
            return -5 / (3 * lengthScale * lengthScale) * (1 + t - t * t) * Math.Exp(-t);
        }

        public override double CovarianceDerivativeMaximum()
        {
            if (order != 2.5)
            {
                return double.NaN;
            }
            double t = 0.5 * (1 + Math.Sqrt(5));
            return Math.Sqrt(5) / lengthScale * (t / 3) * (1 + t) * Math.Exp(-t);
        }

        public override double CovarianceSecondDerivativeMaximum()
        {
            return order == 2.5 ? 5 / (3 * lengthScale * lengthScale) : double.NaN;
        }

        private readonly double order, lengthScale, rate;
    }

    // exp(-pi a^2 |x|^2) cos(2 pi f omega . x) (Gabor noise, anisotropic: the frequency has a direction)
    public sealed class ScGaborAnisotropicKernel : ScKernel
    {
        public ScGaborAnisotropicKernel(double a, double frequency, SdfVector direction)
        {
            this.a = a;
            this.frequency = frequency;
            omega = direction.Normalized();
        }

        public override double Value(SdfVector x)
        {
            return Math.Exp(-Math.PI * a * a * x.LengthSquared()) * Math.Cos(2 * Math.PI * frequency * SdfVector.Dot(omega, x));
        }

        public override SdfVector Gradient(SdfVector x)
        {
            double envelope = Math.Exp(-Math.PI * a * a * x.LengthSquared());
            double phase = 2 * Math.PI * frequency * SdfVector.Dot(omega, x);
            return (-envelope * Math.Sin(phase) * 2 * Math.PI * frequency) * omega + (-Math.Cos(phase) * envelope * 2 * Math.PI * a * a) * x;
        }

        public override double IntegralSquared()
        {
            return Math.Pow(1 / a, 3) * (1 + Math.Exp(-2 * Math.PI * frequency * frequency / (a * a))) / (4 * Math.Sqrt(2));
        }

        public override double MaximumGradient()
        {
            double radius = Radius(3);
            return 2 * Math.PI * frequency + 2 * Math.PI * a * a * radius * 1.0;
        }

        public override double MaximumHessian()
        {
            double radius = Radius(3);
            double w = 2 * Math.PI * frequency;
            double q = 2 * Math.PI * a * a;
            return w * w + 2 * w * q * radius + q * q * radius * radius + q;
        }

        // |grad h| <= exp(-pi a^2 r^2) (w + q r), with w = 2 pi f and q = 2 pi a^2: each term is bounded by its own largest value beyond rMin
        public override double MaximumGradientBeyond(double rMin)
        {
            double c = Math.PI * a * a;
            double w = 2 * Math.PI * frequency;
            double q = 2 * Math.PI * a * a;
            return Math.Min(MaximumGradient(), w * GaussianPowerBeyond(0, c, rMin) + q * GaussianPowerBeyond(1, c, rMin));
        }

        // |Hessian| <= exp(-pi a^2 r^2) (w^2 + q + 2 w q r + q^2 r^2)
        public override double MaximumHessianBeyond(double rMin)
        {
            double c = Math.PI * a * a;
            double w = 2 * Math.PI * frequency;
            double q = 2 * Math.PI * a * a;
            return (w * w + q) * GaussianPowerBeyond(0, c, rMin) + 2 * w * q * GaussianPowerBeyond(1, c, rMin) + q * q * GaussianPowerBeyond(2, c, rMin);
        }

        public override double Radius(double kernelScale)
        {
            return kernelScale * Math.Sqrt(2) / 2 / a;
        }

        public override double Covariance(double distance)
        {
            return double.NaN;
        }

        public override double GradientVariance()
        {
            return double.NaN;
        }

        private readonly double a, frequency;
        private readonly SdfVector omega;
    }

    // exp(-pi a^2 r^2) 2 f sin(2 pi f r) / r (Gabor noise, isotropic: the sinc of a shell of frequencies)
    public sealed class ScGaborIsotropicKernel : ScKernel
    {
        public ScGaborIsotropicKernel(double a, double frequency)
        {
            this.a = a;
            this.frequency = frequency;
        }

        public override double Value(SdfVector x)
        {
            double r = x.Length();
            if (r < 1e-9)
            {
                return 4 * Math.PI * frequency * frequency;
            }
            return Math.Exp(-Math.PI * a * a * r * r) * 2 * frequency / r * Math.Sin(2 * Math.PI * frequency * r);
        }

        public override SdfVector Gradient(SdfVector x)
        {
            double r = x.Length();
            if (r < 1e-9)
            {
                return new SdfVector(0, 0, 0);
            }
            double envelope = Math.Exp(-Math.PI * a * a * r * r);
            double sine = Math.Sin(2 * Math.PI * frequency * r), cosine = Math.Cos(2 * Math.PI * frequency * r);
            double radial = 2 * frequency * envelope * (-sine / (r * r) - 2 * Math.PI * a * a * sine + 2 * Math.PI * frequency * cosine / r);
            return (radial / r) * x;
        }

        public override double IntegralSquared()
        {
            return 2 * Math.Sqrt(2) * Math.PI * frequency * frequency / a * (1 - Math.Exp(-2 * Math.PI * frequency / (a * a)));
        }

        public override double MaximumGradient()
        {
            double radius = Radius(3);
            return RadialMaximum(r => new ScGaborIsotropicKernel(a, frequency).Gradient(new SdfVector(Math.Max(r, 1e-7), 0, 0)).Length(), radius);
        }

        public override double MaximumHessian()
        {
            double radius = Radius(3);
            ScGaborIsotropicKernel self = new ScGaborIsotropicKernel(a, frequency);
            double h = 1e-5;
            return RadialMaximum(r =>
            {
                double x = Math.Max(r, 2 * h);
                return (self.Gradient(new SdfVector(x + h, 0, 0)).x - self.Gradient(new SdfVector(x - h, 0, 0)).x) / (2 * h);
            }, radius) * 1.5;
        }

        public override double Radius(double kernelScale)
        {
            return kernelScale * Math.Sqrt(2) / 4 / a;
        }

        public override double Covariance(double distance)
        {
            return double.NaN;
        }

        public override double GradientVariance()
        {
            return double.NaN;
        }

        private readonly double a, frequency;
    }

    // ScSpecial Definition: the modified Bessel functions K0 and K1 (Abramowitz and Stegun 9.8.5 to 9.8.8)
    public static class ScSpecial
    {
        public static double BesselI0(double x)
        {
            double t = x / 3.75;
            if (Math.Abs(x) < 3.75)
            {
                double y = t * t;
                return 1 + y * (3.5156229 + y * (3.0899424 + y * (1.2067492 + y * (0.2659732 + y * (0.360768e-1 + y * 0.45813e-2)))));
            }
            double ax = Math.Abs(x), z = 3.75 / ax;
            return Math.Exp(ax) / Math.Sqrt(ax) * (0.39894228 + z * (0.1328592e-1 + z * (0.225319e-2 + z * (-0.157565e-2 + z * (0.916281e-2 +
                   z * (-0.2057706e-1 + z * (0.2635537e-1 + z * (-0.1647633e-1 + z * 0.392377e-2))))))));
        }

        public static double BesselI1(double x)
        {
            double ax = Math.Abs(x);
            if (ax < 3.75)
            {
                double y = (x / 3.75) * (x / 3.75);
                return x * (0.5 + y * (0.87890594 + y * (0.51498869 + y * (0.15084934 + y * (0.2658733e-1 + y * (0.301532e-2 + y * 0.32411e-3))))));
            }
            double z = 3.75 / ax;
            double result = 0.2282967e-1 + z * (-0.2895312e-1 + z * (0.1787654e-1 - z * 0.420059e-2));
            result = 0.39894228 + z * (-0.3988024e-1 + z * (-0.362018e-2 + z * (0.163801e-2 + z * (-0.1031555e-1 + z * result))));
            result *= Math.Exp(ax) / Math.Sqrt(ax);
            return x < 0 ? -result : result;
        }

        public static double BesselK0(double x)
        {
            if (x <= 2)
            {
                double y = x * x / 4;
                return -Math.Log(x / 2) * BesselI0(x) + (-0.57721566 + y * (0.42278420 + y * (0.23069756 + y * (0.3488590e-1 + y * (0.262698e-2 + y * (0.10750e-3 + y * 0.74e-5))))));
            }
            double z = 2 / x;
            return Math.Exp(-x) / Math.Sqrt(x) * (1.25331414 + z * (-0.7832358e-1 + z * (0.2189568e-1 + z * (-0.1062446e-1 + z * (0.587872e-2 + z * (-0.251540e-2 + z * 0.53208e-3))))));
        }

        public static double BesselK1(double x)
        {
            if (x <= 2)
            {
                double y = x * x / 4;
                return Math.Log(x / 2) * BesselI1(x) + (1 / x) * (1 + y * (0.15443144 + y * (-0.67278579 + y * (-0.18156897 + y * (-0.1919402e-1 + y * (-0.110404e-2 + y * (-0.4686e-4)))))));
            }
            double z = 2 / x;
            return Math.Exp(-x) / Math.Sqrt(x) * (1.25331414 + z * (0.23498619 + z * (-0.3655620e-1 + z * (0.1504268e-1 + z * (-0.780353e-2 + z * (0.325614e-2 + z * (-0.68245e-3)))))));
        }
    }

    // ScField Definition: a scalar function of the position (the length scale, the amplitude of a non-stationary process)
    public abstract class ScField
    {
        public abstract double At(SdfVector p);

        // A bound of its maximum over the box of the process
        public abstract double Maximum();

        public abstract double Minimum();

        // A bound of the length of the gradient
        public abstract double Lipschitz();

        // The gradient (the central differences of the value where the field has no closed form)
        public virtual SdfVector Gradient(SdfVector p)
        {
            double h = 1e-5;
            return new SdfVector((At(p + new SdfVector(h, 0, 0)) - At(p - new SdfVector(h, 0, 0))) / (2 * h),
                                 (At(p + new SdfVector(0, h, 0)) - At(p - new SdfVector(0, h, 0))) / (2 * h),
                                 (At(p + new SdfVector(0, 0, h)) - At(p - new SdfVector(0, 0, h))) / (2 * h));
        }
    }

    public sealed class ScConstantField : ScField
    {
        public ScConstantField(double value)
        {
            this.value = value;
        }

        public override double At(SdfVector p)
        {
            return value;
        }

        public override double Maximum()
        {
            return value;
        }

        public override double Minimum()
        {
            return value;
        }

        public override double Lipschitz()
        {
            return 0;
        }

        public override SdfVector Gradient(SdfVector p)
        {
            return new SdfVector(0, 0, 0);
        }

        private readonly double value;
    }

    // a + (b - a) clamp(dot(direction, p - origin) / length, 0, 1)
    public sealed class ScRampField : ScField
    {
        public ScRampField(double a, double b, SdfVector origin, SdfVector direction, double length)
        {
            this.a = a;
            this.b = b;
            this.origin = origin;
            this.direction = direction.Normalized();
            this.length = length;
        }

        public override double At(SdfVector p)
        {
            double t = Math.Min(1, Math.Max(0, SdfVector.Dot(direction, p - origin) / length));
            return a + (b - a) * t;
        }

        public override double Maximum()
        {
            return Math.Max(a, b);
        }

        public override double Minimum()
        {
            return Math.Min(a, b);
        }

        public override double Lipschitz()
        {
            return Math.Abs(b - a) / length;
        }

        public override SdfVector Gradient(SdfVector p)
        {
            double t = SdfVector.Dot(direction, p - origin) / length;
            return t > 0 && t < 1 ? ((b - a) / length) * direction : new SdfVector(0, 0, 0);
        }

        private readonly double a, b, length;
        private readonly SdfVector origin, direction;
    }

    // A regular grid of values over a box, trilinearly interpolated (outside the box the nearest value)
    public sealed class ScGridField : ScField
    {
        public ScGridField(double[] values, int nx, int ny, int nz, SdfVector lower, SdfVector upper)
        {
            this.values = values;
            this.nx = nx;
            this.ny = ny;
            this.nz = nz;
            this.lower = lower;
            this.upper = upper;
            maximum = double.MinValue;
            minimum = double.MaxValue;
            foreach (double v in values)
            {
                maximum = Math.Max(maximum, v);
                minimum = Math.Min(minimum, v);
            }
            // (the largest difference of the neighbours over the cell, per axis, combined: the gradient of the trilinear interpolation)
            double gx = 0, gy = 0, gz = 0;
            double hx = (upper.x - lower.x) / (nx - 1), hy = (upper.y - lower.y) / (ny - 1), hz = (upper.z - lower.z) / (nz - 1);
            for (int k = 0; k < nz; ++k)
            {
                for (int j = 0; j < ny; ++j)
                {
                    for (int i = 0; i < nx; ++i)
                    {
                        double v = values[(k * ny + j) * nx + i];
                        if (i + 1 < nx)
                        {
                            gx = Math.Max(gx, Math.Abs(values[(k * ny + j) * nx + i + 1] - v) / hx);
                        }
                        if (j + 1 < ny)
                        {
                            gy = Math.Max(gy, Math.Abs(values[(k * ny + j + 1) * nx + i] - v) / hy);
                        }
                        if (k + 1 < nz)
                        {
                            gz = Math.Max(gz, Math.Abs(values[((k + 1) * ny + j) * nx + i] - v) / hz);
                        }
                    }
                }
            }
            lipschitz = Math.Sqrt(gx * gx + gy * gy + gz * gz);
        }

        public override double At(SdfVector p)
        {
            double fx = Coordinate(p.x, lower.x, upper.x, nx), fy = Coordinate(p.y, lower.y, upper.y, ny), fz = Coordinate(p.z, lower.z, upper.z, nz);
            int ix = Math.Min((int)fx, nx - 2), iy = Math.Min((int)fy, ny - 2), iz = Math.Min((int)fz, nz - 2);
            ix = Math.Max(ix, 0);
            iy = Math.Max(iy, 0);
            iz = Math.Max(iz, 0);
            double tx = fx - ix, ty = fy - iy, tz = fz - iz;
            double result = 0;
            for (int c = 0; c < 8; ++c)
            {
                int dx = c & 1, dy = (c >> 1) & 1, dz = (c >> 2) & 1;
                double weight = (dx == 1 ? tx : 1 - tx) * (dy == 1 ? ty : 1 - ty) * (dz == 1 ? tz : 1 - tz);
                result += weight * values[((iz + dz) * ny + (iy + dy)) * nx + ix + dx];
            }
            return result;
        }

        private static double Coordinate(double x, double lo, double hi, int n)
        {
            double f = (x - lo) / (hi - lo) * (n - 1);
            return Math.Min(Math.Max(f, 0), n - 1 - 1e-9);
        }

        public override double Maximum()
        {
            return maximum;
        }

        private readonly double[] values;
        private readonly int nx, ny, nz;
        private readonly SdfVector lower, upper;
        public override double Minimum()
        {
            return minimum;
        }

        public override double Lipschitz()
        {
            return lipschitz;
        }

        private readonly double maximum, minimum, lipschitz;
    }

    // ScCovariance Definition: a kernel with its amplitude, its map into the isotropic space and, where it is not stationary, the fields of the process
    public sealed class ScCovariance
    {
        public ScCovariance(ScKernel kernel, double sigma, ScMatrix3 worldToKernel, double kernelScale)
        {
            this.kernel = kernel;
            this.sigma = sigma;
            this.worldToKernel = worldToKernel;
            this.kernelScale = kernelScale;
            kernelToWorld = worldToKernel.Inverse();
            normBound = worldToKernel.NormBound();
            lengthScaleField = new ScConstantField(1);
            amplitudeField = new ScConstantField(1);
        }

        public readonly ScKernel kernel;
        public readonly double sigma;
        public readonly ScMatrix3 worldToKernel, kernelToWorld;
        public readonly double kernelScale, normBound;
        // the factor of the length scale, of the amplitude (non-stationary: they are at the position of the query)
        public ScField lengthScaleField, amplitudeField;
        // the base of the levels of the multi-resolution noise (Lagae et al. 2011) that a length scale that varies needs
        public double multiResolutionBase = 2.5;

        public bool IsStationary
        {
            get { return lengthScaleField is ScConstantField && amplitudeField is ScConstantField; }
        }

        public double SupportRadius
        {
            get { return kernel.Radius(kernelScale); }
        }

        // The covariance of the process of the stationary squared exponential kernel at a world distance along the direction that is mapped to unit length
        public double AmplitudeAt(SdfVector p)
        {
            return sigma * amplitudeField.At(p);
        }
    }
}
