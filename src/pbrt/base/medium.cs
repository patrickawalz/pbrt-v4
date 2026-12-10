// pbrt is Copyright(c) 1998-2020 Matt Pharr, Wenzel Jakob, and Greg Humphreys.
// The pbrt source code is licensed under the Apache License, Version 2.0.
// SPDX: Apache-2.0
// base/medium.h
//
// PhaseFunction, RayMajorantIterator and Medium are TaggedPointers in C++; here each is an abstract
// class and the types it tags are sealed subclasses (a null TaggedPointer is null). The inline
// dispatch methods defined in media.h become the abstract methods below.

using System;

namespace pbrt
{

    // PhaseFunctionSample Definition
    public struct PhaseFunctionSample
    {
        public Float p;
        public Vector3f wi;
        public Float pdf;
        // (not in pbrt-v4) A phase function that is not the same at every wavelength may return the value at each of them with
        // the sample (the weight of the path is then spec / pdf), and a sample may be the ray going on undisturbed (delta: wi is
        // -wo, no MIS, and it does not count as a bounce)
        public SampledSpectrum spec;
        public bool hasSpec;
        public bool delta;
    }

    // PhaseFunction Definition
    public abstract unsafe class PhaseFunction
    {
        // PhaseFunction Interface
        public abstract override string ToString();
        public abstract Float p(Vector3f wo, Vector3f wi);
        public abstract pstd.optional<PhaseFunctionSample> Sample_p(Vector3f wo, Point2f u);
        public abstract Float PDF(Vector3f wo, Vector3f wi);

        // (not in pbrt-v4) A phase function that is not the same at every wavelength (the atmosphere mixes the phase functions of the air and of
        // the aerosols with weights that depend on the wavelength). p() and PDF() are then those of the hero wavelength, which sample the
        // direction, and pSpectral() is the value at each wavelength of the sample; the weight of a path is pSpectral() / PDF().
        public virtual bool WavelengthDependent() { return false; }
        public virtual SampledSpectrum pSpectral(Vector3f wo, Vector3f wi) { return new SampledSpectrum(p(wo, wi)); }

        // (not in pbrt-v4) Whether the phase function depends only on the angle between the two directions. That of
        // microflakes (sggxmedium.cs) does not: what draws an angle alone from a phase function asks (OnceMoreScattering).
        public virtual bool DependsOnAngleOnly() { return true; }
    }

    // RayMajorantSegment Definition
    public struct RayMajorantSegment
    {
        public Float tMin, tMax;
        public SampledSpectrum sigma_maj;
        // (not in pbrt-v4) The fraction of the majorant that the extinction is never below along the segment, for the media
        // that know it (decomposition tracking takes it as the control component); zero otherwise
        public Float controlFraction;
        // (not in pbrt-v4) The fraction of the majorant that the extinction is about along the segment (its mean over the
        // voxel), for the media that know it (residual ratio tracking takes it as its control); zero otherwise
        public Float averageFraction;
        // (not in pbrt-v4) For the media whose control component belongs to several volumes (the aggregate): the coefficients
        // of the control component of the segment and what is left of the medium at a point; null for the others
        public SegmentControl control;

        public override string ToString()
        {
            return pbrt.StringPrintf("[ RayMajorantSegment tMin: %f tMax: %f sigma_maj: %s ]", tMin, tMax, sigma_maj);
        }
    }

    // (not in pbrt-v4) The control component of a majorant segment of a medium that is the sum of volumes (decomposition tracking).
    // The control is the sum over the volumes of their smallest density along the segment times their coefficients, so a control
    // collision belongs to one volume, chosen by its share of the control scattering. Two forms: the coefficients themselves
    // (sigma_a, sigma_s, phase), and the smallest of them over the wavelengths, the same for all (flatA, flatS, flatPhase), for
    // the walks that make one control component for every wavelength. residual gives the medium at a point less that control, with
    // the phase function of what scatters in the rest, for the form asked for.
    public sealed class SegmentControl
    {
        public SampledSpectrum sigma_a, sigma_s;
        public PhaseFunction phase;
        public Float flatA, flatS;
        public PhaseFunction flatPhase;
        public Func<Point3f, Vector3f, SampledWavelengths, Float, bool, MediumProperties> residual;
    }

    // RayMajorantIterator Definition
    public abstract unsafe class RayMajorantIterator
    {
        public abstract pstd.optional<RayMajorantSegment> Next();
        public abstract override string ToString();
    }

    // Medium Definition
    public abstract unsafe partial class Medium
    {
        // Medium Interface
        public abstract override string ToString();
        public abstract bool IsEmissive();
        public abstract MediumProperties SamplePoint(Point3f p, SampledWavelengths lambda);
        // (not in pbrt-v4) The properties at a point at the time of the ray: a medium that moves (see TextureMedium and OSLMedium) overrides it; for
        // the others the time does not matter
        public virtual MediumProperties SamplePoint(Point3f p, SampledWavelengths lambda, Float time)
        {
            return SamplePoint(p, lambda);
        }

        // (not in pbrt-v4) The properties at a point for light that travels along w (either way): a medium whose extinction
        // depends on the direction (the microflakes of SGGXMedium, sggxmedium.cs) overrides it; for the others the direction
        // does not matter. The integrators and the trackers ask with the direction of the ray that they follow.
        public virtual MediumProperties SamplePoint(Point3f p, Vector3f w, SampledWavelengths lambda, Float time)
        {
            return SamplePoint(p, lambda, time);
        }

        // Medium Public Methods
        public abstract RayMajorantIterator SampleRay(Ray ray, Float tMax, SampledWavelengths lambda, ScratchBuffer buf);
    }

    // MediumInterface Definition
    // (a struct in C++, always handled through "const MediumInterface *" or by value; as a class,
    // references play the role of the pointers)
    public unsafe class MediumInterface
    {
        // MediumInterface Public Methods
        public override string ToString()
        {
            return pbrt.StringPrintf("[ MediumInterface inside: %s outside: %s ]",
                                        inside != null ? inside.ToString() : "(nullptr)",
                                        outside != null ? outside.ToString() : "(nullptr)");
        }

        public MediumInterface() { }
        public MediumInterface(Medium medium) { inside = medium; outside = medium; }
        public MediumInterface(Medium inside, Medium outside) { this.inside = inside; this.outside = outside; }

        // (not in pbrt-v4) A shape with a priority is a volume boundary (Fong et al., section 3.9): crossing it into the
        // shape enters the inside medium and crossing it out leaves it, whatever medium surrounds the shape, and the medium
        // of highest priority among those a path is in decides the medium of a segment. The outside medium is not used.
        public MediumInterface(Medium inside, Medium outside, int priority)
        {
            this.inside = inside;
            this.outside = outside;
            this.priority = priority;
        }

        // (not in pbrt-v4) The overlap queries of the material that owns the volume (Fong et al., section 3.9, CanOverlap and
        // GetOverlapPriority): whether the volume adds up with the volumes it shares space with, and the rank of its integrator
        // among them (the highest runs the combined volume).
        public MediumInterface(Medium inside, Medium outside, int priority, bool canOverlap, int overlapPriority)
        {
            this.inside = inside;
            this.outside = outside;
            this.priority = priority;
            this.canOverlap = canOverlap;
            this.overlapPriority = overlapPriority;
        }

        public bool IsMediumTransition() { return inside != outside; }

        public bool HasPriority() { return priority != noPriority; }

        // MediumInterface Public Members
        public const int noPriority = int.MinValue;
        public Medium inside, outside;
        public int priority = noPriority;
        public bool canOverlap;
        public int overlapPriority;
        // (not in pbrt-v4) The material that owns the volume, when it creates the volume for every point of entry
        public Material volumeMaterial;
    }

}  // namespace pbrt
