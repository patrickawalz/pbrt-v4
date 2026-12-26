// pbrt is Copyright(c) 1998-2020 Matt Pharr, Wenzel Jakob, and Greg Humphreys.
// The pbrt source code is licensed under the Apache License, Version 2.0.
// SPDX: Apache-2.0
// media.h, media.cpp
//
// The concrete media and majorant iterators are subclasses of Medium / RayMajorantIterator
// (base/medium.cs). C++ code that is templated on the concrete medium type (SampleT_maj<M>) is
// generic over IMajorantMedium<TIter>, which each concrete medium implements.
//
// NanoVDBMedium uses the NanoVDB port in ext/openvdb/nanovdb (uncompressed .nvdb files only).

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace pbrt
{
    public static unsafe partial class pbrt
    {
        // Media Function Definitions
        private struct MeasuredSS
        {
            public string name;
            public RGB sigma_prime_s, sigma_a;  // mm^-1
            public MeasuredSS(string name, RGB sigma_prime_s, RGB sigma_a)
            {
                this.name = name;
                this.sigma_prime_s = sigma_prime_s;
                this.sigma_a = sigma_a;
            }
        }

        private static readonly MeasuredSS[] SubsurfaceParameterTable = {
            // From "A Practical Model for Subsurface Light Transport"
            // Jensen, Marschner, Levoy, Hanrahan
            // Proc SIGGRAPH 2001
            new MeasuredSS("Apple", new RGB(2.29f, 2.39f, 1.97f), new RGB(0.0030f, 0.0034f, 0.046f)),
            new MeasuredSS("Chicken1", new RGB(0.15f, 0.21f, 0.38f), new RGB(0.015f, 0.077f, 0.19f)),
            new MeasuredSS("Chicken2", new RGB(0.19f, 0.25f, 0.32f), new RGB(0.018f, 0.088f, 0.20f)),
            new MeasuredSS("Cream", new RGB(7.38f, 5.47f, 3.15f), new RGB(0.0002f, 0.0028f, 0.0163f)),
            new MeasuredSS("Ketchup", new RGB(0.18f, 0.07f, 0.03f), new RGB(0.061f, 0.97f, 1.45f)),
            new MeasuredSS("Marble", new RGB(2.19f, 2.62f, 3.00f), new RGB(0.0021f, 0.0041f, 0.0071f)),
            new MeasuredSS("Potato", new RGB(0.68f, 0.70f, 0.55f), new RGB(0.0024f, 0.0090f, 0.12f)),
            new MeasuredSS("Skimmilk", new RGB(0.70f, 1.22f, 1.90f), new RGB(0.0014f, 0.0025f, 0.0142f)),
            new MeasuredSS("Skin1", new RGB(0.74f, 0.88f, 1.01f), new RGB(0.032f, 0.17f, 0.48f)),
            new MeasuredSS("Skin2", new RGB(1.09f, 1.59f, 1.79f), new RGB(0.013f, 0.070f, 0.145f)),
            new MeasuredSS("Spectralon", new RGB(11.6f, 20.4f, 14.9f), new RGB(0.00f, 0.00f, 0.00f)),
            new MeasuredSS("Wholemilk", new RGB(2.55f, 3.21f, 3.77f), new RGB(0.0011f, 0.0024f, 0.014f)),

            // From "Acquiring Scattering Properties of Participating Media by
            // Dilution",
            // Narasimhan, Gupta, Donner, Ramamoorthi, Nayar, Jensen
            // Proc SIGGRAPH 2006
            new MeasuredSS("Lowfat Milk", new RGB(0.89187f, 1.5136f, 2.532f), new RGB(0.002875f, 0.00575f, 0.0115f)),
            new MeasuredSS("Reduced Milk", new RGB(2.4858f, 3.1669f, 4.5214f), new RGB(0.0025556f, 0.0051111f, 0.012778f)),
            new MeasuredSS("Regular Milk", new RGB(4.5513f, 5.8294f, 7.136f), new RGB(0.0015333f, 0.0046f, 0.019933f)),
            new MeasuredSS("Espresso", new RGB(0.72378f, 0.84557f, 1.0247f), new RGB(4.7984f, 6.5751f, 8.8493f)),
            new MeasuredSS("Mint Mocha Coffee", new RGB(0.31602f, 0.38538f, 0.48131f), new RGB(3.772f, 5.8228f, 7.82f)),
            new MeasuredSS("Lowfat Soy Milk", new RGB(0.30576f, 0.34233f, 0.61664f), new RGB(0.0014375f, 0.0071875f, 0.035937f)),
            new MeasuredSS("Regular Soy Milk", new RGB(0.59223f, 0.73866f, 1.4693f), new RGB(0.0019167f, 0.0095833f, 0.065167f)),
            new MeasuredSS("Lowfat Chocolate Milk", new RGB(0.64925f, 0.83916f, 1.1057f), new RGB(0.0115f, 0.0368f, 0.1564f)),
            new MeasuredSS("Regular Chocolate Milk", new RGB(1.4585f, 2.1289f, 2.9527f), new RGB(0.010063f, 0.043125f, 0.14375f)),
            new MeasuredSS("Coke", new RGB(8.9053e-05f, 8.372e-05f, 0f), new RGB(0.10014f, 0.16503f, 0.2468f)),
            new MeasuredSS("Pepsi", new RGB(6.1697e-05f, 4.2564e-05f, 0f), new RGB(0.091641f, 0.14158f, 0.20729f)),
            new MeasuredSS("Sprite", new RGB(6.0306e-06f, 6.4139e-06f, 6.5504e-06f), new RGB(0.001886f, 0.0018308f, 0.0020025f)),
            new MeasuredSS("Gatorade", new RGB(0.0024574f, 0.003007f, 0.0037325f), new RGB(0.024794f, 0.019289f, 0.008878f)),
            new MeasuredSS("Chardonnay", new RGB(1.7982e-05f, 1.3758e-05f, 1.2023e-05f), new RGB(0.010782f, 0.011855f, 0.023997f)),
            new MeasuredSS("White Zinfandel", new RGB(1.7501e-05f, 1.9069e-05f, 1.288e-05f), new RGB(0.012072f, 0.016184f, 0.019843f)),
            new MeasuredSS("Merlot", new RGB(2.1129e-05f, 0f, 0f), new RGB(0.11632f, 0.25191f, 0.29434f)),
            new MeasuredSS("Budweiser Beer", new RGB(2.4356e-05f, 2.4079e-05f, 1.0564e-05f), new RGB(0.011492f, 0.024911f, 0.057786f)),
            new MeasuredSS("Coors Light Beer", new RGB(5.0922e-05f, 4.301e-05f, 0f), new RGB(0.006164f, 0.013984f, 0.034983f)),
            new MeasuredSS("Clorox", new RGB(0.0024035f, 0.0031373f, 0.003991f), new RGB(0.0033542f, 0.014892f, 0.026297f)),
            new MeasuredSS("Apple Juice", new RGB(0.00013612f, 0.00015836f, 0.000227f), new RGB(0.012957f, 0.023741f, 0.052184f)),
            new MeasuredSS("Cranberry Juice", new RGB(0.00010402f, 0.00011646f, 7.8139e-05f), new RGB(0.039437f, 0.094223f, 0.12426f)),
            new MeasuredSS("Grape Juice", new RGB(5.382e-05f, 0f, 0f), new RGB(0.10404f, 0.23958f, 0.29325f)),
            new MeasuredSS("Ruby Grapefruit Juice", new RGB(0.011002f, 0.010927f, 0.011036f), new RGB(0.085867f, 0.18314f, 0.25262f)),
            new MeasuredSS("White Grapefruit Juice", new RGB(0.22826f, 0.23998f, 0.32748f), new RGB(0.0138f, 0.018831f, 0.056781f)),
            new MeasuredSS("Shampoo", new RGB(0.0007176f, 0.0008303f, 0.0009016f), new RGB(0.014107f, 0.045693f, 0.061717f)),
            new MeasuredSS("Strawberry Shampoo", new RGB(0.00015671f, 0.00015947f, 1.518e-05f), new RGB(0.01449f, 0.05796f, 0.075823f)),
            new MeasuredSS("Head & Shoulders Shampoo", new RGB(0.023805f, 0.028804f, 0.034306f), new RGB(0.084621f, 0.15688f, 0.20365f)),
            new MeasuredSS("Lemon Tea Powder", new RGB(0.040224f, 0.045264f, 0.051081f), new RGB(2.4288f, 4.5757f, 7.2127f)),
            new MeasuredSS("Orange Powder", new RGB(0.00015617f, 0.00017482f, 0.0001762f), new RGB(0.001449f, 0.003441f, 0.007863f)),
            new MeasuredSS("Pink Lemonade Powder", new RGB(0.00012103f, 0.00013073f, 0.00012528f), new RGB(0.001165f, 0.002366f, 0.003195f)),
            new MeasuredSS("Cappuccino Powder", new RGB(1.8436f, 2.5851f, 2.1662f), new RGB(35.844f, 49.547f, 61.084f)),
            new MeasuredSS("Salt Powder", new RGB(0.027333f, 0.032451f, 0.031979f), new RGB(0.28415f, 0.3257f, 0.34148f)),
            new MeasuredSS("Sugar Powder", new RGB(0.00022272f, 0.00025513f, 0.000271f), new RGB(0.012638f, 0.031051f, 0.050124f)),
            new MeasuredSS("Suisse Mocha Powder", new RGB(2.7979f, 3.5452f, 4.3365f), new RGB(17.502f, 27.004f, 35.433f)),
            new MeasuredSS("Pacific Ocean Surface Water", new RGB(0.0001764f, 0.00032095f, 0.00019617f), new RGB(0.031845f, 0.031324f, 0.030147f))
        };

        public static bool GetMediumScatteringProperties(string name, ref Spectrum sigma_a, ref Spectrum sigma_s, Allocator alloc)
        {
            foreach (MeasuredSS mss in SubsurfaceParameterTable)
            {
                if (name == mss.name)
                {
                    sigma_a = new RGBUnboundedSpectrum(RGBColorSpace.sRGB, mss.sigma_a);
                    sigma_s = new RGBUnboundedSpectrum(RGBColorSpace.sRGB, mss.sigma_prime_s);
                    return true;
                }
            }
            return false;
        }

        // (not in pbrt-v4) The measured coefficients of a preset as RGB values (for the shader parameters of an "osl" medium)
        public static bool GetMediumScatteringRGB(string name, out RGB sigma_s, out RGB sigma_a)
        {
            foreach (MeasuredSS mss in SubsurfaceParameterTable)
            {
                if (name == mss.name)
                {
                    sigma_s = mss.sigma_prime_s;
                    sigma_a = mss.sigma_a;
                    return true;
                }
            }
            sigma_s = default;
            sigma_a = default;
            return false;
        }

        // SampleT_maj<ConcreteMedium>
        public static SampledSpectrum SampleT_maj<ConcreteMedium, MajorantIterator>(
            Ray ray, Medium rayMedium, Float tMax, Float u, ref RNG rng, SampledWavelengths lambda,
            Func<Point3f, MediumProperties, SampledSpectrum, SampledSpectrum, bool> callback)
            where ConcreteMedium : Medium, IMajorantMedium<MajorantIterator>
            where MajorantIterator : RayMajorantIterator
        {
            // Normalize ray direction and update _tMax_ accordingly
            tMax *= Length(ray.d);
            ray.d = Normalize(ray.d);

            // Initialize _MajorantIterator_ for ray majorant sampling
            ConcreteMedium medium = (ConcreteMedium)rayMedium;
            MajorantIterator iter = medium.SampleRay(ray, tMax, lambda);

            // Generate ray majorant samples until termination
            SampledSpectrum T_maj = new SampledSpectrum(1f);
            bool done = false;
            while (!done)
            {
                // Get next majorant segment from iterator and sample it
                pstd.optional<RayMajorantSegment> seg = iter.Next();
                if (!seg)
                    return T_maj;
                RayMajorantSegment sg = seg.value();
                // Handle zero-valued majorant for current segment
                if (sg.sigma_maj[0] == 0)
                {
                    Float dt = sg.tMax - sg.tMin;
                    // Handle infinite _dt_ for ray majorant segment
                    if (IsInf(dt))
                        dt = Float.MaxValue;

                    T_maj *= FastExp(-dt * sg.sigma_maj);
                    continue;
                }

                // Generate samples along current majorant segment
                Float tMin = sg.tMin;
                while (true)
                {
                    // Try to generate sample along current majorant segment
                    Float t = tMin + SampleExponential(u, sg.sigma_maj[0]);
                    u = rng.Uniform<Float>();
                    if (t < sg.tMax)
                    {
                        // Call callback function for sample within segment
                        T_maj *= FastExp(-(t - tMin) * sg.sigma_maj);
                        MediumProperties mp = medium.SamplePoint(ray.Apply(t), ray.d, lambda, ray.time);
                        if (!callback(ray.Apply(t), mp, sg.sigma_maj, T_maj))
                        {
                            // Returning out of doubly-nested while loop is not as good perf. wise
                            // on the GPU vs using "done" here.
                            done = true;
                            break;
                        }
                        T_maj = new SampledSpectrum(1f);
                        tMin = t;
                    }
                    else
                    {
                        // Handle sample past end of majorant segment
                        Float dt = sg.tMax - tMin;
                        // Handle infinite _dt_ for ray majorant segment
                        if (IsInf(dt))
                            dt = Float.MaxValue;

                        T_maj *= FastExp(-dt * sg.sigma_maj);
                        break;
                    }
                }
            }
            return new SampledSpectrum(1f);
        }

        // SampleT_maj(): dispatch on the type of the medium the ray is in (the top of the path's BoundaryStack)
        public static SampledSpectrum SampleT_maj(Ray ray, Medium rayMedium, Float tMax, Float u, ref RNG rng, SampledWavelengths lambda,
                                                  Func<Point3f, MediumProperties, SampledSpectrum, SampledSpectrum, bool> callback)
        {
            Medium m = rayMedium;
            if (m is HomogeneousMedium)
                return SampleT_maj<HomogeneousMedium, HomogeneousMajorantIterator>(ray, rayMedium, tMax, u, ref rng, lambda, callback);
            else if (m is GridMedium adaptive && adaptive.HasHierarchy() && adaptive.adaptiveWalk)
                return SampleT_maj<GridMedium, RayMajorantIterator>(ray, rayMedium, tMax, u, ref rng, lambda, callback);
            else if (m is GridMedium)
                return SampleT_maj<GridMedium, DDAMajorantIterator>(ray, rayMedium, tMax, u, ref rng, lambda, callback);
            else if (m is NanoVDBMedium nanoAdaptive && nanoAdaptive.HasHierarchy() && nanoAdaptive.adaptiveWalk)
                return SampleT_maj<NanoVDBMedium, RayMajorantIterator>(ray, rayMedium, tMax, u, ref rng, lambda, callback);
            else if (m is RGBGridMedium rgbAdaptive && rgbAdaptive.HasHierarchy() && rgbAdaptive.adaptiveWalk)
                return SampleT_maj<RGBGridMedium, RayMajorantIterator>(ray, rayMedium, tMax, u, ref rng, lambda, callback);
            else if (m is RGBGridMedium)
                return SampleT_maj<RGBGridMedium, DDAMajorantIterator>(ray, rayMedium, tMax, u, ref rng, lambda, callback);
            else if (m is TemporalGridMedium)
                return SampleT_maj<TemporalGridMedium, DDAMajorantIterator>(ray, rayMedium, tMax, u, ref rng, lambda, callback);
            else if (m is CloudMedium)
                return SampleT_maj<CloudMedium, HomogeneousMajorantIterator>(ray, rayMedium, tMax, u, ref rng, lambda, callback);
            else if (m is CosineNoiseMedium)
            {
                // (the distances of a cosine noise that is never negative are sampled from its closed form, without a majorant)
                CosineNoiseMedium cosineNoise = (CosineNoiseMedium)m;
                if (cosineNoise.ClosedFormSampling())
                    return cosineNoise.SampleT_maj(ray, tMax, u, ref rng, lambda, callback);
                return SampleT_maj<CosineNoiseMedium, RayMajorantIterator>(ray, rayMedium, tMax, u, ref rng, lambda, callback);
            }
            else if (m is KernelNoiseMedium)
            {
                // (the distances of a kernel noise are sampled from its closed form, without a majorant)
                KernelNoiseMedium kernelNoise = (KernelNoiseMedium)m;
                if (kernelNoise.ClosedFormSampling())
                    return kernelNoise.SampleT_maj(ray, tMax, u, ref rng, lambda, callback);
                return SampleT_maj<KernelNoiseMedium, RayMajorantIterator>(ray, rayMedium, tMax, u, ref rng, lambda, callback);
            }
            else if (m is TextureMedium)
                return SampleT_maj<TextureMedium, RayMajorantIterator>(ray, rayMedium, tMax, u, ref rng, lambda, callback);
            else if (m is NanoVDBMedium)
                return SampleT_maj<NanoVDBMedium, DDAMajorantIterator>(ray, rayMedium, tMax, u, ref rng, lambda, callback);
            else if (m is OSLMedium)
                return SampleT_maj<OSLMedium, RayMajorantIterator>(ray, rayMedium, tMax, u, ref rng, lambda, callback);
            else if (m is ScaledMedium)
                return SampleT_maj<ScaledMedium, RayMajorantIterator>(ray, rayMedium, tMax, u, ref rng, lambda, callback);
            else if (m is SGGXMedium)
                return SampleT_maj<SGGXMedium, RayMajorantIterator>(ray, rayMedium, tMax, u, ref rng, lambda, callback);
            else if (m is SdfEmitterMedium)
                return SampleT_maj<SdfEmitterMedium, RayMajorantIterator>(ray, rayMedium, tMax, u, ref rng, lambda, callback);
            else if (m is MacrofacetMedium)
                return SampleT_maj<MacrofacetMedium, RayMajorantIterator>(ray, rayMedium, tMax, u, ref rng, lambda, callback);
            else if (m is CompositeMedium)
                return SampleT_maj<CompositeMedium, RayMajorantIterator>(ray, rayMedium, tMax, u, ref rng, lambda, callback);
            else if (m is AtmosphereMedium)
                return SampleT_maj<AtmosphereMedium, AtmosphereMajorantIterator>(ray, rayMedium, tMax, u, ref rng, lambda, callback);
            else if (m is AggregateMedium)
                return SampleT_maj<AggregateMedium, RayMajorantIterator>(ray, rayMedium, tMax, u, ref rng, lambda, callback);
            else if (m is AggregateMedium)
                return SampleT_maj<AggregateMedium, RayMajorantIterator>(ray, rayMedium, tMax, u, ref rng, lambda, callback);
            else if (m is BoundedMedium)
                return SampleT_maj<BoundedMedium, RayMajorantIterator>(ray, rayMedium, tMax, u, ref rng, lambda, callback);
            else if (m is GlowDischargeMedium)
                return SampleT_maj<GlowDischargeMedium, DDAMajorantIterator>(ray, rayMedium, tMax, u, ref rng, lambda, callback);
            else if (m is FlameMedium)
                return SampleT_maj<FlameMedium, DDAMajorantIterator>(ray, rayMedium, tMax, u, ref rng, lambda, callback);
            else if (m is AirglowMedium)
                return SampleT_maj<AirglowMedium, DDAMajorantIterator>(ray, rayMedium, tMax, u, ref rng, lambda, callback);
            else if (m is AuroraMedium)
                return SampleT_maj<AuroraMedium, DDAMajorantIterator>(ray, rayMedium, tMax, u, ref rng, lambda, callback);
            LOG_FATAL("SampleT_maj(): ray has no medium");
            return default;
        }
    }


    // HGPhaseFunction Definition
    public sealed unsafe class HGPhaseFunction : PhaseFunction
    {
        // HGPhaseFunction Public Methods
        public HGPhaseFunction() { }
        public HGPhaseFunction(Float g) { this.g = g; }

        // (not in pbrt-v4) A part of the scattering can be Rayleigh scattering, the part that polarises the light (the "rayleigh"
        // parameter of the media: the fraction of the phase function, as the Rayleigh coefficient of PolarisedUPBP next to
        // its scattering coefficient). Without it this is Henyey-Greenstein scattering.
        public HGPhaseFunction(Float g, Float rayleigh)
        {
            this.g = g;
            this.rayleigh = rayleigh;
        }

        // The media that are being created take this fraction of Rayleigh scattering for their phase function
        [ThreadStatic] public static Float creationRayleigh;

        public Float Rayleigh() { return rayleigh; }

        public Float G() { return g; }

        public static Float RayleighPhase(Float cosTheta) { return 3 / (16 * Pi) * (1 + Sqr(cosTheta)); }

        public override Float p(Vector3f wo, Vector3f wi)
        {
            if (rayleigh == 0)
                return HenyeyGreenstein(Dot(wo, wi), g);
            return (1 - rayleigh) * HenyeyGreenstein(Dot(wo, wi), g) + rayleigh * RayleighPhase(Dot(wo, wi));
        }

        public override pstd.optional<PhaseFunctionSample> Sample_p(Vector3f wo, Point2f u)
        {
            Float pdf;
            Vector3f wi;
            if (rayleigh == 0)
                wi = SampleHenyeyGreenstein(wo, g, u, &pdf);
            else
            {
                // Choose the component with u[0], and use it again after the choice
                if (u.x < rayleigh)
                {
                    Float a = std.pow(std.sqrt(16 * (u.x / rayleigh) * (u.x / rayleigh - 1) + 5) + 4 * (u.x / rayleigh) - 2,
                                      1.0f / 3);
                    Float cosTheta = Clamp(-(a - 1 / a), -1, 1);
                    Float sinTheta = SafeSqrt(1 - Sqr(cosTheta));
                    Float phi = 2 * Pi * u.y;
                    wi = Frame.FromZ(wo).FromLocal(new Vector3f(std.cos(phi) * sinTheta, std.sin(phi) * sinTheta, cosTheta));
                }
                else
                    wi = SampleHenyeyGreenstein(wo, g, new Point2f((u.x - rayleigh) / (1 - rayleigh), u.y), &pdf);
                pdf = p(wo, wi);
            }

            PhaseFunctionSample s = new PhaseFunctionSample();
            s.p = pdf;
            s.wi = wi;
            s.pdf = pdf;
            return s;
        }

        public override Float PDF(Vector3f wo, Vector3f wi) { return p(wo, wi); }

        public static string Name() { return "Henyey-Greenstein"; }

        public override string ToString()
        {
            return StringPrintf("[ HGPhaseFunction g: %f ]", g);
        }

        // HGPhaseFunction Private Members
        private Float g;
        private Float rayleigh;
    }

    // MediumProperties Definition
    public struct MediumProperties
    {
        public SampledSpectrum sigma_a, sigma_s;
        public PhaseFunction phase;
        public SampledSpectrum Le;
        // (not in pbrt-v4) Set by progressive null-tracking: the density may exceed the majorant, so the null coefficient
        // (majorant minus extinction) can be negative and the collisions are chosen by the absolute values of the coefficients
        public bool signedNull;
    }

    // HomogeneousMajorantIterator Definition
    public sealed unsafe class HomogeneousMajorantIterator : RayMajorantIterator
    {
        // HomogeneousMajorantIterator Public Methods
        public HomogeneousMajorantIterator() { called = true; }
        public HomogeneousMajorantIterator(Float tMin, Float tMax, SampledSpectrum sigma_maj)
        {
            seg = new RayMajorantSegment { tMin = tMin, tMax = tMax, sigma_maj = sigma_maj };
            called = false;
        }

        public override pstd.optional<RayMajorantSegment> Next()
        {
            if (called)
                return default;
            called = true;
            return seg;
        }

        public override string ToString()
        {
            return StringPrintf("[ HomogeneousMajorantIterator seg: %s called: %s ]", seg, called);
        }

        private RayMajorantSegment seg;
        private bool called;
    }

    // MajorantGrid Definition
    public unsafe class MajorantGrid
    {
        // MajorantGrid Public Methods
        public MajorantGrid() { }
        public MajorantGrid(Bounds3f bounds, Point3i res, Allocator alloc)
        {
            this.bounds = bounds;
            this.voxels = new Float[res.x * res.y * res.z];
            this.res = res;
        }

        public Float Lookup(int x, int y, int z)
        {
            DCHECK(x >= 0 && x < res.x && y >= 0 && y < res.y && z >= 0 && z < res.z);
            return voxels[x + res.x * (y + res.y * z)];
        }
        public void Set(int x, int y, int z, Float v)
        {
            DCHECK(x >= 0 && x < res.x && y >= 0 && y < res.y && z >= 0 && z < res.z);
            voxels[x + res.x * (y + res.y * z)] = v;
        }

        public Bounds3f VoxelBounds(int x, int y, int z)
        {
            Point3f p0 = new Point3f((Float)x / res.x, (Float)y / res.y, (Float)z / res.z);
            Point3f p1 = new Point3f((Float)(x + 1) / res.x, (Float)(y + 1) / res.y, (Float)(z + 1) / res.z);
            return new Bounds3f(p0, p1);
        }

        // MajorantGrid Public Members
        public Bounds3f bounds;
        public Float[] voxels;
        public Point3i res;
        // (not in pbrt-v4) The smallest density of each voxel, where the medium has computed it (null otherwise)
        public Float[] minima;
        // (not in pbrt-v4) A density that the densities of the voxel are about (their mean, or the middle of their bounds),
        // between the smallest and the largest; null where the medium has not computed it
        public Float[] averages;

        // (not in pbrt-v4) The emission-aware majorant (Huang et al. 2021, "Unbiased Emission and Scattering Importance
        // Sampling For Heterogeneous Volumes"): the collisions of a tracker are where the emission is gathered, so a voxel
        // that emits much and absorbs little is given a larger majorant than its density asks. `emission` is a bound of the
        // emission of each voxel. A voxel is raised to `amount` times the largest majorant of the grid, in proportion to its
        // emission over the largest emission: the hottest voxel is then tracked `amount` times as finely as the densest one,
        // which also bounds what is added. Any majorant above the density is a majorant: nothing else changes.
        public void RaiseForEmission(Float[] emission, Float amount)
        {
            Float largestEmission = 0, largest = 0;
            for (int i = 0; i < voxels.Length; ++i)
            {
                largestEmission = std.max(largestEmission, emission[i]);
                largest = std.max(largest, voxels[i]);
            }
            if (!(largestEmission > 0) || !(largest > 0))
            {
                return;
            }
            for (int i = 0; i < voxels.Length; ++i)
            {
                voxels[i] = std.max(voxels[i], amount * largest * emission[i] / largestEmission);
            }
        }
    }

    [InlineArray(3)]
    internal struct Float3 { private Float _e0; }

    [InlineArray(3)]
    internal struct Int3 { private int _e0; }

    // DDAMajorantIterator Definition
    public sealed unsafe class DDAMajorantIterator : RayMajorantIterator
    {
        // DDAMajorantIterator Public Methods
        public DDAMajorantIterator() { }
        public DDAMajorantIterator(Ray ray, Float tMin, Float tMax, MajorantGrid grid, SampledSpectrum sigma_t)
        {
            Initialize(ray, tMin, tMax, grid, sigma_t);
        }

        // (not in pbrt-v4) Lets the hierarchical iterator reuse one iterator per grid level
        public void Initialize(Ray ray, Float tMin, Float tMax, MajorantGrid grid, SampledSpectrum sigma_t)
        {
            this.tMin = tMin;
            this.tMax = tMax;
            this.grid = grid;
            this.sigma_t = sigma_t;
            // Set up 3D DDA for ray through the majorant grid
            Vector3f diag = grid.bounds.Diagonal();
            Ray rayGrid = new Ray((Point3f)grid.bounds.Offset(ray.o), new Vector3f(ray.d.x / diag.x, ray.d.y / diag.y, ray.d.z / diag.z));
            Point3f gridIntersect = rayGrid.Apply(tMin);
            for (int axis = 0; axis < 3; ++axis)
            {
                // Initialize ray stepping parameters for _axis_
                // Compute current voxel for axis and handle negative zero direction
                voxel[axis] = (int)Clamp(gridIntersect[axis] * grid.res[axis], 0, grid.res[axis] - 1);
                deltaT[axis] = 1 / (std.abs(rayGrid.d[axis]) * grid.res[axis]);
                if (rayGrid.d[axis] == -0f)
                    rayGrid.d[axis] = 0f;

                if (rayGrid.d[axis] >= 0)
                {
                    // Handle ray with positive direction for voxel stepping
                    Float nextVoxelPos = (Float)(voxel[axis] + 1) / grid.res[axis];
                    nextCrossingT[axis] = tMin + (nextVoxelPos - gridIntersect[axis]) / rayGrid.d[axis];
                    step[axis] = 1;
                    voxelLimit[axis] = grid.res[axis];
                }
                else
                {
                    // Handle ray with negative direction for voxel stepping
                    Float nextVoxelPos = (Float)(voxel[axis]) / grid.res[axis];
                    nextCrossingT[axis] = tMin + (nextVoxelPos - gridIntersect[axis]) / rayGrid.d[axis];
                    step[axis] = -1;
                    voxelLimit[axis] = -1;
                }
            }
        }

        public override pstd.optional<RayMajorantSegment> Next()
        {
            if (tMin >= tMax)
                return default;
            // Find _stepAxis_ for stepping to next voxel and exit point _tVoxelExit_
            int bits = ((nextCrossingT[0] < nextCrossingT[1] ? 1 : 0) << 2) + ((nextCrossingT[0] < nextCrossingT[2] ? 1 : 0) << 1) +
                       ((nextCrossingT[1] < nextCrossingT[2] ? 1 : 0));
            int[] cmpToAxis = cmpToAxisTable;
            int stepAxis = cmpToAxis[bits];
            Float tVoxelExit = std.min(tMax, nextCrossingT[stepAxis]);

            // Get _maxDensity_ for current voxel and initialize _RayMajorantSegment_, _seg_
            SampledSpectrum sigma_maj = sigma_t * grid.Lookup(voxel[0], voxel[1], voxel[2]);
            RayMajorantSegment seg = new RayMajorantSegment { tMin = tMin, tMax = tVoxelExit, sigma_maj = sigma_maj };
            lastVoxel = voxel[0] + grid.res.x * (voxel[1] + grid.res.y * voxel[2]);
            if (grid.minima != null && grid.voxels[lastVoxel] > 0)
            {
                seg.controlFraction = grid.minima[lastVoxel] / grid.voxels[lastVoxel];
                if (grid.averages != null)
                {
                    seg.averageFraction = grid.averages[lastVoxel] / grid.voxels[lastVoxel];
                }
            }

            // Advance to next voxel in maximum density grid
            tMin = tVoxelExit;
            if (nextCrossingT[stepAxis] > tMax)
                tMin = tMax;
            voxel[stepAxis] += step[stepAxis];
            if (voxel[stepAxis] == voxelLimit[stepAxis])
                tMin = tMax;
            nextCrossingT[stepAxis] += deltaT[stepAxis];

            return seg;
        }

        public override string ToString()
        {
            return StringPrintf("[ DDAMajorantIterator tMin: %f tMax: %f sigma_t: %s " +
                                "nextCrossingT: [ %f %f %f ] deltaT: [ %f %f %f ] " +
                                "step: [ %d %d %d ] voxelLimit: [ %d %d %d ] voxel: [ %d %d %d ] " +
                                "grid: %s ]",
                                tMin, tMax, sigma_t, nextCrossingT[0], nextCrossingT[1], nextCrossingT[2], deltaT[0],
                                deltaT[1], deltaT[2], step[0], step[1], step[2], voxelLimit[0], voxelLimit[1],
                                voxelLimit[2], voxel[0], voxel[1], voxel[2], grid != null ? "(grid)" : "(nullptr)");
        }

        // (not in pbrt-v4) Index of the grid voxel that produced the segment returned by the last Next() call
        public int lastVoxel;

        private static readonly int[] cmpToAxisTable = { 2, 1, 2, 1, 2, 2, 0, 0 };

        // DDAMajorantIterator Private Members
        private SampledSpectrum sigma_t;
        private Float tMin = Infinity, tMax = -Infinity;
        private MajorantGrid grid;
        private Float3 nextCrossingT, deltaT;
        private Int3 step, voxelLimit, voxel;
    }

    // (not in pbrt-v4) A voxel of a hierarchical majorant grid that was refined: _sub_ is the finer grid covering
    // the voxel and _children_ holds, per sub-voxel, its own refinement (null for a leaf)
    public sealed class MajorantNode
    {
        public MajorantGrid sub;
        public MajorantNode[] children;
    }

    // (not in pbrt-v4) Traverses a hierarchical majorant grid: a DDA through the coarse grid that descends, with a nested
    // DDA over the ray segment, into every refined voxel
    public sealed unsafe class HierarchicalMajorantIterator : RayMajorantIterator
    {
        public HierarchicalMajorantIterator(Ray ray, Float tMin, Float tMax, MajorantGrid grid, MajorantNode[] nodes,
                                            SampledSpectrum sigma_t)
        {
            this.ray = ray;
            this.sigma_t = sigma_t;
            iterators[0] = new DDAMajorantIterator(ray, tMin, tMax, grid, sigma_t);
            levelNodes[0] = nodes;
            depth = 1;
        }

        public override pstd.optional<RayMajorantSegment> Next()
        {
            while (depth > 0)
            {
                pstd.optional<RayMajorantSegment> seg = iterators[depth - 1].Next();
                if (!seg)
                {
                    --depth;
                    continue;
                }
                MajorantNode node = levelNodes[depth - 1][iterators[depth - 1].lastVoxel];
                if (node == null)
                    return seg;
                RayMajorantSegment sg = seg.value();
                if (iterators[depth] == null)
                    iterators[depth] = new DDAMajorantIterator();
                iterators[depth].Initialize(ray, sg.tMin, sg.tMax, node.sub, sigma_t);
                levelNodes[depth] = node.children;
                ++depth;
            }
            return default;
        }

        public override string ToString()
        {
            return StringPrintf("[ HierarchicalMajorantIterator depth: %d ]", depth);
        }

        private Ray ray;
        private SampledSpectrum sigma_t;
        private int depth;
        private DDAMajorantIterator[] iterators = new DDAMajorantIterator[6];
        private MajorantNode[][] levelNodes = new MajorantNode[6][];
    }

    // IMajorantMedium: the "using MajorantIterator = ..." member type plus the typed SampleRay
    // that each C++ medium class provides; used by SampleT_maj<ConcreteMedium>().
    public interface IMajorantMedium<TIter> where TIter : RayMajorantIterator
    {
        MediumProperties SamplePoint(Point3f p, SampledWavelengths lambda);
        TIter SampleRay(Ray ray, Float tMax, SampledWavelengths lambda);
    }

    // HomogeneousMedium Definition
    public sealed unsafe class HomogeneousMedium : Medium, IMajorantMedium<HomogeneousMajorantIterator>
    {
        // HomogeneousMedium Public Methods
        public HomogeneousMedium(Spectrum sigma_a, Spectrum sigma_s, Float sigmaScale, Spectrum Le, Float LeScale, Float g,
                                 Allocator alloc)
        {
            sigma_a_spec = new DenselySampledSpectrum(sigma_a, alloc);
            sigma_s_spec = new DenselySampledSpectrum(sigma_s, alloc);
            Le_spec = new DenselySampledSpectrum(Le, alloc);
            phase = new HGPhaseFunction(g, HGPhaseFunction.creationRayleigh);
            sigma_a_spec.Scale(sigmaScale);
            sigma_s_spec.Scale(sigmaScale);
            Le_spec.Scale(LeScale);
        }

        public override bool IsEmissive() { return Le_spec.MaxValue() > 0; }

        // (not in pbrt-v4) What a volume aggregate asks (Medium.AggregateRegion, Medium.AggregateExtinction): a box that the medium
        // is given ("point3 p0", "p1"); without one it cannot be a member
        public override bool AggregateRegion(out Bounds3f mediumBounds, out Transform renderFromMedium, out MajorantGrid grid)
        {
            mediumBounds = extent;
            renderFromMedium = extentRenderFromMedium;
            grid = null;
            return hasExtent;
        }

        public override SampledSpectrum AggregateExtinction(SampledWavelengths lambda)
        {
            return sigma_a_spec.Sample(lambda) + sigma_s_spec.Sample(lambda);
        }

        private Bounds3f extent;
        private Transform extentRenderFromMedium;
        private bool hasExtent;

        public override MediumProperties SamplePoint(Point3f p, SampledWavelengths lambda)
        {
            SampledSpectrum sigma_a = sigma_a_spec.Sample(lambda);
            SampledSpectrum sigma_s = sigma_s_spec.Sample(lambda);
            SampledSpectrum Le = Le_spec.Sample(lambda);
            if (pearlescent != null)
            {
                return new MediumProperties { sigma_a = sigma_a, sigma_s = sigma_s, phase = new PearlescentPhaseFunction(pearlescent, lambda), Le = Le };
            }
            return new MediumProperties { sigma_a = sigma_a, sigma_s = sigma_s, phase = phase, Le = Le };
        }

        public HomogeneousMajorantIterator SampleRay(Ray ray, Float tMax, SampledWavelengths lambda)
        {
            SampledSpectrum sigma_a = sigma_a_spec.Sample(lambda);
            SampledSpectrum sigma_s = sigma_s_spec.Sample(lambda);
            return new HomogeneousMajorantIterator(0, tMax, sigma_a + sigma_s);
        }

        // Medium::SampleRay(): "Iter *iter = buf.Alloc(...); *iter = medium->SampleRay(...)"
        public override RayMajorantIterator SampleRay(Ray ray, Float tMax, SampledWavelengths lambda, ScratchBuffer buf)
        {
            return buf.Alloc(SampleRay(ray, tMax, lambda));
        }
    
        public static HomogeneousMedium Create(ParameterDictionary parameters, Transform renderFromMedium, FileLoc loc, Allocator alloc)
        {
            Spectrum sig_a = null, sig_s = null;
            string preset = parameters.GetOneString("preset", "");
            if (preset.Length != 0)
            {
                if (!GetMediumScatteringProperties(preset, ref sig_a, ref sig_s, alloc))
                    Warning(loc, $"Material preset \"{preset}\" not found.");
            }
            if (sig_a == null)
            {
                sig_a = parameters.GetOneSpectrum("sigma_a", null, SpectrumType.Unbounded, alloc);
                if (sig_a == null)
                    sig_a = new ConstantSpectrum(1f);
            }
            if (sig_s == null)
            {
                sig_s = parameters.GetOneSpectrum("sigma_s", null, SpectrumType.Unbounded, alloc);
                if (sig_s == null)
                    sig_s = new ConstantSpectrum(1f);
            }

            Spectrum Le = parameters.GetOneSpectrum("Le", null, SpectrumType.Illuminant, alloc);
            Float LeScale = parameters.GetOneFloat("Lescale", 1f);
            if (Le == null || Le.MaxValue() == 0)
                Le = new ConstantSpectrum(0f);
            else
                LeScale /= SpectrumToPhotometric(Le);

            Float sigmaScale = parameters.GetOneFloat("scale", 1f);
            Float g = parameters.GetOneFloat("g", 0.0f);
            PearlescentPhaseParameters pearlescent = null;
            if (parameters.GetOneString("phase", "") == "pearlescent")
            {
                // (not in pbrt-v4) gray collision rate = majorant; flake hit / null-forward is decided inside the phase function
                pearlescent = PearlescentPhaseParameters.Create(parameters);
                sig_a = new ConstantSpectrum(0f);
                sig_s = new ConstantSpectrum(pearlescent.kappaMaj);
                sigmaScale = 1;
            }

            HomogeneousMedium medium = new HomogeneousMedium(sig_a, sig_s, sigmaScale, Le, LeScale, g, alloc);
            medium.pearlescent = pearlescent;
            // (not in pbrt-v4) A homogeneous medium has no extent of its own: with "point3 p0" and "p1" it fills that box of its space,
            // which is what lets it be a member of a volume aggregate (inside the box it is the medium, outside there is none)
            if (parameters.GetPoint3fArray("p0").Count > 0 && parameters.GetPoint3fArray("p1").Count > 0)
            {
                medium.extent = new Bounds3f(parameters.GetOnePoint3f("p0", new Point3f(0, 0, 0)), parameters.GetOnePoint3f("p1", new Point3f(1, 1, 1)));
                medium.extentRenderFromMedium = renderFromMedium;
                medium.hasExtent = true;
            }
            return medium;
        }

        // (not in pbrt-v4) "string type" "correlated": the medium of correlatedmedium.cs. The spectra of the homogeneous medium are those of
        // its first kind of scatterer, for whoever asks the medium for its coefficients; its volume (CorrelatedVolume) asks `correlation`.
        public static HomogeneousMedium CreateCorrelated(ParameterDictionary parameters, Transform renderFromMedium, FileLoc loc, Allocator alloc)
        {
            CorrelatedTransport transport = CorrelatedTransport.Create(parameters, renderFromMedium, loc, alloc);
            HomogeneousMedium medium = new HomogeneousMedium(transport.sigmaA[0], transport.sigmaS[0], 1, new ConstantSpectrum(0f), 1, 0, alloc);
            medium.phase = transport.phases[0];
            medium.correlation = transport;
            return medium;
        }

        public CorrelatedTransport correlation;

        // HomogeneousMedium Private Data
        private DenselySampledSpectrum sigma_a_spec, sigma_s_spec, Le_spec;
        private HGPhaseFunction phase;
        // (not in pbrt-v4) "string phase" "pearlescent": the phase function is made for the wavelengths of each lookup
        private PearlescentPhaseParameters pearlescent;

        public override string ToString()
        {
            return StringPrintf("[ Homogeneous medium sigma_a_spec: %s sigma_s_spec: %s Le_spec: %s phase: %s ]",
                                sigma_a_spec, sigma_s_spec, Le_spec, phase);
        }
    }

    // GridMedium Definition
    public sealed unsafe class GridMedium : Medium, IMajorantMedium<DDAMajorantIterator>, IMajorantMedium<RayMajorantIterator>
    {
        // (the iterator of "adaptivegrid", for the tracking that asks the medium by its type)
        RayMajorantIterator IMajorantMedium<RayMajorantIterator>.SampleRay(Ray ray, Float tMax, SampledWavelengths lambda)
        {
            return SampleRay(ray, tMax, lambda, null);
        }

        // STAT_MEMORY_COUNTER("Memory/Volume grids", volumeGridBytes);
        [ThreadStatic] internal static long volumeGridBytes;
        private static StatRegisterer STATS_REGvolumeGridBytes = new StatRegisterer((StatsAccumulator accum) =>
        {
            accum.ReportMemoryCounter("Memory/Volume grids", volumeGridBytes);
            volumeGridBytes = 0;
        });

        public override bool IsEmissive() { return isEmissive; }

        public override MediumProperties SamplePoint(Point3f p, SampledWavelengths lambda)
        {
            // Sample spectra for grid medium $\sigmaa$ and $\sigmas$
            SampledSpectrum sigma_a = sigma_a_spec.Sample(lambda);
            SampledSpectrum sigma_s = sigma_s_spec.Sample(lambda);

            // Scale scattering coefficients by medium density at _p_
            p = renderFromMedium.ApplyInverse(p);
            p = (Point3f)bounds.Offset(p);
            Float d = densityGrid.Lookup(p);
            ++lookups;
            sigma_a *= d;
            sigma_s *= d;

            // Compute grid emission _Le_ at _p_
            SampledSpectrum Le = new SampledSpectrum(0f);
            if (isEmissive)
            {
                Float scale = LeScale.Lookup(p);
                if (scale > 0)
                {
                    // Compute emitted radiance using _temperatureGrid_ or _Le_spec_
                    if (temperatureGrid)
                    {
                        Float temp = temperatureGrid.value().Lookup(p);
                        // Added after book publication: optionally offset and scale
                        // temperature based on user-supplied parameters. (Match
                        // NanoVDBMedium functionality.)
                        temp = (temp - temperatureOffset) * temperatureScale;
                        if (temp > 100f)
                            Le = scale * new BlackbodySpectrum(temp).Sample(lambda);
                    }
                    else
                        Le = scale * Le_spec.Sample(lambda);
                }
            }

            return new MediumProperties { sigma_a = sigma_a, sigma_s = sigma_s, phase = phase, Le = Le };
        }

        public DDAMajorantIterator SampleRay(Ray ray, Float raytMax, SampledWavelengths lambda)
        {
            // Transform ray to medium's space and compute bounds overlap
            ray = renderFromMedium.ApplyInverse(ray, &raytMax);
            Float tMin, tMax;
            if (!bounds.IntersectP(ray.o, ray.d, raytMax, &tMin, &tMax))
                return new DDAMajorantIterator();
            DCHECK_LE(tMax, raytMax);

            // Sample spectra for grid medium $\sigmaa$ and $\sigmas$
            SampledSpectrum sigma_a = sigma_a_spec.Sample(lambda);
            SampledSpectrum sigma_s = sigma_s_spec.Sample(lambda);

            SampledSpectrum sigma_t = sigma_a + sigma_s;
            return new DDAMajorantIterator(ray, tMin, tMax, majorantGrid, sigma_t);
        }

        public override RayMajorantIterator SampleRay(Ray ray, Float tMax, SampledWavelengths lambda, ScratchBuffer buf)
        {
            if (majorantNodes != null)
            {
                // ("adaptivegrid": the majorants of the grid refined where the density varies)
                Float raytMax = tMax;
                ray = renderFromMedium.ApplyInverse(ray, &raytMax);
                Float t0, t1;
                if (!bounds.IntersectP(ray.o, ray.d, raytMax, &t0, &t1))
                    return new DDAMajorantIterator();
                return new HierarchicalMajorantIterator(ray, t0, t1, majorantGrid, majorantNodes, sigma_a_spec.Sample(lambda) + sigma_s_spec.Sample(lambda));
            }
            return buf.Alloc(SampleRay(ray, tMax, lambda));
        }

        // (not in pbrt-v4) "adaptivegrid": the grid medium as it is (the same data, the same lookups, nothing resampled), with
        // majorants that adapt to it. The 16^3 grid of majorants stays the first level; a voxel of it is split into
        // `branching`^3 where the density varies, by the measure of Benyoub and Dupuy, "Adaptive Tetrahedral Grids for
        // Volumetric Path-Tracing" (2025): (max - min) / mean above `variation`; and so on down to `maxDepth` levels or to the
        // size of one cell of the data. Every voxel keeps the largest, smallest and mean density: a tighter majorant (fewer
        // null collisions), and a tighter control for the trackers and estimators that take one (decomposition tracking,
        // "residuallocal", "residualtracking", the residual emission tracking).
        public void RefineMajorants(Float variation, int maxDepth, int branching)
        {
            adaptiveVoxels = 0;
            adaptiveLevels = 0;
            int count = majorantGrid.voxels.Length;
            MajorantNode[] nodes = new MajorantNode[count];
            bool any = false;
            for (int z = 0; z < majorantGrid.res.z; ++z)
                for (int y = 0; y < majorantGrid.res.y; ++y)
                    for (int x = 0; x < majorantGrid.res.x; ++x)
                    {
                        int index = x + majorantGrid.res.x * (y + majorantGrid.res.y * z);
                        nodes[index] = RefineVoxel(majorantGrid.VoxelBounds(x, y, z), majorantGrid.voxels[index], majorantGrid.minima[index],
                                                   majorantGrid.averages[index], variation, maxDepth, branching, 1);
                        any |= nodes[index] != null;
                        if (nodes[index] == null)
                            ++adaptiveVoxels;
                    }
            majorantNodes = any ? nodes : null;
        }

        private MajorantNode RefineVoxel(Bounds3f unitBox, Float largest, Float smallest, Float mean, Float variation, int maxDepth, int branching, int depth)
        {
            Vector3f size = unitBox.Diagonal();
            bool aboveData = size.x * densityGrid.XSize() > 1 || size.y * densityGrid.YSize() > 1 || size.z * densityGrid.ZSize() > 1;
            if (depth > maxDepth || !aboveData || !(largest > 0) || !(largest - smallest > variation * mean))
                return null;
            adaptiveLevels = std.max(adaptiveLevels, depth);
            MajorantNode node = new MajorantNode();
            Bounds3f mediumBox = new Bounds3f(bounds.Lerp(unitBox.pMin), bounds.Lerp(unitBox.pMax));
            node.sub = new MajorantGrid(mediumBox, new Point3i(branching, branching, branching), new Allocator());
            int count = branching * branching * branching;
            node.sub.minima = new Float[count];
            node.sub.averages = new Float[count];
            MajorantNode[] children = new MajorantNode[count];
            bool any = false;
            for (int z = 0; z < branching; ++z)
                for (int y = 0; y < branching; ++y)
                    for (int x = 0; x < branching; ++x)
                    {
                        Bounds3f inVoxel = node.sub.VoxelBounds(x, y, z);
                        Bounds3f child = new Bounds3f(unitBox.Lerp(inVoxel.pMin), unitBox.Lerp(inVoxel.pMax));
                        int index = x + branching * (y + branching * z);
                        Float childLargest = densityGrid.MaxValue(child);
                        node.sub.Set(x, y, z, childLargest);
                        node.sub.minima[index] = std.min(childLargest, std.max<Float>(0, densityGrid.MinValue(child)));
                        node.sub.averages[index] = std.min(childLargest, std.max(node.sub.minima[index], densityGrid.AverageValue(child)));
                        children[index] = RefineVoxel(child, childLargest, node.sub.minima[index], node.sub.averages[index], variation, maxDepth, branching, depth + 1);
                        any |= children[index] != null;
                        if (children[index] == null)
                            ++adaptiveVoxels;
                    }
            // (the iterator asks for the children of every voxel that it crosses)
            node.children = children;
            return node;
        }

        public bool HasHierarchy() { return majorantNodes != null; }

        // Whether the walk of a path (the default tracking of the collisions and ratio tracking, which ask the medium by
        // its type) also goes through the refined majorants ("bool adaptivewalk"). Off, it keeps the 16^3 grid, whose
        // segments are few, and the refined majorants serve what asks for them: the estimators of the transmittance and the
        // trackers that take a control. On, the walk has fewer null collisions and more segments to step through.
        public bool adaptiveWalk;

        // The voxels that rays cross (the leaves) and the levels below the first grid
        public long adaptiveVoxels;
        public int adaptiveLevels;
        private MajorantNode[] majorantNodes;

        // GridMedium Public Methods
        public GridMedium(Bounds3f bounds, Transform renderFromMedium, Spectrum sigma_a, Spectrum sigma_s, Float sigmaScale,
                          Float g, SampledGrid<Float> d, pstd.optional<SampledGrid<Float>> temperature,
                          Float temperatureScale, Float temperatureOffset, Spectrum Le, SampledGrid<Float> LeGrid,
                          Allocator alloc)
        {
            this.bounds = bounds;
            this.renderFromMedium = renderFromMedium;
            sigma_a_spec = new DenselySampledSpectrum(sigma_a, alloc);
            sigma_s_spec = new DenselySampledSpectrum(sigma_s, alloc);
            densityGrid = d;
            phase = new HGPhaseFunction(g, HGPhaseFunction.creationRayleigh);
            temperatureGrid = temperature;
            this.temperatureScale = temperatureScale;
            this.temperatureOffset = temperatureOffset;
            Le_spec = new DenselySampledSpectrum(Le, alloc);
            LeScale = LeGrid;
            majorantGrid = new MajorantGrid(bounds, new Point3i(16, 16, 16), alloc);
            sigma_a_spec.Scale(sigmaScale);
            sigma_s_spec.Scale(sigmaScale);

            volumeGridBytes += (long)LeScale.BytesAllocated();
            volumeGridBytes += (long)densityGrid.BytesAllocated();
            if (temperatureGrid)
                volumeGridBytes += (long)temperatureGrid.value().BytesAllocated();

            isEmissive = temperatureGrid ? true : (Le_spec.MaxValue() > 0);

            // Initialize _majorantGrid_ for _GridMedium_
            for (int z = 0; z < majorantGrid.res.z; ++z)
                for (int y = 0; y < majorantGrid.res.y; ++y)
                    for (int x = 0; x < majorantGrid.res.x; ++x)
                    {
                        Bounds3f vb = majorantGrid.VoxelBounds(x, y, z);
                        majorantGrid.Set(x, y, z, densityGrid.MaxValue(vb));
                    }

            // (not in pbrt-v4) The smallest density of each voxel, for decomposition tracking
            majorantGrid.minima = new Float[majorantGrid.voxels.Length];
            for (int z = 0; z < majorantGrid.res.z; ++z)
                for (int y = 0; y < majorantGrid.res.y; ++y)
                    for (int x = 0; x < majorantGrid.res.x; ++x)
                    {
                        majorantGrid.minima[x + majorantGrid.res.x * (y + majorantGrid.res.y * z)] = densityGrid.MinValue(majorantGrid.VoxelBounds(x, y, z));
                    }
            // and their mean, for the control of residual ratio tracking (kept between the smallest and the largest)
            majorantGrid.averages = new Float[majorantGrid.voxels.Length];
            for (int z = 0; z < majorantGrid.res.z; ++z)
                for (int y = 0; y < majorantGrid.res.y; ++y)
                    for (int x = 0; x < majorantGrid.res.x; ++x)
                    {
                        int index = x + majorantGrid.res.x * (y + majorantGrid.res.y * z);
                        majorantGrid.averages[index] = Clamp(densityGrid.AverageValue(majorantGrid.VoxelBounds(x, y, z)), majorantGrid.minima[index], majorantGrid.voxels[index]);
                    }
        }

        // (not in pbrt-v4) The density is the only thing that varies when nothing is emitted
        public override bool ControlProperties(SampledWavelengths lambda, out MediumProperties unit)
        {
            unit = new MediumProperties { sigma_a = sigma_a_spec.Sample(lambda), sigma_s = sigma_s_spec.Sample(lambda), phase = phase, Le = new SampledSpectrum(0f) };
            return !isEmissive;
        }

        // (not in pbrt-v4) A bound of sigma_a Le over a box of the unit cube of the medium, over the wavelengths
        public override Float EmissionBoundUnit(Bounds3f unitBox)
        {
            if (!isEmissive)
            {
                return 0;
            }
            Float scale = LeScale.MaxValue(unitBox);
            if (!(scale > 0))
            {
                return 0;
            }
            Float radiance;
            if (temperatureGrid)
            {
                // (a blackbody spectrum of pbrt is 1 at its peak)
                radiance = (temperatureGrid.value().MaxValue(unitBox) - temperatureOffset) * temperatureScale > 100f ? 1 : 0;
            }
            else
            {
                radiance = Le_spec.MaxValue();
            }
            return densityGrid.MaxValue(unitBox) * sigma_a_spec.MaxValue() * scale * radiance;
        }

        // (not in pbrt-v4) The number of lookups of the density by this thread, for the comparisons of the trackers
        [ThreadStatic] public static long lookups;
    
        public static GridMedium Create(ParameterDictionary parameters, Transform renderFromMedium, FileLoc loc,
                                        Allocator alloc)
        {
            List<Float> density = parameters.GetFloatArray("density");
            List<Float> temperature = parameters.GetFloatArray("temperature");

            size_t nDensity;
            if (density.Count == 0)
                ErrorExit(loc, "No \"density\" value provided for grid medium.");
            nDensity = (size_t)density.Count;

            if (temperature.Count != 0)
                if (nDensity != (size_t)temperature.Count)
                    ErrorExit(loc, StringPrintf("Different number of samples (%d vs %d) provided for " +
                                                "\"density\" and \"temperature\".", nDensity, temperature.Count));

            int nx = parameters.GetOneInt("nx", 1);
            int ny = parameters.GetOneInt("ny", 1);
            int nz = parameters.GetOneInt("nz", 1);
            if (nDensity != (size_t)(nx * ny * nz))
                ErrorExit(loc, StringPrintf("Grid medium has %d density values; expected nx*ny*nz = %d", nDensity, nx * ny * nz));

            // Create Density Grid
            SampledGrid<Float> densityGrid = new SampledGrid<Float>(density.ToArray(), nx, ny, nz, alloc);

            pstd.optional<SampledGrid<Float>> temperatureGrid = default;
            if (temperature.Count != 0)
                temperatureGrid = new SampledGrid<Float>(temperature.ToArray(), nx, ny, nz, alloc);

            Spectrum Le = parameters.GetOneSpectrum("Le", null, SpectrumType.Illuminant, alloc);

            if (Le != null && temperature.Count != 0)
                ErrorExit(loc, "Both \"Le\" and \"temperature\" values were provided.");

            Float LeNorm = 1;
            if (Le == null || Le.MaxValue() == 0)
                Le = new ConstantSpectrum(0f);
            else
                LeNorm = 1 / SpectrumToPhotometric(Le);

            SampledGrid<Float> LeGrid = new SampledGrid<Float>(alloc);
            List<Float> LeScale = parameters.GetFloatArray("Lescale");

            if (LeScale.Count == 0)
                LeGrid = new SampledGrid<Float>(new Float[] { LeNorm }, 1, 1, 1, alloc);
            else
            {
                if (LeScale.Count != nx * ny * nz)
                    ErrorExit(StringPrintf("Expected %d x %d %d = %d values for \"Lescale\" but were " +
                                           "given %d.", nx, ny, nz, nx * ny * nz, LeScale.Count));
                for (int i = 0; i < nx * ny * nz; ++i)
                    LeScale[i] *= LeNorm;
                LeGrid = new SampledGrid<Float>(LeScale.ToArray(), nx, ny, nz, alloc);
            }

            Point3f p0 = parameters.GetOnePoint3f("p0", new Point3f(0f, 0f, 0f));
            Point3f p1 = parameters.GetOnePoint3f("p1", new Point3f(1f, 1f, 1f));

            Float g = parameters.GetOneFloat("g", 0f);
            Spectrum sigma_a = parameters.GetOneSpectrum("sigma_a", null, SpectrumType.Unbounded, alloc);
            if (sigma_a == null)
                sigma_a = new ConstantSpectrum(1f);
            Spectrum sigma_s = parameters.GetOneSpectrum("sigma_s", null, SpectrumType.Unbounded, alloc);
            if (sigma_s == null)
                sigma_s = new ConstantSpectrum(1f);
            Float sigmaScale = parameters.GetOneFloat("scale", 1f);

            Float temperatureOffset = parameters.GetOneFloat("temperatureoffset", parameters.GetOneFloat("temperaturecutoff", 0f));
            Float temperatureScale = parameters.GetOneFloat("temperaturescale", 1f);

            return new GridMedium(new Bounds3f(p0, p1), renderFromMedium, sigma_a, sigma_s, sigmaScale, g, densityGrid,
                                  temperatureGrid, temperatureScale, temperatureOffset, Le, LeGrid, alloc);
        }

        // GridMedium Private Members
        // (not in pbrt-v4) What a volume aggregate asks (Medium.AggregateRegion, Medium.AggregateExtinction)
        public override bool AggregateRegion(out Bounds3f mediumBounds, out Transform renderFromMedium, out MajorantGrid grid)
        {
            mediumBounds = bounds;
            renderFromMedium = this.renderFromMedium;
            grid = majorantGrid;
            return true;
        }

        public override SampledSpectrum AggregateExtinction(SampledWavelengths lambda)
        {
            return sigma_a_spec.Sample(lambda) + sigma_s_spec.Sample(lambda);
        }

        private Bounds3f bounds;
        private Transform renderFromMedium;
        private DenselySampledSpectrum sigma_a_spec, sigma_s_spec;
        private SampledGrid<Float> densityGrid;
        private HGPhaseFunction phase;
        private pstd.optional<SampledGrid<Float>> temperatureGrid;
        private DenselySampledSpectrum Le_spec;
        private SampledGrid<Float> LeScale;
        private bool isEmissive;
        private Float temperatureScale, temperatureOffset;
        private MajorantGrid majorantGrid;

        public override string ToString()
        {
            return StringPrintf("[ GridMedium bounds: %s renderFromMedium: %s phase: %s " +
                                "LeScale: %s (grids elided) ]",
                                bounds, renderFromMedium, phase, LeScale);
        }
    }

    // RGBGridMedium Definition
    public sealed unsafe class RGBGridMedium : Medium, IMajorantMedium<DDAMajorantIterator>, IMajorantMedium<RayMajorantIterator>
    {
        // (the iterator of "adaptivergbgrid", for the tracking that asks the medium by its type)
        RayMajorantIterator IMajorantMedium<RayMajorantIterator>.SampleRay(Ray ray, Float tMax, SampledWavelengths lambda)
        {
            return SampleRay(ray, tMax, lambda, null);
        }

        public override bool IsEmissive() { return LeGrid && LeScale > 0; }

        public override MediumProperties SamplePoint(Point3f p, SampledWavelengths lambda)
        {
            p = renderFromMedium.ApplyInverse(p);
            p = (Point3f)bounds.Offset(p);
            // Compute $\sigmaa$ and $\sigmas$ for _RGBGridMedium_
            SampledSpectrum sigma_a = sigmaScale * (sigma_aGrid ? sigma_aGrid.value().Lookup(p, lambda) : new SampledSpectrum(1f));
            SampledSpectrum sigma_s = sigmaScale * (sigma_sGrid ? sigma_sGrid.value().Lookup(p, lambda) : new SampledSpectrum(1f));

            // Find emitted radiance _Le_ for _RGBGridMedium_
            SampledSpectrum Le = new SampledSpectrum(0f);
            if (LeGrid && LeScale > 0)
            {
                Le = LeScale * LeGrid.value().Lookup(p, lambda, LeIlluminant);
            }

            return new MediumProperties { sigma_a = sigma_a, sigma_s = sigma_s, phase = phase, Le = Le };
        }

        public DDAMajorantIterator SampleRay(Ray ray, Float raytMax, SampledWavelengths lambda)
        {
            // Transform ray to medium's space and compute bounds overlap
            ray = renderFromMedium.ApplyInverse(ray, &raytMax);
            Float tMin, tMax;
            if (!bounds.IntersectP(ray.o, ray.d, raytMax, &tMin, &tMax))
                return new DDAMajorantIterator();
            DCHECK_LE(tMax, raytMax);

            SampledSpectrum sigma_t = new SampledSpectrum(1);
            return new DDAMajorantIterator(ray, tMin, tMax, majorantGrid, sigma_t);
        }

        public override RayMajorantIterator SampleRay(Ray ray, Float tMax, SampledWavelengths lambda, ScratchBuffer buf)
        {
            if (majorantNodes != null)
            {
                // ("adaptivergbgrid": the majorants refined where they are loose)
                Float raytMax = tMax;
                ray = renderFromMedium.ApplyInverse(ray, &raytMax);
                Float t0, t1;
                if (!bounds.IntersectP(ray.o, ray.d, raytMax, &t0, &t1))
                    return new DDAMajorantIterator();
                return new HierarchicalMajorantIterator(ray, t0, t1, majorantGrid, majorantNodes, new SampledSpectrum(1));
            }
            return buf.Alloc(SampleRay(ray, tMax, lambda));
        }

        // (not in pbrt-v4) "adaptivergbgrid": the majorants of the 16^3 grid refined where they are loose, as GridMedium.RefineMajorants
        // does for a grid of densities (nothing is resampled). A voxel is split into branching^3 where the largest values of its parts
        // (sigma_a plus sigma_s, as the grid bounds them) are on average below it by more than the fraction `variation`; so on down to
        // `maxDepth` levels or the size of one cell of the data.
        public void RefineMajorants(Float variation, int maxDepth, int branching)
        {
            adaptiveVoxels = 0;
            adaptiveLevels = 0;
            int count = majorantGrid.voxels.Length;
            MajorantNode[] nodes = new MajorantNode[count];
            bool any = false;
            for (int z = 0; z < majorantGrid.res.z; ++z)
                for (int y = 0; y < majorantGrid.res.y; ++y)
                    for (int x = 0; x < majorantGrid.res.x; ++x)
                    {
                        int index = x + majorantGrid.res.x * (y + majorantGrid.res.y * z);
                        nodes[index] = RefineVoxel(majorantGrid.VoxelBounds(x, y, z), majorantGrid.voxels[index], variation, maxDepth, branching, 1);
                        any |= nodes[index] != null;
                        if (nodes[index] == null)
                            ++adaptiveVoxels;
                    }
            majorantNodes = any ? nodes : null;
        }

        private Float SigmaTBound(Bounds3f box)
        {
            return sigmaScale * ((sigma_aGrid ? sigma_aGrid.value().MaxValue(box) : 1) + (sigma_sGrid ? sigma_sGrid.value().MaxValue(box) : 1));
        }

        private MajorantNode RefineVoxel(Bounds3f unitBox, Float largest, Float variation, int maxDepth, int branching, int depth)
        {
            Vector3f size = unitBox.Diagonal();
            int nx = sigma_aGrid ? sigma_aGrid.value().XSize() : sigma_sGrid.value().XSize();
            int ny = sigma_aGrid ? sigma_aGrid.value().YSize() : sigma_sGrid.value().YSize();
            int nz = sigma_aGrid ? sigma_aGrid.value().ZSize() : sigma_sGrid.value().ZSize();
            bool aboveData = size.x * nx > 1 || size.y * ny > 1 || size.z * nz > 1;
            if (depth > maxDepth || !aboveData || !(largest > 0))
                return null;
            int count = branching * branching * branching;
            MajorantGrid sub = new MajorantGrid(new Bounds3f(bounds.Lerp(unitBox.pMin), bounds.Lerp(unitBox.pMax)), new Point3i(branching, branching, branching), new Allocator());
            Float[] bounded = new Float[count];
            double sum = 0;
            for (int z = 0; z < branching; ++z)
                for (int y = 0; y < branching; ++y)
                    for (int x = 0; x < branching; ++x)
                    {
                        Bounds3f inVoxel = sub.VoxelBounds(x, y, z);
                        Bounds3f child = new Bounds3f(unitBox.Lerp(inVoxel.pMin), unitBox.Lerp(inVoxel.pMax));
                        int index = x + branching * (y + branching * z);
                        bounded[index] = std.min(largest, SigmaTBound(child));
                        sum += bounded[index];
                    }
            // (what the split takes off the majorant, on average)
            if (!((largest - sum / count) > variation * largest))
                return null;
            adaptiveLevels = std.max(adaptiveLevels, depth);
            MajorantNode node = new MajorantNode();
            node.sub = sub;
            sub.minima = new Float[count];
            sub.averages = new Float[count];
            MajorantNode[] children = new MajorantNode[count];
            for (int z = 0; z < branching; ++z)
                for (int y = 0; y < branching; ++y)
                    for (int x = 0; x < branching; ++x)
                    {
                        Bounds3f inVoxel = sub.VoxelBounds(x, y, z);
                        Bounds3f child = new Bounds3f(unitBox.Lerp(inVoxel.pMin), unitBox.Lerp(inVoxel.pMax));
                        int index = x + branching * (y + branching * z);
                        sub.Set(x, y, z, bounded[index]);
                        children[index] = RefineVoxel(child, bounded[index], variation, maxDepth, branching, depth + 1);
                        if (children[index] == null)
                            ++adaptiveVoxels;
                    }
            node.children = children;
            return node;
        }

        public bool HasHierarchy() { return majorantNodes != null; }

        // Whether the walk of a path also goes through the refined majorants ("bool adaptivewalk"), see GridMedium
        public bool adaptiveWalk;
        public long adaptiveVoxels;
        public int adaptiveLevels;
        private MajorantNode[] majorantNodes;

        // (not in pbrt-v4) A bound of sigma_a Le over a box of the unit cube of the medium, over the wavelengths
        public override Float EmissionBoundUnit(Bounds3f unitBox)
        {
            if (!(LeGrid && LeScale > 0))
            {
                return 0;
            }
            Float absorption = sigmaScale * (sigma_aGrid ? sigma_aGrid.value().MaxValue(unitBox) : 1);
            return absorption * LeScale * LeGrid.value().MaxValue(unitBox) * LeIlluminant.MaxValue();
        }

        // RGBGridMedium Public Methods
        public RGBGridMedium(Bounds3f bounds, Transform renderFromMedium, Float g,
                             pstd.optional<SampledGrid<RGBUnboundedVoxel>> rgbA,
                             pstd.optional<SampledGrid<RGBUnboundedVoxel>> rgbS, Float sigmaScale,
                             pstd.optional<SampledGrid<RGBIlluminantVoxel>> rgbLe, Float LeScale,
                             DenselySampledSpectrum LeIlluminant, Allocator alloc)
        {
            this.bounds = bounds;
            this.renderFromMedium = renderFromMedium;
            phase = new HGPhaseFunction(g, HGPhaseFunction.creationRayleigh);
            sigma_aGrid = rgbA;
            sigma_sGrid = rgbS;
            this.sigmaScale = sigmaScale;
            majorantGrid = new MajorantGrid(bounds, new Point3i(16, 16, 16), alloc);
            LeGrid = rgbLe;
            this.LeScale = LeScale;
            this.LeIlluminant = LeIlluminant;
            if (LeGrid)
                CHECK((bool)sigma_aGrid);
            if (sigma_aGrid)
                GridMedium.volumeGridBytes += (long)sigma_aGrid.value().BytesAllocated();
            if (sigma_sGrid)
                GridMedium.volumeGridBytes += (long)sigma_sGrid.value().BytesAllocated();
            if (LeGrid)
                GridMedium.volumeGridBytes += (long)LeGrid.value().BytesAllocated();

            // Initialize _majorantGrid_ for _RGBGridMedium_
            for (int z = 0; z < majorantGrid.res.z; ++z)
                for (int y = 0; y < majorantGrid.res.y; ++y)
                    for (int x = 0; x < majorantGrid.res.x; ++x)
                    {
                        Bounds3f vb = majorantGrid.VoxelBounds(x, y, z);
                        // Initialize _majorantGrid_ voxel for RGB $\sigmaa$ and $\sigmas$
                        Float maxSigma_t = (sigma_aGrid ? sigma_aGrid.value().MaxValue(vb) : 1) +
                                           (sigma_sGrid ? sigma_sGrid.value().MaxValue(vb) : 1);
                        majorantGrid.Set(x, y, z, sigmaScale * maxSigma_t);
                    }
        }
    
        public static RGBGridMedium Create(ParameterDictionary parameters, Transform renderFromMedium, FileLoc loc,
                                           Allocator alloc)
        {
            List<RGB> sigma_a = parameters.GetRGBArray("sigma_a");
            List<RGB> sigma_s = parameters.GetRGBArray("sigma_s");
            List<RGB> Le = parameters.GetRGBArray("Le");

            if (sigma_a.Count == 0 && sigma_s.Count == 0)
                ErrorExit(loc, "RGB grid requires \"sigma_a\" and/or \"sigma_s\" parameter values.");

            size_t nDensity;
            if (sigma_a.Count != 0)
            {
                nDensity = (size_t)sigma_a.Count;
                if (sigma_s.Count != 0 && nDensity != (size_t)sigma_s.Count)
                    ErrorExit(loc, StringPrintf("Different number of samples (%d vs %d) provided for \"sigma_a\" " +
                                                "and \"sigma_s\".", nDensity, sigma_s.Count));
            }
            else
                nDensity = (size_t)sigma_s.Count;

            if (Le.Count != 0 && sigma_a.Count == 0)
                ErrorExit(loc, "RGB grid requires \"sigma_a\" if \"Le\" value provided.");

            if (Le.Count != 0 && nDensity != (size_t)Le.Count)
                ErrorExit(StringPrintf("Expected %d values for \"Le\" parameter but were given %d.", nDensity, Le.Count));

            int nx = parameters.GetOneInt("nx", 1);
            int ny = parameters.GetOneInt("ny", 1);
            int nz = parameters.GetOneInt("nz", 1);
            if (nDensity != (size_t)(nx * ny * nz))
                ErrorExit(loc, StringPrintf("RGB grid medium has %d density values; expected nx*ny*nz = %d", nDensity, nx * ny * nz));

            pstd.optional<SampledGrid<RGBUnboundedVoxel>> sigma_aGrid = default, sigma_sGrid = default;
            pstd.optional<SampledGrid<RGBIlluminantVoxel>> LeGrid = default;

            if (sigma_a.Count != 0)
            {
                RGBColorSpace colorSpace = parameters.ColorSpace();
                List<RGBUnboundedVoxel> rgbSpectrumDensity = new List<RGBUnboundedVoxel>();
                foreach (RGB rgb in sigma_a)
                    rgbSpectrumDensity.Add(RGBUnboundedVoxel.FromRGB(colorSpace, rgb));
                sigma_aGrid = new SampledGrid<RGBUnboundedVoxel>(rgbSpectrumDensity.ToArray(), nx, ny, nz, alloc);
            }
            if (sigma_s.Count != 0)
            {
                RGBColorSpace colorSpace = parameters.ColorSpace();
                List<RGBUnboundedVoxel> rgbSpectrumDensity = new List<RGBUnboundedVoxel>();
                foreach (RGB rgb in sigma_s)
                    rgbSpectrumDensity.Add(RGBUnboundedVoxel.FromRGB(colorSpace, rgb));
                sigma_sGrid = new SampledGrid<RGBUnboundedVoxel>(rgbSpectrumDensity.ToArray(), nx, ny, nz, alloc);
            }
            if (Le.Count != 0)
            {
                RGBColorSpace colorSpace = parameters.ColorSpace();
                List<RGBIlluminantVoxel> rgbSpectrumDensity = new List<RGBIlluminantVoxel>();
                foreach (RGB rgb in Le)
                    rgbSpectrumDensity.Add(RGBIlluminantVoxel.FromRGB(colorSpace, rgb));
                LeGrid = new SampledGrid<RGBIlluminantVoxel>(rgbSpectrumDensity.ToArray(), nx, ny, nz, alloc);
            }

            Point3f p0 = parameters.GetOnePoint3f("p0", new Point3f(0f, 0f, 0f));
            Point3f p1 = parameters.GetOnePoint3f("p1", new Point3f(1f, 1f, 1f));
            Float LeScale = parameters.GetOneFloat("Lescale", 1f);
            Float g = parameters.GetOneFloat("g", 0f);
            Float sigmaScale = parameters.GetOneFloat("scale", 1f);

            return new RGBGridMedium(new Bounds3f(p0, p1), renderFromMedium, g, sigma_aGrid, sigma_sGrid, sigmaScale, LeGrid,
                                     LeScale, parameters.ColorSpace().illuminant, alloc);
        }

        // RGBGridMedium Private Members
        // (not in pbrt-v4) What a volume aggregate asks (Medium.AggregateRegion, Medium.AggregateExtinction)
        public override bool AggregateRegion(out Bounds3f mediumBounds, out Transform renderFromMedium, out MajorantGrid grid)
        {
            mediumBounds = bounds;
            renderFromMedium = this.renderFromMedium;
            grid = majorantGrid;
            return true;
        }

        public override SampledSpectrum AggregateExtinction(SampledWavelengths lambda)
        {
            return new SampledSpectrum(1f);
        }

        private Bounds3f bounds;
        private Transform renderFromMedium;
        private pstd.optional<SampledGrid<RGBIlluminantVoxel>> LeGrid;
        private Float LeScale;
        private DenselySampledSpectrum LeIlluminant;
        private HGPhaseFunction phase;
        private pstd.optional<SampledGrid<RGBUnboundedVoxel>> sigma_aGrid, sigma_sGrid;
        private Float sigmaScale;
        private MajorantGrid majorantGrid;

        public override string ToString()
        {
            return StringPrintf("[ RGBGridMedium bounds: %s renderFromMedium: %s phase: %s " +
                                "sigmaScale: %f LeScale: %f (grids elided) ]",
                                bounds, renderFromMedium, phase, sigmaScale, LeScale);
        }
    }

    // CloudMedium Definition
    public sealed unsafe class CloudMedium : Medium, IMajorantMedium<HomogeneousMajorantIterator>
    {
        // CloudMedium Public Methods
        public override string ToString()
        {
            return StringPrintf("[ CloudMedium bounds: %s renderFromMedium: %s phase: %s " +
                                "sigma_a_spec: %s sigma_s_spec: %s density: %f wispiness: %f " +
                                "frequency: %f ]",
                                bounds, renderFromMedium, phase, sigma_a_spec, sigma_s_spec, density, wispiness, frequency);
        }

        public CloudMedium(Bounds3f bounds, Transform renderFromMedium, Spectrum sigma_a, Spectrum sigma_s, Float g,
                           Float density, Float wispiness, Float frequency, Allocator alloc, MieSpecies droplets = null,
                           Float liquidWaterContent = 0, Float metersPerUnit = 1, Float edgeFalloff = 0, bool uniform = false)
        {
            this.edgeFalloff = edgeFalloff;
            this.uniform = uniform;
            this.bounds = bounds;
            this.renderFromMedium = renderFromMedium;
            this.droplets = droplets;
            if (droplets != null)
            {
                // Coefficients per scene unit from the Mie extinction of the droplets (m^2/g) and the liquid water content (g/m^3) at density one
                double unit = liquidWaterContent * metersPerUnit;
                sigma_a_spec = DenselySampledSpectrum.SampleFunction((Float lambdaNm) =>
                {
                    return (Float)(unit * droplets.At(droplets.MassExtinction, lambdaNm) * (1.0 - droplets.At(droplets.Albedo, lambdaNm)));
                }, (int)Lambda_min, (int)Lambda_max, alloc);
                sigma_s_spec = DenselySampledSpectrum.SampleFunction((Float lambdaNm) =>
                {
                    return (Float)(unit * droplets.At(droplets.MassExtinction, lambdaNm) * droplets.At(droplets.Albedo, lambdaNm));
                }, (int)Lambda_min, (int)Lambda_max, alloc);
                dropletZero = new DenselySampledSpectrum(new ConstantSpectrum(0f), alloc);
            }
            else
            {
                sigma_a_spec = new DenselySampledSpectrum(sigma_a, alloc);
                sigma_s_spec = new DenselySampledSpectrum(sigma_s, alloc);
            }
            phase = new HGPhaseFunction(g, HGPhaseFunction.creationRayleigh);
            this.density = density;
            this.wispiness = wispiness;
            this.frequency = frequency;
        }

        public override bool IsEmissive() { return false; }

        public override MediumProperties SamplePoint(Point3f p, SampledWavelengths lambda)
        {
            // Compute sampled spectra for cloud $\sigmaa$ and $\sigmas$ at _p_
            Float density = Density(renderFromMedium.ApplyInverse(p));
            SampledSpectrum sigma_a = density * sigma_a_spec.Sample(lambda);
            SampledSpectrum sigma_s = density * sigma_s_spec.Sample(lambda);

            if (droplets != null)
            {
                SampledSpectrum zero = dropletZero.Sample(lambda);
                return new MediumProperties { sigma_a = sigma_a, sigma_s = sigma_s,
                                              phase = new AtmospherePhase(new MieSpecies[] { droplets }, lambda, zero, zero,
                                                                          new SampledSpectrum[] { new SampledSpectrum(1f) }),
                                              Le = new SampledSpectrum(0f) };
            }
            return new MediumProperties { sigma_a = sigma_a, sigma_s = sigma_s, phase = phase, Le = new SampledSpectrum(0f) };
        }

        public HomogeneousMajorantIterator SampleRay(Ray ray, Float raytMax, SampledWavelengths lambda)
        {
            // Transform ray to medium's space and compute bounds overlap
            ray = renderFromMedium.ApplyInverse(ray, &raytMax);
            Float tMin, tMax;
            if (!bounds.IntersectP(ray.o, ray.d, raytMax, &tMin, &tMax))
                return new HomogeneousMajorantIterator();
            DCHECK_LE(tMax, raytMax);

            // Compute $\sigmat$ bound for cloud medium and initialize majorant iterator
            SampledSpectrum sigma_a = sigma_a_spec.Sample(lambda);
            SampledSpectrum sigma_s = sigma_s_spec.Sample(lambda);
            SampledSpectrum sigma_t = sigma_a + sigma_s;
            return new HomogeneousMajorantIterator(tMin, tMax, sigma_t);
        }

        public override RayMajorantIterator SampleRay(Ray ray, Float tMax, SampledWavelengths lambda, ScratchBuffer buf)
        {
            return buf.Alloc(SampleRay(ray, tMax, lambda));
        }

        // CloudMedium Private Methods
        private Float Density(Point3f p)
        {
            if (uniform)
            {
                return Clamp(density, 0, 1) * EdgeFactor(p);
            }
            Point3f pp = frequency * p;
            if (wispiness > 0)
            {
                // Perturb cloud lookup point _pp_ using noise
                Float vomega = 0.05f * wispiness, vlambda = 10f;
                for (int i = 0; i < 2; ++i)
                {
                    pp += vomega * DNoise(vlambda * pp);
                    vomega *= 0.5f;
                    vlambda *= 1.99f;
                }
            }
            // Sum scales of noise to approximate cloud density
            Float d = 0;
            Float omega = 0.5f, lambda = 1f;
            for (int i = 0; i < 5; ++i)
            {
                d += omega * Noise(lambda * pp);
                omega *= 0.5f;
                lambda *= 1.99f;
            }

            // Model decrease in density with altitude and return final cloud density
            d = Clamp((1 - p.y) * 4.5f * density * d, 0, 1);
            d += 2 * std.max<Float>(0, 0.5f - p.y);
            d = Clamp(d, 0, 1);
            d *= EdgeFactor(p);
            return d;
        }

        // CloudMedium Private Members
        // (not in pbrt-v4) What a volume aggregate asks (Medium.AggregateRegion, Medium.AggregateExtinction)
        public override bool AggregateRegion(out Bounds3f mediumBounds, out Transform renderFromMedium, out MajorantGrid grid)
        {
            mediumBounds = bounds;
            renderFromMedium = this.renderFromMedium;
            grid = null;
            return true;
        }

        public override SampledSpectrum AggregateExtinction(SampledWavelengths lambda)
        {
            return sigma_a_spec.Sample(lambda) + sigma_s_spec.Sample(lambda);
        }

        private Bounds3f bounds;
        private Transform renderFromMedium;
        private HGPhaseFunction phase;
        private DenselySampledSpectrum sigma_a_spec, sigma_s_spec, dropletZero;
        private Float density, wispiness, frequency;
        private MieSpecies droplets;
        private Float edgeFalloff;
        private bool uniform;

        // Fades out toward the sides of the box (and the bottom) so that the cloud has no flat faces; one when the falloff is off
        private Float EdgeFactor(Point3f p)
        {
            if (edgeFalloff <= 0)
            {
                return 1;
            }
            Float edge = std.min(std.min(p.x, 1 - p.x), std.min(p.z, 1 - p.z)) / edgeFalloff;
            edge = std.min(edge, p.y / (0.5f * edgeFalloff));
            edge = Clamp(edge, 0, 1);
            return edge * edge * (3 - 2 * edge);
        }

        // Cloud droplets: gamma size distribution with effective radius (micrometres) and effective variance
        public static MieSpecies BuildDroplets(double effectiveRadius, double effectiveVariance)
        {
            int radiusCount = 300;
            double[] radii = MieSpecies.LogarithmicRadii(0.2 * effectiveRadius, 5.0 * effectiveRadius, radiusCount);
            double[] weights = MieSpecies.GammaWeights(0.2 * effectiveRadius, 5.0 * effectiveRadius, effectiveRadius, effectiveVariance, radiusCount);
            return new MieSpecies(WaterData.Wavelength, WaterData.Real, WaterData.Imaginary, radii, weights, 1.0, 360.0, 20.0, 24);
        }
    
        public static CloudMedium Create(ParameterDictionary parameters, Transform renderFromMedium, FileLoc loc,
                                         Allocator alloc)
        {
            Float density = parameters.GetOneFloat("density", 1);
            Float g = parameters.GetOneFloat("g", 0f);
            Float wispiness = parameters.GetOneFloat("wispiness", 1);
            Float frequency = parameters.GetOneFloat("frequency", 5);
            Spectrum sigma_a = parameters.GetOneSpectrum("sigma_a", null, SpectrumType.Unbounded, alloc);
            if (sigma_a == null)
                sigma_a = new ConstantSpectrum(1f);
            Spectrum sigma_s = parameters.GetOneSpectrum("sigma_s", null, SpectrumType.Unbounded, alloc);
            if (sigma_s == null)
                sigma_s = new ConstantSpectrum(1f);

            Point3f p0 = parameters.GetOnePoint3f("p0", new Point3f(0f, 0f, 0f));
            Point3f p1 = parameters.GetOnePoint3f("p1", new Point3f(1f, 1f, 1f));

            if (parameters.GetOneBool("mie", false))
            {
                // Droplets of effective radius "reff" (micrometres) and effective variance "veff"; "lwc" is the liquid water content in g/m^3 where the
                // density is one and "scale" the metres per scene unit
                MieSpecies droplets = BuildDroplets(parameters.GetOneFloat("reff", 10), parameters.GetOneFloat("veff", 0.1f));
                return new CloudMedium(new Bounds3f(p0, p1), renderFromMedium, sigma_a, sigma_s, g, density, wispiness, frequency, alloc, droplets,
                                       parameters.GetOneFloat("lwc", 0.3f), parameters.GetOneFloat("scale", 1), parameters.GetOneFloat("edgefalloff", 0), parameters.GetOneBool("uniform", false));
            }
            return new CloudMedium(new Bounds3f(p0, p1), renderFromMedium, sigma_a, sigma_s, g, density, wispiness, frequency, alloc);
        }
    }

    // NanoVDBMedium Definition
    // NanoVDBBuffer Definition
    public sealed unsafe class NanoVDBBuffer : nanovdb.IGridBuffer<NanoVDBBuffer>
    {
        public static void ptrAssert(void* ptr, string msg, string file, int line, bool abort = true)
        {
            if (abort)
                LOG_FATAL(StringPrintf("%p: %s (%s:%d)", (IntPtr)ptr, msg, file, line));
            else
                LOG_ERROR(StringPrintf("%p: %s (%s:%d)", (IntPtr)ptr, msg, file, line));
        }

        public NanoVDBBuffer() { }
        public NanoVDBBuffer(Allocator alloc) { this.alloc = alloc; }
        public NanoVDBBuffer(ulong size, Allocator alloc = null)
        {
            this.alloc = alloc;
            init(size);
        }
        ~NanoVDBBuffer() { clear(); }

        public void init(ulong size)
        {
            if (size == bytesAllocated)
                return;
            if (bytesAllocated > 0)
                clear();
            if (size == 0)
                return;
            bytesAllocated = size;
            ptr = (byte*)System.Runtime.InteropServices.NativeMemory.AlignedAlloc((nuint)bytesAllocated, 128);
        }

        public byte* data() { return ptr; }
        public ulong size() { return bytesAllocated; }
        public bool empty() { return size() == 0; }

        public void clear()
        {
            if (ptr != null)
                System.Runtime.InteropServices.NativeMemory.AlignedFree(ptr);
            bytesAllocated = 0;
            ptr = null;
        }

        public static NanoVDBBuffer create(ulong size, NanoVDBBuffer context)
        {
            return new NanoVDBBuffer(size, context != null ? context.GetAllocator() : null);
        }

        public Allocator GetAllocator() { return alloc; }

        private Allocator alloc;
        private ulong bytesAllocated = 0;
        private byte* ptr = null;
    }

    public sealed unsafe partial class NanoVDBMedium : Medium, IMajorantMedium<DDAMajorantIterator>, IMajorantMedium<RayMajorantIterator>
    {
        // (the iterator of "adaptivenanovdb", for the tracking that asks the medium by its type)
        RayMajorantIterator IMajorantMedium<RayMajorantIterator>.SampleRay(Ray ray, Float tMax, SampledWavelengths lambda)
        {
            return SampleRay(ray, tMax, lambda, null);
        }
        // NanoVDBMedium Method Definitions
        private static nanovdb.GridHandle<NanoVDBBuffer> readGrid(string filename, string gridName, FileLoc loc,
                                                                  Allocator alloc)
        {
            NanoVDBBuffer buf = new NanoVDBBuffer(alloc);
            nanovdb.GridHandle<NanoVDBBuffer> grid = new nanovdb.GridHandle<NanoVDBBuffer>();
            try
            {
                grid = nanovdb.io.IO.readGrid<NanoVDBBuffer>(filename, gridName, 0 /* not verbose */, buf);
            }
            catch (Exception e) when (!(e is FatalException))
            {
                ErrorExit(StringPrintf("nanovdb: %s: %s", filename, e.Message));
            }

            if (grid)
            {
                if (!grid.gridMetaData().isFogVolume() && !grid.gridMetaData().isUnknown())
                    ErrorExit(loc, StringPrintf("%s: \"%s\" isn't a FogVolume grid?", filename, gridName));

                LOG_VERBOSE("%s: found %d \"%s\" voxels", filename, grid.gridMetaData().activeVoxelCount(), gridName);
            }

            return grid;
        }

        public override bool IsEmissive() { return !temperatureFloatGrid.IsNull && LeScale > 0; }

        public override MediumProperties SamplePoint(Point3f p, SampledWavelengths lambda)
        {
            // Sample spectra for grid $\sigmaa$ and $\sigmas$
            SampledSpectrum sigma_a = sigma_a_spec.Sample(lambda);
            SampledSpectrum sigma_s = sigma_s_spec.Sample(lambda);

            // Scale scattering coefficients by medium density at _p_
            p = renderFromMedium.ApplyInverse(p);

            nanovdb.Vec3<float> pIndex = densityFloatGrid.worldToIndexF(new nanovdb.Vec3<float>((float)p.x, (float)p.y, (float)p.z));
            Float d = new nanovdb.SampleFromVoxels<nanovdb.NanoTree<float>, float>(densityFloatGrid.tree()).Apply(pIndex);

            return new MediumProperties { sigma_a = sigma_a * d, sigma_s = sigma_s * d, phase = phase, Le = Le(p, lambda) };
        }

        public DDAMajorantIterator SampleRay(Ray ray, Float raytMax, SampledWavelengths lambda)
        {
            // Transform ray to medium's space and compute bounds overlap
            ray = renderFromMedium.ApplyInverse(ray, &raytMax);
            Float tMin, tMax;
            if (!bounds.IntersectP(ray.o, ray.d, raytMax, &tMin, &tMax))
                return new DDAMajorantIterator();
            DCHECK_LE(tMax, raytMax);

            // Sample spectra for grid $\sigmaa$ and $\sigmas$
            SampledSpectrum sigma_a = sigma_a_spec.Sample(lambda);
            SampledSpectrum sigma_s = sigma_s_spec.Sample(lambda);

            SampledSpectrum sigma_t = sigma_a + sigma_s;
            return new DDAMajorantIterator(ray, tMin, tMax, majorantGrid, sigma_t);
        }

        public override RayMajorantIterator SampleRay(Ray ray, Float tMax, SampledWavelengths lambda, ScratchBuffer buf)
        {
            if (majorantNodes != null)
            {
                // ("adaptivenanovdb": the majorants refined where the density varies)
                Float raytMax = tMax;
                ray = renderFromMedium.ApplyInverse(ray, &raytMax);
                Float t0, t1;
                if (!bounds.IntersectP(ray.o, ray.d, raytMax, &t0, &t1))
                    return new DDAMajorantIterator();
                return new HierarchicalMajorantIterator(ray, t0, t1, majorantGrid, majorantNodes, sigma_a_spec.Sample(lambda) + sigma_s_spec.Sample(lambda));
            }
            return buf.Alloc(SampleRay(ray, tMax, lambda));
        }

        // (not in pbrt-v4) The largest, the smallest and the mean value of the density that a lookup can reach over a box of the
        // medium (what the grid of majorants takes for its voxels): the smallest is zero where the box reaches beyond the grid
        private void BoxStatistics(Bounds3f box, out Float largest, out Float smallest, out Float mean)
        {
            nanovdb.NanoGrid<float> dgrid = densityFloatGrid;
            nanovdb.Vec3<double> i0 = dgrid.worldToIndexF(new nanovdb.Vec3<double>(box.pMin.x, box.pMin.y, box.pMin.z));
            nanovdb.Vec3<double> i1 = dgrid.worldToIndexF(new nanovdb.Vec3<double>(box.pMax.x, box.pMax.y, box.pMax.z));
            nanovdb.CoordBBox ibbox = dgrid.indexBBox();
            Float delta = 1f;
            int nx0 = std.max((int)(i0[0] - delta), ibbox.min()[0]);
            int nx1 = std.min((int)(i1[0] + delta), ibbox.max()[0]);
            int ny0 = std.max((int)(i0[1] - delta), ibbox.min()[1]);
            int ny1 = std.min((int)(i1[1] + delta), ibbox.max()[1]);
            int nz0 = std.max((int)(i0[2] - delta), ibbox.min()[2]);
            int nz1 = std.min((int)(i1[2] + delta), ibbox.max()[2]);
            bool whole = (int)(i0[0] - delta) >= ibbox.min()[0] && (int)(i1[0] + delta) <= ibbox.max()[0] &&
                         (int)(i0[1] - delta) >= ibbox.min()[1] && (int)(i1[1] + delta) <= ibbox.max()[1] &&
                         (int)(i0[2] - delta) >= ibbox.min()[2] && (int)(i1[2] + delta) <= ibbox.max()[2] &&
                         i0[0] >= delta && i0[1] >= delta && i0[2] >= delta;
            float maxValue = 0, minValue = float.PositiveInfinity;
            double sum = 0;
            long count = 0;
            nanovdb.ReadAccessor<float> accessor = dgrid.getAccessor();
            for (int nz = nz0; nz <= nz1; ++nz)
                for (int ny = ny0; ny <= ny1; ++ny)
                    for (int nx = nx0; nx <= nx1; ++nx)
                    {
                        float value = accessor.getValue(new nanovdb.Coord(nx, ny, nz));
                        maxValue = std.max(maxValue, value);
                        minValue = std.min(minValue, value);
                        sum += value;
                        ++count;
                    }
            largest = maxValue;
            smallest = whole && !float.IsInfinity(minValue) ? std.max(minValue, 0) : 0;
            mean = count > 0 ? Clamp((Float)(sum / count), smallest, maxValue) : 0;
            GC.KeepAlive(densityGrid);
        }

        // (not in pbrt-v4) "adaptivenanovdb": the majorants refined where the density varies, as GridMedium.RefineMajorants does
        // (the same rule of Benyoub and Dupuy; nothing is resampled). Down to `maxDepth` levels or the size of a voxel of the grid.
        public void RefineMajorants(Float variation, int maxDepth, int branching)
        {
            adaptiveVoxels = 0;
            adaptiveLevels = 0;
            int count = majorantGrid.voxels.Length;
            MajorantNode[] nodes = new MajorantNode[count];
            bool any = false;
            for (int z = 0; z < majorantGrid.res.z; ++z)
                for (int y = 0; y < majorantGrid.res.y; ++y)
                    for (int x = 0; x < majorantGrid.res.x; ++x)
                    {
                        int index = x + majorantGrid.res.x * (y + majorantGrid.res.y * z);
                        nodes[index] = RefineVoxel(majorantGrid.VoxelBounds(x, y, z), majorantGrid.voxels[index], majorantGrid.minima[index],
                                                   majorantGrid.averages[index], variation, maxDepth, branching, 1);
                        any |= nodes[index] != null;
                        if (nodes[index] == null)
                            ++adaptiveVoxels;
                    }
            majorantNodes = any ? nodes : null;
        }

        private MajorantNode RefineVoxel(Bounds3f unitBox, Float largest, Float smallest, Float mean, Float variation, int maxDepth, int branching, int depth)
        {
            // (the size of a voxel of the data, in the unit cube of the medium)
            nanovdb.CoordBBox ibbox = densityFloatGrid.indexBBox();
            Vector3f size = unitBox.Diagonal();
            bool aboveData = size.x * (ibbox.max()[0] - ibbox.min()[0] + 1) > 1 || size.y * (ibbox.max()[1] - ibbox.min()[1] + 1) > 1 ||
                             size.z * (ibbox.max()[2] - ibbox.min()[2] + 1) > 1;
            if (depth > maxDepth || !aboveData || !(largest > 0) || !(largest - smallest > variation * mean))
                return null;
            adaptiveLevels = std.max(adaptiveLevels, depth);
            MajorantNode node = new MajorantNode();
            node.sub = new MajorantGrid(new Bounds3f(bounds.Lerp(unitBox.pMin), bounds.Lerp(unitBox.pMax)), new Point3i(branching, branching, branching), new Allocator());
            int count = branching * branching * branching;
            node.sub.minima = new Float[count];
            node.sub.averages = new Float[count];
            MajorantNode[] children = new MajorantNode[count];
            for (int z = 0; z < branching; ++z)
                for (int y = 0; y < branching; ++y)
                    for (int x = 0; x < branching; ++x)
                    {
                        Bounds3f inVoxel = node.sub.VoxelBounds(x, y, z);
                        Bounds3f child = new Bounds3f(unitBox.Lerp(inVoxel.pMin), unitBox.Lerp(inVoxel.pMax));
                        int index = x + branching * (y + branching * z);
                        Float childLargest, childSmallest, childMean;
                        BoxStatistics(new Bounds3f(bounds.Lerp(child.pMin), bounds.Lerp(child.pMax)), out childLargest, out childSmallest, out childMean);
                        childLargest = std.min(childLargest, largest);
                        node.sub.Set(x, y, z, childLargest);
                        node.sub.minima[index] = std.min(childLargest, childSmallest);
                        node.sub.averages[index] = Clamp(childMean, node.sub.minima[index], childLargest);
                        children[index] = RefineVoxel(child, childLargest, node.sub.minima[index], node.sub.averages[index], variation, maxDepth, branching, depth + 1);
                        if (children[index] == null)
                            ++adaptiveVoxels;
                    }
            node.children = children;
            return node;
        }

        public bool HasHierarchy() { return majorantNodes != null; }
        public bool adaptiveWalk;
        public long adaptiveVoxels;
        public int adaptiveLevels;
        private MajorantNode[] majorantNodes;

        // NanoVDBMedium Private Methods
        private SampledSpectrum Le(Point3f p, SampledWavelengths lambda)
        {
            if (temperatureFloatGrid.IsNull)
                return new SampledSpectrum(0f);
            nanovdb.Vec3<float> pIndex = temperatureFloatGrid.worldToIndexF(new nanovdb.Vec3<float>((float)p.x, (float)p.y, (float)p.z));
            Float temp = new nanovdb.SampleFromVoxels<nanovdb.NanoTree<float>, float>(temperatureFloatGrid.tree()).Apply(pIndex);
            temp = (temp - temperatureOffset) * temperatureScale;
            if (temp <= 100f)
                return new SampledSpectrum(0f);
            return LeScale * new BlackbodySpectrum(temp).Sample(lambda);
        }

        public NanoVDBMedium(Transform renderFromMedium, Spectrum sigma_a, Spectrum sigma_s, Float sigmaScale, Float g,
                             nanovdb.GridHandle<NanoVDBBuffer> dg, nanovdb.GridHandle<NanoVDBBuffer> tg, Float LeScale,
                             Float temperatureOffset, Float temperatureScale, Allocator alloc, int majorantResolution = 64)
        {
            this.renderFromMedium = renderFromMedium;
            sigma_a_spec = new DenselySampledSpectrum(sigma_a, alloc);
            sigma_s_spec = new DenselySampledSpectrum(sigma_s, alloc);
            phase = new HGPhaseFunction(g, HGPhaseFunction.creationRayleigh);
            majorantGrid = new MajorantGrid(new Bounds3f(), new Point3i(majorantResolution, majorantResolution, majorantResolution), alloc);
            densityGrid = dg;
            temperatureGrid = tg;
            this.LeScale = LeScale;
            this.temperatureOffset = temperatureOffset;
            this.temperatureScale = temperatureScale;
            densityFloatGrid = densityGrid.grid<float>();

            sigma_a_spec.Scale(sigmaScale);
            sigma_s_spec.Scale(sigmaScale);

            nanovdb.BBox<double> bbox = densityFloatGrid.worldBBox();
            bounds = new Bounds3f(new Point3f((Float)bbox.min()[0], (Float)bbox.min()[1], (Float)bbox.min()[2]),
                                  new Point3f((Float)bbox.max()[0], (Float)bbox.max()[1], (Float)bbox.max()[2]));

            if (temperatureGrid)
            {
                temperatureFloatGrid = temperatureGrid.grid<float>();
                float minTemperature, maxTemperature;
                temperatureFloatGrid.tree().extrema(out minTemperature, out maxTemperature);
                largestTemperature = maxTemperature;
                LOG_VERBOSE("Max temperature: %f", maxTemperature);

                nanovdb.BBox<double> tbbox = temperatureFloatGrid.worldBBox();
                bounds = Union(bounds, new Bounds3f(new Point3f((Float)tbbox.min()[0], (Float)tbbox.min()[1], (Float)tbbox.min()[2]),
                                                    new Point3f((Float)tbbox.max()[0], (Float)tbbox.max()[1], (Float)tbbox.max()[2])));
            }

            majorantGrid.bounds = bounds;

            // Initialize majorantGrid
            LOG_VERBOSE("Starting nanovdb grid GetMaxDensityGrid()");

            int gridSize = majorantGrid.res.x * majorantGrid.res.y * majorantGrid.res.z;
            majorantGrid.minima = new Float[gridSize];
            majorantGrid.averages = new Float[gridSize];
            nanovdb.NanoGrid<float> dgrid = densityFloatGrid;
            MajorantGrid mg = majorantGrid;
            Bounds3f bnds = bounds;
            ParallelFor(0, gridSize, (long index) =>
            {
                // Indices into majorantGrid
                int x = (int)(index % mg.res.x);
                int y = (int)((index / mg.res.x) % mg.res.y);
                int z = (int)(index / (mg.res.x * mg.res.y));
                CHECK_EQ((int)index, x + mg.res.x * (y + mg.res.y * z));

                // World (aka medium) space bounds of this max grid cell
                Bounds3f wb = new Bounds3f(bnds.Lerp(new Point3f((Float)x / mg.res.x, (Float)y / mg.res.y, (Float)z / mg.res.z)),
                                           bnds.Lerp(new Point3f((Float)(x + 1) / mg.res.x, (Float)(y + 1) / mg.res.y,
                                                                 (Float)(z + 1) / mg.res.z)));

                // Compute corresponding NanoVDB index-space bounds in floating-point.
                nanovdb.Vec3<double> i0 = dgrid.worldToIndexF(new nanovdb.Vec3<double>(wb.pMin.x, wb.pMin.y, wb.pMin.z));
                nanovdb.Vec3<double> i1 = dgrid.worldToIndexF(new nanovdb.Vec3<double>(wb.pMax.x, wb.pMax.y, wb.pMax.z));

                // Now find integer index-space bounds, accounting for both
                // filtering and the overall index bounding box.
                nanovdb.CoordBBox ibbox = dgrid.indexBBox();
                Float delta = 1f;  // Filter slop
                int nx0 = std.max((int)(i0[0] - delta), ibbox.min()[0]);
                int nx1 = std.min((int)(i1[0] + delta), ibbox.max()[0]);
                int ny0 = std.max((int)(i0[1] - delta), ibbox.min()[1]);
                int ny1 = std.min((int)(i1[1] + delta), ibbox.max()[1]);
                int nz0 = std.max((int)(i0[2] - delta), ibbox.min()[2]);
                int nz1 = std.min((int)(i1[2] + delta), ibbox.max()[2]);

                // (see the FIXME in pbrt's media.cpp about overly conservative majorants)
                float maxValue = 0;
                // (not in pbrt-v4) The smallest value too, for decomposition tracking: zero where the box reaches beyond the grid
                bool whole = (int)(i0[0] - delta) >= ibbox.min()[0] && (int)(i1[0] + delta) <= ibbox.max()[0] &&
                             (int)(i0[1] - delta) >= ibbox.min()[1] && (int)(i1[1] + delta) <= ibbox.max()[1] &&
                             (int)(i0[2] - delta) >= ibbox.min()[2] && (int)(i1[2] + delta) <= ibbox.max()[2] &&
                             i0[0] >= delta && i0[1] >= delta && i0[2] >= delta;
                float minValue = float.PositiveInfinity;
                double sumValue = 0;
                long countValue = 0;
                nanovdb.ReadAccessor<float> accessor = dgrid.getAccessor();
                // Apparently nanovdb integer bounding boxes are inclusive on
                // the upper end...
                for (int nz = nz0; nz <= nz1; ++nz)
                    for (int ny = ny0; ny <= ny1; ++ny)
                        for (int nx = nx0; nx <= nx1; ++nx)
                        {
                            float value = accessor.getValue(new nanovdb.Coord(nx, ny, nz));
                            maxValue = std.max(maxValue, value);
                            minValue = std.min(minValue, value);
                            sumValue += value;
                            ++countValue;
                        }

                // Only write into maxGrid once when we're done to minimize
                // cache thrashing..
                mg.Set(x, y, z, maxValue);
                mg.minima[index] = whole && !float.IsInfinity(minValue) ? std.max(minValue, 0) : 0;
                mg.averages[index] = countValue > 0 ? Clamp((Float)(sumValue / countValue), mg.minima[index], maxValue) : 0;
            });

            LOG_VERBOSE("Finished nanovdb grid GetMaxDensityGrid()");
            densities = (Float[])majorantGrid.voxels.Clone();
            GC.KeepAlive(densityGrid);  // (grids are raw memory owned by the handles' buffers)
        }

        // (not in pbrt-v4) The density is the only thing that varies when nothing is emitted
        public override bool ControlProperties(SampledWavelengths lambda, out MediumProperties unit)
        {
            unit = new MediumProperties { sigma_a = sigma_a_spec.Sample(lambda), sigma_s = sigma_s_spec.Sample(lambda), phase = phase, Le = new SampledSpectrum(0f) };
            return !IsEmissive();
        }

        public override string ToString()
        {
            return StringPrintf("[ NanoVDBMedium bounds: %s LeScale: %f " +
                                "temperatureOffset: %f temperatureScale: %f (grids elided) ]",
                                bounds, LeScale, temperatureOffset, temperatureScale);
        }

        public static NanoVDBMedium Create(ParameterDictionary parameters, Transform renderFromMedium, FileLoc loc,
                                           Allocator alloc)
        {
            string filename = ResolveFilename(parameters.GetOneString("filename", ""));
            if (filename.Length == 0)
                ErrorExit(loc, "Must supply \"filename\" to \"nanovdb\" medium.");

            string gridname = parameters.GetOneString("gridname", "density");
            nanovdb.GridHandle<NanoVDBBuffer> densityGrid = readGrid(filename, gridname, loc, alloc);
            if (!densityGrid)
                ErrorExit(loc, StringPrintf("%s: didn't find \"density\" grid.", filename));
            if (densityGrid.grid<float>().IsNull)  // (the C++ dereferences a null grid here)
                ErrorExit(loc, StringPrintf("%s: \"%s\" isn't a float grid.", filename, gridname));

            string temperaturename = parameters.GetOneString("temperaturename", "temperature");
            nanovdb.GridHandle<NanoVDBBuffer> temperatureGrid = readGrid(filename, temperaturename, loc, alloc);
            if (temperatureGrid && temperatureGrid.grid<float>().IsNull)
                ErrorExit(loc, StringPrintf("%s: \"%s\" isn't a float grid.", filename, temperaturename));

            Float LeScale = parameters.GetOneFloat("Lescale", 1f);
            Float temperatureOffset = parameters.GetOneFloat("temperatureoffset", parameters.GetOneFloat("temperaturecutoff", 0f));
            Float temperatureScale = parameters.GetOneFloat("temperaturescale", 1f);

            Float g = parameters.GetOneFloat("g", 0f);
            Spectrum sigma_a = parameters.GetOneSpectrum("sigma_a", null, SpectrumType.Unbounded, alloc);
            if (sigma_a == null)
                sigma_a = new ConstantSpectrum(1f);
            Spectrum sigma_s = parameters.GetOneSpectrum("sigma_s", null, SpectrumType.Unbounded, alloc);
            if (sigma_s == null)
                sigma_s = new ConstantSpectrum(1f);
            Float sigmaScale = parameters.GetOneFloat("scale", 1f);

            // (not in pbrt-v4) "integer majorantres": the voxels of the grid of majorants on each side (pbrt-v4: 64)
            int majorantResolution = parameters.GetOneInt("majorantres", 64);
            if (majorantResolution < 1 || majorantResolution > 512)
                ErrorExit(loc, "\"majorantres\" must be 1 to 512.");
            return new NanoVDBMedium(renderFromMedium, sigma_a, sigma_s, sigmaScale, g, densityGrid, temperatureGrid, LeScale,
                                     temperatureOffset, temperatureScale, alloc, majorantResolution);
        }

        // NanoVDBMedium Private Members
        // (not in pbrt-v4) What a volume aggregate asks (Medium.AggregateRegion, Medium.AggregateExtinction)
        public override bool AggregateRegion(out Bounds3f mediumBounds, out Transform renderFromMedium, out MajorantGrid grid)
        {
            mediumBounds = bounds;
            renderFromMedium = this.renderFromMedium;
            grid = majorantGrid;
            return true;
        }

        public override SampledSpectrum AggregateExtinction(SampledWavelengths lambda)
        {
            return sigma_a_spec.Sample(lambda) + sigma_s_spec.Sample(lambda);
        }

        private Bounds3f bounds;
        private Transform renderFromMedium;
        private DenselySampledSpectrum sigma_a_spec, sigma_s_spec;
        private HGPhaseFunction phase;
        private MajorantGrid majorantGrid;
        private nanovdb.GridHandle<NanoVDBBuffer> densityGrid;
        private nanovdb.GridHandle<NanoVDBBuffer> temperatureGrid;
        private nanovdb.NanoGrid<float> densityFloatGrid;
        private nanovdb.NanoGrid<float> temperatureFloatGrid;
        private Float LeScale, temperatureOffset, temperatureScale;
        private Float largestTemperature;

        // (not in pbrt-v4) A bound of sigma_a Le over a box of the unit cube of the medium, over the wavelengths: the largest
        // density of the cells of the majorant grid that the box touches, where any temperature of the grid emits (the
        // temperatures are not bounded cell by cell)
        public override Float EmissionBoundUnit(Bounds3f unitBox)
        {
            if (!IsEmissive() || !((largestTemperature - temperatureOffset) * temperatureScale > 100f))
            {
                return 0;
            }
            MajorantGrid mg = majorantGrid;
            int x0 = std.min(std.max((int)(unitBox.pMin.x * mg.res.x), 0), mg.res.x - 1), x1 = std.min(std.max((int)(unitBox.pMax.x * mg.res.x), 0), mg.res.x - 1);
            int y0 = std.min(std.max((int)(unitBox.pMin.y * mg.res.y), 0), mg.res.y - 1), y1 = std.min(std.max((int)(unitBox.pMax.y * mg.res.y), 0), mg.res.y - 1);
            int z0 = std.min(std.max((int)(unitBox.pMin.z * mg.res.z), 0), mg.res.z - 1), z1 = std.min(std.max((int)(unitBox.pMax.z * mg.res.z), 0), mg.res.z - 1);
            Float density = 0;
            for (int z = z0; z <= z1; ++z)
            {
                for (int y = y0; y <= y1; ++y)
                {
                    for (int x = x0; x <= x1; ++x)
                    {
                        density = std.max(density, densities != null ? densities[x + mg.res.x * (y + mg.res.y * z)] : mg.Lookup(x, y, z));
                    }
                }
            }
            return density * sigma_a_spec.MaxValue() * LeScale;
        }

        // (the largest densities of the cells, kept apart from the majorants that "emissionmajorant" may raise)
        private Float[] densities;
    }

    // Medium Method Definitions
    public abstract unsafe partial class Medium
    {
        // (not in pbrt-v4) How collisions are sampled and shadow-ray transmittance is estimated in this medium
        public VolumeIntegrator volumeIntegrator = VolumeIntegrator.Default;
        // (not in pbrt-v4) "string kernel": the kernel of a non-exponential medium (kernelmedium.cs); null for the classical medium
        public TransportKernel kernel;
        // (not in pbrt-v4) "string freeflight": the free flight of a non-exponential medium that is designed directly (freepathkernel.cs); null for the classical medium
        public FreePathKernel freePath;
        public BlendedTransmittance blend;
        // (not in pbrt-v4) The light layer of what the medium emits: 0 is the layer "default" (lightlayers.cs)
        public int layer;

        // (Kulla, "Volume Rendering Techniques at Imageworks", holdouts) The share of the extinction of the medium that is held out,
        // so that sigma_h = holdout * sigma_t ("float holdout", default 0). It is in the units of the extinction so that
        // overlapping volumes add up correctly when only one of them is held out. What it does is the alpha of the film (see
        // VolumeHoldout): the image itself is not changed.
        public Float holdout;

        public virtual bool HasHoldout() { return holdout > 0; }

        // The holdout coefficient sigma_h at a point, in the units of sigma_t
        public virtual SampledSpectrum HoldoutCoefficient(Point3f p, Vector3f w, SampledWavelengths lambda, Float time)
        {
            if (!(holdout > 0))
                return new SampledSpectrum(0f);
            MediumProperties properties = SamplePoint(p, w, lambda, time);
            return holdout * (properties.sigma_a + properties.sigma_s);
        }

        // (not in pbrt-v4) An extinction that holds everywhere in the medium (a lower bound), for residual ratio tracking
        // (not in pbrt-v4) For decomposition tracking (Kutz et al. 2017): whether the medium is one set of coefficients and one
        // phase function scaled by a density that alone varies, and then those coefficients for the density 1. A collision of
        // the control component is made from them without a lookup.
        public virtual bool ControlProperties(SampledWavelengths lambda, out MediumProperties unit)
        {
            unit = default;
            return false;
        }

        public virtual SampledSpectrum ControlExtinction(SampledWavelengths lambda)
        {
            return new SampledSpectrum(0f);
        }

        // (not in pbrt-v4) For the "closedform" transmittance estimator: the transmittance of the segment of the ray up to tMax (in
        // units of the length of ray.d) from an integral that the medium has in closed form, exact or unbiased. False for a medium
        // that has none, and for a segment it cannot do; the segment is then ratio tracked.
        public virtual bool ClosedFormTransmittance(Ray ray, Float tMax, ref RNG rng, SampledWavelengths lambda, out SampledSpectrum T)
        {
            T = new SampledSpectrum(1f);
            return false;
        }

        // (not in pbrt-v4) The emission of the medium as a light (media_emission_light.cs). The region that may emit, a box in
        // the space of the medium; false for a medium that has no extent of its own.
        public virtual bool EmissionRegion(out Bounds3f mediumBounds, out Transform renderFromMedium)
        {
            MajorantGrid grid;
            return AggregateRegion(out mediumBounds, out renderFromMedium, out grid);
        }

        // A bound of sigma_a Le over a box of the unit cube of that region, over the wavelengths. It is the density of the
        // light: it has to be positive wherever the medium emits.
        public virtual Float EmissionBoundUnit(Bounds3f unitBox)
        {
            return 0;
        }

        // What the power of the light of the emission is estimated from (VolumeEmissionLight.Phi): sigma_a Le, or for a
        // spectrum of lines, which a few fixed wavelengths never find, a smooth spectrum of the same luminance
        public virtual SampledSpectrum EmissionForPower(Point3f p, SampledWavelengths lambda, Float time)
        {
            MediumProperties mp = SamplePoint(p, lambda, time);
            return mp.sigma_a * mp.Le;
        }

        // The majorant that the tracking of a ray uses at the point: that of the first segment of a ray that starts there
        public virtual SampledSpectrum MajorantAt(Point3f p, SampledWavelengths lambda, Float time)
        {
            RayMajorantIterator iter = SampleRay(new Ray(p, new Vector3f(0, 0, 1), time), Infinity, lambda, new ScratchBuffer());
            pstd.optional<RayMajorantSegment> seg = iter.Next();
            return seg ? seg.value().sigma_maj : new SampledSpectrum(0f);
        }

        // The light of the emission, where the medium asks for one ("bool emission_nee"); null otherwise
        public VolumeEmissionLight emissionLight;

        public VolumeEmissionLight EmissionLight() { return emissionLight; }

        // Next event estimation of the emission: the light that samples it, added to the lights of the scene by the integrators
        public void EnableEmissionSampling(int res, bool fnee)
        {
            lock (emissionLights)
            {
                if (emissionLight == null)
                {
                    emissionLight = CreateEmissionLight(EmissionResolution(res));
                    emissionLight.SetFnee(fnee);
                    emissionLights.Add(emissionLight);
                }
            }
        }

        // (not in pbrt-v4) The light that samples the emission of the medium, and the resolution of its grid: a medium that has a better way
        // to sample itself than the grid (the SDF emitter) says so
        protected virtual VolumeEmissionLight CreateEmissionLight(int res)
        {
            return new VolumeEmissionLight(this, res);
        }

        protected virtual int EmissionResolution(int requested)
        {
            return requested;
        }

        // The lights plus the emission lights of the media that ask for them
        public static List<Light> AddEmissionLights(List<Light> lights)
        {
            List<Light> all = new List<Light>(lights);
            lock (emissionLights)
            {
                foreach (VolumeEmissionLight light in emissionLights)
                {
                    if (light.HasEmission() && !all.Contains(light))
                    {
                        all.Add(light);
                    }
                }
            }
            return all;
        }

        // The emission lights alone
        public static List<VolumeEmissionLight> EmissionLights()
        {
            List<VolumeEmissionLight> all = new List<VolumeEmissionLight>();
            lock (emissionLights)
            {
                foreach (VolumeEmissionLight light in emissionLights)
                {
                    if (light.HasEmission())
                    {
                        all.Add(light);
                    }
                }
            }
            return all;
        }

        // Whether a medium of the scene emits and is not sampled as a light: what it emits is found only by a ray that
        // passes through it (a volume that lights points of its own then follows a direction from each for it)
        public static bool AnyUnsampledEmission() { return unsampledEmission; }

        // Whether any medium of the scene emits, sampled as a light or not (a scene with no light but glowing media is not black)
        public static bool AnyEmission() { return unsampledEmission || emissionLights.Count > 0; }

        private static bool unsampledEmission;

        private static readonly List<VolumeEmissionLight> emissionLights = new List<VolumeEmissionLight>();

        // The emission-aware majorant ("float emissionmajorant", MajorantGrid.RaiseForEmission)
        public void RaiseMajorantForEmission(Float amount, FileLoc loc)
        {
            Bounds3f mediumBounds;
            Transform renderFromMedium;
            MajorantGrid grid;
            if (!AggregateRegion(out mediumBounds, out renderFromMedium, out grid) || grid == null)
            {
                ErrorExit(loc, "\"emissionmajorant\" needs a medium with a grid of majorants.");
            }
            Float[] emission = new Float[grid.voxels.Length];
            for (int z = 0; z < grid.res.z; ++z)
            {
                for (int y = 0; y < grid.res.y; ++y)
                {
                    for (int x = 0; x < grid.res.x; ++x)
                    {
                        emission[x + grid.res.x * (y + grid.res.y * z)] = std.max<Float>(0, EmissionBoundUnit(grid.VoxelBounds(x, y, z)));
                    }
                }
            }
            grid.RaiseForEmission(emission, amount);
        }

        // (not in pbrt-v4) What a volume aggregate asks of a volume (Fong et al., "Production Volume Rendering", section 6.9,
        // listing 25: extinction() at a point is SamplePoint(), extinctionMinMax() over a region is these two). The region
        // that the medium fills, a box in its own space, with the grid of the largest densities over it (null: the density
        // is at most 1 everywhere in the box); false for a medium that has no extent of its own. The extinction at a point of
        // a cell is at most the value of the grid there times AggregateExtinction().
        public virtual bool AggregateRegion(out Bounds3f mediumBounds, out Transform renderFromMedium, out MajorantGrid grid)
        {
            mediumBounds = default;
            renderFromMedium = default;
            grid = null;
            return false;
        }

        public virtual SampledSpectrum AggregateExtinction(SampledWavelengths lambda)
        {
            return new SampledSpectrum(0f);
        }

        // (not in pbrt-v4) "bool emission_nee", "bool emission_fnee", "integer emission_nee_res": the emission is sampled as a
        // light; "float emissionmajorant": the emission-aware majorant
        public void CreateEmissionSampling(ParameterDictionary parameters, FileLoc loc)
        {
            Float emissionMajorant = parameters.GetOneFloat("emissionmajorant", 0f);
            if (emissionMajorant < 0)
            {
                ErrorExit(loc, "\"emissionmajorant\" must not be negative.");
            }
            if (emissionMajorant > 0)
            {
                if ((this is TextureMedium texture && texture.HasHierarchy()) || (this is GridMedium adaptive && adaptive.HasHierarchy()) || (this is RGBGridMedium rgbHierarchy && rgbHierarchy.HasHierarchy()) || (this is NanoVDBMedium nanoHierarchy && nanoHierarchy.HasHierarchy()))
                {
                    ErrorExit(loc, "\"emissionmajorant\" is for one grid of majorants: not with \"hierarchydepth\".");
                }
                RaiseMajorantForEmission(emissionMajorant, loc);
            }
            if (this is TextureMedium)
            {
                // (the medium reads its own parameters of the light)
                return;
            }
            bool emissionNee = parameters.GetOneBool("emission_nee", false);
            bool emissionFnee = parameters.GetOneBool("emission_fnee", false);
            int emissionNeeRes = parameters.GetOneInt("emission_nee_res", 16);
            if (emissionFnee && !emissionNee)
            {
                ErrorExit(loc, "\"emission_fnee\" needs \"emission_nee\" (it chooses how the emission is sampled).");
            }
            if (!emissionNee)
            {
                return;
            }
            Bounds3f mediumBounds;
            Transform renderFromMedium;
            if (!IsEmissive() || !EmissionRegion(out mediumBounds, out renderFromMedium))
            {
                ErrorExit(loc, "\"emission_nee\" needs a medium that emits and has an extent of its own.");
            }
            EnableEmissionSampling(emissionNeeRes, emissionFnee);
        }

        public static Medium Create(string name, ParameterDictionary parameters, Transform renderFromMedium, FileLoc loc,
                                    Allocator alloc, AnimatedTransform renderFromMediumAnimated = null)
        {
            Medium m = null;
            // (not in pbrt-v4) The fraction of Rayleigh scattering of the phase function
            HGPhaseFunction.creationRayleigh = parameters.GetOneFloat("rayleigh", 0);
            if (name == "homogeneous")
                m = HomogeneousMedium.Create(parameters, renderFromMedium, loc, alloc);
            else if (name == "correlated")
            {
                // (not in pbrt-v4) Spatially-correlated scatterers (Jarabo et al. 2018, correlatedmedium.cs)
                m = HomogeneousMedium.CreateCorrelated(parameters, renderFromMedium, loc, alloc);
            }
            else if (name == "uniformgrid")
            {
                m = GridMedium.Create(parameters, renderFromMedium, loc, alloc);
            }
            else if (name == "adaptivegrid")
            {
                // (not in pbrt-v4) The grid medium with adaptive majorants (GridMedium.RefineMajorants)
                GridMedium grid = GridMedium.Create(parameters, renderFromMedium, loc, alloc);
                Float variation = parameters.GetOneFloat("variation", 0.5f);
                int maxDepth = parameters.GetOneInt("maxdepth", 3);
                int branching = parameters.GetOneInt("branching", 2);
                if (!(variation >= 0) || maxDepth < 0 || maxDepth > 5 || branching < 2 || branching > 8)
                    ErrorExit(loc, "\"adaptivegrid\": \"variation\" must not be negative, \"maxdepth\" is 0 to 5 and \"branching\" 2 to 8.");
                grid.RefineMajorants(variation, maxDepth, branching);
                grid.adaptiveWalk = parameters.GetOneBool("adaptivewalk", false);
                m = grid;
            }
            else if (name == "rgbgrid")
            {
                m = RGBGridMedium.Create(parameters, renderFromMedium, loc, alloc);
            }
            else if (name == "adaptivergbgrid")
            {
                // (not in pbrt-v4) The RGB grid with adaptive majorants (RGBGridMedium.RefineMajorants)
                RGBGridMedium grid = RGBGridMedium.Create(parameters, renderFromMedium, loc, alloc);
                Float variation = parameters.GetOneFloat("variation", 0.25f);
                int maxDepth = parameters.GetOneInt("maxdepth", 3);
                int branching = parameters.GetOneInt("branching", 2);
                if (!(variation >= 0) || maxDepth < 0 || maxDepth > 5 || branching < 2 || branching > 8)
                    ErrorExit(loc, "\"adaptivergbgrid\": \"variation\" must not be negative, \"maxdepth\" is 0 to 5 and \"branching\" 2 to 8.");
                grid.RefineMajorants(variation, maxDepth, branching);
                grid.adaptiveWalk = parameters.GetOneBool("adaptivewalk", false);
                m = grid;
            }
            else if (name == "temporalgrid")
            {
                // (not in pbrt-v4) A grid whose voxels are functions of time: volumetric motion blur (temporalgrid.cs)
                m = TemporalGridMedium.Create(parameters, renderFromMedium, loc, alloc);
            }
            else if (name == "cloud")
            {
                m = CloudMedium.Create(parameters, renderFromMedium, loc, alloc);
            }
            else if (name == "cosinenoise")
            {
                m = CosineNoiseMedium.Create(parameters, renderFromMedium, loc, alloc);
            }
            else if (name == "kernelnoise")
            {
                m = KernelNoiseMedium.Create(parameters, renderFromMedium, loc, alloc);
            }
            else if (name == "glowdischarge")
            {
                // (not in pbrt-v4) The light of a gas in a discharge tube (glowdischarge.cs)
                m = GlowDischargeMedium.Create(parameters, renderFromMedium, loc, alloc);
            }
            else if (name == "flame")
            {
                // (not in pbrt-v4) A flame of glowing soot and a reaction zone (flame.cs)
                m = FlameMedium.Create(parameters, renderFromMedium, loc, alloc);
            }
            else if (name == "airglow")
            {
                // (not in pbrt-v4) The light of the night sky from the upper atmosphere (airglow.cs)
                m = AirglowMedium.Create(parameters, renderFromMedium, loc, alloc);
            }
            else if (name == "aurora")
            {
                // (not in pbrt-v4) The emission of an aurora (aurora.cs)
                m = AuroraMedium.Create(parameters, renderFromMedium, loc, alloc);
            }
            else if (name == "atmosphere")
            {
                m = AtmosphereMedium.Create(parameters, loc, alloc);
            }
            else if (name == "nanovdb")
            {
                m = NanoVDBMedium.Create(parameters, renderFromMedium, loc, alloc);
            }
            else if (name == "adaptivenanovdb")
            {
                // (not in pbrt-v4) The NanoVDB medium with adaptive majorants (NanoVDBMedium.RefineMajorants)
                NanoVDBMedium grid = NanoVDBMedium.Create(parameters, renderFromMedium, loc, alloc);
                Float variation = parameters.GetOneFloat("variation", 0.5f);
                int maxDepth = parameters.GetOneInt("maxdepth", 3);
                int branching = parameters.GetOneInt("branching", 2);
                if (!(variation >= 0) || maxDepth < 0 || maxDepth > 5 || branching < 2 || branching > 8)
                    ErrorExit(loc, "\"adaptivenanovdb\": \"variation\" must not be negative, \"maxdepth\" is 0 to 5 and \"branching\" 2 to 8.");
                grid.RefineMajorants(variation, maxDepth, branching);
                grid.adaptiveWalk = parameters.GetOneBool("adaptivewalk", false);
                m = grid;
            }
            else if (name == "texture")
            {
                m = TextureMedium.Create(parameters, renderFromMedium, loc, alloc, renderFromMediumAnimated);
            }
            else if (name == "osl")
            {
                m = OSLMedium.Create(parameters, renderFromMedium, loc, alloc, renderFromMediumAnimated);
            }
            else if (name == "spheremacrofacet")
            {
                // (not in pbrt-v4) Gaussian process surfaces as media (Huang et al. 2026, macrofacetmedium.cs)
                m = SphereMacrofacetMedium.Create(parameters, renderFromMedium, loc, alloc);
            }
            else if (name == "gaussians")
            {
                // (not in pbrt-v4) Unified Gaussian primitives (Zhou, Wu, Yan 2026, ugpmedium.cs)
                m = GaussianMedium.Create(parameters, renderFromMedium, loc, alloc);
            }
            else if (name == "sdfemitter")
            {
                // (not in pbrt-v4) A volume that emits inside of a signed distance field (Huang et al. 2026, sdfemitter.cs)
                m = SdfEmitterMedium.Create(parameters, renderFromMedium, loc, alloc);
            }
            else if (name == "sdfmacrofacet")
            {
                m = SdfMacrofacetMedium.Create(parameters, renderFromMedium, loc, alloc);
            }
            else if (name == "knobmacrofacet")
            {
                m = KnobMacrofacetMedium.Create(parameters, renderFromMedium, loc, alloc);
            }
            else if (name == "macrofacetvdb")
            {
                m = MacrofacetVDBMedium.Create(parameters, renderFromMedium, loc, alloc);
            }
            else
                ErrorExit(loc, $"{name}: medium unknown.");

            HGPhaseFunction.creationRayleigh = 0;
            if (m == null)
                ErrorExit(loc, $"{name}: unable to create medium.");
            if (m is MacrofacetMedium macrofacet)
            {
                // (not in pbrt-v4) polarisation only: the facets as mirrors of a conductor (macrofacetmedium.cs)
                macrofacet.SetFlakeK(parameters.GetOneSpectrum("flakek", null, SpectrumType.Unbounded, alloc), alloc);
            }
            // (not in pbrt-v4) The volume integrator of the medium: "string tracker", "string transmittance"
            // (the cosine and the kernel noise media have their transmittance in closed form, and take it unless told otherwise)
            m.kernel = TransportKernel.Create(parameters, loc, m);
            m.freePath = FreePathKernel.Create(parameters, loc);
            m.blend = BlendedTransmittance.Create(parameters, renderFromMedium, loc, m);
            if (m.blend != null && (m.freePath != null || m.kernel != null))
            {
                ErrorExit(loc, "\"transmittancemodel\" \"blend\" cannot be given with \"kernel\" or \"freeflight\": a medium has one non-exponential transport.");
            }
            // (a procedural texture that tracks progressively by default takes the estimator that was best with it, "residuallocal")
            string defaultEstimator = name == "cosinenoise" || name == "kernelnoise" ? "closedform" : (m is TextureMedium defaulted && defaulted.IsProgressive() ? "residuallocal" : "ratio");
            m.volumeIntegrator = VolumeIntegrator.Create(parameters, loc, defaultEstimator);
            if (m is TextureMedium progressiveMedium && progressiveMedium.IsProgressive())
            {
                // The majorants of the medium are learned, and its null coefficient is signed where the density is above them: only the trackers and
                // estimators that work with a signed null coefficient (the ratio steps) give the unbiased result
                string trackerName = m.volumeIntegrator.tracker.Name();
                string estimatorName = m.volumeIntegrator.transmittance.Name();
                // (a medium that learns its control, "learncontrol", also takes decomposition tracking and residual ratio tracking: their residual is signed)
                bool control = progressiveMedium.LearnsControl();
                if (trackerName != "majorant" && !(control && trackerName == "decomposition"))
                {
                    ErrorExit(loc, $"{name}: \"progressive\" works with \"tracker\" \"majorant\" only, or \"decomposition\" with \"learncontrol\" (the \"{trackerName}\" tracker takes a fixed majorant or a control).");
                }
                // (every estimator whose weights are linear in the null coefficient, or that does not use it, gives the mean of the quadrature with a signed one: ratio, tracklength
                // (the ratio step where it is negative), residual, the power series, the next flight with the ratio walk, unidirectional, bidirectional, ray marching, the closed
                // forms; the delta next flight and residual tracking clamp it, and are off the quadrature by several per cent: TextureMedium_ProgressiveEstimatorAuditFirstPass)
                if (estimatorName == "nextflight" || estimatorName == "residualtracking")
                {
                    ErrorExit(loc, $"{name}: \"progressive\" does not work with \"transmittance\" \"{estimatorName}\" (it clamps the null coefficient, which is negative where the density is above the majorant).");
                }
            }
            // (not in pbrt-v4) "string microflakes": the medium filled with SGGX microflakes (sggxmedium.cs)
            m = SGGXMedium.Wrap(m, parameters, renderFromMedium, loc, alloc);
            // (Kulla 2017) A volume primitive defined by a mesh: the medium is inside of it only
            m = MeshMaskedMedium.Wrap(m, parameters, renderFromMedium, loc);
            // (not in pbrt-v4) The light layer of what the medium emits
            // (a medium that does not emit is no light of its layer: the default layer would be one that has lights, and be black)
            m.layer = m.IsEmissive() ? LightLayers.Scene.Use(parameters.GetOneString("layer", "default")) : 0;
            m.holdout = parameters.GetOneFloat("holdout", 0);
            if (!(m.holdout >= 0 && m.holdout <= 1))
                ErrorExit(loc, "\"holdout\" is a share of the extinction, from 0 to 1.");
            m.CreateEmissionSampling(parameters, loc);
            if (m.IsEmissive() && m.EmissionLight() == null)
            {
                unsampledEmission = true;
            }

            parameters.ReportUnused();
            return m;
        }
    }

}  // namespace pbrt
