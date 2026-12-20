// (not in pbrt-v4) scconditioning.cs: a realization of a sparse convolution process conditioned on the value and the gradient of the field at a point
//
// The "Renewal+" memory model of Xu, Bitterli, d'Eon and Jarosz (2025) and of the conditional product next event estimation of Shi, Xu and Jarosz (2026): each
// ray has a realization of its own, and the ray that leaves a surface point has a realization in which the field is 0 at the point and has the gradient of
// the scattering there (the field would otherwise cut the surface again within a tolerance of the point, or not at all). The realization is conditioned by
// the pathwise update of Matheron (a draw of the prior plus the correction of the covariance with the observations), so one seed of the sparse noise is the
// prior and the correction is an expression of the covariance of the kernel:
//
//   N*(p) = N(p) + c(p - o) (y0 - N(o)) + (-grad c(p - o)) . S^-1 (yg - grad N(o))
//
// with the target of the value y0 = -mean(o) / sigma, of the gradient yg = (G - grad mean(o)) / sigma, and S = Var(grad N) = g M^T M the covariance of the gradient of the
// noise (g the variance of the gradient of the kernel in its own space and M the map of the world to that space). The value and the gradient of the noise
// are not correlated at a point, so the two observations are updated apart.
//
// The correction is the closed form of the kernel: the squared exponential and the Matern kernel of order 5/2 (the kernels whose covariance has its derivatives
// in closed form and whose gradient is not singular).

using System;

namespace pbrt
{
    public sealed class ScConditioning
    {
        public SdfVector origin;
        public double valueResidual;
        public SdfVector gradientTerm;
        // A bound of the length of the gradient of the correction of the unit noise (the march adds the amplitude times it to the bound of the field)
        public double gradientBound;

        private ScMatrix3 map;
        private ScKernel kernel;

        // Whether the kernel has the closed forms the conditioning needs
        public static bool Supports(ScProcess process)
        {
            ScKernel kernel = process.covariance.kernel;
            return process.covariance.IsStationary && !double.IsNaN(kernel.CovarianceDerivativeMaximum()) && !double.IsNaN(kernel.CovarianceSecondDerivativeMaximum()) &&
                   !double.IsInfinity(kernel.GradientVariance()) && !double.IsNaN(kernel.GradientVariance());
        }

        // The realization of `seed` conditioned on f(origin) = 0 and grad f(origin) = gradient
        public static ScConditioning Create(ScProcess process, uint seed, SdfVector origin, SdfVector gradient)
        {
            ScCovariance covariance = process.covariance;
            double scale = covariance.lengthScaleField.At(origin);
            ScMatrix3 map = covariance.worldToKernel.Scaled(1 / scale);
            double amplitude = covariance.AmplitudeAt(origin);
            SdfVector noiseGradient;
            double noise = process.Noise(origin, seed, out noiseGradient);
            double targetValue = -process.mean.Value(origin) / amplitude;
            SdfVector targetGradient = (gradient - process.mean.Gradient(origin)) / amplitude;
            ScConditioning conditioning = new ScConditioning();
            conditioning.origin = origin;
            conditioning.map = map;
            conditioning.kernel = covariance.kernel;
            conditioning.valueResidual = targetValue - noise;
            ScMatrix3 inverse = map.Inverse();
            SdfVector residual = targetGradient - noiseGradient;
            conditioning.gradientTerm = inverse.Multiply(inverse.MultiplyTranspose(residual)) / covariance.kernel.GradientVariance();
            double norm = map.NormBound();
            conditioning.gradientBound = Math.Abs(conditioning.valueResidual) * covariance.kernel.CovarianceDerivativeMaximum() * norm +
                                         conditioning.gradientTerm.Length() * covariance.kernel.CovarianceSecondDerivativeMaximum() * norm * norm;
            return conditioning;
        }

        // The correction of the unit noise at p and its gradient
        public double Correction(SdfVector p, out SdfVector gradient)
        {
            SdfVector q = map.Multiply(p - origin);
            double rho = q.Length();
            double covariance = kernel.Covariance(rho);
            double ratio, along;
            if (rho < 1e-6)
            {
                ratio = kernel.CovarianceSecondDerivative(0);
                along = 0;
            }
            else
            {
                double first = kernel.CovarianceDerivative(rho);
                ratio = first / rho;
                along = (kernel.CovarianceSecondDerivative(rho) - ratio) / (rho * rho);
            }
            SdfVector w = map.Multiply(gradientTerm);
            SdfVector gradientOfCovariance = ratio * map.MultiplyTranspose(q);
            SdfVector hessianTimes = map.MultiplyTranspose((along * SdfVector.Dot(q, w)) * q + ratio * w);
            gradient = valueResidual * gradientOfCovariance - hessianTimes;
            return valueResidual * covariance - SdfVector.Dot(gradientOfCovariance, gradientTerm);
        }
    }
}
