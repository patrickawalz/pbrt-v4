// (not in pbrt-v4) cpu/pathwalk.cs
//
// The random walk that volpath and bdpt share, after LuxCore's PathTracer and pbrt-v4's own BDPT::RandomWalk(): one loop that
// intersects the scene, follows the ray through the medium it is in with the tracker of that medium, handles a collision as
// an absorption, a real scattering or a null collision, passes through surfaces that only mark a boundary, and samples the
// BSDF at the others. What an integrator does at each of those points (store a vertex, sample the light, gather an
// emission) is a PathWalkHook. The order in which the walk draws random numbers from the sampler is fixed here, so an
// integrator that is a function of its sampler (as Metropolis light transport needs) stays one.

using System;
using PLight = pbrt.PolarisedLightSystem.Light;

namespace pbrt
{
    using static pbrt;

    // WalkContext Definition: the state of one walk, shared with the hook
    public sealed unsafe class WalkContext
    {
        public Integrator integrator;
        public SampledWavelengths lambda;
        public RayDifferential ray;
        public BoundaryStack stack;
        public Sampler sampler;
        public Camera camera;
        public ScratchBuffer scratchBuffer;
        public TransportMode mode;
        public PathState st;
        // (prodbidir) The production volumes of the walk: the state that they are asked with (VolumeContext.r holds the densities of the
        // wavelengths along the walk), and the volume of the point that the walk stores as a vertex next
        public VolumeContext volume;
        public ProductionPathIntegrator.Services services;
        public bool vertexGathering;
        public VolumeDirectWeight vertexDirect;
    }

    // PathWalkHook Definition
    public abstract unsafe class PathWalkHook
    {
        // The top of each iteration; false ends the walk
        public abstract bool BeginIteration(WalkContext ctx);

        // The ray is in a medium and the segment up to tMax (the next surface, or infinity) is about to be sampled
        // A surface that only bounds media was passed: the next piece of the segment does not start at the vertex
        public virtual void OnBoundaryPassed(WalkContext ctx)
        {
        }

        // (prodbidir) The scatterings that the walk has made, and its limit
        public virtual int Depth() { return 0; }
        public virtual int MaxDepth() { return int.MaxValue; }

        // (prodbidir) What the volume that the walk went through gathered along the segment by itself (single scattering, the light that
        // it draws points for, emission): for a camera subpath with the throughput before the segment
        public virtual void OnVolumeGathered(WalkContext ctx, SampledSpectrum gathered, PLight polarised)
        {
        }

        public virtual void BeginSegment(WalkContext ctx, Medium medium, Float tMax)
        {
        }

        // A collision of the majorant, before its event is chosen; false ends the walk
        public abstract bool BeginCollision(WalkContext ctx, Medium medium, Point3f p, MediumProperties mp,
                                            SampledSpectrum sigma_maj, SampledSpectrum T_maj);

        // A real scattering was chosen, before the throughput is updated; false ends the walk
        public abstract bool BeginScatter(WalkContext ctx);

        // The throughput is updated for the scattering. The hook makes the interaction and the BSDF of its phase function;
        // false ends the walk.
        public abstract bool OnScatterVertex(WalkContext ctx, Medium medium, Point3f p, MediumProperties mp,
                                             out MediumInteraction intr, out BSDF phaseBsdf);

        // A direction was sampled from the phase function and the throughput is updated; the hook moves the ray
        public abstract void OnPhaseSampled(WalkContext ctx, MediumInteraction intr, Point3f p, BSDFSample ps);

        // After the tracker has returned; true ends the walk
        public abstract bool EndAfterMedium(WalkContext ctx, bool terminated);

        // The ray left the scene
        public abstract void OnEscape(WalkContext ctx);

        // The ray reached a surface, before its BSDF is made
        public abstract void OnSurfaceHit(WalkContext ctx, SurfaceInteraction isect);

        // The surface has a BSDF; false ends the walk
        public abstract bool OnBSDF(WalkContext ctx, ShapeIntersection si, SurfaceInteraction isect, BSDF bsdf);

        // A direction was sampled from the BSDF, the throughput is updated and the ray is spawned; false ends the walk
        public abstract bool OnSurfaceScattered(WalkContext ctx, ShapeIntersection si, SurfaceInteraction isect, BSDF bsdf,
                                                BSDFSample bs);
    }

    // PathWalk Definition
    public static unsafe class PathWalk
    {
        // (prodbidir) One segment through a volume of the production volume code. 0: the walk goes on to the surface (or out of the
        // scene) at the end of the segment, 1: the volume scattered the path (a vertex was stored, a direction sampled and the ray moved),
        // 2: the walk is over
        private static int ProductionSegment(WalkContext ctx, PathWalkHook hook, Medium medium)
        {
            Float length = Length(ctx.ray.d);
            Ray unit = new Ray(ctx.ray.o, ctx.ray.d / length, ctx.ray.time);
            VolumeContext volume = ctx.volume;
            ProductionPathIntegrator.Services rs = ctx.services;
            rs.stack = ctx.stack;
            int depth = hook.Depth();
            volume.SetP(unit.o);
            volume.medium = medium;
            volume.lambda = ctx.lambda;
            volume.time = unit.time;
            volume.mayScatter = depth < hook.MaxDepth();
            volume.mayScatterTwice = depth + 1 < hook.MaxDepth();
            volume.depth = depth;
            volume.equiangularSamples = ctx.integrator.volumes.EquiangularSamplesAt(depth);
            volume.throughput = ctx.st.beta;
            volume.joint = null;
            volume.emissionWeight = 1;
            volume.emissionPoint = null;
            Volume integrating = Volume.Create(volume, medium);
            bool hit = integrating.Integrate(rs, unit, out SampledSpectrum Lv, out SampledSpectrum transmittance, out SampledSpectrum weight,
                                             out Point3f P, out Ray wo, out VolumeGeometry g);
            // (what the volume recorded as polarised light is the polarised part of what it gathered; the rest is unpolarised)
            PLight polarisedLv = volume.polar != null ? volume.polar.Take(Lv) : default;
            if (ctx.mode == TransportMode.Radiance && (bool)Lv)
            {
                hook.OnVolumeGathered(ctx, Lv, polarisedLv);
            }
            ctx.st.Scale(weight * transmittance);
            if (!ctx.st.beta || !volume.r)
            {
                return 2;
            }
            if (!hit || g.isSurface)
            {
                return 0;
            }
            // A point of the volume: a vertex of the path, with the phase function as its scattering function
            bool gathers = ProductionPathIntegrator.Gathers(medium);
            if (ctx.mode == TransportMode.Importance && gathers)
            {
                // (no strategy uses a vertex of a volume that gathers light by itself with a light subpath: it ends here)
                return 2;
            }
            ctx.vertexGathering = gathers;
            ctx.vertexDirect = g.direct;
            MediumProperties mp = medium.SamplePoint(g.scatter.p(), ctx.ray.d, ctx.lambda, ctx.ray.time);
            mp.phase = g.phase;
            if (!hook.OnScatterVertex(ctx, medium, g.scatter.p(), mp, out MediumInteraction intr, out BSDF phaseBsdf))
            {
                return 2;
            }
            pstd.optional<BSDFSample> ps = phaseBsdf.Sample_f(-ctx.ray.d, 0.0f, ctx.sampler.Get2D());
            if (!ps || ps.value().pdf == 0)
            {
                return 2;
            }
            ctx.st.ScatterPhase(g.phase, -ctx.ray.d, ps.value());
            hook.OnPhaseSampled(ctx, intr, g.scatter.p(), ps.value());
            return 1;
        }

        public static void Run(WalkContext ctx, PathWalkHook hook)
        {
            while (true)
            {
                if (!hook.BeginIteration(ctx))
                {
                    return;
                }
                bool scattered = false, terminated = false;
                // Trace a ray and sample the medium, if any
                pstd.optional<ShapeIntersection> si = ctx.integrator.Intersect(new Ray(ctx.ray));
                Medium rayMedium = MediumTracking.Current(ctx.stack);
                if (rayMedium != null && ctx.volume != null)
                {
                    // The volume integrates the segment: it says where the next point is, and the weight of the step
                    int outcome = ProductionSegment(ctx, hook, rayMedium);
                    if (outcome == 1)
                    {
                        // a scattering in the volume; the ray was moved
                        continue;
                    }
                    if (outcome == 2)
                    {
                        return;
                    }
                }
                else if (rayMedium != null)
                {
                    Float tMax = si ? si.value().tHit : Infinity;
                    hook.BeginSegment(ctx, rayMedium, tMax);
                    RNG rng = new RNG(Hash(ctx.ray.o, tMax), Hash(ctx.ray.d));
                    Float u = ctx.sampler.Get1D();
                    SampledSpectrum T_maj = rayMedium.volumeIntegrator.tracker.SampleT_maj(
                        new Ray(ctx.ray), rayMedium, tMax, u, ref rng, ctx.lambda,
                        (Point3f p, MediumProperties mp, SampledSpectrum sigma_maj, SampledSpectrum T_maj_) =>
                        {
                            if (!hook.BeginCollision(ctx, rayMedium, p, mp, sigma_maj, T_maj_))
                            {
                                terminated = true;
                                return false;
                            }
                            // Randomly sample the medium event
                            Float um = ctx.sampler.Get1D();
                            MediumEventType evt = MediumEvents.SampleEvent(mp, sigma_maj, um);
                            if (evt == MediumEventType.Absorb)
                            {
                                terminated = true;
                                return false;
                            }
                            else if (evt == MediumEventType.Scatter)
                            {
                                if (!hook.BeginScatter(ctx))
                                {
                                    terminated = true;
                                    return false;
                                }
                                ctx.st.RealScatter(T_maj_, mp.sigma_s);
                                if (!hook.OnScatterVertex(ctx, rayMedium, p, mp, out MediumInteraction intr, out BSDF phaseBsdf))
                                {
                                    terminated = true;
                                    return false;
                                }
                                // Sample a direction from the phase function
                                pstd.optional<BSDFSample> ps = phaseBsdf.Sample_f(-ctx.ray.d, 0.0f, ctx.sampler.Get2D());
                                if (!ps || ps.value().pdf == 0)
                                {
                                    terminated = true;
                                    return false;
                                }
                                ctx.st.ScatterPhase(mp.phase, -ctx.ray.d, ps.value());
                                hook.OnPhaseSampled(ctx, intr, p, ps.value());
                                scattered = true;
                                return false;
                            }
                            else
                            {
                                // Null collision
                                SampledSpectrum sigma_n = ClampZero(sigma_maj - mp.sigma_a - mp.sigma_s);
                                return ctx.st.NullCollision(T_maj_, sigma_maj, sigma_n);
                            }
                        });
                    if (hook.EndAfterMedium(ctx, terminated))
                    {
                        return;
                    }
                    if (scattered)
                    {
                        continue;
                    }
                    ctx.st.EndSegment(T_maj);
                }

                // Handle escaped rays after no medium scattering event
                if (!si)
                {
                    hook.OnEscape(ctx);
                    return;
                }

                // Handle surface interaction for path generation
                SurfaceInteraction isect = si.value().intr;
                hook.OnSurfaceHit(ctx, isect);
                // Get BSDF and skip over medium boundaries
                BSDF bsdf = isect.GetBSDF(ctx.ray, ref ctx.lambda, ctx.camera, ctx.scratchBuffer, ctx.sampler);
                if (!bsdf)
                {
                    if (ctx.st.polarised && PolarisedPathIntegrator.PassedCoat(isect, -ctx.ray.d, ctx.mode, out PolarisedLightSystem.Attenuation Ac))
                    {
                        ctx.st.Apply(Ac);
                    }
                    isect.SkipIntersection(ref ctx.ray, si.value().tHit);
                    MediumTracking.CrossSurface(ref ctx.stack, isect, ctx.ray.d);
                    hook.OnBoundaryPassed(ctx);
                    continue;
                }

                if (!hook.OnBSDF(ctx, si.value(), isect, bsdf))
                {
                    return;
                }
                // Sample the BSDF at the current vertex
                Vector3f wo = isect.wo;
                Float uc = ctx.sampler.Get1D();
                bool pathPolarised = false;
                PolarisedLightSystem.Attenuation pathMatrix = default;
                Point2f u2 = ctx.sampler.Get2D();
                pstd.optional<BSDFSample> bs = ctx.st.polarised
                    ? bsdf.Sample_f(wo, uc, u2, ctx.mode, BxDFReflTransFlags.All, out pathPolarised, out pathMatrix)
                    : bsdf.Sample_f(wo, uc, u2, ctx.mode, BxDFReflTransFlags.All);
                if (!bs)
                {
                    return;
                }
                ctx.st.ScatterSurface(bsdf, isect, wo, bs.value(), ctx.mode, pathPolarised, pathMatrix);
                ctx.ray = isect.SpawnRay(ctx.ray, bsdf, bs.value().wi, bs.value().flags, bs.value().eta);
                MediumTracking.CrossSurface(ref ctx.stack, isect, ctx.ray.d);
                if (!hook.OnSurfaceScattered(ctx, si.value(), isect, bsdf, bs.value()))
                {
                    return;
                }
            }
        }
    }

}  // namespace pbrt
