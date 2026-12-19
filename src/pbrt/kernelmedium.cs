// (not in pbrt-v4) kernelmedium.cs
//
// Non-exponential media: Bitterli, Ravichandran, Mueller, Wrenninge, Novak, Marschner and Jarosz, "A radiative transfer framework for
// non-exponential media" (2018), with the reciprocal formulation of d'Eon (2018, 2019). Any medium takes `"string kernel"`: the
// medium keeps its coefficients (its macroscopic density, heterogeneous or not) and the kernel says how the light is attenuated
// over an optical depth tau of it. The path integral is the classical one with the transmittance replaced by the reciprocal
// transport kernel (Bitterli equations 22 to 25), which depends on what the two ends of a segment are:
//     ff(tau)  both ends on surfaces,   pf(tau)  one end a collision of the medium,   pp(tau)  both ends collisions.
//
// The kernels here are those that are the mean of exponentials over a distribution of the density (Bitterli table 1, the design by
// the fluctuations of the density; section 5, "Unbiased delta tracking"): with a density scale s of mean 1,
//     ff(tau) = E[exp(-s tau)],   pf(tau) = E[s exp(-s tau)],   pp(tau) = E[s^2 exp(-s tau)].
// A segment draws one scale and is then a segment of the classical medium with its coefficients times the scale, so every tracker
// and transmittance estimator of the volume framework serves unchanged and the result is unbiased in a heterogeneous medium too:
//   - a walk that leaves a surface draws s from the distribution; a collision then has the density s sigma exp(-s tau), whose mean is
//     sigma pf, and the surface behind is reached with exp(-s tau), whose mean is ff;
//   - a walk that leaves a collision draws s from the distribution times s (size biased): the collision has sigma pp and the surface pf;
//   - a connection draws s as the walk from its first end would, and has one more factor s where its other end is a collision.
// The kernel is the same from both ends of a segment, so the path tracer, bdpt and mlt have one path integral.
//
// An aggregate (aggregatemedium.cs) whose volumes have kernels: every volume draws a scale of its own for the segment, and the aggregate
// is then the classical aggregate of its volumes at their scales. A collision that a segment leaves belongs to one volume, chosen by
// its share of the extinction there, and that volume draws its scale times the scale; a connection that ends at a collision has the
// scales weighted by those shares as its factor. (A kernel on the aggregate itself is one more scale that all its volumes share.)
//
// The media that a segment is in at once through the boundary stack (compositemedium.cs) are treated as the volumes of an aggregate:
// each with a kernel draws its own scale, and the segment is in the composite of the media at their scales.
//
// The scale holds for the pieces of a segment that follow one another in the same medium (a segment that passes a surface that only
// bounds something); a piece in another medium, or after a gap, draws again: media with different kernels are uncorrelated with each
// other, which is the one case of a boundary between media that the papers define.
//
//   "string kernel"  "exponential" (default: the classical medium, nothing here is used)
//                    "gamma"       the Gamma distributed density of Davis and Mineev-Weinstein for pink noise: ff = (1 + tau / alpha)^-alpha.
//                                  "float kernelalpha", or the parameters of Jarabo et al. 2018 for the same transmittance,
//                                  "float kernelvariance" and "float kernelconcentration" (alpha = C^2 / Var(C))
//                    "deltasum"    a sum of exponentials: "float kernelscales" and "float kernelweights"
//                    "uniform"     a density uniform in 1 +- "float kernelhalfwidth"
//                    "linear"      a density with the linear distribution of table 1 (pdf 2/b (1 - x/b), b = 3 for the mean 1)

using System;
using System.Collections.Generic;

namespace pbrt
{
    using static pbrt;

    public enum KernelDistribution
    {
        Gamma,
        DeltaSum,
        Uniform,
        Linear
    }

    // TransportKernel Definition: the distribution of the density scale of a segment
    public sealed class TransportKernel
    {
        public static TransportKernel Create(ParameterDictionary parameters, FileLoc loc)
        {
            string name = parameters.GetOneString("kernel", "exponential");
            if (name == "exponential")
            {
                return null;
            }
            TransportKernel kernel = new TransportKernel();
            if (name == "gamma")
            {
                kernel.distribution = KernelDistribution.Gamma;
                Float variance = parameters.GetOneFloat("kernelvariance", 0);
                Float concentration = parameters.GetOneFloat("kernelconcentration", 1);
                kernel.alpha = variance > 0 ? concentration * concentration / variance : parameters.GetOneFloat("kernelalpha", 1);
                if (!(kernel.alpha > 0))
                {
                    ErrorExit(loc, "\"kernel\" \"gamma\": \"kernelalpha\" must be positive.");
                }
            }
            else if (name == "deltasum")
            {
                kernel.distribution = KernelDistribution.DeltaSum;
                List<Float> scales = parameters.GetFloatArray("kernelscales");
                List<Float> weights = parameters.GetFloatArray("kernelweights");
                if (scales.Count == 0 || scales.Count != weights.Count)
                {
                    ErrorExit(loc, "\"kernel\" \"deltasum\" needs \"kernelscales\" and as many \"kernelweights\".");
                }
                double total = 0, mean = 0;
                for (int i = 0; i < scales.Count; ++i)
                {
                    if (scales[i] < 0 || !(weights[i] > 0))
                    {
                        ErrorExit(loc, "\"kernel\" \"deltasum\": the scales must not be negative and the weights must be positive.");
                    }
                    total += weights[i];
                    mean += weights[i] * scales[i];
                }
                if (!(mean > 0))
                {
                    ErrorExit(loc, "\"kernel\" \"deltasum\": a scale must be positive.");
                }
                // (the scales are taken about their mean, so the coefficients of the medium are its mean coefficients)
                kernel.scales = new Float[scales.Count];
                kernel.weights = new Float[scales.Count];
                for (int i = 0; i < scales.Count; ++i)
                {
                    kernel.scales[i] = (Float)(scales[i] * total / mean);
                    kernel.weights[i] = (Float)(weights[i] / total);
                }
            }
            else if (name == "uniform")
            {
                kernel.distribution = KernelDistribution.Uniform;
                kernel.halfWidth = parameters.GetOneFloat("kernelhalfwidth", 0.5f);
                if (!(kernel.halfWidth > 0) || kernel.halfWidth > 1)
                {
                    ErrorExit(loc, "\"kernel\" \"uniform\": \"kernelhalfwidth\" must be in (0, 1].");
                }
            }
            else if (name == "linear")
            {
                kernel.distribution = KernelDistribution.Linear;
            }
            else
            {
                ErrorExit(loc, StringPrintf("\"%s\": unknown \"kernel\"; expected \"exponential\", \"gamma\", \"deltasum\", \"uniform\" or \"linear\".", name));
            }
            return kernel;
        }

        // A density scale for a segment that leaves a surface (the distribution) or a collision (the distribution times the scale)
        public Float Sample(bool fromCollision, VolumeServices rs)
        {
            switch (distribution)
            {
            case KernelDistribution.Gamma:
                // (the Gamma distribution of shape alpha and mean 1; times its variable it is that of shape alpha + 1)
                return (Float)(SampleGamma(fromCollision ? alpha + 1 : alpha, rs) / alpha);
            case KernelDistribution.DeltaSum:
            {
                double u = rs.GenerateRandomNumber(), running = 0;
                for (int i = 0; i < scales.Length; ++i)
                {
                    running += fromCollision ? weights[i] * scales[i] : weights[i];
                    if (u < running || i == scales.Length - 1)
                    {
                        return scales[i];
                    }
                }
                return scales[scales.Length - 1];
            }
            case KernelDistribution.Uniform:
            {
                double a = 1 - halfWidth, b = 1 + halfWidth, u = rs.GenerateRandomNumber();
                return (Float)(fromCollision ? Math.Sqrt(a * a + u * (b * b - a * a)) : a + u * (b - a));
            }
            default:
            {
                // pdf(x) = 2/3 (1 - x/3) on (0, 3); times x its distribution function is (x^2 / 2 - x^3 / 9) / 1.5
                double u = rs.GenerateRandomNumber();
                if (!fromCollision)
                {
                    return (Float)(3 * (1 - Math.Sqrt(1 - u)));
                }
                double low = 0, high = 3;
                for (int step = 0; step < 48; ++step)
                {
                    double middle = 0.5 * (low + high);
                    if ((middle * middle / 2 - middle * middle * middle / 9) / 1.5 < u)
                    {
                        low = middle;
                    }
                    else
                    {
                        high = middle;
                    }
                }
                return (Float)(0.5 * (low + high));
            }
            }
        }

        // A Gamma variate of the shape and scale 1 (Marsaglia and Tsang 2000; a shape below 1 by the variate of shape + 1)
        private static double SampleGamma(double shape, VolumeServices rs)
        {
            if (shape < 1)
            {
                double boost = Math.Max((double)rs.GenerateRandomNumber(), 1e-30);
                return SampleGamma(shape + 1, rs) * Math.Pow(boost, 1 / shape);
            }
            double d = shape - 1.0 / 3, c = 1 / Math.Sqrt(9 * d);
            while (true)
            {
                double u1 = Math.Max((double)rs.GenerateRandomNumber(), 1e-30), u2 = rs.GenerateRandomNumber();
                double normal = Math.Sqrt(-2 * Math.Log(u1)) * Math.Cos(2 * Math.PI * u2);
                double v = 1 + c * normal;
                if (v <= 0)
                {
                    continue;
                }
                v = v * v * v;
                double u = Math.Max((double)rs.GenerateRandomNumber(), 1e-30);
                if (Math.Log(u) < 0.5 * normal * normal + d - d * v + d * Math.Log(v))
                {
                    return d * v;
                }
            }
        }

        private KernelDistribution distribution;
        private Float alpha, halfWidth;
        private Float[] scales, weights;
    }

    // The scales of a segment: that of the medium, and for an aggregate those of its volumes
    public sealed class KernelScales
    {
        public Float common = 1;
        public Float[] members;
    }

    // KernelVolume Definition: the volume of a medium with a kernel. It draws the density scale of the segment and hands the segment to
    // the volume that the medium would have, for the medium at that scale.
    public sealed unsafe class KernelVolume : Volume
    {
        public KernelVolume(VolumeContext ctx, Medium medium) : base(ctx, medium)
        {
            aggregate = medium as AggregateMedium;
            if (aggregate != null && !aggregate.HasMemberKernels())
            {
                aggregate = null;
            }
            composite = medium as CompositeMedium;
            if (composite != null && !HasKernelChildren(composite))
            {
                composite = null;
            }
            memberCount = aggregate != null ? aggregate.MemberCount() : (composite != null ? composite.Children().Length : 0);
        }

        // Whether one of the media that overlap (compositemedium.cs: the media of the boundary stack that a segment is in at once) has a kernel
        public static bool HasKernelChildren(CompositeMedium composite)
        {
            Medium[] children = composite.Children();
            for (int k = 0; k < children.Length; ++k)
            {
                if (children[k].kernel != null)
                {
                    return true;
                }
            }
            return false;
        }

        private Medium Member(int k)
        {
            return aggregate != null ? aggregate.MemberMedium(k) : composite.Children()[k];
        }

        private static bool Near(Point3f a, Point3f b)
        {
            return DistanceSquared(a, b) <= 1e-6f * (1 + LengthSquared(new Vector3f(a)));
        }

        // The extinction of each volume of the aggregate at the point (zero where the point is outside it), and their sum
        private SampledSpectrum[] Shares(Point3f p, out SampledSpectrum total)
        {
            SampledSpectrum[] shares = new SampledSpectrum[memberCount];
            total = new SampledSpectrum(0f);
            for (int k = 0; k < shares.Length; ++k)
            {
                shares[k] = new SampledSpectrum(0f);
                if (aggregate == null || aggregate.MemberInside(k, p))
                {
                    MediumProperties mp = Member(k).SamplePoint(p, m_ctx.lambda, m_ctx.time);
                    shares[k] = mp.sigma_a + mp.sigma_s;
                    total += shares[k];
                }
            }
            return shares;
        }

        // The scales of a segment that leaves a surface, or a collision at the point. `ratio`: for an aggregate, the probability of the
        // volume that the collision was given to at each wavelength over that at the first, which chose it.
        private KernelScales Draw(bool fromCollision, Point3f collision, VolumeServices rs, out SampledSpectrum ratio)
        {
            ratio = new SampledSpectrum(1f);
            KernelScales scales = new KernelScales();
            if (memberCount == 0)
            {
                scales.common = medium.kernel.Sample(fromCollision, rs);
                return scales;
            }
            int owner = -1;
            if (fromCollision)
            {
                SampledSpectrum total;
                SampledSpectrum[] shares = Shares(collision, out total);
                if (total[0] > 0)
                {
                    Float u = rs.GenerateRandomNumber() * total[0], running = 0;
                    for (int k = 0; k < shares.Length; ++k)
                    {
                        running += shares[k][0];
                        if (shares[k][0] > 0 && (u < running || owner < 0))
                        {
                            owner = k;
                            if (u < running)
                            {
                                break;
                            }
                        }
                    }
                    for (int i = 0; i < NSpectrumSamples; ++i)
                    {
                        ratio[i] = total[i] > 0 ? (shares[owner][i] / total[i]) / (shares[owner][0] / total[0]) : 0;
                    }
                }
            }
            // (a kernel on the aggregate itself: the collision is one of the aggregate as a whole)
            if (medium.kernel != null)
            {
                scales.common = medium.kernel.Sample(fromCollision, rs);
            }
            scales.members = new Float[memberCount];
            for (int k = 0; k < scales.members.Length; ++k)
            {
                TransportKernel kernel = Member(k).kernel;
                scales.members[k] = kernel != null ? kernel.Sample(k == owner, rs) : 1;
            }
            return scales;
        }

        // The medium at the scales (scaledmedium.cs), in the light layer of the medium
        private Medium Realisation(KernelScales scales)
        {
            if (composite != null)
            {
                // the media that overlap, each at its scale (those with a kernel are always in a ScaledMedium, so the composite of
                // them has no kernel left)
                Medium[] children = composite.Children();
                Medium[] realised = new Medium[children.Length];
                for (int k = 0; k < children.Length; ++k)
                {
                    realised[k] = children[k];
                    if (children[k].kernel != null)
                    {
                        ScaledMedium child = new ScaledMedium(children[k], scales.members[k]);
                        child.layer = children[k].layer;
                        child.holdout = children[k].holdout;
                        realised[k] = child;
                    }
                }
                return new CompositeMedium(realised, composite.OverlapPriorities());
            }
            ScaledMedium scaled = new ScaledMedium(medium, scales.common);
            scaled.layer = medium.layer;
            scaled.holdout = medium.holdout;
            return scaled;
        }

        // The scales of the volumes of an aggregate are read by the aggregate while it integrates the segment (AggregateMedium.memberScales)
        private void Enter(KernelScales scales, out Float[] outerScales, out AggregateMedium outerOwner)
        {
            outerScales = AggregateMedium.memberScales;
            outerOwner = AggregateMedium.memberScalesOwner;
            if (aggregate != null)
            {
                AggregateMedium.memberScales = scales.members;
                AggregateMedium.memberScalesOwner = aggregate;
            }
        }

        private static void Leave(Float[] outerScales, AggregateMedium outerOwner)
        {
            AggregateMedium.memberScales = outerScales;
            AggregateMedium.memberScalesOwner = outerOwner;
        }

        public override bool Integrate(VolumeServices rs, Ray wi, out SampledSpectrum L, out SampledSpectrum transmittance, out SampledSpectrum weight,
                                       out Point3f P, out Ray wo, out VolumeGeometry g)
        {
            Vector3f direction = Normalize(wi.d);
            KernelScales scales;
            SampledSpectrum ratio = new SampledSpectrum(1f);
            if (m_ctx.kernelPieceMedium == medium && Near(wi.o, m_ctx.kernelPieceEnd) && Dot(direction, m_ctx.kernelPieceDirection) > 0.999999f)
            {
                // the segment goes on behind a surface that it only passed: the scales that it has
                scales = m_ctx.kernelPieceScale;
            }
            else
            {
                bool fromCollision = m_ctx.kernelCollisionMedium == medium && Near(wi.o, m_ctx.kernelCollision);
                scales = Draw(fromCollision, wi.o, rs, out ratio);
            }
            m_ctx.kernelPieceMedium = null;
            m_ctx.kernelCollisionMedium = null;
            Medium scaled = Realisation(scales);
            Float[] outer;
            AggregateMedium outerOwner;
            Enter(scales, out outer, out outerOwner);
            m_ctx.medium = scaled;
            bool hit;
            try
            {
                hit = Volume.Create(m_ctx, scaled).Integrate(rs, wi, out L, out transmittance, out weight, out P, out wo, out g);
            }
            finally
            {
                m_ctx.medium = medium;
                Leave(outer, outerOwner);
            }
            weight *= ratio;
            m_ctx.r *= ratio;
            if (g != null && !g.isSurface && g.scatter != null)
            {
                // a collision: it is a collision of the medium, and the next segment leaves it
                g.scatter = new MediumInteraction(g.scatter.p(), g.scatter.wo, g.scatter.time, medium, g.phase);
                m_ctx.kernelCollisionMedium = medium;
                m_ctx.kernelCollision = g.scatter.p();
            }
            else if (hit)
            {
                m_ctx.kernelPieceMedium = medium;
                m_ctx.kernelPieceEnd = P;
                m_ctx.kernelPieceDirection = direction;
                m_ctx.kernelPieceScale = scales;
            }
            return hit;
        }

        // The transmittance of a piece of a connection (VolumePathSupport.ShadowTransmittance says what its ends are): the pieces that
        // follow one another in the medium have one set of scales, drawn as the walk from the first end of the connection would, and the
        // piece that ends at a collision at the other end has the scale there as a factor
        public override SampledSpectrum Transmittance(VolumeServices rs, Point3f P0, Point3f P1)
        {
            KernelScales scales;
            SampledSpectrum ratio = new SampledSpectrum(1f);
            if (m_ctx.kernelChainActive && m_ctx.kernelChainMedium == medium)
            {
                scales = m_ctx.kernelChainScale;
            }
            else
            {
                scales = Draw(m_ctx.kernelChainActive && m_ctx.kernelOriginCollision, P0, rs, out ratio);
                m_ctx.kernelChainMedium = medium;
                m_ctx.kernelChainScale = scales;
            }
            Medium scaled = Realisation(scales);
            Float[] outer;
            AggregateMedium outerOwner;
            Enter(scales, out outer, out outerOwner);
            m_ctx.medium = scaled;
            SampledSpectrum T;
            try
            {
                T = Volume.Create(m_ctx, scaled).Transmittance(rs, P0, P1);
            }
            finally
            {
                m_ctx.medium = medium;
                Leave(outer, outerOwner);
            }
            T *= ratio;
            m_ctx.r *= ratio;
            if (m_ctx.kernelChainActive && m_ctx.kernelTargetCollision)
            {
                T *= scales.common;
                if (memberCount > 0)
                {
                    // (the scale of the collision at the end: those of the volumes by their shares of the extinction there)
                    SampledSpectrum total;
                    SampledSpectrum[] shares = Shares(P1, out total);
                    SampledSpectrum mixed = new SampledSpectrum(0f);
                    for (int k = 0; k < shares.Length; ++k)
                    {
                        mixed += scales.members[k] * shares[k];
                    }
                    T *= SafeDiv(mixed, total);
                }
            }
            return T;
        }

        public override SampledSpectrum Emission(VolumeServices rs, Point3f P0, Point3f P1)
        {
            SampledSpectrum ratio;
            KernelScales scales = Draw(false, P0, rs, out ratio);
            Medium scaled = Realisation(scales);
            Float[] outer;
            AggregateMedium outerOwner;
            Enter(scales, out outer, out outerOwner);
            m_ctx.medium = scaled;
            try
            {
                return Volume.Create(m_ctx, scaled).Emission(rs, P0, P1);
            }
            finally
            {
                m_ctx.medium = medium;
                Leave(outer, outerOwner);
            }
        }

        private readonly AggregateMedium aggregate;
        private readonly CompositeMedium composite;
        private readonly int memberCount;
    }
}
