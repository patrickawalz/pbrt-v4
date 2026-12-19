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
        // The collision that the ray of the next segment leaves from, where the volume drew two points jointly or put one more scattering
        // before a light (VolumeGeometry.joint): the segment that follows weighs its light against them, as the path tracer does (for that
        // segment only)
        public VolumeJoint pendingJoint;
        public VolumeJoint carriedJoint;
        // (not in pbrt-v4) The density of the opposite direction of the BSDF sample just taken, when the walk asked for it
        public bool hasSampledPdfReverse;
        public Float sampledPdfReverse;
    }

    // PathWalkHook Definition
    public abstract unsafe class PathWalkHook
    {
        // The top of each iteration; false ends the walk
        public abstract bool BeginIteration(WalkContext ctx);

        // (prodbidir) The scatterings that the walk has made, and its limit
        public virtual int Depth() { return 0; }
        public virtual int MaxDepth() { return int.MaxValue; }

        // (prodbidir) What the volume that the walk went through gathered along the segment by itself (single scattering, the light that
        // it draws points for, emission): for a camera subpath with the throughput before the segment
        public virtual void OnVolumeGathered(WalkContext ctx, SampledSpectrum gathered, PLight polarised)
        {
        }

        // The throughput is updated for the scattering. The hook makes the interaction and the BSDF of its phase function;
        // false ends the walk.
        public abstract bool OnScatterVertex(WalkContext ctx, Medium medium, Point3f p, MediumProperties mp,
                                             out MediumInteraction intr, out BSDF phaseBsdf);

        // A direction was sampled from the phase function and the throughput is updated; the hook moves the ray
        public abstract void OnPhaseSampled(WalkContext ctx, MediumInteraction intr, Point3f p, BSDFSample ps);

        // The ray left the scene
        public abstract void OnEscape(WalkContext ctx);

        // The surface has a BSDF; false ends the walk
        public abstract bool OnBSDF(WalkContext ctx, ShapeIntersection si, SurfaceInteraction isect, BSDF bsdf);

        // (not in pbrt-v4) True if OnSurfaceScattered uses WalkContext.sampledPdfReverse, so the sample asks for it
        public virtual bool NeedsReversePdf()
        {
            return false;
        }

        // (not in pbrt-v4) The walk went through a BSSRDF from the surface of the last OnBSDF to the exit point, with the BSDF Sw and the density of
        // the point per unit area; the throughput is updated, the hook stores the vertex; false ends the walk
        public virtual bool OnSubsurfaceExit(WalkContext ctx, ShapeIntersection exit, SurfaceInteraction exitIntr, BSDF Sw, Float areaPdf)
        {
            return false;
        }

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
            volume.importance = ctx.mode == TransportMode.Importance;
            volume.equiangularSamples = ctx.integrator.volumes.EquiangularSamplesAt(depth);
            volume.throughput = ctx.st.beta;
            volume.joint = ctx.carriedJoint;
            volume.emissionWeight = 1;
            volume.emissionPoint = null;
            Volume integrating = Volume.Create(volume, medium);
            rs.ResetLayers();
            // (Metropolis light transport with "samplertracking": each segment has its own numbers of the sampler)
            if (TrackingStream.Active)
            {
                rs.rng = TrackingStream.NextBlock();
            }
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
            // One more scattering between this collision and a light at a position, where the volume asks for it (Volume.OnceMoreShare): what
            // the next collision's light was weighed against (the carried joint of the next segment) is gathered here, as the path tracer does
            if (ctx.mode == TransportMode.Radiance && g.joint != null && g.joint.onceMore != VolumeOnceMore.None && depth + 1 < hook.MaxDepth())
            {
                Medium here = MediumTracking.Current(rs.stack);
                if (here != null)
                {
                    Volume.OnceMoreStart start = new Volume.OnceMoreStart();
                    start.point = intr;
                    start.phase = g.phase;
                    rs.ResetLayers();
                    SampledSpectrum once = ctx.integrator.volumes.OnceMore(rs, volume, here, start, g.phase, g.joint);
                    PLight polarisedOnce = volume.polar != null ? volume.polar.Take(once) : default;
                    if ((bool)once)
                    {
                        hook.OnVolumeGathered(ctx, once, polarisedOnce);
                    }
                }
            }
            pstd.optional<BSDFSample> ps = phaseBsdf.Sample_f(-ctx.ray.d, 0.0f, ctx.sampler.Get2D());
            if (!ps || ps.value().pdf == 0)
            {
                return 2;
            }
            ctx.st.ScatterPhase(g.phase, -ctx.ray.d, ps.value());
            hook.OnPhaseSampled(ctx, intr, g.scatter.p(), ps.value());
            if (ctx.mode == TransportMode.Radiance && g.joint != null)
            {
                g.joint.phasePdf = ps.value().pdf;
                ctx.pendingJoint = g.joint;
            }
            return 1;
        }

        // Sample the BSDF at the vertex that the hook has stored, scatter, and follow a transmission through a subsurface material to its
        // exit point; false ends the walk
        private static bool SurfaceStep(WalkContext ctx, PathWalkHook hook, ShapeIntersection si, SurfaceInteraction isect, BSDF bsdf)
        {
            // (not in pbrt-v4's BDPT) A subsurface material: the camera subpath follows a transmission through its BSSRDF (as pbrt-v4's volpath
            // does); the light subpath has no such scattering and ends at one (see BDPT, "subsurface")
            bool subsurface = isect.material != null && isect.material.HasSubsurfaceScattering();
            BSSRDF bssrdf = null;
            if (subsurface && ctx.mode == TransportMode.Radiance)
            {
                bssrdf = isect.GetBSSRDF(ctx.ray, ref ctx.lambda, ctx.camera, ctx.scratchBuffer);
            }
            // Sample the BSDF at the current vertex
            Vector3f wo = isect.wo;
            Float uc = ctx.sampler.Get1D();
            bool pathPolarised = false;
            PolarisedLightSystem.Attenuation pathMatrix = default;
            Point2f u2 = ctx.sampler.Get2D();
            Float sampledPdfReverse = 0;
            ctx.hasSampledPdfReverse = false;
            pstd.optional<BSDFSample> bs;
            if (ctx.st.polarised)
            {
                bs = bsdf.Sample_f(wo, uc, u2, ctx.mode, BxDFReflTransFlags.All, out pathPolarised, out pathMatrix);
            }
            else if (hook.NeedsReversePdf())
            {
                bs = bsdf.Sample_f(wo, uc, u2, ctx.mode, BxDFReflTransFlags.All, &sampledPdfReverse);
                ctx.hasSampledPdfReverse = true;
                ctx.sampledPdfReverse = sampledPdfReverse;
            }
            else
            {
                bs = bsdf.Sample_f(wo, uc, u2, ctx.mode, BxDFReflTransFlags.All);
            }
            if (!bs)
            {
                return false;
            }
            if (subsurface && ctx.mode == TransportMode.Importance && bs.value().IsTransmission())
            {
                return false;
            }
            ctx.st.ScatterSurface(bsdf, isect, wo, bs.value(), ctx.mode, pathPolarised, pathMatrix);
            ctx.ray = isect.SpawnRay(ctx.ray, bsdf, bs.value().wi, bs.value().flags, bs.value().eta);
            MediumTracking.CrossSurface(ref ctx.stack, isect, ctx.ray.d);
            if (!hook.OnSurfaceScattered(ctx, si, isect, bsdf, bs.value()))
            {
                return false;
            }
            if (bssrdf != null && bs.value().IsTransmission())
            {
                return SubsurfaceStep(ctx, hook, isect, bssrdf);
            }
            return true;
        }

        // The scattering of pbrt-v4's volpath through a BSSRDF: a probe segment finds the exit point, the throughput takes the profile over the
        // density of the point, the exit is a vertex with the BSDF Sw, and the walk goes on from it with a direction of Sw
        private static bool SubsurfaceStep(WalkContext ctx, PathWalkHook hook, SurfaceInteraction entry, BSSRDF bssrdf)
        {
            Float uProbe = ctx.sampler.Get1D();
            Point2f upProbe = ctx.sampler.Get2D();
            pstd.optional<BSSRDFProbeSegment> probe = bssrdf.SampleSp(uProbe, upProbe);
            if (!probe)
            {
                return false;
            }
            // Sample a random intersection along the probe segment
            uint64_t seed = MixBits(FloatToBits((float)ctx.sampler.Get1D()));
            WeightedReservoirSampler<ShapeIntersection> exits = new WeightedReservoirSampler<ShapeIntersection>(seed);
            Interaction baseIntr = new Interaction(probe.value().p0, ctx.ray.time, (Medium)null);
            while (true)
            {
                Ray probeRay = baseIntr.SpawnRayTo(probe.value().p1);
                if (probeRay.d == new Vector3f(0, 0, 0))
                {
                    break;
                }
                pstd.optional<ShapeIntersection> hit = ctx.integrator.aggregate.Intersect(probeRay, 1);
                if (!hit)
                {
                    break;
                }
                baseIntr = hit.value().intr;
                if (hit.value().intr.material == entry.material)
                {
                    exits.Add(hit.value(), 1.0f);
                }
            }
            if (exits.HasSample() == 0)
            {
                return false;
            }
            ShapeIntersection exit = exits.GetSample();
            SurfaceInteraction exitIntr = exit.intr;
            BSSRDFSample sample = bssrdf.ProbeIntersectionToSample(new SubsurfaceInteraction(exitIntr), ctx.scratchBuffer);
            if (!sample.Sp || !sample.pdf)
            {
                return false;
            }
            // The density of the exit point per unit area (what the point is drawn with, over the number of candidates)
            Float areaPdf = exits.SampleProbability() * sample.pdf[0];
            if (!(areaPdf > 0))
            {
                return false;
            }
            SampledSpectrum weight;
            if (ctx.volume != null)
            {
                // (the densities of the other wavelengths join the ratios of the walk, which divide the connection)
                weight = sample.Sp / areaPdf;
                ctx.volume.r *= sample.pdf / sample.pdf[0];
            }
            else
            {
                // (without the ratios, the mean over the wavelengths of their densities)
                weight = sample.Sp / (exits.SampleProbability() * sample.pdf.Average());
            }
            ctx.st.beta *= weight;
            ctx.st.Apply(PolarisedLightSystem.Attenuation.Lambert(weight));
            exitIntr.wo = sample.wo;
            BSDF Sw = sample.Sw;
            if (!hook.OnSubsurfaceExit(ctx, exit, exitIntr, Sw, areaPdf))
            {
                return false;
            }
            return SurfaceStep(ctx, hook, exit, exitIntr, Sw);
        }

        public static void Run(WalkContext ctx, PathWalkHook hook)
        {
            // (macrofacet media: the rays of a light subpath go with the photon, those of a camera subpath against it)
            bool previous = MacrofacetOrientation.PhotonAlongRay;
            MacrofacetOrientation.PhotonAlongRay = ctx.mode == TransportMode.Importance;
            try
            {
                RunWalk(ctx, hook);
            }
            finally
            {
                MacrofacetOrientation.PhotonAlongRay = previous;
            }
        }

        private static void RunWalk(WalkContext ctx, PathWalkHook hook)
        {
            while (true)
            {
                if (!hook.BeginIteration(ctx))
                {
                    return;
                }
                ctx.carriedJoint = ctx.pendingJoint;
                ctx.pendingJoint = null;
                // Trace a ray and let the volume integrate the segment, if any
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

                // Handle escaped rays after no medium scattering event
                if (!si)
                {
                    hook.OnEscape(ctx);
                    return;
                }

                // Handle surface interaction for path generation
                SurfaceInteraction isect = si.value().intr;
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
                    continue;
                }

                if (!hook.OnBSDF(ctx, si.value(), isect, bsdf))
                {
                    return;
                }
                if (!SurfaceStep(ctx, hook, si.value(), isect, bsdf))
                {
                    return;
                }
            }
        }
    }

}  // namespace pbrt
