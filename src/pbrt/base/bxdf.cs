// pbrt is Copyright(c) 1998-2020 Matt Pharr, Wenzel Jakob, and Greg Humphreys.
// The pbrt source code is licensed under the Apache License, Version 2.0.
// SPDX: Apache-2.0
// base/bxdf.h
//
// BxDFReflTransFlags, BxDFFlags and TransportMode are enums with overloaded operators in C++ (e.g.
// operator& returns int, operator! on TransportMode); C# enums cannot overload operators, so they are
// small structs with the same named constants. BxDF is a TaggedPointer: abstract class + subclasses.

using System;
using System.Collections.Generic;

namespace pbrt
{
    public static unsafe partial class pbrt
    {
        // BxDFFlags Inline Functions
        public static bool IsReflective(BxDFFlags f) { return (f & BxDFFlags.Reflection) != 0; }
        public static bool IsTransmissive(BxDFFlags f) { return (f & BxDFFlags.Transmission) != 0; }
        public static bool IsDiffuse(BxDFFlags f) { return (f & BxDFFlags.Diffuse) != 0; }
        public static bool IsGlossy(BxDFFlags f) { return (f & BxDFFlags.Glossy) != 0; }
        public static bool IsSpecular(BxDFFlags f) { return (f & BxDFFlags.Specular) != 0; }
        public static bool IsNonSpecular(BxDFFlags f) { return (f & (BxDFFlags.Diffuse | BxDFFlags.Glossy)) != 0; }
    }


    // BxDFReflTransFlags Definition
    public struct BxDFReflTransFlags : IEquatable<BxDFReflTransFlags>
    {
        public int value;
        public BxDFReflTransFlags(int v) { value = v; }

        public static readonly BxDFReflTransFlags Unset = new BxDFReflTransFlags(0);
        public static readonly BxDFReflTransFlags Reflection = new BxDFReflTransFlags(1 << 0);
        public static readonly BxDFReflTransFlags Transmission = new BxDFReflTransFlags(1 << 1);
        public static readonly BxDFReflTransFlags All = new BxDFReflTransFlags((1 << 0) | (1 << 1));

        public void operator |=(BxDFReflTransFlags b)
        {
            this = this | b;
        }

        public static BxDFReflTransFlags operator |(BxDFReflTransFlags a, BxDFReflTransFlags b)
        {
            return new BxDFReflTransFlags(a.value | b.value);
        }
        public static int operator &(BxDFReflTransFlags a, BxDFReflTransFlags b) { return a.value & b.value; }
        public static bool operator ==(BxDFReflTransFlags a, BxDFReflTransFlags b) { return a.value == b.value; }
        public static bool operator !=(BxDFReflTransFlags a, BxDFReflTransFlags b) { return a.value != b.value; }
        public bool Equals(BxDFReflTransFlags o) { return value == o.value; }
        public override bool Equals(object o) { return o is BxDFReflTransFlags f && f.value == value; }
        public override int GetHashCode() { return value; }

        public override string ToString()
        {
            if (this == Unset)
                return "Unset";
            string s = "";
            if ((this & Reflection) != 0)
                s += "Reflection,";
            if ((this & Transmission) != 0)
                s += "Transmission,";
            return s;
        }
    }

    // BxDFFlags Definition
    public struct BxDFFlags : IEquatable<BxDFFlags>
    {
        public int value;
        public BxDFFlags(int v) { value = v; }

        public static readonly BxDFFlags Unset = new BxDFFlags(0);
        public static readonly BxDFFlags Reflection = new BxDFFlags(1 << 0);
        public static readonly BxDFFlags Transmission = new BxDFFlags(1 << 1);
        public static readonly BxDFFlags Diffuse = new BxDFFlags(1 << 2);
        public static readonly BxDFFlags Glossy = new BxDFFlags(1 << 3);
        public static readonly BxDFFlags Specular = new BxDFFlags(1 << 4);
        // Composite _BxDFFlags_ definitions
        public static readonly BxDFFlags DiffuseReflection = new BxDFFlags((1 << 2) | (1 << 0));
        public static readonly BxDFFlags DiffuseTransmission = new BxDFFlags((1 << 2) | (1 << 1));
        public static readonly BxDFFlags GlossyReflection = new BxDFFlags((1 << 3) | (1 << 0));
        public static readonly BxDFFlags GlossyTransmission = new BxDFFlags((1 << 3) | (1 << 1));
        public static readonly BxDFFlags SpecularReflection = new BxDFFlags((1 << 4) | (1 << 0));
        public static readonly BxDFFlags SpecularTransmission = new BxDFFlags((1 << 4) | (1 << 1));
        public static readonly BxDFFlags All = new BxDFFlags((1 << 2) | (1 << 3) | (1 << 4) | (1 << 0) | (1 << 1));

        public void operator |=(BxDFFlags b)
        {
            this = this | b;
        }

        public static BxDFFlags operator |(BxDFFlags a, BxDFFlags b) { return new BxDFFlags(a.value | b.value); }
        public static int operator &(BxDFFlags a, BxDFFlags b) { return a.value & b.value; }
        public static int operator &(BxDFFlags a, BxDFReflTransFlags b) { return a.value & b.value; }
        public static bool operator ==(BxDFFlags a, BxDFFlags b) { return a.value == b.value; }
        public static bool operator !=(BxDFFlags a, BxDFFlags b) { return a.value != b.value; }
        public bool Equals(BxDFFlags o) { return value == o.value; }
        public override bool Equals(object o) { return o is BxDFFlags f && f.value == value; }
        public override int GetHashCode() { return value; }

        public override string ToString()
        {
            if (this == Unset)
                return "Unset";
            string s = "";
            if ((this & Reflection) != 0)
                s += "Reflection,";
            if ((this & Transmission) != 0)
                s += "Transmission,";
            if ((this & Diffuse) != 0)
                s += "Diffuse,";
            if ((this & Glossy) != 0)
                s += "Glossy,";
            if ((this & Specular) != 0)
                s += "Specular,";
            return s;
        }
    }

    // TransportMode Definition
    public readonly struct TransportMode : IEquatable<TransportMode>
    {
        public readonly int value;
        private TransportMode(int v) { value = v; }

        public static readonly TransportMode Radiance = new TransportMode(0);
        public static readonly TransportMode Importance = new TransportMode(1);

        public static TransportMode operator !(TransportMode mode)
        {
            return (mode == Radiance) ? Importance : Radiance;
        }
        public static bool operator ==(TransportMode a, TransportMode b) { return a.value == b.value; }
        public static bool operator !=(TransportMode a, TransportMode b) { return a.value != b.value; }
        public bool Equals(TransportMode o) { return value == o.value; }
        public override bool Equals(object o) { return o is TransportMode m && m.value == value; }
        public override int GetHashCode() { return value; }

        public override string ToString()
        {
            return this == Radiance ? "Radiance" : "Importance";
        }
    }

    // BSDFSample Definition
    public struct BSDFSample
    {
        // BSDFSample Public Methods
        public BSDFSample()
        {
            f = default;
            wi = default;
            pdf = 0;
            flags = BxDFFlags.Unset;
            eta = 1;
            pdfIsProportional = false;
        }
        public BSDFSample(SampledSpectrum f, Vector3f wi, Float pdf, BxDFFlags flags, Float eta = 1,
                          bool pdfIsProportional = false)
        {
            this.f = f;
            this.wi = wi;
            this.pdf = pdf;
            this.flags = flags;
            this.eta = eta;
            this.pdfIsProportional = pdfIsProportional;
        }

        public bool IsReflection() { return pbrt.IsReflective(flags); }
        public bool IsTransmission() { return pbrt.IsTransmissive(flags); }
        public bool IsDiffuse() { return pbrt.IsDiffuse(flags); }
        public bool IsGlossy() { return pbrt.IsGlossy(flags); }
        public bool IsSpecular() { return pbrt.IsSpecular(flags); }

        public override string ToString()
        {
            return pbrt.StringPrintf("[ BSDFSample f: %s wi: %s pdf: %f flags: %s eta: %f pdfIsProportional: %s ]",
                                        f, wi, pdf, flags, eta, pdfIsProportional);
        }

        public SampledSpectrum f;
        public Vector3f wi;
        public Float pdf = 0;
        public BxDFFlags flags;
        public Float eta = 1;
        public bool pdfIsProportional;
        // (not in pbrt-v4) The label of the lobe that made a sample, for the light path expressions (null if it has none)
        public string label;
    }

    // LobePart Definition
    // A part of the value of a BSDF for a pair of directions that has a label of its own (null for none): its diffuse part and the rest
    public struct LobePart
    {
        public LobePart(string label, SampledSpectrum diffuse, SampledSpectrum glossy)
        {
            this.label = label;
            this.diffuse = diffuse;
            this.glossy = glossy;
        }

        public string label;
        public SampledSpectrum diffuse;
        public SampledSpectrum glossy;
    }

    // BxDF Definition
    public abstract unsafe partial class BxDF
    {
        // BxDF Interface
        public abstract BxDFFlags Flags();
        public abstract override string ToString();
        public abstract SampledSpectrum f(Vector3f wo, Vector3f wi, TransportMode mode);
        public abstract pstd.optional<BSDFSample> Sample_f(Vector3f wo, Float uc, Point2f u, TransportMode mode,
                                                           BxDFReflTransFlags sampleFlags);
        public pstd.optional<BSDFSample> Sample_f(Vector3f wo, Float uc, Point2f u, TransportMode mode)
        {
            return Sample_f(wo, uc, u, mode, BxDFReflTransFlags.All);
        }
        public pstd.optional<BSDFSample> Sample_f(Vector3f wo, Float uc, Point2f u)
        {
            return Sample_f(wo, uc, u, TransportMode.Radiance, BxDFReflTransFlags.All);
        }
        public abstract Float PDF(Vector3f wo, Vector3f wi, TransportMode mode, BxDFReflTransFlags sampleFlags);

        // (not in pbrt-v4) Sample_f that also gives, when pdfReverse is not null, the density of sampling wo from the sampled wi in the
        // opposite transport mode (LuxRender's pdfBack). The default asks PDF for it.
        public virtual pstd.optional<BSDFSample> Sample_f(Vector3f wo, Float uc, Point2f u, TransportMode mode,
                                                          BxDFReflTransFlags sampleFlags, Float* pdfReverse)
        {
            pstd.optional<BSDFSample> bs = Sample_f(wo, uc, u, mode, sampleFlags);
            if (pdfReverse != null && bs)
                *pdfReverse = PDF(bs.value().wi, wo, !mode, sampleFlags);
            return bs;
        }

        // (not in pbrt-v4) The part of f that diffuse scattering makes, for the AOVs that tell diffuse from glossy light (the LuxCore
        // direct_diffuse and light path expressions): f is the value of the pair of directions, and what is left of it is glossy.
        // A BxDF with one kind of lobe is all of one or the other; the BxDFs that combine lobes or layers answer from their parts.
        public virtual SampledSpectrum DiffusePart(Vector3f wo, Vector3f wi, TransportMode mode, SampledSpectrum f)
        {
            BxDFFlags flags = Flags();
            if (pbrt.IsDiffuse(flags) && !pbrt.IsGlossy(flags))
            {
                return f;
            }
            return new SampledSpectrum(0f);
        }

        // (not in pbrt-v4) f of a pair of directions as the parts of lobes that have a label of their own, each divided into its
        // diffuse part and the rest (glossy): for the light path expressions that name the labels of closures. A BxDF without
        // labelled lobes is one part with no label.
        public virtual void LobeParts(Vector3f wo, Vector3f wi, TransportMode mode, SampledSpectrum f, List<LobePart> parts)
        {
            SampledSpectrum diffuse = DiffusePart(wo, wi, mode, f);
            parts.Add(new LobePart(null, diffuse, f - diffuse));
        }

        // (not in pbrt-v4) Whether the f below builds a Mueller matrix: asked before f is evaluated only for its matrix
        public virtual bool HasMuellerMatrix() { return false; }

        // (not in pbrt-v4) The same value with the Mueller matrix of the scattering, from the one evaluation: for a BxDF whose
        // f is a random walk, the walk is made once. The matrix has the weight of one: times a scalar weight of the
        // scattering it is its Mueller weight (the first element is then that weight, to the ratio of the polarised
        // reflectance to the scalar one). polarised is false when the BxDF has nothing to say (the matrix is not set, and the
        // scattering is taken as depolarising). bsdf gives the frame of the surface, for the frames of the matrix.
        public virtual SampledSpectrum f(BSDF bsdf, Vector3f wo, Vector3f wi, TransportMode mode, out bool polarised,
                                         out PolarisedLightSystem.Attenuation matrix)
        {
            polarised = false;
            matrix = default;
            return f(wo, wi, mode);
        }

        // (not in pbrt-v4) The same sample with the Mueller matrix of the path that was sampled, with the weight of one as
        // above: times f cos / pdf of the sample it is the Mueller weight of the sample.
        public virtual pstd.optional<BSDFSample> Sample_f(BSDF bsdf, Vector3f wo, Float uc, Point2f u, TransportMode mode,
                                                          BxDFReflTransFlags sampleFlags, out bool polarised,
                                                          out PolarisedLightSystem.Attenuation matrix)
        {
            polarised = false;
            matrix = default;
            return Sample_f(wo, uc, u, mode, sampleFlags);
        }
        public Float PDF(Vector3f wo, Vector3f wi, TransportMode mode)
        {
            return PDF(wo, wi, mode, BxDFReflTransFlags.All);
        }
        public abstract void Regularize();

        // rho() is defined in bxdfs.cs (BxDF::rho in bxdfs.cpp)
    }

}  // namespace pbrt
