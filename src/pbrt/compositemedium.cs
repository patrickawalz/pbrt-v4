// (not in pbrt-v4) compositemedium.cs
//
// Overlapping volumes, Fong et al., "Production Volume Rendering", section 3.9. The volumes that a path is inside of at
// the same time are made of particles that do not react to each other, so the combined volume has the sum of their
// absorption and scattering coefficients, one integrator runs over it, and a collision belongs to one volume: the
// probability that it is volume i is sigma_s,i / sum(sigma_s). The majorant is the sum of the majorants, and the emission
// is the sum of sigma_a * Le (the radiance of the volumes is not additive, their emission coefficients are).
//
// A CompositeMedium is a Medium like any other, so the walks, the shadow rays and bdpt need no change: the boundary stack
// hands them the composite in place of the medium on top when several of the media that it holds can overlap.

using System;
using System.Collections.Concurrent;

namespace pbrt
{

    // MixturePhaseFunction Definition
    //
    // The phase function of a collision in overlapping volumes: the phase function of volume i is chosen with probability
    // weights[i], as a BSDF chooses a lobe. Made by Combine() the mixture is exact for every wavelength: the probabilities are
    // the mean over the wavelengths of the share of each volume in the scattering, and the value (pSpectral) is the mixture of
    // the shares of each wavelength, so that volumes of different colour and phase function are right for all four wavelengths.
    // (With the shares of the wavelength that samples, for all of them, the colours are biased: BdptVolume.MixtureValuePerWavelength.)
    public sealed unsafe class MixturePhaseFunction : PhaseFunction
    {
        // MixturePhaseFunction Public Methods
        public MixturePhaseFunction(PhaseFunction[] phases, Float[] weights)
        {
            this.phases = phases;
            this.weights = weights;
        }

        // (not in pbrt-v4) With the share of each component in the scattering of each wavelength: the component is chosen with
        // the probabilities `weights` (the same for every wavelength) and pSpectral() is the exact mixture of each wavelength
        public MixturePhaseFunction(PhaseFunction[] phases, Float[] weights, SampledSpectrum[] shares)
        {
            this.phases = phases;
            this.weights = weights;
            this.shares = shares;
        }

        // The phase function of a collision in overlapping volumes: sigma_s[k] is the scattering coefficient of volume k at the point
        // and phases[k] its phase function (null where it does not scatter). null where nothing scatters; the phase function itself
        // where one volume does. With several, a lobe is chosen as a BSDF chooses one: with probabilities that do not depend on the
        // wavelength (the mean over the wavelengths of the share of the volume), and the value is the exact mixture of each
        // wavelength, pSpectral(), so that the volumes may differ in colour and in phase function.
        public static PhaseFunction Combine(PhaseFunction[] phases, SampledSpectrum[] sigma_s)
        {
            int count = 0, last = -1;
            SampledSpectrum total = new SampledSpectrum(0f);
            for (int k = 0; k < phases.Length; ++k)
            {
                if (phases[k] != null && sigma_s[k].MaxComponentValue() > 0)
                {
                    ++count;
                    last = k;
                    total += sigma_s[k];
                }
            }
            if (count == 0)
            {
                return null;
            }
            if (count == 1)
            {
                return phases[last];
            }
            PhaseFunction[] chosen = new PhaseFunction[count];
            Float[] probabilities = new Float[count];
            SampledSpectrum[] exact = new SampledSpectrum[count];
            int n = 0;
            Float sum = 0;
            int wavelengths = 0;
            for (int c = 0; c < NSpectrumSamples; ++c)
            {
                if (total[c] > 0)
                {
                    ++wavelengths;
                }
            }
            for (int k = 0; k < phases.Length; ++k)
            {
                if (phases[k] == null || !(sigma_s[k].MaxComponentValue() > 0))
                {
                    continue;
                }
                chosen[n] = phases[k];
                SampledSpectrum share = new SampledSpectrum(0f);
                Float mean = 0;
                for (int c = 0; c < NSpectrumSamples; ++c)
                {
                    share[c] = total[c] > 0 ? sigma_s[k][c] / total[c] : 0;
                    mean += share[c];
                }
                exact[n] = share;
                probabilities[n] = mean / wavelengths;
                sum += probabilities[n];
                ++n;
            }
            if (!(sum > 0))
            {
                return chosen[0];
            }
            for (int k = 0; k < count; ++k)
            {
                probabilities[k] /= sum;
            }
            return new MixturePhaseFunction(chosen, probabilities, exact);
        }

        public override bool WavelengthDependent()
        {
            return shares != null;
        }

        public override SampledSpectrum pSpectral(Vector3f wo, Vector3f wi)
        {
            if (shares == null)
            {
                return new SampledSpectrum(p(wo, wi));
            }
            SampledSpectrum sum = new SampledSpectrum(0f);
            for (int i = 0; i < phases.Length; ++i)
            {
                sum += shares[i] * phases[i].p(wo, wi);
            }
            return sum;
        }

        public override string ToString()
        {
            return pbrt.StringPrintf("[ MixturePhaseFunction components: %d ]", phases.Length);
        }

        public override Float p(Vector3f wo, Vector3f wi)
        {
            Float sum = 0;
            for (int i = 0; i < phases.Length; ++i)
                sum += weights[i] * phases[i].p(wo, wi);
            return sum;
        }

        public override pstd.optional<PhaseFunctionSample> Sample_p(Vector3f wo, Point2f u)
        {
            // Choose the component with u[0], and use it again after the choice
            int index = phases.Length - 1;
            Float lower = 0;
            for (int i = 0; i < phases.Length - 1; ++i)
            {
                if (u.x < lower + weights[i])
                {
                    index = i;
                    break;
                }
                lower += weights[i];
            }
            Float remapped = Math.Min((u.x - lower) / weights[index], pbrt.OneMinusEpsilon);
            pstd.optional<PhaseFunctionSample> ps = phases[index].Sample_p(wo, new Point2f(remapped, u.y));
            if (!ps)
                return default;
            PhaseFunctionSample sample = ps.value();
            sample.p = p(wo, sample.wi);
            sample.pdf = PDF(wo, sample.wi);
            return sample;
        }

        public override Float PDF(Vector3f wo, Vector3f wi)
        {
            Float sum = 0;
            for (int i = 0; i < phases.Length; ++i)
                sum += weights[i] * phases[i].PDF(wo, wi);
            return sum;
        }

        // (not in pbrt-v4) Whether the first wavelength can choose every component (SampleFirstWavelength)
        public bool FirstWavelengthChoosesEvery()
        {
            if (shares == null)
            {
                return false;
            }
            for (int i = 0; i < phases.Length; ++i)
            {
                if (!(shares[i][0] > 0))
                {
                    return false;
                }
            }
            return true;
        }

        // (not in pbrt-v4) Path-level spectral MIS: where the first wavelength can choose every component, the direction is drawn from
        // the mixture of that wavelength alone (pdf of the first wavelength in `pdf`), and pdfs holds the pdf each wavelength would
        // have had for the direction. Where it cannot, false.
        public bool SampleFirstWavelength(Vector3f wo, Point2f u, out Vector3f wi, out Float pdf, out SampledSpectrum pdfs)
        {
            wi = default;
            pdf = 0;
            pdfs = default;
            if (shares == null)
            {
                return false;
            }
            for (int i = 0; i < phases.Length; ++i)
            {
                if (!(shares[i][0] > 0))
                {
                    return false;
                }
            }
            int index = phases.Length - 1;
            Float lower = 0;
            for (int i = 0; i < phases.Length - 1; ++i)
            {
                if (u.x < lower + shares[i][0])
                {
                    index = i;
                    break;
                }
                lower += shares[i][0];
            }
            Float remapped = Math.Min((u.x - lower) / shares[index][0], pbrt.OneMinusEpsilon);
            pstd.optional<PhaseFunctionSample> ps = phases[index].Sample_p(wo, new Point2f(remapped, u.y));
            if (!ps)
            {
                return false;
            }
            wi = ps.value().wi;
            pdfs = new SampledSpectrum(0f);
            for (int i = 0; i < phases.Length; ++i)
            {
                pdfs += shares[i] * phases[i].PDF(wo, wi);
            }
            pdf = pdfs[0];
            return pdf > 0;
        }

        // The components and their probabilities, for the polarised Mueller matrix of the mixture
        internal PhaseFunction[] Phases()
        {
            return phases;
        }

        internal Float[] Weights()
        {
            return weights;
        }

        // MixturePhaseFunction Private Members
        private PhaseFunction[] phases;
        private Float[] weights;
        private SampledSpectrum[] shares;
    }

    // MergedMajorantIterator Definition
    //
    // The segments of the children, cut at every breakpoint of any of them, with the sum of the majorants of the children
    // that have a segment over the piece. Stretches where no child has a majorant are skipped.
    public sealed unsafe class MergedMajorantIterator : RayMajorantIterator
    {
        // MergedMajorantIterator Public Methods
        public MergedMajorantIterator(Medium[] children, Ray ray, Float tMax, SampledWavelengths lambda, ScratchBuffer buf)
        {
            iterators = new RayMajorantIterator[children.Length];
            segments = new RayMajorantSegment[children.Length];
            hasSegment = new bool[children.Length];
            for (int i = 0; i < children.Length; ++i)
            {
                iterators[i] = children[i].SampleRay(ray, tMax, lambda, buf);
                Fetch(i);
            }
            t = 0;
        }

        public override pstd.optional<RayMajorantSegment> Next()
        {
            while (true)
            {
                Float next = Float.PositiveInfinity;
                SampledSpectrum sum = new SampledSpectrum(0f);
                bool anyActive = false;
                bool anyLeft = false;
                for (int i = 0; i < iterators.Length; ++i)
                {
                    while (hasSegment[i] && segments[i].tMax <= t)
                        Fetch(i);
                    if (!hasSegment[i])
                        continue;
                    anyLeft = true;
                    if (segments[i].tMin > t)
                    {
                        next = Math.Min(next, segments[i].tMin);
                        continue;
                    }
                    anyActive = true;
                    sum += segments[i].sigma_maj;
                    next = Math.Min(next, segments[i].tMax);
                }
                if (!anyLeft)
                    return default;
                RayMajorantSegment merged = new RayMajorantSegment { tMin = t, tMax = next, sigma_maj = sum };
                t = next;
                if (anyActive && (bool)sum)
                    return merged;
                if (Float.IsPositiveInfinity(next))
                    return default;
            }
        }

        public override string ToString()
        {
            return pbrt.StringPrintf("[ MergedMajorantIterator children: %d t: %f ]", iterators.Length, t);
        }

        // MergedMajorantIterator Private Methods
        private void Fetch(int index)
        {
            pstd.optional<RayMajorantSegment> seg = iterators[index].Next();
            hasSegment[index] = (bool)seg;
            if (hasSegment[index])
                segments[index] = seg.value();
        }

        // MergedMajorantIterator Private Members
        private RayMajorantIterator[] iterators;
        private RayMajorantSegment[] segments;
        private bool[] hasSegment;
        private Float t;
    }

    // CompositeMedium Definition
    public sealed unsafe class CompositeMedium : Medium, IMajorantMedium<RayMajorantIterator>
    {
        // CompositeMedium Public Methods
        // overlapPriorities[i] is the rank of the integrator of children[i]: the combined volume runs with the volume
        // integrator of the child of the highest rank, and of the one entered last among those
        public CompositeMedium(Medium[] children, int[] overlapPriorities)
        {
            this.children = children;
            this.overlapPriorities = overlapPriorities;
            int best = 0;
            for (int i = 0; i < children.Length; ++i)
            {
                emissive |= children[i].IsEmissive();
                if (overlapPriorities[i] >= overlapPriorities[best])
                    best = i;
            }
            volumeIntegrator = children[best].volumeIntegrator;
        }

        public override string ToString()
        {
            return pbrt.StringPrintf("[ CompositeMedium children: %d ]", children.Length);
        }

        public override bool IsEmissive() { return emissive; }

        // The holdouts of the volumes that overlap add up, as their extinctions do
        public override bool HasHoldout()
        {
            for (int i = 0; i < children.Length; ++i)
            {
                if (children[i].HasHoldout())
                    return true;
            }
            return false;
        }

        public override SampledSpectrum HoldoutCoefficient(Point3f p, Vector3f w, SampledWavelengths lambda, Float time)
        {
            SampledSpectrum sum = new SampledSpectrum(0f);
            for (int i = 0; i < children.Length; ++i)
            {
                if (children[i].HasHoldout())
                    sum += children[i].HoldoutCoefficient(p, w, lambda, time);
            }
            return sum;
        }

        public Medium[] Children() { return children; }

        public int[] OverlapPriorities() { return overlapPriorities; }

        public override MediumProperties SamplePoint(Point3f p, SampledWavelengths lambda)
        {
            return SamplePoint(p, lambda, 0);
        }

        public override MediumProperties SamplePoint(Point3f p, SampledWavelengths lambda, Float time)
        {
            return SampleAt(p, new Vector3f(0, 0, 0), false, lambda, time);
        }

        // (not in pbrt-v4) With the direction of travel, for the media inside whose extinction depends on it
        public override MediumProperties SamplePoint(Point3f p, Vector3f w, SampledWavelengths lambda, Float time)
        {
            return SampleAt(p, w, true, lambda, time);
        }

        // directed: w is the direction of travel, and the media inside are asked with it
        private MediumProperties SampleAt(Point3f p, Vector3f w, bool directed, SampledWavelengths lambda, Float time)
        {
            MediumProperties total = default;
            total.sigma_a = new SampledSpectrum(0f);
            total.sigma_s = new SampledSpectrum(0f);
            SampledSpectrum emission = new SampledSpectrum(0f);
            MediumProperties[] properties = new MediumProperties[children.Length];
            for (int i = 0; i < children.Length; ++i)
            {
                properties[i] = (directed ? children[i].SamplePoint(p, w, lambda, time) : children[i].SamplePoint(p, lambda, time));
                total.sigma_a += properties[i].sigma_a;
                total.sigma_s += properties[i].sigma_s;
                // a child whose density may exceed its majorant makes the sum's null coefficient signed
                total.signedNull |= properties[i].signedNull;
                emission += properties[i].sigma_a * properties[i].Le;
            }
            // The integrators gather sigma_a * Le, which is the sum of those of the children
            total.Le = new SampledSpectrum(0f);
            if (emissive)
            {
                for (int c = 0; c < pbrt.NSpectrumSamples; ++c)
                    total.Le[c] = total.sigma_a[c] > 0 ? emission[c] / total.sigma_a[c] : 0;
            }

            // The collision is with one volume (MixturePhaseFunction.Combine)
            PhaseFunction[] scatterers = new PhaseFunction[children.Length];
            SampledSpectrum[] coefficients = new SampledSpectrum[children.Length];
            for (int i = 0; i < children.Length; ++i)
            {
                coefficients[i] = properties[i].sigma_s;
                scatterers[i] = properties[i].sigma_s.MaxComponentValue() > 0 ? properties[i].phase : null;
            }
            PhaseFunction mixed = MixturePhaseFunction.Combine(scatterers, coefficients);
            if (mixed != null)
            {
                total.phase = mixed;
            }
            return total;
        }

        public RayMajorantIterator SampleRay(Ray ray, Float tMax, SampledWavelengths lambda)
        {
            return SampleRay(ray, tMax, lambda, new ScratchBuffer());
        }

        public override RayMajorantIterator SampleRay(Ray ray, Float tMax, SampledWavelengths lambda, ScratchBuffer buf)
        {
            return buf.Alloc(new MergedMajorantIterator(children, ray, tMax, lambda, buf));
        }

        // A lower bound that every child guarantees, so the sum is one
        public override SampledSpectrum ControlExtinction(SampledWavelengths lambda)
        {
            SampledSpectrum sum = new SampledSpectrum(0f);
            for (int i = 0; i < children.Length; ++i)
                sum += children[i].ControlExtinction(lambda);
            return sum;
        }

        // CompositeMedium Private Members
        private Medium[] children;
        private int[] overlapPriorities;
        private bool emissive;
    }

    // CompositeMediumCache Definition
    //
    // One CompositeMedium for every combination of media that occurs, found without allocating: the key is a hash of
    // the entries of the stack, checked against the children of the entry.
    public static class CompositeMediumCache
    {
        // CompositeMediumCache Public Methods
        public static Medium Get(in BoundaryStack stack, int count)
        {
            long key = 17;
            for (int i = 0; i < count; ++i)
            {
                BoundaryStackElement element = stack.ElementFromTop(i);
                key = key * 1000003 + System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(element.medium);
                key = key * 1000003 + element.overlapPriority;
            }
            if (cache.TryGetValue(key, out CompositeMedium[] entries))
            {
                for (int e = 0; e < entries.Length; ++e)
                {
                    if (Matches(entries[e], stack, count))
                        return entries[e];
                }
            }
            lock (cache)
            {
                CompositeMedium[] old = cache.TryGetValue(key, out CompositeMedium[] existing) ? existing : new CompositeMedium[0];
                for (int e = 0; e < old.Length; ++e)
                {
                    if (Matches(old[e], stack, count))
                        return old[e];
                }
                // Children from the bottom of the part of the stack that overlaps up to the top, so that equal stacks
                // make equal composites
                Medium[] children = new Medium[count];
                int[] priorities = new int[count];
                for (int i = 0; i < count; ++i)
                {
                    BoundaryStackElement element = stack.ElementFromTop(i);
                    children[count - 1 - i] = element.medium;
                    priorities[count - 1 - i] = element.overlapPriority;
                }
                CompositeMedium made = new CompositeMedium(children, priorities);
                CompositeMedium[] grown = new CompositeMedium[old.Length + 1];
                Array.Copy(old, grown, old.Length);
                grown[old.Length] = made;
                cache[key] = grown;
                return made;
            }
        }

        // CompositeMediumCache Private Methods
        private static bool Matches(CompositeMedium composite, in BoundaryStack stack, int count)
        {
            Medium[] children = composite.Children();
            if (children.Length != count)
                return false;
            for (int i = 0; i < count; ++i)
            {
                BoundaryStackElement element = stack.ElementFromTop(i);
                if (!ReferenceEquals(children[count - 1 - i], element.medium) ||
                    composite.OverlapPriorities()[count - 1 - i] != element.overlapPriority)
                    return false;
            }
            return true;
        }

        // CompositeMediumCache Private Members
        private static readonly ConcurrentDictionary<long, CompositeMedium[]> cache = new ConcurrentDictionary<long, CompositeMedium[]>();
    }

}  // namespace pbrt
