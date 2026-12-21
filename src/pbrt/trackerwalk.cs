// (not in pbrt-v4) The walk of a tracker with the step as a struct and not a delegate. The step is a struct that implements IMajorantStep, and the
// walk is compiled for each step type, so that the step is called directly (and can be inlined) and the state of the walk lives in the
// struct that the caller owns: no closure is made for a walk, and no call goes through a delegate. The random numbers are drawn in the order that
// the delegate walks draw them: the step is given the generator of the walk, so a shadow ray reads the same sequence as before.

using System;

namespace pbrt
{
    using static pbrt;

    public interface IMajorantStep
    {
        // A collision of the walk: false stops it
        bool Step(Point3f p, MediumProperties mp, SampledSpectrum sigma_maj, SampledSpectrum T_maj, ref RNG rng);
    }

    public static unsafe class StructWalk
    {
        // The walk of a tracker: the plain majorant tracker (the default) is walked without a delegate, every other tracker through one
        public static SampledSpectrum Run<TStep>(VolumeTracker tracker, Ray ray, Medium medium, Float tMax, Float u, ref RNG rng,
                                                 SampledWavelengths lambda, ref TStep step) where TStep : struct, IMajorantStep
        {
            if (tracker is MajorantTracker)
            {
                return SampleT_maj<TStep>(ray, medium, tMax, u, ref rng, lambda, ref step);
            }
            TStep local = step;
            RNG shared = rng;
            SampledSpectrum T = tracker.SampleT_maj(ray, medium, tMax, u, ref shared, lambda,
                (Point3f p, MediumProperties mp, SampledSpectrum sigma_maj, SampledSpectrum T_maj) => local.Step(p, mp, sigma_maj, T_maj, ref shared));
            rng = shared;
            step = local;
            return T;
        }

        public static SampledSpectrum RunEscalated<TStep>(Ray ray, Medium medium, Float tMax, Float u, ref RNG rng, SampledWavelengths lambda,
                                                          Float bump, ref TStep step) where TStep : struct, IMajorantStep
        {
            tMax *= Length(ray.d);
            ray.d = Normalize(ray.d);
            RayMajorantIterator iter = medium.SampleRay(ray, tMax, lambda, new ScratchBuffer());
            SampledSpectrum T_maj = new SampledSpectrum(1f);
            Float scale = 1;
            while (true)
            {
                pstd.optional<RayMajorantSegment> seg = iter.Next();
                if (!seg)
                {
                    return T_maj;
                }
                RayMajorantSegment sg = seg.value();
                if (sg.sigma_maj[0] == 0)
                {
                    Float dt = sg.tMax - sg.tMin;
                    if (IsInf(dt))
                    {
                        dt = Float.MaxValue;
                    }
                    T_maj *= FastExp(-dt * sg.sigma_maj);
                    continue;
                }
                Float tMin = sg.tMin;
                while (true)
                {
                    SampledSpectrum sigma_maj = scale * sg.sigma_maj;
                    Float t = tMin + SampleExponential(u, sigma_maj[0]);
                    u = rng.Uniform<Float>();
                    if (t < sg.tMax)
                    {
                        T_maj *= FastExp(-(t - tMin) * sigma_maj);
                        Point3f p = ray.Apply(t);
                        MediumProperties mp = medium.SamplePoint(p, ray.d, lambda, ray.time);
                        if (!step.Step(p, mp, sigma_maj, T_maj, ref rng))
                        {
                            return new SampledSpectrum(1f);
                        }
                        T_maj = new SampledSpectrum(1f);
                        tMin = t;
                        Float ratio = (mp.sigma_a[0] + mp.sigma_s[0]) / sigma_maj[0];
                        if (ratio > 1)
                        {
                            scale *= bump * ratio;
                        }
                    }
                    else
                    {
                        Float dt = sg.tMax - tMin;
                        if (IsInf(dt))
                        {
                            dt = Float.MaxValue;
                        }
                        T_maj *= FastExp(-dt * sigma_maj);
                        break;
                    }
                }
            }
        }

        // pbrt-v4's SampleT_maj<ConcreteMedium>
        public static SampledSpectrum SampleT_maj<ConcreteMedium, MajorantIterator, TStep>(
            Ray ray, Medium rayMedium, Float tMax, Float u, ref RNG rng, SampledWavelengths lambda, ref TStep step)
            where ConcreteMedium : Medium, IMajorantMedium<MajorantIterator>
            where MajorantIterator : RayMajorantIterator
            where TStep : struct, IMajorantStep
        {
            tMax *= Length(ray.d);
            ray.d = Normalize(ray.d);
            ConcreteMedium medium = (ConcreteMedium)rayMedium;
            MajorantIterator iter = medium.SampleRay(ray, tMax, lambda);
            SampledSpectrum T_maj = new SampledSpectrum(1f);
            bool done = false;
            while (!done)
            {
                pstd.optional<RayMajorantSegment> seg = iter.Next();
                if (!seg)
                {
                    return T_maj;
                }
                RayMajorantSegment sg = seg.value();
                if (sg.sigma_maj[0] == 0)
                {
                    Float dt = sg.tMax - sg.tMin;
                    if (IsInf(dt))
                    {
                        dt = Float.MaxValue;
                    }
                    T_maj *= FastExp(-dt * sg.sigma_maj);
                    continue;
                }
                Float tMin = sg.tMin;
                while (true)
                {
                    Float t = tMin + SampleExponential(u, sg.sigma_maj[0]);
                    u = rng.Uniform<Float>();
                    if (t < sg.tMax)
                    {
                        T_maj *= FastExp(-(t - tMin) * sg.sigma_maj);
                        MediumProperties mp = medium.SamplePoint(ray.Apply(t), ray.d, lambda, ray.time);
                        if (!step.Step(ray.Apply(t), mp, sg.sigma_maj, T_maj, ref rng))
                        {
                            done = true;
                            break;
                        }
                        T_maj = new SampledSpectrum(1f);
                        tMin = t;
                    }
                    else
                    {
                        Float dt = sg.tMax - tMin;
                        if (IsInf(dt))
                        {
                            dt = Float.MaxValue;
                        }
                        T_maj *= FastExp(-dt * sg.sigma_maj);
                        break;
                    }
                }
            }
            return new SampledSpectrum(1f);
        }

        public static SampledSpectrum SampleT_maj<TStep>(Ray ray, Medium rayMedium, Float tMax, Float u, ref RNG rng, SampledWavelengths lambda, ref TStep step)
            where TStep : struct, IMajorantStep
        {
            Medium m = rayMedium;
            if (m is HomogeneousMedium)
                return SampleT_maj<HomogeneousMedium, HomogeneousMajorantIterator, TStep>(ray, rayMedium, tMax, u, ref rng, lambda, ref step);
            else if (m is GridMedium adaptive && adaptive.HasHierarchy() && adaptive.adaptiveWalk)
                return SampleT_maj<GridMedium, RayMajorantIterator, TStep>(ray, rayMedium, tMax, u, ref rng, lambda, ref step);
            else if (m is GridMedium)
                return SampleT_maj<GridMedium, DDAMajorantIterator, TStep>(ray, rayMedium, tMax, u, ref rng, lambda, ref step);
            else if (m is NanoVDBMedium nanoAdaptive && nanoAdaptive.HasHierarchy() && nanoAdaptive.adaptiveWalk)
                return SampleT_maj<NanoVDBMedium, RayMajorantIterator, TStep>(ray, rayMedium, tMax, u, ref rng, lambda, ref step);
            else if (m is RGBGridMedium rgbAdaptive && rgbAdaptive.HasHierarchy() && rgbAdaptive.adaptiveWalk)
                return SampleT_maj<RGBGridMedium, RayMajorantIterator, TStep>(ray, rayMedium, tMax, u, ref rng, lambda, ref step);
            else if (m is RGBGridMedium)
                return SampleT_maj<RGBGridMedium, DDAMajorantIterator, TStep>(ray, rayMedium, tMax, u, ref rng, lambda, ref step);
            else if (m is TemporalGridMedium)
                return SampleT_maj<TemporalGridMedium, DDAMajorantIterator, TStep>(ray, rayMedium, tMax, u, ref rng, lambda, ref step);
            else if (m is CloudMedium)
                return SampleT_maj<CloudMedium, HomogeneousMajorantIterator, TStep>(ray, rayMedium, tMax, u, ref rng, lambda, ref step);
            else if (m is CosineNoiseMedium)
            {
                // (the distances of a cosine noise that is never negative are sampled from its closed form, without a majorant)
                CosineNoiseMedium cosineNoise = (CosineNoiseMedium)m;
                if (cosineNoise.ClosedFormSampling())
                {
                    TStep local = step;
                    RNG shared = rng;
                    SampledSpectrum T = cosineNoise.SampleT_maj(ray, tMax, u, ref shared, lambda,
                        (Point3f p, MediumProperties mp, SampledSpectrum sigma_maj, SampledSpectrum T_maj) => local.Step(p, mp, sigma_maj, T_maj, ref shared));
                    rng = shared;
                    step = local;
                    return T;
                }
                return SampleT_maj<CosineNoiseMedium, RayMajorantIterator, TStep>(ray, rayMedium, tMax, u, ref rng, lambda, ref step);
            }
            else if (m is KernelNoiseMedium)
            {
                // (the distances of a kernel noise are sampled from its closed form, without a majorant)
                KernelNoiseMedium kernelNoise = (KernelNoiseMedium)m;
                if (kernelNoise.ClosedFormSampling())
                {
                    TStep local = step;
                    RNG shared = rng;
                    SampledSpectrum T = kernelNoise.SampleT_maj(ray, tMax, u, ref shared, lambda,
                        (Point3f p, MediumProperties mp, SampledSpectrum sigma_maj, SampledSpectrum T_maj) => local.Step(p, mp, sigma_maj, T_maj, ref shared));
                    rng = shared;
                    step = local;
                    return T;
                }
                return SampleT_maj<KernelNoiseMedium, RayMajorantIterator, TStep>(ray, rayMedium, tMax, u, ref rng, lambda, ref step);
            }
            else if (m is TextureMedium)
                return SampleT_maj<TextureMedium, RayMajorantIterator, TStep>(ray, rayMedium, tMax, u, ref rng, lambda, ref step);
            else if (m is NanoVDBMedium)
                return SampleT_maj<NanoVDBMedium, DDAMajorantIterator, TStep>(ray, rayMedium, tMax, u, ref rng, lambda, ref step);
            else if (m is OSLMedium)
                return SampleT_maj<OSLMedium, RayMajorantIterator, TStep>(ray, rayMedium, tMax, u, ref rng, lambda, ref step);
            else if (m is ScaledMedium)
                return SampleT_maj<ScaledMedium, RayMajorantIterator, TStep>(ray, rayMedium, tMax, u, ref rng, lambda, ref step);
            else if (m is SGGXMedium)
                return SampleT_maj<SGGXMedium, RayMajorantIterator, TStep>(ray, rayMedium, tMax, u, ref rng, lambda, ref step);
            else if (m is SdfEmitterMedium)
                return SampleT_maj<SdfEmitterMedium, RayMajorantIterator, TStep>(ray, rayMedium, tMax, u, ref rng, lambda, ref step);
            else if (m is MacrofacetMedium)
                return SampleT_maj<MacrofacetMedium, RayMajorantIterator, TStep>(ray, rayMedium, tMax, u, ref rng, lambda, ref step);
            else if (m is CompositeMedium)
                return SampleT_maj<CompositeMedium, RayMajorantIterator, TStep>(ray, rayMedium, tMax, u, ref rng, lambda, ref step);
            else if (m is AtmosphereMedium)
                return SampleT_maj<AtmosphereMedium, AtmosphereMajorantIterator, TStep>(ray, rayMedium, tMax, u, ref rng, lambda, ref step);
            else if (m is AggregateMedium)
                return SampleT_maj<AggregateMedium, RayMajorantIterator, TStep>(ray, rayMedium, tMax, u, ref rng, lambda, ref step);
            else if (m is AggregateMedium)
                return SampleT_maj<AggregateMedium, RayMajorantIterator, TStep>(ray, rayMedium, tMax, u, ref rng, lambda, ref step);
            else if (m is BoundedMedium)
                return SampleT_maj<BoundedMedium, RayMajorantIterator, TStep>(ray, rayMedium, tMax, u, ref rng, lambda, ref step);
                        LOG_FATAL("SampleT_maj(): ray has no medium");
            return default;
        }
    }
}
