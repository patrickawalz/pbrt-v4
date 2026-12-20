// (not in pbrt-v4) aggregatemedium.cs
//
// The volume aggregate of volumeaggregate.cs given to the volume integrator as a medium like any other, `MakeNamedMedium "name"
// "string type" "aggregate" "string members" [ ... ]` ("aggregate2", its name while the first aggregate with its own walk was
// beside it, is read as "aggregate"). Like every medium it is asked only for the majorants along a ray (SampleRay) and for its
// properties at a point (SamplePoint); the estimators of the transmittance, the trackers, equiangular sampling and its weighting
// against next event estimation, the double scattering, the once-more scattering and the residual tracking of the emission are
// those of the volumes of productionvolume.cs, for the volume integrator settings of the aggregate. The octree answers:
//
//   - SampleRay: one segment per leaf that the ray crosses (AggregateMajorantIterator). The majorant of a leaf is the sum
//     over its volumes of the largest density of each there times its extinction; its control and its mean are the same
//     sums with the smallest and the mean densities, given as the fractions of the majorant that the segments carry. The
//     volumes may differ in colour, and one fraction scales every wavelength alike: the control is the smallest of the
//     fractions of the wavelengths (it must not exceed the extinction at any), the mean is their mean (any value serves).
//   - SamplePoint: the sum of the volumes of the leaf at the point that hold it, with the mixture of their phase functions
//     by their scattering coefficients (what CompositeMedium does for media that overlap, over the few volumes of the leaf
//     and not over all the members).
//
// So the volume of an "aggregate" is whichever "scattering" asks for, with "tracker", "transmittance", "distancesampling",
// "doublescattering", "emission" and the rest read from the aggregate medium as from any medium, and the emission light
// ("emission_nee") as for any emissive medium.
//
// Decomposition tracking ("tracker" "decomposition", also under "spectral" "tracking"): the control component of a segment is the
// sum over the volumes of the leaf that know their coefficients without a lookup (Medium.ControlProperties) of those at their
// smallest density there (RayMajorantSegment.control, SegmentControl). A control collision belongs to one volume, chosen by its
// share of the control scattering, and so has its phase function; what is left of the medium at a point is the sum of the volumes
// less their control, with the phase functions mixed by what each has left. The walk that makes one control component for every
// wavelength takes the smallest of the coefficients over the wavelengths of each volume. An aggregate that emits has no control
// component. The phase function of a collision of overlapping volumes is a mixture by the scattering coefficients of the
// wavelength that samples: it is exact when the volumes have one phase function or the same colour.

using System;

namespace pbrt
{
    using static pbrt;

    public sealed unsafe class AggregateMajorantIterator : RayMajorantIterator
    {
        public AggregateMajorantIterator(VolumeAggregate aggregate, SampledSpectrum[] extinctions, Ray ray, Float tMax,
                                         AggregateMedium owner, SampledWavelengths lambda)
        {
            this.owner = owner;
            this.lambda = lambda;
            this.aggregate = aggregate;
            if (owner != null)
            {
                units = new MediumProperties[aggregate.MemberCount()];
                unitState = new int[aggregate.MemberCount()];
            }
            // (the iterator of the octree wants a direction of unit length; the segments are given in the units of the ray)
            length = Length(ray.d);
            this.extinctions = extinctions;
            interval = aggregate.GetIterator(ray.o, ray.d / length, tMax * length);
        }

        public override pstd.optional<RayMajorantSegment> Next()
        {
            if (!interval.Next())
            {
                return default;
            }
            SampledSpectrum largest = new SampledSpectrum(0f), smallest = new SampledSpectrum(0f), mean = new SampledSpectrum(0f);
            int[] volumes = interval.Volumes();
            for (int k = 0; k < volumes.Length; ++k)
            {
                SampledSpectrum extinction = extinctions[volumes[k]];
                largest += interval.MaxDensity(k) * extinction;
                smallest += interval.MinDensity(k) * extinction;
                mean += interval.MeanDensity(k) * extinction;
            }
            RayMajorantSegment seg = new RayMajorantSegment { tMin = interval.Start() / length, tMax = interval.End() / length, sigma_maj = largest };
            Float control = 1, average = 0;
            int counted = 0;
            for (int i = 0; i < NSpectrumSamples; ++i)
            {
                if (largest[i] > 0)
                {
                    control = std.min(control, smallest[i] / largest[i]);
                    average += mean[i] / largest[i];
                    ++counted;
                }
            }
            if (counted > 0)
            {
                seg.controlFraction = std.max<Float>(0, control);
                seg.averageFraction = std.min<Float>(1, std.max(seg.controlFraction, average / counted));
            }
            if (owner != null)
            {
                seg.control = Control(volumes);
            }
            return seg;
        }

        // The control component of the interval for decomposition tracking: each volume of it that has a smallest density there and
        // knows its coefficients without a lookup (Medium.ControlProperties) gives its coefficients at that density
        private SegmentControl Control(int[] volumes)
        {
            int n = volumes.Length;
            int[] ids = new int[n];
            SampledSpectrum[] spectralA = new SampledSpectrum[n], spectralS = new SampledSpectrum[n];
            SampledSpectrum[] flatA = new SampledSpectrum[n], flatS = new SampledSpectrum[n];
            PhaseFunction[] phases = new PhaseFunction[n];
            SampledSpectrum sumA = new SampledSpectrum(0f), sumS = new SampledSpectrum(0f);
            Float sumFlatA = 0, sumFlatS = 0;
            bool any = false;
            for (int k = 0; k < n; ++k)
            {
                ids[k] = volumes[k];
                spectralA[k] = new SampledSpectrum(0f);
                spectralS[k] = new SampledSpectrum(0f);
                flatA[k] = new SampledSpectrum(0f);
                flatS[k] = new SampledSpectrum(0f);
                // (a volume at a scale of its density, kernelmedium.cs, has its control at that scale)
                Float least = interval.MinDensity(k) * owner.ScaleOf(volumes[k]);
                if (!(least > 0))
                {
                    continue;
                }
                int index = volumes[k];
                if (unitState[index] == 0)
                {
                    Medium member = aggregate.Member(index).medium;
                    unitState[index] = !member.IsEmissive() && member.ControlProperties(lambda, out units[index]) ? 1 : -1;
                }
                if (unitState[index] < 0)
                {
                    continue;
                }
                MediumProperties unit = units[index];
                spectralA[k] = least * unit.sigma_a;
                spectralS[k] = least * unit.sigma_s;
                // (the smallest over the wavelengths is below the coefficient at each, wherever the density is above its smallest)
                flatA[k] = new SampledSpectrum(least * unit.sigma_a.MinComponentValue());
                flatS[k] = new SampledSpectrum(least * unit.sigma_s.MinComponentValue());
                phases[k] = unit.phase;
                sumA += spectralA[k];
                sumS += spectralS[k];
                sumFlatA += flatA[k][0];
                sumFlatS += flatS[k][0];
                any = true;
            }
            if (!any)
            {
                return null;
            }
            SegmentControl control = new SegmentControl();
            control.sigma_a = sumA;
            control.sigma_s = sumS;
            control.flatA = sumFlatA;
            control.flatS = sumFlatS;
            control.phase = MixturePhaseFunction.Combine(phases, spectralS);
            control.flatPhase = MixturePhaseFunction.Combine(phases, flatS);
            AggregateMedium medium = owner;
            control.residual = (p, w, wavelengths, time, flat) =>
                medium.ResidualAt(ids, flat ? flatA : spectralA, flat ? flatS : spectralS, p, w, wavelengths, time);
            return control;
        }

        public override string ToString()
        {
            return StringPrintf("[ AggregateMajorantIterator start: %f end: %f ]", interval.Start(), interval.End());
        }

        private VolumeAggregate.Iterator interval;
        private AggregateMedium owner;
        private SampledWavelengths lambda;
        private VolumeAggregate aggregate;
        private MediumProperties[] units;
        private int[] unitState;
        private SampledSpectrum[] extinctions;
        private Float length;
    }

    public sealed unsafe class AggregateMedium : Medium, IMajorantMedium<RayMajorantIterator>
    {
        public AggregateMedium(Medium[] media, Float threshold, int maxDepth, FileLoc loc)
        {
            // (the octree, and what the emission light asks, are those of "aggregate")
            inner = new AggregateBase(media, threshold, maxDepth, loc);
            aggregate = inner.Aggregate();
        }

        public static AggregateMedium Create(Medium[] media, ParameterDictionary parameters, FileLoc loc)
        {
            if (media.Length == 0)
            {
                ErrorExit(loc, "An \"aggregate2\" medium needs \"string members\".");
            }
            Float threshold = parameters.GetOneFloat("threshold", 2);
            int maxDepth = parameters.GetOneInt("maxdepth", 6);
            if (!(threshold > 0) || maxDepth < 0 || maxDepth > 10)
            {
                ErrorExit(loc, "\"threshold\" must be positive and \"maxdepth\" between 0 and 10.");
            }
            return new AggregateMedium(media, threshold, maxDepth, loc);
        }

        public override string ToString()
        {
            return StringPrintf("[ AggregateMedium members: %d leaves: %d ]", aggregate.MemberCount(), aggregate.LeafCount());
        }

        public override bool IsEmissive() { return inner.IsEmissive(); }

        public VolumeAggregate Aggregate() { return aggregate; }

        public override bool EmissionRegion(out Bounds3f mediumBounds, out Transform renderFromMedium)
        {
            return inner.EmissionRegion(out mediumBounds, out renderFromMedium);
        }

        public override Float EmissionBoundUnit(Bounds3f unitBox)
        {
            return inner.EmissionBoundUnit(unitBox);
        }

        public override MediumProperties SamplePoint(Point3f p, SampledWavelengths lambda)
        {
            return SamplePoint(p, lambda, 0);
        }

        // The sum of the volumes of the leaf at the point that hold the point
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
        // (not in pbrt-v4) Set by the walks that estimate a transmittance: they use the coefficients of a point, never its phase function
        // or emission, which the lookup then does not build
        [ThreadStatic]
        public static bool CoefficientsOnly;

        // (kernelmedium.cs) The scale of the density of each volume for the segment that a KernelVolume has the aggregate integrate: the
        // volumes that have a kernel are not exponential, each with a scale of its own. null: every volume as it is.
        [ThreadStatic]
        public static Float[] memberScales;
        // (the aggregate that the scales are those of: another aggregate that the same thread asks meanwhile has none)
        [ThreadStatic]
        public static AggregateMedium memberScalesOwner;

        public int MemberCount()
        {
            return aggregate.MemberCount();
        }

        public Medium MemberMedium(int index)
        {
            return aggregate.Member(index).medium;
        }

        public bool MemberInside(int index, Point3f p)
        {
            return aggregate.Member(index).Inside(p);
        }

        // Whether a volume of the aggregate has a kernel
        public bool HasMemberKernels()
        {
            for (int i = 0; i < aggregate.MemberCount(); ++i)
            {
                if (aggregate.Member(i).medium.kernel != null)
                {
                    return true;
                }
            }
            return false;
        }

        // Whether a volume of the aggregate has a designed free flight (freepathkernel.cs), which the aggregate cannot carry
        public bool HasMemberFreePaths()
        {
            for (int i = 0; i < aggregate.MemberCount(); ++i)
            {
                if (aggregate.Member(i).medium.freePath != null)
                {
                    return true;
                }
            }
            return false;
        }

        public bool HasMemberBlends()
        {
            for (int i = 0; i < aggregate.MemberCount(); ++i)
            {
                if (aggregate.Member(i).medium.blend != null)
                {
                    return true;
                }
            }
            return false;
        }

        public Float ScaleOf(int index)
        {
            return memberScales != null && memberScalesOwner == this ? memberScales[index] : 1;
        }

        private MediumProperties AtScale(MediumProperties mp, int index)
        {
            if (memberScales != null && memberScalesOwner == this)
            {
                mp.sigma_a *= memberScales[index];
                mp.sigma_s *= memberScales[index];
            }
            return mp;
        }

        private MediumProperties SampleAt(Point3f p, Vector3f w, bool directed, SampledWavelengths lambda, Float time)
        {
            if (CoefficientsOnly)
            {
                MediumProperties sum = default;
                sum.sigma_a = new SampledSpectrum(0f);
                sum.sigma_s = new SampledSpectrum(0f);
                sum.Le = new SampledSpectrum(0f);
                int[] here = aggregate.VolumesAt(p);
                if (here != null)
                {
                    for (int k = 0; k < here.Length; ++k)
                    {
                        AggregateMember member = aggregate.Member(here[k]);
                        if (member.Inside(p))
                        {
                            MediumProperties onlyHere = AtScale(directed ? member.medium.SamplePoint(p, w, lambda, time) : member.medium.SamplePoint(p, lambda, time), here[k]);
                            sum.sigma_a += onlyHere.sigma_a;
                            sum.sigma_s += onlyHere.sigma_s;
                        }
                    }
                }
                return sum;
            }
            MediumProperties total = default;
            total.sigma_a = new SampledSpectrum(0f);
            total.sigma_s = new SampledSpectrum(0f);
            total.Le = new SampledSpectrum(0f);
            int[] volumes = aggregate.VolumesAt(p);
            if (volumes == null || volumes.Length == 0)
            {
                return total;
            }
            if (volumes.Length == 1)
            {
                AggregateMember only = aggregate.Member(volumes[0]);
                return only.Inside(p) ? AtScale(directed ? only.medium.SamplePoint(p, w, lambda, time) : only.medium.SamplePoint(p, lambda, time), volumes[0]) : total;
            }
            MediumProperties[] properties = new MediumProperties[volumes.Length];
            SampledSpectrum emission = new SampledSpectrum(0f);
            int scattering = 0, last = -1;
            for (int k = 0; k < volumes.Length; ++k)
            {
                AggregateMember member = aggregate.Member(volumes[k]);
                if (!member.Inside(p))
                {
                    properties[k].sigma_s = new SampledSpectrum(0f);
                    continue;
                }
                properties[k] = AtScale(directed ? member.medium.SamplePoint(p, w, lambda, time) : member.medium.SamplePoint(p, lambda, time), volumes[k]);
                total.sigma_a += properties[k].sigma_a;
                total.sigma_s += properties[k].sigma_s;
                emission += properties[k].sigma_a * properties[k].Le;
                if (properties[k].sigma_s[0] > 0)
                {
                    ++scattering;
                    last = k;
                }
                else if (last < 0 && properties[k].phase != null)
                {
                    total.phase = properties[k].phase;
                }
            }
            // (the integrators gather sigma_a Le, which is the sum of those of the volumes)
            for (int c = 0; c < NSpectrumSamples; ++c)
            {
                total.Le[c] = total.sigma_a[c] > 0 ? emission[c] / total.sigma_a[c] : 0;
            }
            if (scattering == 0)
            {
                return total;
            }
            // The collision is with one volume (MixturePhaseFunction.Combine)
            PhaseFunction[] scatterers = new PhaseFunction[volumes.Length];
            SampledSpectrum[] coefficients = new SampledSpectrum[volumes.Length];
            for (int k = 0; k < volumes.Length; ++k)
            {
                coefficients[k] = properties[k].sigma_s;
                scatterers[k] = properties[k].phase;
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
            SampledSpectrum[] extinctions = new SampledSpectrum[aggregate.MemberCount()];
            for (int i = 0; i < extinctions.Length; ++i)
            {
                extinctions[i] = aggregate.Member(i).medium.AggregateExtinction(lambda);
                if (memberScales != null && memberScalesOwner == this)
                {
                    extinctions[i] *= memberScales[i];
                }
            }
            // (the control components of the segments are made only for the walks that use them, and for an aggregate that does not emit)
            bool controls = volumeIntegrator.tracker is DecompositionTracker && !inner.IsEmissive();
            return new AggregateMajorantIterator(aggregate, extinctions, ray, tMax, controls ? this : null, lambda);
        }

        // What the volumes of a control segment are at a point less the control of each: their summed coefficients, and the phase
        // function of the scattering that is left, a mixture of theirs by what each has left (that of the wavelength that samples)
        internal MediumProperties ResidualAt(int[] ids, SampledSpectrum[] controlA, SampledSpectrum[] controlS, Point3f p, Vector3f w,
                                             SampledWavelengths lambda, Float time)
        {
            MediumProperties total = default;
            total.sigma_a = new SampledSpectrum(0f);
            total.sigma_s = new SampledSpectrum(0f);
            total.Le = new SampledSpectrum(0f);
            PhaseFunction[] phases = new PhaseFunction[ids.Length];
            SampledSpectrum[] left = new SampledSpectrum[ids.Length];
            SampledSpectrum emission = new SampledSpectrum(0f);
            for (int k = 0; k < ids.Length; ++k)
            {
                AggregateMember member = aggregate.Member(ids[k]);
                if (!member.Inside(p))
                {
                    continue;
                }
                MediumProperties properties = AtScale(member.medium.SamplePoint(p, w, lambda, time), ids[k]);
                SampledSpectrum sigma_a = ClampZero(properties.sigma_a - controlA[k]);
                SampledSpectrum sigma_s = ClampZero(properties.sigma_s - controlS[k]);
                total.sigma_a += sigma_a;
                total.sigma_s += sigma_s;
                emission += properties.sigma_a * properties.Le;
                phases[k] = properties.phase;
                left[k] = sigma_s;
                if (total.phase == null && properties.phase != null)
                {
                    total.phase = properties.phase;
                }
            }
            for (int c = 0; c < NSpectrumSamples; ++c)
            {
                total.Le[c] = total.sigma_a[c] > 0 ? emission[c] / total.sigma_a[c] : 0;
            }
            PhaseFunction mixed = MixturePhaseFunction.Combine(phases, left);
            if (mixed != null)
            {
                total.phase = mixed;
            }
            return total;
        }


        public override RayMajorantIterator SampleRay(Ray ray, Float tMax, SampledWavelengths lambda, ScratchBuffer buf)
        {
            return SampleRay(ray, tMax, lambda);
        }

        private AggregateBase inner;
        private VolumeAggregate aggregate;
    }
}
