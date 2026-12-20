// (not in pbrt-v4) correlatedmedium.cs
//
// Jarabo, Aliaga and Gutierrez, "A Radiative Transfer Framework for Spatially-Correlated Materials" (2018): the scatterers of a medium
// are correlated within a differential volume, so the extinction is not exponential. The differential probability of extinction
// Sigma(t) depends on the distance t that the light has travelled since its last scattering, its emission, its reflection by a
// surface or its entry into the medium (the boundary conditions of section 4.3: each of them is a source with t = 0).
//
// `MakeNamedMedium "name" "string type" "correlated"` with the parameters of "homogeneous" ("sigma_a", "sigma_s", "scale", "g") as
// the mean coefficients, and
//   "string correlation" "positive" (default), "negative" or "gammaflight"
//   "float variance"       Var(C) of the concentration of the scatterers ("positive"; 0 is the classic exponential medium)
//   "float concentration"  the mean concentration C (default 1): alpha = C^2 / Var(C), beta = C / Var(C) (equation 19)
//   "vector3 variances"    Var(C) along the three axes of the medium, for the directional correlation of appendix B (equation 31)
//   "float flightvariance" Var(t) of the free path ("gammaflight", section S.8.2)
// A mixture of scatterers (appendix A) gives every parameter one value for each kind and "float weights" their probabilities.
//
// What the integral form (equations 11 and 12) asks of a path: the segment between two vertices has a factor that depends on the
// vertex that the light reaches last, the later one in the flow of the light. Where that vertex is a collision of the medium the
// factor is Lambda Sigma(t) T(t) (the scattering operator B times the transmittance); where it is a surface, a boundary or the
// sensor it is T(t). The factor is the same from whichever end the segment is made, so a path has one value for the path tracer,
// for a light subpath and for a connection:
//   - a walk in the direction of the light (a light subpath) draws its distance from p(t) = Sigma(t) T(t) (equation 21), the weight
//     of a collision is the albedo and that of a surface 1;
//   - a walk against it (a camera path) that leaves a collision draws from p(t) too; the weight of a collision is the albedo of the
//     collision that it left, that of a surface Lambda Sigma(d). Where it leaves a surface or a boundary the factor is T(t), and the
//     distance is drawn in proportion to T (equations 23 to 25) where T has an integral, else from p(t) (section S.7, general case);
//   - a connection has T(d), times Lambda Sigma(d) where its later end is a collision (CorrelatedVolume.Transmittance).
// T(t), p(t) and Sigma(t) are those of the local model of section 5.2 (equations 20 to 22), of the perfect negative correlation
// (S.58 to S.60) and of the gamma distribution of the free path (S.62 to S.64).

using System;
using System.Collections.Generic;

namespace pbrt
{
    using static pbrt;

    public enum CorrelationModel
    {
        Positive,
        Negative,
        GammaFlight
    }

    // CorrelatedTransport Definition: what a "correlated" medium is made of, one entry for each kind of scatterer
    public sealed class CorrelatedTransport
    {
        public CorrelatedTransport(DenselySampledSpectrum[] sigmaA, DenselySampledSpectrum[] sigmaS, HGPhaseFunction[] phases, Float[] weights,
                                   CorrelationModel[] models, Vector3f[] relativeVariances, Float[] flightVariances, Transform renderFromMedium)
        {
            this.sigmaA = sigmaA;
            this.sigmaS = sigmaS;
            this.phases = phases;
            this.weights = weights;
            this.models = models;
            this.relativeVariances = relativeVariances;
            this.flightVariances = flightVariances;
            this.renderFromMedium = renderFromMedium;
        }

        public int Count()
        {
            return weights.Length;
        }

        // The functions of the distance along a ray of the direction, for the wavelengths
        public CorrelatedAlong Along(Vector3f direction, SampledWavelengths lambda)
        {
            Vector3f local = Normalize(renderFromMedium.ApplyInverse(direction));
            CorrelatedAlong along = new CorrelatedAlong();
            int count = weights.Length;
            along.transport = this;
            along.extinction = new SampledSpectrum[count];
            along.albedo = new SampledSpectrum[count];
            along.variance = new double[count];
            for (int k = 0; k < count; ++k)
            {
                SampledSpectrum a = sigmaA[k].Sample(lambda), s = sigmaS[k].Sample(lambda);
                along.extinction[k] = a + s;
                along.albedo[k] = SafeDiv(s, a + s);
                // (appendix B, equation 31: the variance along the direction is the square root of the direction's quadratic form in
                // the matrix whose eigenvalues are the squares of the variances of the axes)
                Vector3f v = relativeVariances[k];
                along.variance[k] = Math.Sqrt((double)local.x * local.x * v.x * v.x + (double)local.y * local.y * v.y * v.y + (double)local.z * local.z * v.z * v.z);
            }
            return along;
        }

        // Whether Sigma(t) of a kind has no bound: every model but the local one of section 5.2
        public bool HasUnboundedExtinction()
        {
            for (int k = 0; k < models.Length; ++k)
            {
                if (models[k] != CorrelationModel.Positive)
                {
                    return true;
                }
            }
            return false;
        }

        // The phase function that a collision is given before the distance of its segment is known: the mixture of the kinds by
        // their mean scattering coefficients
        public PhaseFunction ProposalPhase(SampledWavelengths lambda)
        {
            if (phases.Length == 1)
            {
                return phases[0];
            }
            SampledSpectrum[] coefficients = new SampledSpectrum[phases.Length];
            for (int k = 0; k < phases.Length; ++k)
            {
                coefficients[k] = weights[k] * sigmaS[k].Sample(lambda);
            }
            return MixturePhaseFunction.Combine(phases, coefficients);
        }

        public static CorrelatedTransport Create(ParameterDictionary parameters, Transform renderFromMedium, FileLoc loc, Allocator alloc)
        {
            List<Spectrum> absorption = parameters.GetSpectrumArray("sigma_a", SpectrumType.Unbounded, alloc);
            List<Spectrum> scattering = parameters.GetSpectrumArray("sigma_s", SpectrumType.Unbounded, alloc);
            List<Float> weightList = parameters.GetFloatArray("weights");
            int count = Math.Max(1, weightList.Count);
            if (absorption.Count != count || scattering.Count != count)
            {
                ErrorExit(loc, "\"correlated\": \"sigma_a\" and \"sigma_s\" need one value for each of the \"weights\" (one value without them).");
            }
            List<Float> g = parameters.GetFloatArray("g");
            List<Float> variance = parameters.GetFloatArray("variance");
            List<Float> concentration = parameters.GetFloatArray("concentration");
            List<Float> flight = parameters.GetFloatArray("flightvariance");
            List<string> names = parameters.GetStringArray("correlation");
            List<Vector3f> directional = parameters.GetVector3fArray("variances");
            Float scale = parameters.GetOneFloat("scale", 1f);
            Float rayleigh = HGPhaseFunction.creationRayleigh;
            DenselySampledSpectrum[] sigmaA = new DenselySampledSpectrum[count], sigmaS = new DenselySampledSpectrum[count];
            HGPhaseFunction[] phases = new HGPhaseFunction[count];
            Float[] weights = new Float[count];
            CorrelationModel[] models = new CorrelationModel[count];
            Vector3f[] relative = new Vector3f[count];
            Float[] flights = new Float[count];
            Float sum = 0;
            for (int k = 0; k < count; ++k)
            {
                weights[k] = weightList.Count > 0 ? weightList[k] : 1;
                if (!(weights[k] > 0))
                {
                    ErrorExit(loc, "\"correlated\": the \"weights\" must be positive.");
                }
                sum += weights[k];
            }
            for (int k = 0; k < count; ++k)
            {
                weights[k] /= sum;
                sigmaA[k] = new DenselySampledSpectrum(absorption[k], alloc);
                sigmaS[k] = new DenselySampledSpectrum(scattering[k], alloc);
                sigmaA[k].Scale(scale);
                sigmaS[k].Scale(scale);
                phases[k] = new HGPhaseFunction(g.Count > 0 ? g[Math.Min(k, g.Count - 1)] : 0, rayleigh);
                string name = names.Count > 0 ? names[Math.Min(k, names.Count - 1)] : "positive";
                if (name == "positive")
                {
                    models[k] = CorrelationModel.Positive;
                }
                else if (name == "negative")
                {
                    models[k] = CorrelationModel.Negative;
                }
                else if (name == "gammaflight")
                {
                    models[k] = CorrelationModel.GammaFlight;
                }
                else
                {
                    ErrorExit(loc, StringPrintf("\"%s\": unknown \"correlation\"; expected \"positive\", \"negative\" or \"gammaflight\".", name));
                }
                Float c = concentration.Count > 0 ? concentration[Math.Min(k, concentration.Count - 1)] : 1;
                if (!(c > 0))
                {
                    ErrorExit(loc, "\"correlated\": the \"concentration\" must be positive.");
                }
                // (alpha = C^2 / Var(C) and sigma / beta = mu Var(C) / C^2: the model needs the variance over the square of the mean)
                Vector3f axes;
                if (directional.Count > 0)
                {
                    axes = directional[Math.Min(k, directional.Count - 1)];
                }
                else
                {
                    Float isotropic = variance.Count > 0 ? variance[Math.Min(k, variance.Count - 1)] : 0;
                    axes = new Vector3f(isotropic, isotropic, isotropic);
                }
                if (axes.x < 0 || axes.y < 0 || axes.z < 0)
                {
                    ErrorExit(loc, "\"correlated\": a variance must not be negative.");
                }
                relative[k] = axes / (c * c);
                flights[k] = flight.Count > 0 ? flight[Math.Min(k, flight.Count - 1)] : 0;
                if (models[k] == CorrelationModel.GammaFlight && !(flights[k] > 0))
                {
                    ErrorExit(loc, "\"correlated\": \"gammaflight\" needs a positive \"flightvariance\".");
                }
            }
            return new CorrelatedTransport(sigmaA, sigmaS, phases, weights, models, relative, flights, renderFromMedium);
        }

        public readonly DenselySampledSpectrum[] sigmaA, sigmaS;
        public readonly HGPhaseFunction[] phases;
        public readonly Float[] weights;
        public readonly CorrelationModel[] models;
        // (Var(C) / C^2 along the axes of the medium)
        public readonly Vector3f[] relativeVariances;
        public readonly Float[] flightVariances;
        private readonly Transform renderFromMedium;
    }

    // CorrelatedAlong Definition: T(t), p(t) = Sigma(t) T(t) and Sigma_s(t) T(t) along one direction, for the wavelengths. A mixture
    // (appendix A) has Sigma(t) = sum w_k Sigma_k(t), so T(t) = prod T_k(t)^w_k.
    public sealed class CorrelatedAlong
    {
        public CorrelatedTransport transport;
        public SampledSpectrum[] extinction, albedo;
        public double[] variance;

        // The variance below which a kind is the classic medium (equation S.46)
        private const double Classic = 1e-6;
        private const double ProportionalVarianceLimit = 0.9;

        // T_k(t) of one wavelength
        private double TransmittanceOf(int k, int i, double t)
        {
            double mu = extinction[k][i];
            switch (transport.models[k])
            {
            case CorrelationModel.Negative:
                return Math.Max(0, 1 - mu * t);
            case CorrelationModel.GammaFlight:
            {
                // (S.62: k = mean^2 / Var(t), theta = Var(t) / mean, with the mean free path 1 / mu)
                double shape = 1 / (mu * mu * transport.flightVariances[k]), theta = transport.flightVariances[k] * mu;
                return mu > 0 ? UpperGamma(shape, t / theta) : 1;
            }
            default:
            {
                // (equation 20, with sigma / beta = mu Var(C) / C^2 and alpha = C^2 / Var(C))
                double v = variance[k];
                return v < Classic ? Math.Exp(-mu * t) : Math.Exp(-Math.Log(1 + mu * v * t) / v);
            }
            }
        }

        // p_k(t) = Sigma_k(t) T_k(t) of one wavelength
        private double DensityOf(int k, int i, double t)
        {
            double mu = extinction[k][i];
            switch (transport.models[k])
            {
            case CorrelationModel.Negative:
                return mu * t < 1 ? mu : 0;
            case CorrelationModel.GammaFlight:
            {
                double shape = 1 / (mu * mu * transport.flightVariances[k]), theta = transport.flightVariances[k] * mu;
                if (!(mu > 0) || !(t > 0))
                {
                    return 0;
                }
                double x = t / theta;
                return Math.Exp((shape - 1) * Math.Log(x) - x - LogGamma(shape)) / theta;
            }
            default:
            {
                // (equation 21)
                double v = variance[k];
                return v < Classic ? mu * Math.Exp(-mu * t) : mu * Math.Exp(-(1 + 1 / v) * Math.Log(1 + mu * v * t));
            }
            }
        }

        public SampledSpectrum Transmittance(double t)
        {
            SampledSpectrum T = new SampledSpectrum(1f);
            for (int i = 0; i < NSpectrumSamples; ++i)
            {
                double product = 1;
                for (int k = 0; k < extinction.Length && product > 0; ++k)
                {
                    double Tk = TransmittanceOf(k, i, t);
                    product = Tk > 0 ? product * (extinction.Length == 1 ? Tk : Math.Pow(Tk, transport.weights[k])) : 0;
                }
                T[i] = (Float)product;
            }
            return T;
        }

        // p(t) = Sigma(t) T(t)
        public SampledSpectrum FreePathDensity(double t)
        {
            return Weighted(t, false, null);
        }

        // Sigma_s(t) T(t): the scattering operator of a segment of the length times its transmittance. With `shares`, the part of
        // each kind in it (for the phase function of the collision, equation 28).
        public SampledSpectrum ScatteredDensity(double t, SampledSpectrum[] shares)
        {
            return Weighted(t, true, shares);
        }

        private SampledSpectrum Weighted(double t, bool scattered, SampledSpectrum[] shares)
        {
            SampledSpectrum T = Transmittance(t);
            SampledSpectrum result = new SampledSpectrum(0f);
            for (int k = 0; k < extinction.Length; ++k)
            {
                SampledSpectrum part = new SampledSpectrum(0f);
                for (int i = 0; i < NSpectrumSamples; ++i)
                {
                    double Tk = TransmittanceOf(k, i, t);
                    if (T[i] > 0 && Tk > 0)
                    {
                        // (w_k Sigma_k(t) T(t), with Sigma_k = p_k / T_k)
                        part[i] = (Float)(transport.weights[k] * DensityOf(k, i, t) / Tk * T[i] * (scattered ? albedo[k][i] : 1));
                    }
                }
                if (shares != null)
                {
                    shares[k] = part;
                }
                result += part;
            }
            return result;
        }

        // The distance at which the transmittance of the first wavelength is u: a distance of the density p(t) for u uniform
        public double SampleFreePath(double u)
        {
            if (!(u > 0))
            {
                return double.PositiveInfinity;
            }
            double mu = extinction[0][0];
            if (extinction.Length == 1 && transport.models[0] == CorrelationModel.Negative)
            {
                // (S.61)
                return mu > 0 ? (1 - u) / mu : double.PositiveInfinity;
            }
            if (extinction.Length == 1 && transport.models[0] == CorrelationModel.Positive)
            {
                if (!(mu > 0))
                {
                    return double.PositiveInfinity;
                }
                double v = variance[0];
                // (the inverse of equation 20)
                return v < Classic ? -Math.Log(u) / mu : ExpMinusOne(-v * Math.Log(u)) / (mu * v);
            }
            // (a mixture, or the gamma distribution of the free path: T decreases, and is inverted by bisection)
            double low = 0, high = 1;
            int doublings = 0;
            while (Transmittance(high)[0] > u)
            {
                low = high;
                high *= 2;
                if (++doublings > 200)
                {
                    return double.PositiveInfinity;
                }
            }
            for (int step = 0; step < 64; ++step)
            {
                double middle = 0.5 * (low + high);
                if (Transmittance(middle)[0] > u)
                {
                    low = middle;
                }
                else
                {
                    high = middle;
                }
            }
            return 0.5 * (low + high);
        }

        // Whether a distance can be drawn in proportion to T(t) in closed form: one kind, of the local model with alpha > 1 (the
        // condition of equation 23) or of the perfect negative correlation
        public bool HasTransmittanceDensity()
        {
            if (extinction.Length != 1 || !(extinction[0][0] > 0))
            {
                return false;
            }
            if (transport.models[0] == CorrelationModel.Negative)
            {
                return true;
            }
            // (not in the paper) alpha only just above 1 makes the integral of T enormous, so the proportional draw almost never produces a
            // collision and the weight of the rare one is huge; and variance 1 itself, recomputed along a direction, falls either side of 1
            // by rounding (a ring of directions around each axis). Below the margin the free path is drawn from p(t) instead.
            return transport.models[0] == CorrelationModel.Positive && variance[0] < ProportionalVarianceLimit;
        }

        // (equation 24; for the negative correlation the inverse of 1 - (1 - mu t)^2)
        public double SampleTransmittance(double xi)
        {
            double mu = extinction[0][0], v = variance[0];
            if (transport.models[0] == CorrelationModel.Negative)
            {
                return (1 - Math.Sqrt(1 - xi)) / mu;
            }
            if (v < Classic)
            {
                return -Math.Log(1 - xi) / mu;
            }
            return ExpMinusOne(-Math.Log(1 - xi) * v / (1 - v)) / (mu * v);
        }

        // (equation 23: T(t) over its integral)
        public SampledSpectrum TransmittanceDensity(double t)
        {
            SampledSpectrum density = new SampledSpectrum(0f);
            double v = variance[0];
            for (int i = 0; i < NSpectrumSamples; ++i)
            {
                double mu = extinction[0][i];
                if (transport.models[0] == CorrelationModel.Negative)
                {
                    density[i] = (Float)(mu * t < 1 ? 2 * mu * (1 - mu * t) : 0);
                }
                else if (v < Classic)
                {
                    density[i] = (Float)(mu * Math.Exp(-mu * t));
                }
                else
                {
                    density[i] = (Float)(mu * (1 - v) * Math.Exp(-Math.Log(1 + mu * v * t) / v));
                }
            }
            return density;
        }

        // (equation 25: the probability that the distance of TransmittanceDensity is beyond d)
        public SampledSpectrum TransmittanceTail(double d)
        {
            SampledSpectrum tail = new SampledSpectrum(0f);
            double v = variance[0];
            for (int i = 0; i < NSpectrumSamples; ++i)
            {
                double mu = extinction[0][i];
                if (transport.models[0] == CorrelationModel.Negative)
                {
                    double left = Math.Max(0, 1 - mu * d);
                    tail[i] = (Float)(left * left);
                }
                else if (v < Classic)
                {
                    tail[i] = (Float)Math.Exp(-mu * d);
                }
                else
                {
                    tail[i] = (Float)Math.Exp(-Math.Log(1 + mu * v * d) * (1 - v) / v);
                }
            }
            return tail;
        }

        // exp(x) - 1, also for a small x
        private static double ExpMinusOne(double x)
        {
            return Math.Abs(x) < 1e-5 ? x + 0.5 * x * x : Math.Exp(x) - 1;
        }

        // The regularised upper incomplete gamma function Q(a, x) = 1 - gamma_P(a, x) / gamma(a) of S.62 (the series below a + 1, the
        // continued fraction above it)
        private static double UpperGamma(double a, double x)
        {
            if (!(x > 0))
            {
                return 1;
            }
            double logFront = a * Math.Log(x) - x - LogGamma(a);
            if (x < a + 1)
            {
                double term = 1 / a, sum = term, n = a;
                for (int step = 0; step < 500; ++step)
                {
                    n += 1;
                    term *= x / n;
                    sum += term;
                    if (Math.Abs(term) < Math.Abs(sum) * 1e-15)
                    {
                        break;
                    }
                }
                return Math.Max(0, 1 - sum * Math.Exp(logFront));
            }
            const double tiny = 1e-300;
            double b = x + 1 - a, c = 1 / tiny, d = 1 / b, h = d;
            for (int step = 1; step < 500; ++step)
            {
                double an = -step * (step - a);
                b += 2;
                d = an * d + b;
                if (Math.Abs(d) < tiny)
                {
                    d = tiny;
                }
                c = b + an / c;
                if (Math.Abs(c) < tiny)
                {
                    c = tiny;
                }
                d = 1 / d;
                double delta = d * c;
                h *= delta;
                if (Math.Abs(delta - 1) < 1e-15)
                {
                    break;
                }
            }
            return Math.Min(1, Math.Exp(logFront) * h);
        }
    }

    // CorrelatedVolume Definition: the volume of a "correlated" medium (see the head of the file)
    public sealed unsafe class CorrelatedVolume : Volume
    {
        public CorrelatedVolume(VolumeContext ctx, HomogeneousMedium medium) : base(ctx, medium)
        {
            transport = medium.correlation;
        }

        public override bool Integrate(VolumeServices rs, Ray wi, out SampledSpectrum L, out SampledSpectrum transmittance, out SampledSpectrum weight,
                                       out Point3f P, out Ray wo, out VolumeGeometry g)
        {
            CorrelatedAlong along = transport.Along(wi.d, m_ctx.lambda);
            Float distance;
            bool hit = rs.GetNearestHit(wi, out P, out distance, out g);
            transmittance = new SampledSpectrum(1f);
            L = new SampledSpectrum(0f);
            wo = new Ray(P, wi.d, wi.time);
            // Whether the ray leaves a collision of this medium: the point that the volume returned last
            bool fromCollision = m_ctx.correlatedCollisionMedium == medium && DistanceSquared(wi.o, m_ctx.correlatedCollision) <= 1e-10f * (1 + LengthSquared(new Vector3f(wi.o)));
            Vector3f collisionWo = m_ctx.correlatedCollisionWo;
            m_ctx.correlatedCollisionMedium = null;
            // The segment arrives, in the flow of the light, at the far vertex (a light subpath) or at the origin (a camera path)
            bool laterIsCollisionAtOrigin = !m_ctx.importance && fromCollision;
            bool proportional = !m_ctx.importance && !fromCollision && along.HasTransmittanceDensity();
            double xi = rs.GenerateRandomNumber();
            // (not in the paper) A camera path that leaves a collision and reaches a surface has the weight Sigma(d), which has no bound
            // where the transmittance reaches zero (the negative correlation, where the variance of the weight is infinite). There the
            // surface is chosen with a probability that is never below `Defensive`, and the distance of a collision is drawn from p(t)
            // before the surface; the estimate is the same and its weights are bounded.
            bool defensive = laterIsCollisionAtOrigin && transport.HasUnboundedExtinction() && !IsInf(distance);
            SampledSpectrum reachProbability = new SampledSpectrum(0f);
            double collisionScale = 1;
            if (defensive)
            {
                SampledSpectrum T_d = along.Transmittance(distance);
                reachProbability = T_d + Defensive * (new SampledSpectrum(1f) - T_d);
                if (xi < reachProbability[0])
                {
                    weight = ScatteredAt(along, distance, collisionWo, wi.d) / reachProbability[0];
                    m_ctx.r *= reachProbability / reachProbability[0];
                    return hit;
                }
                xi = (xi - reachProbability[0]) / (1 - reachProbability[0]);
                collisionScale = 1 - Defensive;
            }
            double t = proportional ? along.SampleTransmittance(xi) : along.SampleFreePath(defensive ? 1 - xi * (1 - along.Transmittance(distance)[0]) : 1 - xi);
            if (defensive && !(t < distance))
            {
                // (the collision was chosen: its distance is before the surface)
                t = distance * (1 - 1e-6);
            }
            if (t < distance)
            {
                SampledSpectrum pdf = proportional ? along.TransmittanceDensity(t) : (Float)collisionScale * along.FreePathDensity(t);
                if (!(pdf[0] > 0))
                {
                    weight = new SampledSpectrum(0f);
                    return false;
                }
                PhaseFunction phase;
                SampledSpectrum value;
                if (m_ctx.importance)
                {
                    // the far vertex is the later one, a collision: Lambda Sigma(t) T(t), and its phase function for this t
                    SampledSpectrum[] shares = new SampledSpectrum[transport.Count()];
                    value = along.ScatteredDensity(t, shares);
                    phase = transport.Count() == 1 ? transport.phases[0] : MixturePhaseFunction.Combine(transport.phases, shares);
                }
                else
                {
                    value = laterIsCollisionAtOrigin ? ScatteredAt(along, t, collisionWo, wi.d) : along.Transmittance(t);
                    phase = transport.ProposalPhase(m_ctx.lambda);
                }
                if (phase == null)
                {
                    weight = new SampledSpectrum(0f);
                    return false;
                }
                weight = value / pdf[0];
                m_ctx.r *= pdf / pdf[0];
                P = wi.Apply((Float)t);
                g = new VolumeGeometry();
                g.isSurface = false;
                g.phase = phase;
                g.scatter = new MediumInteraction(P, -wi.d, wi.time, medium, phase);
                wo = new Ray(P, wi.d, wi.time);
                m_ctx.correlatedCollisionMedium = medium;
                m_ctx.correlatedCollision = P;
                m_ctx.correlatedCollisionWo = -wi.d;
                return true;
            }
            // no collision before the surface or the boundary
            SampledSpectrum tail = proportional ? along.TransmittanceTail(distance) : along.Transmittance(distance);
            if (!(tail[0] > 0) || IsInf(distance))
            {
                weight = new SampledSpectrum(0f);
                return false;
            }
            SampledSpectrum reached = laterIsCollisionAtOrigin ? ScatteredAt(along, distance, collisionWo, wi.d) : along.Transmittance(distance);
            weight = reached / tail[0];
            m_ctx.r *= tail / tail[0];
            return hit;
        }

        // Lambda Sigma(t) T(t) for the segment of the length that arrives at a collision whose direction was drawn from the proposal
        // phase function: with several kinds of scatterers the phase function of the collision depends on t (equation 28), and the
        // value has the ratio of the two
        private SampledSpectrum ScatteredAt(CorrelatedAlong along, double t, Vector3f wo, Vector3f wi)
        {
            if (transport.Count() == 1)
            {
                return along.ScatteredDensity(t, null);
            }
            SampledSpectrum[] shares = new SampledSpectrum[transport.Count()];
            along.ScatteredDensity(t, shares);
            SampledSpectrum proposal = transport.ProposalPhase(m_ctx.lambda).pSpectral(wo, wi);
            SampledSpectrum sum = new SampledSpectrum(0f);
            for (int k = 0; k < shares.Length; ++k)
            {
                sum += shares[k] * transport.phases[k].p(wo, wi);
            }
            return SafeDiv(sum, proposal);
        }

        // T(d) between the points, times Lambda Sigma(d) where the end of the connection that the light reaches last is a
        // collision of this medium at one of them (VolumeContext.collisionEnd)
        public override SampledSpectrum Transmittance(VolumeServices rs, Point3f P0, Point3f P1)
        {
            Vector3f d = P1 - P0;
            Float length = Length(d);
            if (!(length > 0))
            {
                return new SampledSpectrum(1f);
            }
            CorrelatedAlong along = transport.Along(d, m_ctx.lambda);
            if (m_ctx.collisionEnd == 0)
            {
                return along.Transmittance(length);
            }
            Vector3f away = m_ctx.collisionEnd == 1 ? d / length : -d / length;
            return ScatteredAt(along, length, m_ctx.collisionEndWo, away);
        }

        // (the medium has no volume source: Q of equation 11 is the surfaces and the boundaries)
        public override SampledSpectrum Emission(VolumeServices rs, Point3f P0, Point3f P1)
        {
            return new SampledSpectrum(0f);
        }

        private const Float Defensive = 0.25f;
        private readonly CorrelatedTransport transport;
    }
}
