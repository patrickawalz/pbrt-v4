// (not in pbrt-v4) gpisraymarch.cs: the intersection of a ray with a realization of a Gaussian process implicit surface, by the adaptive
// ray marching of Zhou, Seyb and Zhao (2026), Algorithm 1, on the online sampler of gaussianprocess.cs.
//
// The realization is made along the ray one point at a time, each drawn from the process conditioned on every earlier value (of the
// ray and of the path before it). The step to the next point is the largest for which the probability that the realization crosses
// 0 between the two points without the sign changing at them is at most eta. Two bounds of a step are used and the larger is taken:
//
//   far:  the mean is further from 0 than a few standard deviations of the process over the whole step, whatever the realization:
//         the mean is Lipschitz (Lambda), so |mu(t + s)| >= |mu(t)| - Lambda s, and the process deviates by u only with the probability of
//         the exceedance bound below.
//   near: the value f(t_i) is known and the realization has to travel |f(t_i)| to reach 0: with the slope of the realization bounded
//         by Lambda + u over the step, the step is |f(t_i)| / (Lambda + u).
//
// The exceedance bound (the same one for both, for the process g = f - mu or its derivative g', with standard deviation s0 of the
// process and s1 of its derivative): P(sup over [0, h] of |g| > u) <= 2 (Q(u / s0) + h / (2 pi) (s1 / s0) exp(-u^2 / 2 s0^2)), the
// probability at the start plus the expected number of upcrossings of u (Rice's formula), twice for the two signs. This is where
// Q_eta and C_eta of the paper come from: u / s0 for the far bound, and u / s1 for the near one, solved for each step (the supplemental
// document of the paper that defines them is not available, so they are derived here and checked by the tests of the risk of a step).
//
// When a point of the march has the opposite sign the zero is bracketed and solved by regula falsi with bisection (Illinois), each
// evaluation conditioned on all the points before it, to a bracket of rootTolerance times the length scale s0 / s1. Then the value 0 is
// observed at the root, and the derivative along the ray at it is drawn: the slope over a bracket that small.

using System;

namespace pbrt
{
    // GpMarchSettings Definition
    public sealed class GpMarchSettings
    {
        // The probability that a step misses a crossing (the bound of the exceedance of its step)
        public double eta = 1e-4;
        // The smallest step (a crossing of two points closer than this, a dip into the surface and out of it, can be missed): a fraction of
        // the length scale
        public double minStepFraction = 1e-3;
        // The largest step, in length scales
        public double maxStepLengths = 64;
        // The width of the final bracket of the root, in length scales
        public double rootTolerance = 1e-4;
        // The most points of a ray
        public int maxPoints = 4096;
        // A fixed step in length scales instead of the adaptive one (0: adaptive): the reference of the tests of the adaptive step
        public double fixedStepLengths = 0;
    }

    // GpStepBounds Definition
    public sealed class GpStepBounds
    {
        public GpStepBounds(GpMean mean, GpCovariance covariance, double eta)
        {
            lipschitz = mean.Lipschitz();
            s0 = covariance.ValueStdDev();
            s1 = covariance.DerivativeStdDev();
            s2 = covariance.SecondDerivativeStdDev();
            this.eta = eta;
        }

        public double LengthScale { get { return s1 > 0 ? s0 / s1 : 1; } }

        public bool HasNearBound { get { return !double.IsInfinity(s2) && s2 > 0; } }

        // A bound of the probability that the centred process with the standard deviations s0 and s1 exceeds u in size over [0, h]
        public static double Exceedance(double u, double h, double s0, double s1)
        {
            if (!(u > 0))
            {
                return 1;
            }
            double z = u / s0;
            double bound = 2 * (GpMath.NormalTail(z) + h / (2 * Math.PI) * (s1 / s0) * Math.Exp(-0.5 * z * z));
            return Math.Min(1, bound);
        }

        // The largest step from a point where the mean is `mean`
        public double FarStep(double mean, double maxStep)
        {
            double absMean = Math.Abs(mean);
            if (Exceedance(absMean, 0, s0, s1) > eta)
            {
                return 0;
            }
            if (Exceedance(absMean - lipschitz * maxStep, maxStep, s0, s1) <= eta)
            {
                return maxStep;
            }
            double low = 0, high = maxStep;
            for (int i = 0; i < 50; ++i)
            {
                double mid = 0.5 * (low + high);
                if (Exceedance(absMean - lipschitz * mid, mid, s0, s1) <= eta)
                {
                    low = mid;
                }
                else
                {
                    high = mid;
                }
            }
            return low;
        }

        // The largest step from a point where the realization has the value `value`
        public double NearStep(double value, double maxStep)
        {
            if (!HasNearBound)
            {
                return 0;
            }
            double absValue = Math.Abs(value);
            if (absValue <= 0)
            {
                return 0;
            }
            double low = 0, high = maxStep;
            if (Exceedance(absValue / maxStep - lipschitz, maxStep, s1, s2) <= eta)
            {
                return maxStep;
            }
            for (int i = 0; i < 50; ++i)
            {
                double mid = 0.5 * (low + high);
                if (Exceedance(absValue / mid - lipschitz, mid, s1, s2) <= eta)
                {
                    low = mid;
                }
                else
                {
                    high = mid;
                }
            }
            return low;
        }

        private readonly double lipschitz, s0, s1, s2, eta;
    }

    // The outcome of a march
    public struct GpMarchHit
    {
        public bool hit;
        // The distance along the ray of the zero crossing
        public double t;
        // The points that the march made
        public int points;
    }

    // GpRayMarcher Definition
    public static class GpRayMarcher
    {
        // March from the point at `tStart` of the ray (origin + t direction, the direction of length 1), whose value `valueStart` has been
        // drawn and is in the conditioner, to `tEnd`. The first crossing to a negative value is solved, and observed with the value 0.
        public static GpMarchHit March(GpConditioner conditioner, GpStepBounds bounds, GpMarchSettings settings, SdfVector origin,
                                       SdfVector direction, double tStart, double tEnd, double valueStart, GpRandom random, bool startInsideIsHit = true)
        {
            GpMarchHit result = new GpMarchHit();
            double lengthScale = bounds.LengthScale;
            double minStep = settings.minStepFraction * lengthScale;
            double maxStep = settings.maxStepLengths * lengthScale;
            double t = tStart;
            double value = valueStart;
            int made = 0;
            // The side of the surface that the march starts on: a crossing is a change of it
            double sign = valueStart > 0 ? 1 : -1;
            if (valueStart <= 0 && startInsideIsHit)
            {
                // (the start is inside: the crossing is at the start)
                result.hit = true;
                result.t = tStart;
                return result;
            }
            while (t < tEnd && made < settings.maxPoints)
            {
                double remaining = tEnd - t;
                SdfVector p = origin + t * direction;
                double far = bounds.FarStep(conditioner.Mean.Value(p), Math.Min(maxStep, remaining));
                double near = bounds.NearStep(value, Math.Min(maxStep, remaining));
                double step = Math.Max(Math.Max(far, near), minStep);
                if (settings.fixedStepLengths > 0)
                {
                    step = settings.fixedStepLengths * lengthScale;
                }
                step = Math.Min(step, remaining);
                double tNext = t + step;
                GpObservation next = GpObservation.Value(origin + tNext * direction);
                double nextValue = conditioner.Sample(next, random);
                ++made;
                if (sign * nextValue <= 0)
                {
                    result.hit = true;
                    result.t = SolveRoot(conditioner, settings, bounds, origin, direction, t, sign * value, tNext, sign * nextValue, sign, random, ref made);
                    // (the value at the crossing is 0: later points of the path are drawn given it)
                    conditioner.Add(GpObservation.Value(origin + result.t * direction), 0);
                    result.points = made;
                    return result;
                }
                t = tNext;
                value = nextValue;
            }
            result.points = made;
            return result;
        }

        // The gradient of the realization at a point, drawn given everything observed before it and observed from then on: the three
        // partial derivatives in turn, each given the ones before
        public static SdfVector SampleGradient(GpConditioner conditioner, SdfVector p, GpRandom random)
        {
            double gx = conditioner.Sample(GpObservation.Derivative(p, new SdfVector(1, 0, 0)), random);
            double gy = conditioner.Sample(GpObservation.Derivative(p, new SdfVector(0, 1, 0)), random);
            double gz = conditioner.Sample(GpObservation.Derivative(p, new SdfVector(0, 0, 1)), random);
            return new SdfVector(gx, gy, gz);
        }

        // The zero between a point of positive value and one of negative value, by Illinois' regula falsi with bisection, every
        // evaluation drawn given all the points before it; then the value 0 is observed at it
        private static double SolveRoot(GpConditioner conditioner, GpMarchSettings settings, GpStepBounds bounds, SdfVector origin,
                                        SdfVector direction, double a, double fa, double b, double fb, double sign, GpRandom random, ref int made)
        {
            double tolerance = settings.rootTolerance * bounds.LengthScale;
            int side = 0;
            for (int i = 0; i < 100 && b - a > tolerance; ++i)
            {
                double t = a + fa / (fa - fb) * (b - a);
                // (safeguarded: always inside the bracket, away from its ends, so the bracket shrinks)
                double margin = 0.1 * (b - a);
                if (!(t > a + margin) || !(t < b - margin))
                {
                    t = 0.5 * (a + b);
                }
                double f = sign * conditioner.Sample(GpObservation.Value(origin + t * direction), random);
                ++made;
                if (f > 0)
                {
                    a = t;
                    fa = f;
                    if (side == 1)
                    {
                        fb *= 0.5;
                    }
                    side = 1;
                }
                else
                {
                    b = t;
                    fb = f;
                    if (side == -1)
                    {
                        fa *= 0.5;
                    }
                    side = -1;
                }
            }
            double root = a + fa / (fa - fb) * (b - a);
            root = Math.Min(b, Math.Max(a, root));
            return root;
        }
    }
}
