// (not in pbrt-v4) cpu/volumepathsupport_manifold.cs
//
// The manifold next event estimation (manifoldnee.cs) at the surface points of the paths of "integralvolpath" and of the camera subpaths of
// "integralbdpt": where a surface that bends the light (a mirror, a smooth dielectric) stops the shadow ray to a point light, a spot light or a distant
// light, the estimator looks for the path through the surface to the light and adds its light. Ported from the PathTracer of SuperLuxCore
// (LuxCoreRender, Copyright 1998-2026 by the authors of LuxCoreRender; Apache License, Version 2.0, http://www.apache.org/licenses/LICENSE-2.0):
// PathTracer::MNEEDirectSampling (one specular vertex), PathTracer::MNEEMultiDirectSampling (a chain of 2 to 4 vertices), the call site in
// PathTracer::DirectLightSampling and the seed cache.
//
// The estimators are disjoint, as in LuxCore: the ordinary estimate is zero where a specular surface stops the shadow ray, and the scattering function
// cannot sample a light that is a point or a direction, so no weight is needed. (A light with an area, or a cone of directions, is not taken: the
// scattering function finds it through the specular surfaces, and the weight against that is what LuxCore does not have either.)
//
// What this renderer adds to what LuxCore does: the transmittance of the segments of the chain is that of the volumes of the framework (the glass
// that holds a medium, the medium around it), and each segment between two vertices is checked for what stands in its way.
//
// Options of the integrator: "bool sms" (false), "integer smsmaxiterations" (12), "integer smsmaxspecular" (1 = one vertex; up to 4 = chains),
// "bool smsseedcache" (true), "bool ssp" (true: the tail of the specular surfaces of the camera subpath serves the connections of the light
// subpaths of "integralbdpt"; effective only with "sms"). A path that is polarised is not handled (the Mueller matrices of a chain are not made).

using System;
using System.Collections.Generic;
using PLight = pbrt.PolarisedLightSystem.Light;
using PAttenuation = pbrt.PolarisedLightSystem.Attenuation;
using System.Runtime.CompilerServices;

namespace pbrt
{
    using static pbrt;

    // The options of the estimator and its seed cache
    public sealed unsafe class ManifoldNee
    {
        public int maxIterations = ManifoldSolver.DefaultMaxIterations;
        public int maxSpecular = 1;
        // ("specularnee") Specular next event estimation on the rough conductors of triangles (specularnee.cs)
        public bool specularNee;
        // ("specularneetriangles" "bounds") The triangles are found in the hierarchy of the boxes that rays from the light give (specularneebounds.cs)
        public bool specularNeeBounds;
        public ManifoldSeedCache cache;
        public Float cellSize = 1e-4f;
        public bool ssp = true;
        // ("sms") Unbiased specular manifold sampling of the chains of one vertex (specularmanifoldsampling.cs); null where it is off
        public SpecularManifoldSampler sms;
        // ("smslighttracing", on by default) Whether the bidirectional integrator shares the paths of the sampler's connections with its light subpaths too
        // (the weights of all the strategies of the path); off, the connection and the camera subpath that hits the light share them alone, and the light
        // subpaths leave them
        public bool lightTracing;

        // null where "sms" is off
        public static ManifoldNee Create(ParameterDictionary parameters, Primitive aggregate, FileLoc loc)
        {
            bool enable = parameters.GetOneBool("sms", false);
            int iterations = Math.Max(1, parameters.GetOneInt("smsmaxiterations", ManifoldSolver.DefaultMaxIterations));
            int specular = Math.Max(1, Math.Min(ManifoldSolver.MaxChainVertices, parameters.GetOneInt("smsmaxspecular", 1)));
            bool seedCache = parameters.GetOneBool("smsseedcache", true);
            bool ssp = parameters.GetOneBool("ssp", true);
            int smsMaxTrials = Math.Max(1, parameters.GetOneInt("smsmaxtrials", 4096));
            Float smsTolerance = parameters.GetOneFloat("smstolerance", 1e-2f);
            int smsBatch = Math.Max(1, parameters.GetOneInt("smsbatch", 1));
            bool smsLightTracing = parameters.GetOneBool("smslighttracing", true);
            if (!enable)
            {
                return null;
            }
            ManifoldNee manifold = new ManifoldNee();
            manifold.maxIterations = iterations;
            manifold.maxSpecular = specular;
            manifold.specularNee = parameters.GetOneBool("specularnee", false);
            manifold.ssp = ssp;
            manifold.lightTracing = smsLightTracing;
            if (seedCache)
            {
                manifold.cache = new ManifoldSeedCache();
            }
            if (aggregate != null)
            {
                CasterBoundsBuilder casters = new CasterBoundsBuilder();
                aggregate.CollectCasterBounds(casters);
                manifold.sms = new SpecularManifoldSampler(casters, smsMaxTrials, smsTolerance, smsBatch);
                // ("smsphotons", "smsphotonupdate", "smsphotoncone") Photon driven manifold sampling (photonseeds.cs)
                string photonMode = parameters.GetOneString("smsphotonmode", "paper");
                if (photonMode != "paper" && photonMode != "mixed")
                {
                    pbrt.ErrorExit(loc, pbrt.StringPrintf("%s: unknown \"smsphotonmode\" (paper, mixed).", photonMode));
                }
                manifold.sms.ConfigurePhotons(parameters.GetOneInt("smsphotons", 0), photonMode == "mixed", parameters.GetOneFloat("smsphotonshare", 0.5f),
                                              parameters.GetOneFloat("smsphotonupdate", 0.25f), parameters.GetOneFloat("smsphotoncone", 15f), specular);
                string specularNeeTriangles = parameters.GetOneString("specularneetriangles", "bounds");
                if (specularNeeTriangles != "tree" && specularNeeTriangles != "bounds")
                {
                    pbrt.ErrorExit(loc, pbrt.StringPrintf("%s: unknown \"specularneetriangles\" (tree, bounds).", specularNeeTriangles));
                }
                manifold.specularNeeBounds = specularNeeTriangles == "bounds";
                string specularNeeSampling = parameters.GetOneString("specularneesampling", "projected");
                if (specularNeeSampling != "projected" && specularNeeSampling != "uniform")
                {
                    pbrt.ErrorExit(loc, pbrt.StringPrintf("%s: unknown \"specularneesampling\" (projected, uniform).", specularNeeSampling));
                }
                SlopeSpace.projected = specularNeeSampling == "projected";
                string specularNeeSubdivision = parameters.GetOneString("specularneesubdivision", "distance");
                if (specularNeeSubdivision != "distance" && specularNeeSubdivision != "slope")
                {
                    pbrt.ErrorExit(loc, pbrt.StringPrintf("%s: unknown \"specularneesubdivision\" (distance, slope).", specularNeeSubdivision));
                }
                SpecularManifoldSampler.specularNeeDistanceRule = specularNeeSubdivision == "distance";
                manifold.sms.specularNeeBoundSamples = parameters.GetOneInt("specularneesamples", 0);
                manifold.sms.specularNeeActivation = parameters.GetOneFloat("specularneeactivation", 0);
                manifold.sms.specularNeePrune = parameters.GetOneFloat("specularneeprune", 0);
            }
            if (aggregate != null)
            {
                Bounds3f bounds = aggregate.Bounds();
                Point3f center;
                Float radius;
                bounds.BoundingSphere(&center, &radius);
                manifold.cellSize = Math.Max(radius / ManifoldSeedCache.CellFraction, 1e-4f);
                manifold.sceneRadius = radius;
            }
            return manifold;
        }

        // The lights that the estimator takes: a point or a spot (a position), a distant light (a direction); LuxCore's TYPE_POINT, TYPE_SPOT,
        // TYPE_MAPPOINT and TYPE_SHARPDISTANT. A distant light with a cone of directions, or a light with an area, is not disjoint from the
        // sampling of the scattering function.
        public static bool TakesLight(Light light)
        {
            LightType type = light.Type();
            if (light is GaussianBeamLight || light is VolumeEmissionLight)
            {
                return false;
            }
            return type == LightType.DeltaPosition || type == LightType.DeltaDirection || type == LightType.Area || type == LightType.Infinite;
        }

        // The radius of the bounding sphere of the scene: the far end of a direction (infinite lights)
        public Float sceneRadius;

        public static uint Identifier(object o)
        {
            return (uint)RuntimeHelpers.GetHashCode(o);
        }
    }

    // The share of the manifold's connection of a camera vertex among the strategies of the path: its density, the ratio of the density of the scattering
    // function that samples the same path, the first surface of the chain, the probability of the choice of the object, the vertices of the chain
    public delegate Float ManifoldEyeWeight(Float density, Float scatterRatio, SurfaceInteraction firstSurface, Float chooser, int chainVertices);

    // The scene as the solver sees it: the first surface with a scattering function along a ray
    public sealed class IntegratorManifoldTracer : ManifoldTracer
    {
        public IntegratorManifoldTracer(Integrator integrator, SampledWavelengths lambda)
        {
            this.integrator = integrator;
            lambdaPath = lambda;
            lambdaWork = lambda;
        }

        readonly Integrator integrator;
        readonly ScratchBuffer scratch = new ScratchBuffer();
        SampledWavelengths lambdaPath, lambdaWork;

        public override SampledWavelengths PathWavelengths() { return lambdaPath; }

        public override SampledWavelengths WorkingWavelengths() { return lambdaWork; }

        public override bool Trace(Ray ray, Float tMax, out SurfaceInteraction intr, out BSDF bsdf)
        {
            intr = null;
            bsdf = default;
            Ray current = ray;
            Float remaining = tMax;
            for (int guard = 0; guard < 64; ++guard)
            {
                pstd.optional<ShapeIntersection> si = integrator.Intersect(current, remaining);
                if (!si)
                {
                    return false;
                }
                SurfaceInteraction hit = si.value().intr;
                lambdaWork = lambdaPath;
                BSDF hitBsdf = hit.material != null ? hit.GetBSDF(current.d, ref lambdaWork, scratch) : default;
                if (!hitBsdf)
                {
                    // a surface that only bounds a volume: the ray goes on
                    current = new Ray(hit.OffsetRayOrigin(current.d), current.d, current.time);
                    if (!std.isinf(remaining))
                    {
                        remaining -= si.value().tHit;
                    }
                    continue;
                }
                intr = hit;
                bsdf = hitBsdf;
                return true;
            }
            return false;
        }
    }

    public abstract unsafe partial class VolumePathSupport
    {
        // (null: no manifold next event estimation)
        protected ManifoldNee manifold;

        // The density of the choice of a direction of a light at infinity: the sampling of the light of "integralvolpath" leaves out what the scattering
        // function samples (the incomplete density), the strategies of "integralbdpt" sample it all
        protected bool allowIncompletePdf = true;

        public void UseBidirectionalPdfs()
        {
            allowIncompletePdf = false;
        }

        protected void ParseManifold(ParameterDictionary parameters, Primitive aggregate, FileLoc loc)
        {
            manifold = ManifoldNee.Create(parameters, aggregate, loc);
            if (manifold != null && manifold.sms != null)
            {
                manifold.sms.photonLights = lights;
            }
            // ("omvnee") One-more-vertex next event estimation at the points of the surfaces (volumepathsupport_omv.cs)
            ParseOneMoreVertex(parameters, aggregate);
            // ("snee") Subdivision next event estimation at the points of the volumes (volumepathsupport_snee.cs)
            subdivisionNee = parameters.GetOneBool("snee", false);
            // ("nnee") Next-next event estimation at the points of the volumes (volumepathsupport_nnee.cs)
            nextNextEvent = parameters.GetOneBool("nnee", false);
            nneeRadius = parameters.GetOneFloat("nneeradius", 5);
            nneeResample = parameters.GetOneBool("nneeresample", false);
            nneeBoost = parameters.GetOneFloat("nneeboost", 1);
            // ("bernstein") The Bernstein bounds for caustics, for the lights at a position and the receiver of "bernsteinreceiver" (bernsteincaustics.cs)
            bool bernstein = parameters.GetOneBool("bernstein", false);
            List<Point3f> receiver = parameters.GetPoint3fArray("bernsteinreceiver");
            int resolution = parameters.GetOneInt("bernsteinresolution", 64);
            string pairBounds = parameters.GetOneString("bernsteinpairbounds", "interval");
            int pairResolution = Math.Max(0, parameters.GetOneInt("bernsteinpairresolution", 0));
            if (pairBounds != "polynomial" && pairBounds != "interval")
            {
                ErrorExit(loc, StringPrintf("\"%s\": unknown \"bernsteinpairbounds\"; expected \"polynomial\" or \"interval\".", pairBounds));
            }
            string solver = parameters.GetOneString("bernsteinsolver", "subdivision");
            if (solver != "subdivision" && solver != "resultant")
            {
                ErrorExit(loc, StringPrintf("\"%s\": unknown \"bernsteinsolver\"; expected \"subdivision\" or \"resultant\".", solver));
            }
            if (bernstein && manifold != null && manifold.sms != null)
            {
                if (receiver == null || receiver.Count != 3)
                {
                    ErrorExit(loc, "\"bernstein\" needs \"point3 bernsteinreceiver\" with three points: a corner of the receiver and the ends of its two edges.");
                }
                List<Point3f> positions = new List<Point3f>();
                foreach (Light light in lights)
                {
                    if (light.Type() == LightType.DeltaPosition && ManifoldNee.TakesLight(light))
                    {
                        pstd.optional<LightBounds> bounds = light.Bounds();
                        if (bounds)
                        {
                            positions.Add(bounds.value().Centroid());
                        }
                    }
                }
                manifold.sms.bernsteinSolver = solver == "resultant" ? 1 : 0;
                manifold.sms.bernsteinPairBounds = pairBounds == "interval" ? 1 : 0;
                manifold.sms.bernsteinPairResolution = pairResolution;
                // (the receiver is given in world space)
                CameraTransform cameraTransform = camera.GetCameraTransform();
                manifold.sms.EnableBernstein(cameraTransform.RenderFromWorld(receiver[0]), cameraTransform.RenderFromWorld(receiver[1]),
                                             cameraTransform.RenderFromWorld(receiver[2]), resolution, positions);
            }
        }

        // The estimator of an integrator that owns it (the production volumes of "mlt"'s bidirectional estimators) takes the options of "sms"
        public void EnableManifold(ParameterDictionary parameters, Primitive aggregate, FileLoc loc)
        {
            ParseManifold(parameters, aggregate, loc);
            UseBidirectionalPdfs();
        }

        // A Markov chain evaluates a sample again and expects the same light: the seed cache changes what the solver finds from one evaluation to the
        // next, so the estimator of "mlt" has no cache
        public void MakeManifoldDeterministic()
        {
            if (manifold != null)
            {
                manifold.cache = null;
            }
        }

        // The transmittance of the segments of a specular chain, from `x0` through the vertices to `target`: the volumes of the framework answer
        // for each segment, and what stands in the way of a segment makes it zero
        protected SampledSpectrum ChainTransmittance(Services rs, VolumeContext ctx, Interaction x0, ManifoldChainVertex[] chain, int n,
                                                     Interaction target, out SampledSpectrum beamR)
        {
            beamR = new SampledSpectrum(1f);
            SampledSpectrum T = new SampledSpectrum(1f);
            BoundaryStack stack = rs.stack;
            Interaction origin = x0;
            for (int i = 0; i <= n; ++i)
            {
                Interaction next = i < n ? chain[i].surface.intr : target;
                SampledSpectrum segmentR;
                T *= ShadowTransmittance(rs, ctx, origin, next, stack, out segmentR, out BoundaryStack end);
                beamR *= segmentR;
                if (!T)
                {
                    return T;
                }
                stack = end;
                if (i < n)
                {
                    // (the surface of the chain is entered from the point that the light came from: the medium tracking decides from `wo` which side the segment leaves)
                    chain[i].surface.intr.wo = Normalize(origin.p() - next.p());
                }
                origin = next;
            }
            return T;
        }

        // The factor of a specular vertex for a path that arrives from `wiPrev` (the direction to the previous point of the path), in the
        // radiance mode: the Fresnel reflectance of a mirror, the transmittance over the square of the relative index of a dielectric (the
        // static EvalSpecularTransmission of LuxCore, with the convention of pbrt's DielectricBxDF). False for a total internal reflection.
        static bool SpecularFactor(ManifoldChainVertex vertex, Vector3f wiPrev, out SampledSpectrum factor)
        {
            factor = new SampledSpectrum(0f);
            ManifoldSurface surface = vertex.surface;
            Vector3f local = surface.bsdf.RenderToLocal(wiPrev);
            if (surface.conductor != null)
            {
                factor = FrComplex(AbsCosTheta(local), surface.conductor.Eta(), surface.conductor.K());
                return (bool)factor;
            }
            Float eta = surface.dielectric.Eta();
            Float cosTheta = CosTheta(local);
            if (surface.reflects)
            {
                // (the reflection of a dielectric: its Fresnel reflectance)
                Float R = FrDielectric(cosTheta, eta);
                factor = new SampledSpectrum(R);
                return R > 0;
            }
            Float etap = cosTheta > 0 ? eta : 1 / eta;
            Float sin2Theta = Math.Max((Float)0, 1 - cosTheta * cosTheta) / (etap * etap);
            if (sin2Theta >= 1)
            {
                return false;
            }
            Float T = 1 - FrDielectric(cosTheta, eta);
            factor = new SampledSpectrum(T / (etap * etap));
            return T > 0;
        }

        // Only the hero wavelength has the constraint: its bin carries the estimate, with the weight of the wavelengths that are not kept
        static SampledSpectrum KeepHero(SampledSpectrum value)
        {
            SampledSpectrum hero = new SampledSpectrum(0f);
            hero[0] = value[0] * NSpectrumSamples;
            return hero;
        }

        // The light of a point light, a spot light or a distant light that reaches the surface point `x0` through delta specular surfaces, in the place of
        // what the shadow ray could not find (`ctx.blocker` is the surface that stopped it). LuxCore tries one specular vertex first, and a chain
        // of 2 to maxSpecular vertices when that finds no solution. `pLight` is the density of the choice of the light. What it returns is what
        // SampleLd returns for a light that is visible (f L T / p, over the mean density of the wavelengths).
        // The number of specular vertices that a connection from the point may add to the path: the depth that the integrator leaves (the integrators
        // that limit the depth themselves have no budget to give)
        int ChainBudget(VolumeContext ctx)
        {
            return ctx.pathDepth > 0 ? maxDepth - ctx.pathDepth : int.MaxValue;
        }

        protected SampledSpectrum SampleLdThroughSpecular(Services rs, VolumeContext ctx, Interaction x0, BSDF bsdf, PhaseFunction phase, Light light, Float pLight,
                                                          LightLiSample ls)
        {
            SampledSpectrum none = new SampledSpectrum(0f);
            if (ChainBudget(ctx) < 1)
            {
                return none;
            }
            ManifoldStats.Count("entered");
            if (!ManifoldNee.TakesLight(light))
            {
                ManifoldStats.Count("entered-rejected");
                return none;
            }
            SurfaceInteraction blocker = ctx.blocker;
            Ray blockerRay = ctx.blockerRay;
            ManifoldEndpoint ep = new ManifoldEndpoint();
            bool lightIsDir = light.Type() == LightType.DeltaDirection || light.Type() == LightType.Infinite;
            ep.isDir = lightIsDir;
            if (lightIsDir)
            {
                ep.dir = Normalize(ls.wi);
                ep.pos = new Point3f(0, 0, 0);
            }
            else
            {
                ep.pos = ls.pLight.p();
                ep.dir = new Vector3f(0, 0, 0);
            }

            IntegratorManifoldTracer tracer = new IntegratorManifoldTracer(this, ctx.lambda);
            SampledWavelengths lambdaWork = ctx.lambda;
            BSDF blockerBsdf = blocker.material != null ? blocker.GetBSDF(blockerRay.d, ref lambdaWork, new ScratchBuffer()) : default;
            ManifoldSurface shadowSurface = ManifoldSurface.Create(blocker, blockerBsdf, ctx.lambda, lambdaWork);
            if (shadowSurface == null)
            {
                ManifoldStats.Count("blocker-not-specular");
                return none;
            }

            Point3f x0p = x0.p();
            Float etaVertex = shadowSurface.etaVertex;
            // The density of the sample: for a light at a position or a direction the one SampleLd gives, for an area light that of the point on its area
            // (the chain ends at that point, whatever the straight line to it did: SampleLd's density is per solid angle of the line)
            Float sampleDensity = pLight;
            if (light.Type() == LightType.Area)
            {
                Float pmf = ls.pdf > 0 ? pLight / ls.pdf : 0;
                sampleDensity = pmf * ls.pdf * AbsDot(ls.wi, ls.pLight.n) / DistanceSquared(x0p, ls.pLight.p());
            }
            // ("sms") The connections of one specular vertex are those of the walks of specular manifold sampling, from random seeds, with the factor of the
            // series; the chains of 2 or more vertices are those of the deterministic solver. Two estimators of two sets of paths: the estimate of the
            // production path tracer adds them, the connection of bdpt takes one (`manifoldFamily`) and its caller the other.
            bool smsObject = manifold.sms != null && manifold.sms.Knows(shadowSurface);
            if (smsObject && manifoldFamily == 0)
            {
                // (the chains of 2 or more vertices are the estimate of SampleLdSpecularChains, from every line, with the walks of the sampler)
                SampledSpectrum refracted = SampleLdSpecularManifoldSampling(rs, ctx, x0, bsdf, phase, light, sampleDensity, ls, ep, tracer, shadowSurface);
                if (shadowSurface.dielectric == null)
                {
                    return refracted;
                }
                // (the reflections of the dielectric are the paths of their own: the estimate of the same connection with the surface as a mirror)
                return refracted + SampleLdSpecularManifoldSampling(rs, ctx, x0, bsdf, phase, light, sampleDensity, ls, ep, tracer, shadowSurface.Reflecting());
            }
            if (manifold.sms != null && smsObject)
            {
                return none;
            }
            bool chainsOnly = false;
            // The seed cache: the cache is an accelerator of the choice of the basin, it never decides which root is found. A mirror takes the
            // vertex of the cache at once (it saves the trace of the seed); the glass solves from the line first (its basin is the reference one)
            // and consults the cache only as a rescue of a failure. The entries of the cache are of the endpoint, the occluder and the side that the
            // connection arrived at.
            ManifoldNee options = manifold;
            uint seedLightIndex = ManifoldNee.Identifier(light);
            uint seedMesh = ManifoldNee.Identifier(blocker.material) * 2u + (Dot(Normalize(blockerRay.d), blocker.n) > 0 ? 1u : 0u);
            if (chainsOnly)
            {
                goto chainPart;
            }
            uint seedKey = 0;
            uint failEvidence = 0;
            bool hasSeed = false;
            ManifoldVertex seedVertex = default;
            bool mirrorMode = shadowSurface.IsMirror();
            if (options.cache != null)
            {
                seedKey = ManifoldSeedCache.Key(seedLightIndex, seedMesh, blocker.p(), options.cellSize);
                if (options.cache.Lookup(seedKey, seedLightIndex, seedMesh, mirrorMode, out Point3f seedP, out Normal3f seedN, out failEvidence) &&
                    etaVertex == 1)
                {
                    hasSeed = ManifoldSolver.InitSeedVertex(seedP, seedN, etaVertex, out seedVertex);
                }
            }
            // A cell that failed twice gets a probe of a small budget: the outcome of a solve is nearly the same for the same cell
            int solveBudget = failEvidence >= 2u ? Math.Min(options.maxIterations, ManifoldSolver.FailProbeIterations) : options.maxIterations;

            bool solveOk = ManifoldSolver.SolveSingleVertex(tracer, x0, x0.time, ep, shadowSurface, etaVertex, solveBudget, hasSeed, seedVertex,
                                                           out ManifoldVertex vtx, out SurfaceInteraction finalIntr, out BSDF finalBsdf, out Float solvedG,
                                                           out Float solvedDet1, out Float solvedDet2);
            if (!solveOk && etaVertex != 1 && !hasSeed && options.cache != null &&
                options.cache.Lookup(seedKey, seedLightIndex, seedMesh, mirrorMode, out Point3f rescueP, out Normal3f rescueN, out uint unusedEvidence))
            {
                // The rescue of a failure: the entry is read again at the time of the failure (the solves of other threads keep storing)
                ManifoldSolver.InitSeedVertex(rescueP, rescueN, etaVertex, out ManifoldVertex rescueVertex);
                solveOk = ManifoldSolver.SolveSingleVertex(tracer, x0, x0.time, ep, shadowSurface, etaVertex, options.maxIterations, true, rescueVertex,
                                                           out vtx, out finalIntr, out finalBsdf, out solvedG, out solvedDet1, out solvedDet2);
            }
            ManifoldStats.Count(solveOk ? "single-solved" : "single-failed");
            if (solveOk)
            {
                ManifoldChainVertex[] single = new ManifoldChainVertex[1];
                single[0].v = vtx;
                single[0].etaVertex = etaVertex;
                single[0].dispersive = shadowSurface.dispersive;
                single[0].surface = shadowSurface.At(finalIntr, finalBsdf);
                SampledSpectrum lit = AssembleThroughSpecular(rs, ctx, x0, bsdf, phase, light, sampleDensity, ls, ep, single, 1, solvedG, true);
                if ((bool)lit)
                {
                    // The vertex is published as a seed only after the whole connection was valid: a vertex that solves and fails downstream lands
                    // its reuse in the same dead basin
                    if (options.cache != null)
                    {
                        options.cache.Store(seedKey, vtx.p, vtx.n, seedLightIndex, seedMesh, mirrorMode, ctx.throughput.Average());
                    }
                    return lit;
                }
            }
            else if (options.cache != null)
            {
                options.cache.RecordFail(seedKey, seedLightIndex, seedMesh, mirrorMode);
            }
            chainPart:
            if (options.maxSpecular <= 1)
            {
                return none;
            }

            // The single vertex solve found no solution (the light is not visible from that vertex since a second refracting face is in the way): the
            // chain of N vertices (a closed slab or a ball of glass). The two are different structures of the path, so they never add to the same path.
            ManifoldChainVertex[] chain = new ManifoldChainVertex[ManifoldSolver.MaxChainVertices];
            int maxVertices = Math.Min(options.maxSpecular, ManifoldSolver.MaxChainVertices);
            int n = ManifoldSolver.ChainDiscover(tracer, x0, x0.time, ep, shadowSurface, chain, maxVertices);
            ManifoldStats.Count("chain-discovered-" + n);
            if (n < 2)
            {
                return none;
            }
            // The evidence of the failures of the chains shares the table under a mesh index salted by the length of the chain
            uint chainMesh = seedMesh ^ ((uint)n << 24);
            uint chainKey = 0;
            uint chainEvidence = 0;
            if (options.cache != null)
            {
                chainKey = ManifoldSeedCache.Key(seedLightIndex, chainMesh, blocker.p(), options.cellSize);
                options.cache.Lookup(chainKey, seedLightIndex, chainMesh, false, out Point3f unusedP, out Normal3f unusedN, out chainEvidence);
            }
            int chainBudget = chainEvidence >= 2u ? Math.Min(options.maxIterations, ManifoldSolver.FailProbeIterations) : options.maxIterations;
            ManifoldJacobianBlock[] geoBlocks = new ManifoldJacobianBlock[ManifoldSolver.MaxChainVertices];
            bool chainSolved = ManifoldSolver.SolveChain(tracer, x0.time, x0p, ep, chain, n, chainBudget, out string failWhy, geoBlocks);
            if (!chainSolved)
            {
                // The seed from the other end (the walk from the light), aimed at the point of the blocker and at points along the tangent
                // toward x0
                Float[] aimShifts = new Float[] { 0f, 0.3f, 0.6f, -0.3f, 0.15f, 0.9f, -0.6f, 1.3f };
                for (int a = 0; a < aimShifts.Length && !chainSolved; ++a)
                {
                    ManifoldChainVertex[] chainEnd = new ManifoldChainVertex[ManifoldSolver.MaxChainVertices];
                    int nEnd = ManifoldSolver.ChainDiscoverFromEnd(tracer, x0, x0.time, ep, shadowSurface, chainEnd, maxVertices, aimShifts[a]);
                    if (nEnd >= 2 && ManifoldSolver.SolveChain(tracer, x0.time, x0p, ep, chainEnd, nEnd, chainBudget, out string failEnd, geoBlocks))
                    {
                        chain = chainEnd;
                        n = nEnd;
                        chainSolved = true;
                        ManifoldStats.Count("chain-solved-from-light-" + a);
                    }
                }
            }
            if (!chainSolved)
            {
                ManifoldStats.Count("chain-solve-fail-" + failWhy);
                if (options.cache != null)
                {
                    options.cache.RecordFail(chainKey, seedLightIndex, chainMesh, false);
                }
                return none;
            }
            if (!ManifoldSolver.ChainGeometricTerm(x0p, ep, chain, n, geoBlocks, out Float chainG, out string geoFail, tracer, x0.time))
            {
                ManifoldStats.Count("chain-geo-fail-" + geoFail);
                return none;
            }
            SampledSpectrum chainLit = AssembleThroughSpecular(rs, ctx, x0, bsdf, phase, light, sampleDensity, ls, ep, chain, n, chainG, false);
            ManifoldStats.Count((bool)chainLit ? "chain-ok" : "chain-assemble-reject");
            return chainLit;
        }

        // The connection of one vertex by unbiased specular manifold sampling (Algorithm 2 of the paper): the first walk finds the solution, the factor
        // K of AssembleThroughSpecular counts the walks that estimate 1 / p_k
        SampledSpectrum SampleLdSpecularManifoldSampling(Services rs, VolumeContext ctx, Interaction x0, BSDF bsdf, PhaseFunction phase, Light light,
                                                         Float sampleDensity, LightLiSample ls, ManifoldEndpoint ep, IntegratorManifoldTracer tracer,
                                                         ManifoldSurface shadowSurface)
        {
            SampledSpectrum none = new SampledSpectrum(0f);
            if (SampleLdExactSpecular(rs, ctx, x0, bsdf, phase, light, sampleDensity, ls, ep, tracer, shadowSurface, -1, shadowSurface.reflects && shadowSurface.dielectric != null,
                                      out SampledSpectrum exactLit))
            {
                return exactLit;
            }
            if (!shadowSurface.reflects && manifold.sms.SingleImpossible(tracer, new CasterKey(shadowSurface.intr.material, shadowSurface.intr.areaLight), x0, ep))
            {
                return none;
            }
            // (photon driven manifold sampling: the paths of the object that are not exact are those of the walks of the photons, in SampleLdSpecularChains)
            if (manifold.sms.PhotonWalks(shadowSurface))
            {
                return none;
            }
            // The solution of the straight line (the solve of manifold next event estimation, found with probability 1) has the factor 1 and no walks; the
            // walks are for the other solutions of the connection (a walk that ends on the solution of the line is a walk that found none of them)
            SampledSpectrum total = none;
            CasterKey lineKey = new CasterKey(shadowSurface.intr.material, shadowSurface.intr.areaLight);
            bool hasFirst = manifold.sms.FirstSolution(tracer, x0, ep, lineKey, shadowSurface.reflects, manifold.maxIterations, out ManifoldSurface lineSurface, out ManifoldVertex firstVertex,
                                                       out SurfaceInteraction firstIntr, out BSDF firstBsdf, out Float firstG, out Float firstSlack);
            if (hasFirst)
            {
                ManifoldChainVertex[] first = new ManifoldChainVertex[1];
                first[0].v = firstVertex;
                first[0].etaVertex = lineSurface.etaVertex;
                first[0].dispersive = lineSurface.dispersive;
                first[0].surface = lineSurface.At(firstIntr, firstBsdf);
                ctx.smsActive = true;
                ctx.smsBatch = false;
                ctx.smsChooser = 1;
                ctx.smsCaster = shadowSurface;
                ctx.smsEndpoint = ep;
                ctx.smsExact = true;
                total += AssembleThroughSpecular(rs, ctx, x0, bsdf, phase, light, sampleDensity, ls, ep, first, 1, firstG, true);
                ctx.smsExact = false;
            }
            if (manifold.sms.batch > 1)
            {
                return total + SampleLdBatchSpecularManifoldSampling(rs, ctx, x0, bsdf, phase, light, sampleDensity, ls, ep, tracer, shadowSurface, -1, false, hasFirst,
                                                                     firstVertex.p, firstSlack);
            }
            if (!manifold.sms.Walk(tracer, x0, ep, shadowSurface, manifold.maxIterations, rs, out ManifoldVertex vtx, out SurfaceInteraction finalIntr,
                                   out BSDF finalBsdf, out Float solvedG, out Float solvedDet1, out Float solvedDet2))
            {
                ManifoldStats.Count("sms-first-failed");
                return total;
            }
            if (hasFirst && manifold.sms.SameSolution(x0, firstVertex.p, Math.Max(firstSlack, ManifoldSolver.LastSolveSlack), vtx.p))
            {
                ManifoldStats.Count("sms-walk-on-first");
                return total;
            }
            ManifoldChainVertex[] single = new ManifoldChainVertex[1];
            single[0].v = vtx;
            single[0].etaVertex = shadowSurface.etaVertex;
            single[0].dispersive = shadowSurface.dispersive;
            single[0].surface = shadowSurface.At(finalIntr, finalBsdf);
            ctx.smsActive = true;
            ctx.smsBatch = false;
            ctx.smsChooser = 1;
            ctx.smsCaster = shadowSurface;
            ctx.smsEndpoint = ep;
            SampledSpectrum lit = AssembleThroughSpecular(rs, ctx, x0, bsdf, phase, light, sampleDensity, ls, ep, single, 1, solvedG, true);
            ManifoldStats.Count((bool)lit ? "sms-lit" : "sms-black");
            return total + lit;
        }

        // ("sms") The connection through an object whose mirror solutions are known exactly (a sphere or a cylinder, analyticmirror.cs): the sum over all the
        // solutions, each found with probability 1, so the factor of the series of walks is 1 and the estimate has no walks at all. The object is the one of the
        // surface of the line (`shadowSurface`) or the one chosen among all (`objectIndex`). False where the object's solutions are not known exactly.
        bool SampleLdExactSpecular(Services rs, VolumeContext ctx, Interaction x0, BSDF bsdf, PhaseFunction phase, Light light, Float sampleDensity,
                                   LightLiSample ls, ManifoldEndpoint ep, IntegratorManifoldTracer tracer, ManifoldSurface shadowSurface, int objectIndex,
                                   bool reflect, out SampledSpectrum lit)
        {
            lit = new SampledSpectrum(0f);
            CasterKey key = objectIndex >= 0 ? manifold.sms.KeyAt(objectIndex) : new CasterKey(shadowSurface.intr.material, shadowSurface.intr.areaLight);
            List<ManifoldSurface> surfaces = new List<ManifoldSurface>();
            List<ManifoldVertex> vertices = new List<ManifoldVertex>();
            List<SurfaceInteraction> intrs = new List<SurfaceInteraction>();
            List<BSDF> bsdfs = new List<BSDF>();
            List<Float> terms = new List<Float>();
            // (1 over the probability of a solution: 1 for the exact solutions, that of its triangle for the solutions of the Bernstein bounds)
            List<Float> factors = null;
            // (a closed object of triangles with both ends outside it has no path of one refraction: nothing to solve)
            if (!reflect && key.material is DielectricMaterial && manifold.sms.ClosedMeshOutside(key, x0, ep))
            {
                return true;
            }
            if (!manifold.sms.SolveExact(tracer, x0, ep, key, reflect, manifold.maxIterations, surfaces, vertices, intrs, bsdfs, terms))
            {
                // ("bernstein") The object is triangles, the light at a position and x0 on the receiver: the triangles of the cell of x0, sampled by
                // their bounds, and all the paths through each
                bool dielectricObject = key.material is DielectricMaterial;
                factors = new List<Float>();
                // (the mode of the reflection is the one of a dielectric: a mirror has its reflections in the other mode)
                if ((reflect && !dielectricObject) ||
                    !manifold.sms.SolveBernstein(tracer, x0, ep, key, reflect || !dielectricObject, reflect, manifold.maxIterations,
                                                 () => rs.GenerateRandomNumber(), surfaces, vertices, intrs, bsdfs, terms, factors))
                {
                    return false;
                }
            }
            if (surfaces.Count == 0)
            {
                ManifoldStats.Count("sms-first-failed");
                return true;
            }
            bool savedBalance = ctx.manifoldBalance;
            ctx.manifoldBalance = false;
            ctx.smsActive = true;
            ctx.smsBatch = false;
            ctx.smsExact = true;
            ctx.smsComplete = true;
            ctx.smsChooser = objectIndex >= 0 ? 1f / manifold.sms.casterCount : 1;
            ctx.smsEndpoint = ep;
            for (int i = 0; i < surfaces.Count; ++i)
            {
                ManifoldChainVertex[] single = new ManifoldChainVertex[1];
                single[0].v = vertices[i];
                single[0].etaVertex = surfaces[i].etaVertex;
                single[0].dispersive = surfaces[i].dispersive;
                single[0].surface = surfaces[i];
                ctx.smsCaster = surfaces[i];
                SampledSpectrum solution = AssembleThroughSpecular(rs, ctx, x0, bsdf, phase, light, sampleDensity, ls, ep, single, 1, terms[i], true);
                lit += factors != null ? solution * factors[i] : solution;
            }
            ctx.smsExact = false;
            ctx.manifoldBalance = savedBalance;
            ManifoldStats.Count((bool)lit ? "sms-exact-lit" : "sms-black");
            return true;
        }

        // The connection of one vertex by batch specular manifold sampling (Algorithms 2 to 4 of Hong et al.): the walks of the batch find the solutions, one
        // Bernoulli experiment estimates their reciprocal probabilities, the estimate is the mean over the batch of the contribution times LAST / O
        SampledSpectrum SampleLdBatchSpecularManifoldSampling(Services rs, VolumeContext ctx, Interaction x0, BSDF bsdf, PhaseFunction phase, Light light,
                                                              Float sampleDensity, LightLiSample ls, ManifoldEndpoint ep, IntegratorManifoldTracer tracer,
                                                              ManifoldSurface shadowSurface, int objectIndex, bool reflect, bool hasFirst, Point3f firstPoint,
                                                              Float firstSlack)
        {
            SampledSpectrum none = new SampledSpectrum(0f);
            List<ManifoldVertex> vertices = new List<ManifoldVertex>();
            List<SurfaceInteraction> intrs = new List<SurfaceInteraction>();
            List<BSDF> bsdfs = new List<BSDF>();
            List<Float> terms = new List<Float>();
            List<int> counts = new List<int>();
            Float chooser = 1;
            if (objectIndex >= 0)
            {
                // (no surface of the line bends the light: the object was chosen among all)
                chooser = 1f / manifold.sms.casterCount;
                manifold.sms.SampleBatchObject(tracer, x0, ep, objectIndex, reflect, ctx.lambda, manifold.maxIterations, rs, out shadowSurface, vertices, intrs, bsdfs, terms,
                                               counts);
            }
            else
            {
                manifold.sms.SampleBatch(tracer, x0, ep, shadowSurface, manifold.maxIterations, rs, vertices, intrs, bsdfs, terms, counts);
            }
            for (int i = vertices.Count - 1; i >= 0 && hasFirst; --i)
            {
                // (the solution of the line has its estimate already: the walks that ended on it found none of the others)
                if (manifold.sms.SameSolution(x0, firstPoint, firstSlack, vertices[i].p))
                {
                    vertices.RemoveAt(i);
                    intrs.RemoveAt(i);
                    bsdfs.RemoveAt(i);
                    terms.RemoveAt(i);
                    counts.RemoveAt(i);
                }
            }
            if (vertices.Count == 0 || shadowSurface == null)
            {
                ManifoldStats.Count("sms-first-failed");
                return none;
            }
            ctx.smsActive = true;
            ctx.smsChooser = chooser;
            ctx.smsBatch = true;
            ctx.smsCaster = shadowSurface;
            ctx.smsEndpoint = ep;
            // The solutions that carry light (a solution of no contribution needs no probability: the solutions that the experiment waits for are a function of
            // the sampling step alone), with the share of the connection in the paths of each (1 where no other strategy has them)
            PolarisedGather savedPolar = ctx.polar;
            ctx.polar = null;
            List<int> kept = new List<int>();
            List<Float> shares = new List<Float>();
            bool shared = false;
            for (int i = 0; i < vertices.Count; ++i)
            {
                ManifoldChainVertex[] probeChain = BatchChain(shadowSurface, vertices[i], intrs[i], bsdfs[i]);
                if ((bool)AssembleThroughSpecular(rs, ctx, x0, bsdf, phase, light, sampleDensity, ls, ep, probeChain, 1, terms[i], true))
                {
                    kept.Add(i);
                    shares.Add(ctx.smsShare);
                    shared |= ctx.smsShare < 1;
                }
            }
            ctx.polar = savedPolar;
            if (kept.Count == 0)
            {
                ManifoldStats.Count("sms-black");
                return none;
            }
            List<Point3f> solutions = new List<Point3f>();
            List<int> keptCounts = new List<int>();
            for (int j = 0; j < kept.Count; ++j)
            {
                solutions.Add(vertices[kept[j]].p);
                keptCounts.Add(counts[kept[j]]);
            }
            Float[] inverse = new Float[kept.Count];
            if (shared)
            {
                // (another strategy has the paths of some solution: the series of walks of each solution goes on with the probability of its share, and the walks of
                // the solutions are the same walks)
                manifold.sms.SharedTrials(tracer, x0, ep, shadowSurface, solutions, shares, manifold.maxIterations, rs, inverse);
            }
            else
            {
                manifold.sms.InverseProbabilities(tracer, x0, ep, shadowSurface, solutions, keptCounts, manifold.maxIterations, rs, inverse);
            }
            SampledSpectrum total = none;
            for (int j = 0; j < kept.Count; ++j)
            {
                int i = kept[j];
                // (the experiment of the walks that found a solution `counts[i]` times estimates its reciprocal probability; the series of its share estimates the
                // reciprocal of its density with the other strategies, for each walk that found it)
                Float scale = (Float)counts[i] * inverse[j] / manifold.sms.batch;
                total += AssembleThroughSpecular(rs, ctx, x0, bsdf, phase, light, sampleDensity, ls, ep, BatchChain(shadowSurface, vertices[i], intrs[i], bsdfs[i]), 1,
                                                 terms[i], true, scale);
            }
            ManifoldStats.Count((bool)total ? "sms-lit" : "sms-black");
            return total;
        }

        // Whether a surface of the straight line to the light is the one that the connection goes through. With specular manifold sampling: the first surface
        // of an object of the sampler (the other surfaces of the line, a diffuse one or the light itself in front of a point of its far side, do not matter
        // to the chain, which does not follow the line; whether they stop the chain is the visibility of its own segments). Without it: the surface that
        // stops the shadow ray.
        protected bool StopsLine(SurfaceInteraction intr, Vector3f d)
        {
            if (!ThinCoatMaterial.Blocks(intr, d))
            {
                return false;
            }
            return manifold == null || manifold.sms == null || manifold.sms.Knows(intr);
        }

        // The straight line from `origin` to the end `ep` (or along `direction`) has a surface that bends the light and that the solver models (the first, as
        // the estimates through the surfaces of the line take it), or none
        protected SurfaceInteraction StraightSpecularBlocker(Interaction origin, Vector3f direction, Float tMax, out Ray blockerRay)
        {
            // (a line to a point ends at the point: past a surface that does not stop it, the rest of the line is the ray to the point)
            bool toPoint = !std.isinf(tMax);
            Point3f target = origin.p() + direction;
            Ray ray = origin.SpawnRay(direction);
            blockerRay = ray;
            for (int guard = 0; guard < 64; ++guard)
            {
                pstd.optional<ShapeIntersection> si = Intersect(ray, tMax);
                if (!si)
                {
                    return null;
                }
                if (StopsLine(si.value().intr, ray.d))
                {
                    blockerRay = ray;
                    return si.value().intr;
                }
                ray = toPoint ? si.value().intr.SpawnRayTo(target) : si.value().intr.SpawnRay(direction);
            }
            return null;
        }

        // ("sms") The connection through one of the objects of the manifold where no surface of the line to the end bends the light: the object is chosen among all
        // with the same probability, and its surface comes from the first seed that meets it (the walks and the series are those of the connection through a
        // surface of the line, the estimate has the factor 1 over the probability of the choice)
        protected SampledSpectrum SampleLdUnblockedSpecular(Services rs, VolumeContext ctx, Interaction x0, BSDF bsdf, PhaseFunction phase, Light light, Float pLight,
                                                            LightLiSample ls)
        {
            SampledSpectrum none = new SampledSpectrum(0f);
            if (ChainBudget(ctx) < 1)
            {
                return none;
            }
            if (manifold == null || manifold.sms == null || manifold.sms.casterCount == 0 || !ManifoldNee.TakesLight(light))
            {
                return none;
            }
            ManifoldEndpoint ep = new ManifoldEndpoint();
            bool lightIsDir = light.Type() == LightType.DeltaDirection || light.Type() == LightType.Infinite;
            ep.isDir = lightIsDir;
            if (lightIsDir)
            {
                ep.dir = Normalize(ls.wi);
                ep.pos = new Point3f(0, 0, 0);
            }
            else
            {
                ep.pos = ls.pLight.p();
                ep.dir = new Vector3f(0, 0, 0);
            }
            Point3f x0p = x0.p();
            Float sampleDensity = pLight;
            if (light.Type() == LightType.Area)
            {
                Float pmf = ls.pdf > 0 ? pLight / ls.pdf : 0;
                sampleDensity = pmf * ls.pdf * AbsDot(ls.wi, ls.pLight.n) / DistanceSquared(x0p, ls.pLight.p());
            }
            IntegratorManifoldTracer tracer = new IntegratorManifoldTracer(this, ctx.lambda);
            int index = Math.Min((int)(rs.GenerateRandomNumber() * manifold.sms.casterCount), manifold.sms.casterCount - 1);
            // (the refractions and the reflections of a dielectric object are two sets of paths: the estimate of each)
            return SampleLdUnblockedMode(rs, ctx, x0, bsdf, phase, light, sampleDensity, ls, ep, tracer, index, false) +
                   SampleLdUnblockedMode(rs, ctx, x0, bsdf, phase, light, sampleDensity, ls, ep, tracer, index, true);
        }

        SampledSpectrum SampleLdUnblockedMode(Services rs, VolumeContext ctx, Interaction x0, BSDF bsdf, PhaseFunction phase, Light light, Float sampleDensity,
                                              LightLiSample ls, ManifoldEndpoint ep, IntegratorManifoldTracer tracer, int index, bool reflect)
        {
            SampledSpectrum none = new SampledSpectrum(0f);
            ctx.smsBatch = false;
            CasterKey key = manifold.sms.KeyAt(index);
            if (!reflect && manifold.sms.SingleImpossible(tracer, key, x0, ep))
            {
                return none;
            }
            // (the reflections of a smooth dielectric that is a sphere, a cylinder or flat are known exactly, as those of a mirror)
            if (SampleLdExactSpecular(rs, ctx, x0, bsdf, phase, light, sampleDensity, ls, ep, tracer, null, index, reflect, out SampledSpectrum exactLit))
            {
                return exactLit;
            }
            // (photon driven manifold sampling: the refractions and the reflections of mirrors that are not exact are the walks of the photons, in SampleLdSpecularChains)
            if (!reflect && manifold.sms.photonCount > 0)
            {
                return none;
            }
            // The solution that the solver finds from the seed aimed at the object (found with probability 1: no walks), then the walks for the others
            SampledSpectrum total = none;
            Float chooser = 1f / manifold.sms.casterCount;
            bool hasFirst = manifold.sms.FirstSolution(tracer, x0, ep, key, reflect, manifold.maxIterations, out ManifoldSurface aimSurface, out ManifoldVertex firstVertex,
                                                       out SurfaceInteraction firstIntr, out BSDF firstBsdf, out Float firstG, out Float firstSlack);
            if (hasFirst)
            {
                ManifoldChainVertex[] first = new ManifoldChainVertex[1];
                first[0].v = firstVertex;
                first[0].etaVertex = aimSurface.etaVertex;
                first[0].dispersive = aimSurface.dispersive;
                first[0].surface = aimSurface.At(firstIntr, firstBsdf);
                ctx.smsActive = true;
                ctx.smsChooser = chooser;
                ctx.smsCaster = aimSurface;
                ctx.smsEndpoint = ep;
                ctx.smsExact = true;
                total += AssembleThroughSpecular(rs, ctx, x0, bsdf, phase, light, sampleDensity, ls, ep, first, 1, firstG, true);
                ctx.smsExact = false;
                ManifoldStats.Count(reflect ? ((bool)total ? "sms-aimed-reflection-lit" : "sms-aimed-reflection-black") : ((bool)total ? "sms-aimed-refraction-lit" : "sms-aimed-refraction-black"));
            }
            else
            {
                ManifoldStats.Count(reflect ? "sms-aimed-reflection-none" : "sms-aimed-refraction-none");
            }
            if (manifold.sms.batch > 1)
            {
                return total + SampleLdBatchSpecularManifoldSampling(rs, ctx, x0, bsdf, phase, light, sampleDensity, ls, ep, tracer, null, index, reflect, hasFirst,
                                                                     firstVertex.p, firstSlack);
            }
            if (!manifold.sms.WalkObject(tracer, x0, ep, index, reflect, ctx.lambda, manifold.maxIterations, rs, out ManifoldSurface caster, out ManifoldVertex vtx,
                                         out SurfaceInteraction finalIntr, out BSDF finalBsdf, out Float solvedG, out Float solvedDet1, out Float solvedDet2))
            {
                ManifoldStats.Count("sms-first-failed");
                return total;
            }
            if (hasFirst && manifold.sms.SameSolution(x0, firstVertex.p, Math.Max(firstSlack, ManifoldSolver.LastSolveSlack), vtx.p))
            {
                ManifoldStats.Count("sms-walk-on-first");
                return total;
            }
            ManifoldChainVertex[] single = new ManifoldChainVertex[1];
            single[0].v = vtx;
            single[0].etaVertex = caster.etaVertex;
            single[0].dispersive = caster.dispersive;
            single[0].surface = caster.At(finalIntr, finalBsdf);
            ctx.smsActive = true;
            ctx.smsChooser = chooser;
            ctx.smsCaster = caster;
            ctx.smsEndpoint = ep;
            SampledSpectrum lit = AssembleThroughSpecular(rs, ctx, x0, bsdf, phase, light, sampleDensity, ls, ep, single, 1, solvedG, true);
            ManifoldStats.Count((bool)lit ? "sms-unblocked-lit" : "sms-black");
            return total + lit;
        }

        bool AllKnownChain(ManifoldChainVertex[] chain, int n)
        {
            for (int k = 0; k < n; ++k)
            {
                if (!manifold.sms.Knows(chain[k].surface))
                {
                    return false;
                }
            }
            return true;
        }

        static Point3f[] FoundOf(ManifoldChainVertex[] chain, int n)
        {
            Point3f[] found = new Point3f[n];
            for (int k = 0; k < n; ++k)
            {
                found[k] = chain[k].v.p;
            }
            return found;
        }

        // ("sms") Whether all the surfaces of a path's specular vertices are objects of the sampler's manifold
        bool AllKnown(List<SurfaceInteraction> walkIntr)
        {
            if (manifold == null || manifold.sms == null || walkIntr.Count == 0)
            {
                return false;
            }
            for (int k = 0; k < walkIntr.Count; ++k)
            {
                if (!manifold.sms.Knows(walkIntr[k]))
                {
                    return false;
                }
            }
            return true;
        }

        // ("sms") The connection through chains of 2 or more specular vertices, from every line to the light (a surface on it or not): one walk of the sampler
        // (the length of the chain and the first object chosen at random), the solved chain's estimate with the factor of the series of walks. The
        // paths of the chains are the set of their own: the sum of the estimates is the estimate of the connection.
        protected SampledSpectrum SampleLdSpecularChains(Services rs, VolumeContext ctx, Interaction x0, BSDF bsdf, PhaseFunction phase, Light light, Float pLight,
                                                         LightLiSample ls)
        {
            SampledSpectrum none = new SampledSpectrum(0f);
            if (manifold == null || manifold.sms == null || (manifold.maxSpecular < 2 && manifold.sms.photonCount == 0) || manifold.sms.casterCount == 0 ||
                !ManifoldNee.TakesLight(light))
            {
                return none;
            }
            ManifoldEndpoint ep = new ManifoldEndpoint();
            bool lightIsDir = light.Type() == LightType.DeltaDirection || light.Type() == LightType.Infinite;
            ep.isDir = lightIsDir;
            if (lightIsDir)
            {
                ep.dir = Normalize(ls.wi);
                ep.pos = new Point3f(0, 0, 0);
            }
            else
            {
                ep.pos = ls.pLight.p();
                ep.dir = new Vector3f(0, 0, 0);
            }
            Float sampleDensity = pLight;
            if (light.Type() == LightType.Area)
            {
                Float pmf = ls.pdf > 0 ? pLight / ls.pdf : 0;
                sampleDensity = pmf * ls.pdf * AbsDot(ls.wi, ls.pLight.n) / DistanceSquared(x0.p(), ls.pLight.p());
            }
            IntegratorManifoldTracer tracer = new IntegratorManifoldTracer(this, ctx.lambda);
            ManifoldChainVertex[] chain = new ManifoldChainVertex[ManifoldSolver.MaxChainVertices];
            bool photons = manifold.sms.photonCount > 0;
            int maxVertices = Math.Min(Math.Min(manifold.maxSpecular, ManifoldSolver.MaxChainVertices), ChainBudget(ctx));
            if (maxVertices < (photons ? 1 : 2))
            {
                return none;
            }
            SampledSpectrum total = new SampledSpectrum(0f);
            bool exactChains = manifold.sms.ChainsExact(tracer, maxVertices) || manifold.sms.PairsExact(tracer, x0, ep);
            bool savedBalance = ctx.manifoldBalance;
            if (exactChains)
            {
                // The chains of flat mirrors and at most one round mirror are summed over, each with the factor 1 (no walks); the connection is then complete
                // (the share of the strategy is in it), the walks of the other chains too
                List<ManifoldChainVertex[]> exactChainList = new List<ManifoldChainVertex[]>();
                List<int> exactLengths = new List<int>();
                List<Float> exactTerms = new List<Float>();
                manifold.sms.SolveExactChains(tracer, x0, ep, maxVertices, manifold.maxIterations, exactChainList, exactLengths, exactTerms);
                ctx.manifoldBalance = false;
                ctx.smsBatch = false;
                ctx.smsActive = true;
                ctx.smsComplete = true;
                ctx.smsChooser = 1;
                ctx.smsEndpoint = ep;
                ctx.smsExact = true;
                for (int i = 0; i < exactChainList.Count; ++i)
                {
                    ctx.smsCaster = exactChainList[i][0].surface;
                    total += AssembleThroughSpecular(rs, ctx, x0, bsdf, phase, light, sampleDensity, ls, ep, exactChainList[i], exactLengths[i], exactTerms[i], false);
                }
                ctx.smsExact = false;
                ManifoldStats.Count((bool)total ? "sms-exact-chain-lit" : "sms-exact-chain-black");
            }
            // (the walks of the photons also sample the paths of one vertex: the chains that are exact are not all there is)
            if (!(exactChains && !photons && manifold.sms.OnlyExactChains(tracer, x0, ep, maxVertices)) &&
                (photons ? manifold.sms.WalkPhoton(tracer, x0, ep, maxVertices, manifold.maxIterations, rs, chain, out int n, out Float chainG)
                         : manifold.sms.WalkChain(tracer, x0, ep, maxVertices, manifold.maxIterations, rs, chain, out n, out chainG)))
            {
                ctx.smsBatch = false;
                ctx.smsActive = true;
                ctx.smsChooser = 1;
                ctx.smsCaster = chain[0].surface;
                ctx.smsEndpoint = ep;
                SampledSpectrum lit = AssembleThroughSpecular(rs, ctx, x0, bsdf, phase, light, sampleDensity, ls, ep, chain, n, chainG, n == 1);
                ManifoldStats.Count((bool)lit ? "sms-chain-lit" : "sms-chain-black");
                total += lit;
            }
            if (exactChains)
            {
                ctx.manifoldBalance = savedBalance;
            }
            return total;
        }

        static ManifoldChainVertex[] BatchChain(ManifoldSurface shadowSurface, ManifoldVertex vtx, SurfaceInteraction finalIntr, BSDF finalBsdf)
        {
            ManifoldChainVertex[] single = new ManifoldChainVertex[1];
            single[0].v = vtx;
            single[0].etaVertex = shadowSurface.etaVertex;
            single[0].dispersive = shadowSurface.dispersive;
            single[0].surface = shadowSurface.At(finalIntr, finalBsdf);
            return single;
        }

        // The estimate of a solved chain: the checks of the mode of each vertex, the product of the specular factors, the light at the last vertex,
        // the transmittance of the segments, the scattering function at x0, the geometric term. `chain` has the solved vertices of the surfaces.
        SampledSpectrum AssembleThroughSpecular(Services rs, VolumeContext ctx, Interaction x0, BSDF bsdf, PhaseFunction phase, Light light, Float pLight,
                                                LightLiSample sampled, ManifoldEndpoint ep, ManifoldChainVertex[] chain, int n, Float geometricTerm, bool singleVertex,
                                                Float scale = 1)
        {
            SampledSpectrum none = new SampledSpectrum(0f);
            Point3f x0p = x0.p();
            if (!(geometricTerm > 0) || std.isnan(geometricTerm) || std.isinf(geometricTerm))
            {
                ManifoldStats.Count("asm-geo");
                return none;
            }
            Point3f[] pts = new Point3f[ManifoldSolver.MaxChainVertices + 2];
            pts[0] = x0p;
            for (int i = 0; i < n; ++i)
            {
                pts[i + 1] = chain[i].v.p;
            }
            pts[n + 1] = ep.pos;

            // Each vertex must have solved the mode that its material implies (a mirror reflects: the two segments stay on one side of the surface;
            // glass transmits: they are on opposite sides), and every specular factor must be valid at the solved configuration
            SampledSpectrum specProduct = new SampledSpectrum(1f);
            bool chainDispersive = false;
            for (int i = 0; i < n; ++i)
            {
                Vector3f wi = Normalize(pts[i] - pts[i + 1]);
                Vector3f wo = ep.isDir && i == n - 1 ? ep.dir : Normalize(pts[i + 2] - pts[i + 1]);
                Float cosI = Dot(chain[i].v.gn, wi);
                Float cosO = Dot(chain[i].v.gn, wo);
                bool refraction = cosI * cosO < 0;
                if (chain[i].surface.IsMirror())
                {
                    if (refraction)
                    {
                        ManifoldStats.Count("asm-mirror-side");
                return none;
                    }
                }
                else if (!refraction)
                {
                    // glass: only the refractions are handled (the reflection of a dielectric is out of the scope of the solver)
                    ManifoldStats.Count("asm-same-side");
                return none;
                }
                if (!SpecularFactor(chain[i], wi, out SampledSpectrum factor))
                {
                    ManifoldStats.Count("asm-spec-tir");
                return none;
                }
                specProduct *= factor;
                chainDispersive |= chain[i].dispersive;
            }
            if (!specProduct)
            {
                ManifoldStats.Count("asm-spec-black");
                return none;
            }

            // The light at the last vertex (a point light: its intensity over the squared distance; a distant light: its radiance)
            SurfaceInteraction last = chain[n - 1].surface.intr;
            bool areaLight = light.Type() == LightType.Area;
            bool infiniteLight = light.Type() == LightType.Infinite;
            LightLiSample lightSample;
            Float cosLight = 1;
            if (areaLight)
            {
                // the radiance of the sampled point towards the last vertex (its cosine is part of the measure of the area)
                Interaction y = sampled.pLight;
                Vector3f towardChain = Normalize(chain[n - 1].v.p - y.p());
                SampledSpectrum emitted = light.L(y.p(), y.n, y.uv, towardChain, ctx.lambda, x0.time);
                cosLight = AbsDot(towardChain, y.n);
                lightSample = new LightLiSample(emitted, -towardChain, 1, y);
            }
            else if (light.Type() == LightType.Infinite)
            {
                // the radiance of the light in the direction that the solved chain leaves in (the chain ends at the direction that was sampled)
                SampledSpectrum emitted = light.Le(new Ray(last.p(), ep.dir, x0.time), ctx.lambda);
                lightSample = new LightLiSample(emitted, ep.dir, 1, new Interaction(last.p() + ep.dir * (2 * manifold.sceneRadius), new MediumInterface()));
            }
            else
            {
                LightSampleContext lastContext = new LightSampleContext(last);
                pstd.optional<LightLiSample> ls2 = light.SampleLi(lastContext, new Point2f(0.5f, 0.5f), ctx.lambda, false);
                if (!ls2)
                {
                    ManifoldStats.Count("asm-light");
                    return none;
                }
                lightSample = ls2.value();
            }
            if (!(bool)lightSample.L || lightSample.pdf == 0)
            {
                ManifoldStats.Count("asm-light");
                return none;
            }
            SampledSpectrum beamR;
            SampledSpectrum T = ChainTransmittance(rs, ctx, x0, chain, n, lightSample.pLight, out beamR);
            if (!T)
            {
                ManifoldStats.Count("asm-blocked");
                return none;
            }

            // The scattering function at x0 towards the first vertex (with the cosine, as the ordinary estimate)
            Vector3f wiFirst = Normalize(chain[0].v.p - x0p);
            ctx.lastLightDirection = wiFirst;
            SampledSpectrum f = phase != null ? phase.pSpectral(x0.wo, wiFirst) : bsdf.f(x0.wo, wiFirst) * AbsDot(wiFirst, ((SurfaceInteraction)x0).shading.n);
            if (!f)
            {
                ManifoldStats.Count("asm-bsdf0");
                return none;
            }
            SampledSpectrum r = ctx.r * beamR;
            if (!r)
            {
                ManifoldStats.Count("asm-r");
                return none;
            }

            // The geometric term is the Jacobian from the directions at x0 to the position of the light: for a light at a position it carries the
            // conversion of the measure of the last segment, so what multiplies it is the intensity (the radiance of LuxCore's Illuminate without
            // the falloff); for a direction the term is in the space of the directions, and the radiance is what multiplies it
            Float measure = 1;
            if (!ep.isDir && !areaLight)
            {
                measure = DistanceSquared(ep.pos, chain[n - 1].v.p);
            }
            SampledSpectrum lit = f * specProduct * geometricTerm * lightSample.L * (measure * cosLight) * T / pLight / r.Average();
            if (areaLight || infiniteLight)
            {
                // The scattering function samples the same paths (its direction goes through the chain to the light): power heuristic of the two densities
                // over the area of the light (for a direction of an infinite light, the densities are of the direction that the chain leaves in)
                Float scatterDensity = (phase != null ? phase.PDF(x0.wo, wiFirst) : bsdf.PDF(x0.wo, wiFirst)) * ChainProbability(chain, n, pts) * geometricTerm * cosLight;
                Float lightDensityOfPath = infiniteLight ? InfiniteLightDensity(new LightSampleContext(x0), ep.dir) : pLight;
                ctx.manifoldScatterRatio = scatterDensity / lightDensityOfPath;
                if (ctx.smsActive)
                {
                    // the balance heuristic, whose reciprocal sum the series of the walks estimates (the share of this strategy for p_k = 1)
                    // (the density of the manifold's estimate has the choice of the object)
                    Float chosenDensity = lightDensityOfPath * ctx.smsChooser;
                    ctx.smsShare = scatterDensity > 0 ? chosenDensity / (chosenDensity + scatterDensity) : 1;
                }
                else if (!ctx.manifoldBalance)
                {
                    lit *= PowerHeuristic(1, lightDensityOfPath, 1, scatterDensity);
                }
            }
            if (ctx.smsActive)
            {
                lit /= ctx.smsChooser;
                if (!areaLight && !infiniteLight)
                {
                    ctx.smsShare = 1;
                    ctx.manifoldScatterRatio = 0;
                }
                if (ctx.eyeWeight != null)
                {
                    // (the bidirectional integrator: the share of the strategy among all the strategies of the path, those of the light subpaths too)
                    Float pathDensity = EffectiveDensity(light, ep, chain, n, pts, x0, lightSample.pLight, geometricTerm, ctx.lambda);
                    ctx.smsShare = pathDensity > 0 ? ctx.eyeWeight(pathDensity, ctx.manifoldScatterRatio, chain[0].surface.intr, ctx.smsChooser, n) : 0;
                }
                if (!ctx.manifoldBalance)
                {
                    lit *= ctx.smsShare;
                }
                if (ctx.smsBatch)
                {
                    lit *= scale;
                }
                else if (ctx.smsExact)
                {
                    // (the solution is one of those that the connection sums over, each found with probability 1: K = 1)
                }
                else if (!ctx.manifoldBalance)
                {
                    IntegratorManifoldTracer smsTracer = new IntegratorManifoldTracer(this, ctx.lambda);
                    lit *= manifold.sms.CountTrials(smsTracer, x0, ep, ctx.smsCaster, FoundOf(chain, n), ctx.smsShare, manifold.maxIterations, rs,
                                                    Math.Min(Math.Min(manifold.maxSpecular, ManifoldSolver.MaxChainVertices), ChainBudget(ctx)));
                }
                else
                {
                    // (the weight of the strategy is known to the integrator that combines them: it takes the walks of the series after it)
                    smsPendingFound = FoundOf(chain, n);
                }
            }
            if (chainDispersive)
            {
                lit = KeepHero(lit);
            }
            if (!lit)
            {
                ManifoldStats.Count("asm-lit-black");
                return none;
            }
            rs.NoteLayer(light.layer, lit);
            ctx.manifoldFirst = chain[0].surface.intr;
            ctx.manifoldChain = n;
            ctx.manifoldDensity = EffectiveDensity(light, ep, chain, n, pts, x0, lightSample.pLight, geometricTerm, ctx.lambda);
            if (ctx.polar != null)
            {
                RecordPolarised(ctx, x0, bsdf, phase, light, lightSample, ep, chain, n, pts, wiFirst, lit);
            }
            return lit;
        }

        // The probability that the scattering functions along the chain give its events to a path that arrives at them: a dielectric refracts with the
        // transmittance (the sampling picks the refraction with T / (R + T)), a conductor reflects always
        static Float ChainProbability(ManifoldChainVertex[] chain, int n, Point3f[] pts)
        {
            Float probability = 1;
            for (int i = 0; i < n; ++i)
            {
                if (!chain[i].surface.IsMirror())
                {
                    Vector3f wi = Normalize(pts[i] - pts[i + 1]);
                    Float cosTheta = CosTheta(chain[i].surface.bsdf.RenderToLocal(wi));
                    probability *= 1 - FrDielectric(cosTheta, chain[i].surface.dielectric.Eta());
                }
                else if (chain[i].surface.reflects)
                {
                    // (the sampling of a dielectric picks its reflection with R / (R + T))
                    Vector3f wi = Normalize(pts[i] - pts[i + 1]);
                    Float cosTheta = CosTheta(chain[i].surface.bsdf.RenderToLocal(wi));
                    probability *= FrDielectric(cosTheta, chain[i].surface.dielectric.Eta());
                }
            }
            return probability;
        }

        // The weight of a path of the scattering function that went from the point `origin` through the delta surfaces `walk` to the area light `hit`: when
        // the manifold next event estimation of the point reaches the same path (the straight line to the point of the light is stopped by a surface
        // that it solves), the two share it by the power heuristic; else the path weighs 1.
        // The weight of a path of the scattering function that went from the point `origin` through the delta surfaces `walk` to the area light `hit`: when
        // the manifold next event estimation of the point reaches the same path they share it by the power heuristic; else the path weighs 1.
        protected Float ManifoldHitWeight(VolumeContext ctx, Interaction origin, Float originPdf, List<SurfaceInteraction> walkIntr, List<BSDF> walkBsdf,
                                          SurfaceInteraction hit, Light light, SampledWavelengths lambda)
        {
            if (Environment.GetEnvironmentVariable("MAGI_MNEE_NOHITWEIGHT") != null)
            {
                return 1;
            }
            if (!ManifoldPairDensities(origin, originPdf, walkIntr, walkBsdf, hit, light, lambda, out Float scatterDensity, out Float lightDensity))
            {
                return 1;
            }
            if (smsHitPending)
            {
                Services rs = NewServices(null, default, new RNG(Hash(origin.p()), Hash(hit.p())));
                return SmsHitWeight(origin, scatterDensity, lightDensity, lambda, rs, ctx.chainBudget);
            }
            return PowerHeuristic(1, scatterDensity, 1, lightDensity);
        }

        // The ratio of the densities of the manifold's estimate and of the camera subpath, for the camera subpath that ends on an area light after delta
        // surfaces (0 where the estimate does not reach the path): what the weight of that strategy has besides the strategies of the walks
        public Float ManifoldUnidirectionalRatio(Vertex[] cameraVertices, int t, SampledWavelengths lambda)
        {
            unidirectionalDensity = 0;
            smsHitPending = false;
            smsHitChooser = 1;
            if (manifold == null || t < 3)
            {
                return 0;
            }
            Vertex hitVertex = cameraVertices[t - 1];
            if (hitVertex.type == VertexType.Light && hitVertex.ei != null && hitVertex.ei.light == null && soleInfiniteLight != null)
            {
                return ManifoldUnidirectionalRatioInfinite(cameraVertices, t, lambda);
            }
            if (hitVertex.type != VertexType.Surface || hitVertex.si.areaLight == null || hitVertex.si.areaLight.Type() != LightType.Area)
            {
                return 0;
            }
            int j = t - 2;
            List<SurfaceInteraction> walkIntr = new List<SurfaceInteraction>();
            List<BSDF> walkBsdf = new List<BSDF>();
            while (j >= 1 && cameraVertices[j].delta && cameraVertices[j].type == VertexType.Surface)
            {
                walkIntr.Insert(0, cameraVertices[j].si);
                walkBsdf.Insert(0, cameraVertices[j].bsdf);
                --j;
            }
            Vertex x0 = cameraVertices[j];
            bool x0InMedium = x0.type == VertexType.Medium && x0.mi != null && x0.mi.phase != null;
            if (j < 1 || x0.delta || walkIntr.Count == 0 || (!x0InMedium && (x0.type != VertexType.Surface || x0.bsdf == null)))
            {
                return 0;
            }
            Vector3f wi = Normalize(cameraVertices[j + 1].p() - x0.p());
            Float originPdf = x0InMedium ? x0.mi.phase.PDF(x0.mi.wo, wi) : x0.bsdf.PDF(x0.si.wo, wi);
            if (!ManifoldPairDensities(x0.GetInteraction(), originPdf, walkIntr, walkBsdf, hitVertex.si, hitVertex.si.areaLight, lambda, out Float scatterDensity,
                                       out Float lightDensity))
            {
                return 0;
            }
            unidirectionalFirst = walkIntr[0];
            unidirectionalDensity = pairEffectiveDensity;
            unidirectionalIndex = j;
            unidirectionalLight = hitVertex.si.areaLight;
            return lightDensity / scatterDensity;
        }

        // The path of a camera subpath that left the scene through the delta surfaces to the infinite light: the density of the scattering function at x0 over
        // that of the connection from x0 (as ManifoldUnidirectionalRatio for an area light)
        Float ManifoldUnidirectionalRatioInfinite(Vertex[] cameraVertices, int t, SampledWavelengths lambda)
        {
            int j = t - 2;
            List<SurfaceInteraction> walkIntr = new List<SurfaceInteraction>();
            List<BSDF> walkBsdf = new List<BSDF>();
            while (j >= 1 && cameraVertices[j].delta && cameraVertices[j].type == VertexType.Surface)
            {
                walkIntr.Insert(0, cameraVertices[j].si);
                walkBsdf.Insert(0, cameraVertices[j].bsdf);
                --j;
            }
            Vertex x0 = cameraVertices[j];
            bool x0InMedium = x0.type == VertexType.Medium && x0.mi != null && x0.mi.phase != null;
            if (j < 1 || x0.delta || walkIntr.Count == 0 || (!x0InMedium && (x0.type != VertexType.Surface || x0.bsdf == null)))
            {
                return 0;
            }
            Vector3f direction = Normalize(cameraVertices[t - 1].p() - cameraVertices[t - 2].p());
            Vector3f wi = Normalize(cameraVertices[j + 1].p() - x0.p());
            Float originPdf = x0InMedium ? x0.mi.phase.PDF(x0.mi.wo, wi) : x0.bsdf.PDF(x0.si.wo, wi);
            if (!ManifoldPairDensitiesInfinite(x0.GetInteraction(), originPdf, walkIntr, walkBsdf, direction, soleInfiniteLight, lambda, out Float scatterDensity, out Float lightDensity))
            {
                return 0;
            }
            unidirectionalFirst = walkIntr[0];
            unidirectionalDensity = pairEffectiveDensity;
            unidirectionalIndex = j;
            unidirectionalLight = soleInfiniteLight;
            return lightDensity / scatterDensity;
        }

        // Whether the solver of the manifold estimate, from `origin` to the end point `ep`, finds the chain that has the points `pts` (the walk of the scattering
        // function that reached the light through the same surfaces): the estimate has the density of that path only where it does
        // Whether a surface that blocks stands between the solved vertex and the endpoint (the estimate then goes on to the chain)
        bool SingleVertexBlocked(SurfaceInteraction vertex, ManifoldEndpoint ep, Float time)
        {
            Vector3f direction = ep.isDir ? ep.dir : ep.pos - vertex.p();
            Float tMax = ep.isDir ? Infinity : 1 - ShadowEpsilon;
            Ray ray = vertex.SpawnRay(direction);
            for (int guard = 0; guard < 16; ++guard)
            {
                pstd.optional<ShapeIntersection> si = Intersect(ray, tMax);
                if (!si)
                {
                    return false;
                }
                if (ThinCoatMaterial.Blocks(si.value().intr, ray.d))
                {
                    return true;
                }
                ray = si.value().intr.SpawnRay(direction);
            }
            return false;
        }

        // The connection from a vertex to a point is stopped by a specular surface: where the manifold next event estimation takes the connection over
        // (a light that the vertex sees straight is not the manifold's, whatever chain would reach it too)
        bool BlockedBySpecular(Interaction vertex, Point3f target)
        {
            Vector3f direction = target - vertex.p();
            Ray ray = vertex.SpawnRay(direction);
            for (int guard = 0; guard < 16; ++guard)
            {
                pstd.optional<ShapeIntersection> si = Intersect(ray, 1 - ShadowEpsilon);
                if (!si)
                {
                    return false;
                }
                if (ThinCoatMaterial.Blocks(si.value().intr, ray.d))
                {
                    Material material = si.value().intr.material;
                    return material != null && (material is DielectricMaterial || material.GetType().Name == "ConductorMaterial");
                }
                ray = si.value().intr.SpawnRay(direction);
            }
            return false;
        }

        // ("sms") The point of an area light for the connections of the sampler: over the whole area of the light, as specular manifold sampling takes it (the
        // chain ends at the point and the light leaves it towards the last vertex of the chain: a point that the origin does not face, or that another part
        // of the light hides from it, lights the origin through the chain all the same; the sampling of the light from the origin never gives those points).
        // The sample has the form of SampleLi's, its density per solid angle of the straight line, as the connections take it.
        public bool SampleSpecularLightPoint(Light light, Interaction origin, Point2f u, SampledWavelengths lambda, out LightLiSample sample)
        {
            sample = default;
            pstd.optional<LightLeSample> emitted = light.SampleLe(u, new Point2f(0.25f, 0.5f), ref lambda, origin.time);
            if (!emitted || !emitted.value().intr || !(emitted.value().pdfPos > 0))
            {
                return false;
            }
            Interaction y = emitted.value().intr.value();
            Vector3f toLight = y.p() - origin.p();
            Float distanceSquared = LengthSquared(toLight);
            if (!(distanceSquared > 0))
            {
                return false;
            }
            Vector3f wi = toLight / std.sqrt(distanceSquared);
            Float cosLight = AbsDot(wi, y.n);
            if (!(cosLight > 0))
            {
                return false;
            }
            Float density = emitted.value().pdfPos * distanceSquared / cosLight;
            if (std.isinf(density) || !(density > 0))
            {
                return false;
            }
            sample = new LightLiSample(new SampledSpectrum(1f), wi, density, y);
            return true;
        }

        // ("sms") The light that reaches `x0` through the surfaces that bend it: one light, chosen by power whatever the point is, and its sample (for an area
        // light the point of SampleSpecularLightPoint; for a light at a position that does not light the point straight, the position alone). The connection
        // goes through the object of the straight line to the sample where the line has one, through an object chosen among all where it has none; the
        // chains of 2 or more vertices are taken from every line.
        protected SampledSpectrum SampleLdSpecular(Services rs, VolumeContext ctx, Interaction x0, BSDF bsdf, PhaseFunction phase, LightSampleContext lightContext,
                                                   Float uChoice, Point2f u, bool allowIncomplete)
        {
            SampledSpectrum total = new SampledSpectrum(0f);
            pstd.optional<SampledLight> chosen = specularLightSampler.Sample(uChoice);
            if (!chosen || !ManifoldNee.TakesLight(chosen.value().light))
            {
                return total;
            }
            Light light = chosen.value().light;
            LightLiSample ls;
            if (light.Type() == LightType.Area)
            {
                if (!SampleSpecularLightPoint(light, x0, u, ctx.lambda, out ls))
                {
                    return total;
                }
            }
            else
            {
                pstd.optional<LightLiSample> sampled = light.SampleLi(lightContext, u, ctx.lambda, allowIncomplete);
                if (sampled)
                {
                    ls = sampled.value();
                }
                else if (!SpecularPositionSample(light, x0, out ls))
                {
                    return total;
                }
            }
            if (!(ls.pdf > 0))
            {
                return total;
            }
            Float pLight = chosen.value().p * ls.pdf;
            bool toInfinity = light.Type() == LightType.DeltaDirection || light.Type() == LightType.Infinite;
            Vector3f lineDirection = toInfinity ? Normalize(ls.wi) : ls.pLight.p() - x0.p();
            SurfaceInteraction lineBlocker = StraightSpecularBlocker(x0, lineDirection, toInfinity ? Infinity : 1 - ShadowEpsilon, out Ray lineRay);
            if (lineBlocker == null)
            {
                total += SampleLdUnblockedSpecular(rs, ctx, x0, bsdf, phase, light, pLight, ls);
            }
            else
            {
                ctx.blocker = lineBlocker;
                ctx.blockerRay = lineRay;
                total += SampleLdThroughSpecular(rs, ctx, x0, bsdf, phase, light, pLight, ls);
                ctx.blocker = null;
            }
            if (manifold.maxSpecular > 1 || manifold.sms.photonCount > 0)
            {
                VolumeContext chainCtx = new VolumeContext();
                chainCtx.lambda = ctx.lambda;
                chainCtx.time = ctx.time;
                chainCtx.r = ctx.r;
                chainCtx.P = ctx.P;
                chainCtx.medium = ctx.medium;
                chainCtx.polar = ctx.polar;
                chainCtx.mayScatter = ctx.mayScatter;
                chainCtx.mayScatterTwice = ctx.mayScatterTwice;
                chainCtx.pathDepth = ctx.pathDepth;
                total += SampleLdSpecularChains(rs, chainCtx, x0, bsdf, phase, light, pLight, ls);
            }
            return total;
        }

        // The probability with which the connections of the sampler choose the light (without the sampler: that of the light sampler at the point)
        protected Float SpecularLightPmf(LightSampleContext context, Light light)
        {
            return manifold != null && manifold.sms != null ? specularLightSampler.PMF(light) : pointLightSampler.PMF(context, light);
        }

        // ("sms") A light at a position that does not light `origin` straight (a point outside the cone of a spot, a black direction of a goniometric light) has
        // no sample of SampleLi, and lights the point through a chain all the same: the sample of the position alone, without light (the chain has the
        // light that leaves the position towards its last vertex)
        public bool SpecularPositionSample(Light light, Interaction origin, out LightLiSample sample)
        {
            sample = default;
            if (light.Type() != LightType.DeltaPosition || !ManifoldNee.TakesLight(light))
            {
                return false;
            }
            pstd.optional<LightBounds> bounds = light.Bounds();
            if (!bounds)
            {
                return false;
            }
            Point3f position = bounds.value().Centroid();
            Vector3f toLight = position - origin.p();
            if (!(LengthSquared(toLight) > 0))
            {
                return false;
            }
            sample = new LightLiSample(new SampledSpectrum(0f), Normalize(toLight), 1, new Interaction(position, new MediumInterface()));
            return true;
        }

        // The density by area with which the connections of the sampler take the point `y` of an area light
        Float SpecularLightPointDensity(Light light, Interaction y, Vector3f leaving)
        {
            Float pdfPos = 0, pdfDir = 0;
            light.PDF_Le(y, leaving, &pdfPos, &pdfDir);
            return pdfPos;
        }

        bool ManifoldReproduces(IntegratorManifoldTracer tracer, Interaction origin, ManifoldEndpoint ep, ManifoldSurface shadowSurface, Point3f[] pts, int n)
        {
            ManifoldNee options = manifold;
            Float tolerance = 2e-3f * (1 + Distance(pts[0], pts[n + 1]));
            Point3f x0p = origin.p();
            Float etaVertex = shadowSurface.etaVertex;
            // (with specular manifold sampling the paths of one vertex are its own: the chains are the set that the deterministic solver has)
            bool singleOk = false;
            ManifoldVertex vtx = default;
            SurfaceInteraction finalIntr = default;
            if (options.sms == null || !options.sms.Knows(shadowSurface))
            {
                singleOk = ManifoldSolver.SolveSingleVertex(tracer, origin, origin.time, ep, shadowSurface, etaVertex, options.maxIterations, false, default,
                                                            out vtx, out finalIntr, out BSDF finalBsdf, out Float solvedG, out Float solvedDet1, out Float solvedDet2);
            }
            if (singleOk && !SingleVertexBlocked(finalIntr, ep, origin.time))
            {
                // (the estimate takes the single vertex whenever it solves and the segment from it to the light is free)
                return n == 1 && Distance(vtx.p, pts[1]) <= tolerance;
            }
            if (n < 2 || options.maxSpecular <= 1)
            {
                return false;
            }
            int maxVertices = Math.Min(options.maxSpecular, ManifoldSolver.MaxChainVertices);
            ManifoldJacobianBlock[] geoBlocks = new ManifoldJacobianBlock[ManifoldSolver.MaxChainVertices];
            ManifoldChainVertex[] chain = new ManifoldChainVertex[ManifoldSolver.MaxChainVertices];
            int found = ManifoldSolver.ChainDiscover(tracer, origin, origin.time, ep, shadowSurface, chain, maxVertices);
            bool solved = found >= 2 && ManifoldSolver.SolveChain(tracer, origin.time, x0p, ep, chain, found, options.maxIterations, out string why, geoBlocks);
            if (!solved)
            {
                Float[] aimShifts = new Float[] { 0f, 0.3f, 0.6f, -0.3f, 0.15f, 0.9f, -0.6f, 1.3f };
                for (int a = 0; a < aimShifts.Length && !solved; ++a)
                {
                    ManifoldChainVertex[] chainEnd = new ManifoldChainVertex[ManifoldSolver.MaxChainVertices];
                    int nEnd = ManifoldSolver.ChainDiscoverFromEnd(tracer, origin, origin.time, ep, shadowSurface, chainEnd, maxVertices, aimShifts[a]);
                    if (nEnd >= 2 && ManifoldSolver.SolveChain(tracer, origin.time, x0p, ep, chainEnd, nEnd, options.maxIterations, out string whyEnd, geoBlocks))
                    {
                        chain = chainEnd;
                        found = nEnd;
                        solved = true;
                    }
                }
            }
            if (!solved || found != n)
            {
                return false;
            }
            for (int k = 0; k < n; ++k)
            {
                if (Distance(chain[k].v.p, pts[k + 1]) > tolerance)
                {
                    return false;
                }
            }
            return true;
        }

        // (the density that the light subpath has for the origin through the chain of the last ManifoldPairDensities: the share of the light side strategy)
        [ThreadStatic] protected static Float pairEffectiveDensity;
        // ("sms") The last pair of densities is of a path that specular manifold sampling samples too: the object, the end and the vertex of the path
        [ThreadStatic] protected static bool smsHitPending;
        [ThreadStatic] protected static ManifoldSurface smsHitCaster;
        [ThreadStatic] protected static ManifoldEndpoint smsHitEndpoint;
        [ThreadStatic] protected static Point3f[] smsHitFound;
        // (the probability that the connection chose the object of the path: 1 for a line that has a surface that bends the light)
        [ThreadStatic] public static Float smsHitChooser;
        [ThreadStatic] public static SurfaceInteraction unidirectionalFirst;
        [ThreadStatic] public static Float unidirectionalDensity;
        [ThreadStatic] public static int unidirectionalIndex;
        [ThreadStatic] public static Light unidirectionalLight;

        protected bool ManifoldPairDensities(Interaction origin, Float originPdf, List<SurfaceInteraction> walkIntr, List<BSDF> walkBsdf,
                                             SurfaceInteraction hit, Light light, SampledWavelengths lambda, out Float scatterDensity, out Float lightDensity)
        {
            scatterDensity = 0;
            lightDensity = 0;
            ManifoldStats.Count("pair-called");
            int n = walkIntr.Count;
            if (manifold == null || n < 1 || n > manifold.maxSpecular || light == null || !ManifoldNee.TakesLight(light) || light.Type() != LightType.Area ||
                !(originPdf > 0))
            {
                ManifoldStats.Count("pair-fail-1");
                return false;
            }
            // the straight line from the origin to the point of the light: stopped by a surface that the solver models
            Point3f y = hit.p();
            Interaction target = hit;
            Ray ray = origin.SpawnRayTo(target);
            SurfaceInteraction blocker = null;
            for (int guard = 0; guard < 64; ++guard)
            {
                pstd.optional<ShapeIntersection> si = Intersect(ray, 1 - ShadowEpsilon);
                if (!si)
                {
                    break;
                }
                if (StopsLine(si.value().intr, ray.d))
                {
                    blocker = si.value().intr;
                    break;
                }
                ray = si.value().intr.SpawnRayTo(target);
            }
            // ("sms") No surface of the line bends the light: the connection chose the object among all, and the path is the one of the vertex of the walk
            // ("sms") A chain of 2 or more vertices on objects of the sampler is the estimate of SampleLdSpecularChains, whatever the straight line has
            bool smsChain = n >= 2 && AllKnown(walkIntr);
            bool unblockedLine = false;
            if (smsChain)
            {
                blocker = walkIntr[0];
                unblockedLine = true;
            }
            else if (blocker == null)
            {
                if (manifold.sms == null || n != 1 || manifold.sms.casterCount == 0)
                {
                    ManifoldStats.Count("pair-fail-2");
                    return false;
                }
                blocker = walkIntr[0];
                unblockedLine = true;
            }
            SampledWavelengths lambdaWork = lambda;
            BSDF blockerBsdf = unblockedLine ? walkBsdf[0] : blocker.material != null ? blocker.GetBSDF(ray.d, ref lambdaWork, new ScratchBuffer()) : default;
            ManifoldSurface shadowSurface = ManifoldSurface.Create(blocker, blockerBsdf, lambda, lambdaWork);
            if (shadowSurface == null)
            {
                ManifoldStats.Count("pair-fail-3");
                return false;
            }
            ManifoldChainVertex[] chain = new ManifoldChainVertex[ManifoldSolver.MaxChainVertices];
            Point3f[] pts = new Point3f[ManifoldSolver.MaxChainVertices + 2];
            pts[0] = origin.p();
            for (int k = 0; k < n; ++k)
            {
                ManifoldSurface surface = ManifoldSurface.Create(walkIntr[k], walkBsdf[k], lambda, lambda);
                if (!ManifoldSolver.ChainVertexInit(surface, out chain[k]))
                {
                    ManifoldStats.Count("pair-fail-4");
                    return false;
                }
                pts[k + 1] = walkIntr[k].p();
            }
            pts[n + 1] = y;
            for (int k = 0; k < n; ++k)
            {
                Float cosI = Dot(chain[k].v.gn, Normalize(pts[k] - pts[k + 1]));
                Float cosO = Dot(chain[k].v.gn, Normalize(pts[k + 2] - pts[k + 1]));
                if (n == 1)
                {
                    // (a path that reflected at a dielectric is the connection of its reflection)
                    chain[k].surface = chain[k].surface.ForSides(cosI * cosO);
                    chain[k].etaVertex = chain[k].surface.etaVertex;
                    chain[k].v.eta = chain[k].etaVertex;
                    chain[k].dispersive = chain[k].surface.dispersive;
                }
                if (chain[k].surface.IsMirror() ? cosI * cosO <= 0 : cosI * cosO >= 0)
                {
                    ManifoldStats.Count("pair-fail-5");
                    return false;
                }
            }
            ManifoldEndpoint ep = new ManifoldEndpoint();
            ep.pos = y;
            IntegratorManifoldTracer tracer = new IntegratorManifoldTracer(this, lambda);
            if (!ManifoldSolver.ChainGeometry(tracer, origin.time, origin.p(), ep, chain, n, out Float geometricTerm))
            {
                ManifoldStats.Count("pair-fail-6");
                return false;
            }
            Vector3f towardHit = Normalize(y - pts[n]);
            Float cosLight = AbsDot(towardHit, hit.n);
            scatterDensity = originPdf * ChainProbability(chain, n, pts) * geometricTerm * cosLight;
            LightSampleContext lightContext = new LightSampleContext(origin);
            Vector3f straight = Normalize(y - origin.p());
            Float pmf = SpecularLightPmf(lightContext, light);
            lightDensity = manifold.sms != null
                ? pmf * SpecularLightPointDensity(light, hit, -towardHit)
                : pmf * light.PDF_Li(lightContext, straight, allowIncompletePdf) * AbsDot(straight, hit.n) / DistanceSquared(origin.p(), y);
            // The estimate of the manifold shares the path only where its solver, run from the origin to this point of the light, finds this very chain
            pairEffectiveDensity = EffectiveDensity(light, ep, chain, n, pts, origin, hit, geometricTerm, lambda);
            smsHitPending = false;
            // (photon driven manifold sampling: the paths of one vertex that the walks of the photons sample, from every line, whatever object the line met)
            bool photonSingle = n == 1 && manifold.sms != null && manifold.sms.photonCount > 0 && manifold.sms.Knows(chain[0].surface) &&
                                manifold.sms.PhotonPath(tracer, origin, ep, chain[0].surface, pts[1]);
            if (manifold.sms != null && (smsChain || photonSingle || (n == 1 && manifold.sms.Knows(shadowSurface))))
            {
                // Specular manifold sampling takes the connections of one vertex, on the object that the line met: it samples this path with the probability
                // p_k that the series of walks estimates
                if (!photonSingle && !ManifoldSolver.SameObject(walkIntr[0], shadowSurface.intr))
                {
                    ManifoldStats.Count("pair-fail-7");
                    return false;
                }
                smsHitPending = true;
                smsHitCaster = photonSingle ? chain[0].surface : n == 1 && chain[0].surface.reflects ? shadowSurface.Reflecting() : shadowSurface;
                smsHitEndpoint = ep;
                smsHitFound = new Point3f[n];
                for (int k = 0; k < n; ++k)
                {
                    smsHitFound[k] = pts[k + 1];
                }
                smsHitChooser = unblockedLine && n == 1 && !photonSingle ? 1f / manifold.sms.casterCount : 1;
                lightDensity *= smsHitChooser;
                ManifoldStats.Count("hit-sms");
                return scatterDensity > 0 && lightDensity > 0 && !std.isnan(scatterDensity) && !std.isnan(lightDensity);
            }
            if (unblockedLine || !ManifoldReproduces(tracer, origin, ep, shadowSurface, pts, n))
            {
                ManifoldStats.Count("hit-not-reproduced");
                ManifoldStats.Count("pair-fail-7");
                return false;
            }
            ManifoldStats.Count("hit-reproduced");
            return scatterDensity > 0 && lightDensity > 0 && !std.isnan(scatterDensity) && !std.isnan(lightDensity);
        }

        // The densities of the two estimators of a path of the scattering function that went from the point `origin` through the delta surfaces `walk` and left
        // the scene in the direction `direction` to the infinite light: the walk's (of the direction it leaves in) and the manifold estimate's
        protected bool ManifoldPairDensitiesInfinite(Interaction origin, Float originPdf, List<SurfaceInteraction> walkIntr, List<BSDF> walkBsdf, Vector3f direction,
                                                     Light light, SampledWavelengths lambda, out Float scatterDensity, out Float lightDensity)
        {
            scatterDensity = 0;
            lightDensity = 0;
            ManifoldStats.Count("inf-called");
            int n = walkIntr.Count;
            if (manifold == null || n < 1 || n > manifold.maxSpecular || light == null || light.Type() != LightType.Infinite || !(originPdf > 0))
            {
                ManifoldStats.Count("inf-fail-1");
                return false;
            }
            // the straight line from the origin in that direction: stopped by a surface that the solver models
            Ray ray = origin.SpawnRay(direction);
            SurfaceInteraction blocker = null;
            for (int guard = 0; guard < 64; ++guard)
            {
                pstd.optional<ShapeIntersection> si = Intersect(ray, Infinity);
                if (!si)
                {
                    break;
                }
                if (StopsLine(si.value().intr, ray.d))
                {
                    blocker = si.value().intr;
                    break;
                }
                ray = si.value().intr.SpawnRay(direction);
            }
            bool smsChain = n >= 2 && AllKnown(walkIntr);
            bool unblockedLine = false;
            if (smsChain)
            {
                blocker = walkIntr[0];
                unblockedLine = true;
            }
            else if (blocker == null)
            {
                if (manifold.sms == null || n != 1 || manifold.sms.casterCount == 0)
                {
                    ManifoldStats.Count("inf-fail-2");
                    return false;
                }
                blocker = walkIntr[0];
                unblockedLine = true;
            }
            SampledWavelengths lambdaWork = lambda;
            BSDF blockerBsdf = unblockedLine ? walkBsdf[0] : blocker.material != null ? blocker.GetBSDF(ray.d, ref lambdaWork, new ScratchBuffer()) : default;
            ManifoldSurface shadowSurface = ManifoldSurface.Create(blocker, blockerBsdf, lambda, lambdaWork);
            if (shadowSurface == null)
            {
                ManifoldStats.Count("inf-fail-3");
                return false;
            }
            ManifoldChainVertex[] chain = new ManifoldChainVertex[ManifoldSolver.MaxChainVertices];
            Point3f[] pts = new Point3f[ManifoldSolver.MaxChainVertices + 2];
            pts[0] = origin.p();
            for (int k = 0; k < n; ++k)
            {
                ManifoldSurface surface = ManifoldSurface.Create(walkIntr[k], walkBsdf[k], lambda, lambda);
                if (!ManifoldSolver.ChainVertexInit(surface, out chain[k]))
                {
                    ManifoldStats.Count("inf-fail-4");
                    return false;
                }
                pts[k + 1] = walkIntr[k].p();
            }
            pts[n + 1] = pts[n] + direction;
            for (int k = 0; k < n; ++k)
            {
                Vector3f towardNext = k == n - 1 ? direction : Normalize(pts[k + 2] - pts[k + 1]);
                Float cosI = Dot(chain[k].v.gn, Normalize(pts[k] - pts[k + 1]));
                Float cosO = Dot(chain[k].v.gn, towardNext);
                if (n == 1)
                {
                    // (a path that reflected at a dielectric is the connection of its reflection)
                    chain[k].surface = chain[k].surface.ForSides(cosI * cosO);
                    chain[k].etaVertex = chain[k].surface.etaVertex;
                    chain[k].v.eta = chain[k].etaVertex;
                    chain[k].dispersive = chain[k].surface.dispersive;
                }
                if (chain[k].surface.IsMirror() ? cosI * cosO <= 0 : cosI * cosO >= 0)
                {
                    ManifoldStats.Count("inf-fail-5");
                    return false;
                }
            }
            ManifoldEndpoint ep = new ManifoldEndpoint();
            ep.isDir = true;
            ep.dir = direction;
            IntegratorManifoldTracer tracer = new IntegratorManifoldTracer(this, lambda);
            if (!ManifoldSolver.ChainGeometry(tracer, origin.time, origin.p(), ep, chain, n, out Float geometricTerm))
            {
                ManifoldStats.Count("inf-fail-6");
                return false;
            }
            scatterDensity = originPdf * ChainProbability(chain, n, pts) * geometricTerm;
            pairEffectiveDensity = EffectiveDensity(light, ep, chain, n, pts, origin, null, geometricTerm, lambda);
            LightSampleContext lightContext = new LightSampleContext(origin);
            lightDensity = InfiniteLightDensity(lightContext, direction);
            smsHitPending = false;
            // (photon driven manifold sampling: the paths of one vertex that the walks of the photons sample, from every line, whatever object the line met)
            bool photonSingle = n == 1 && manifold.sms != null && manifold.sms.photonCount > 0 && manifold.sms.Knows(chain[0].surface) &&
                                manifold.sms.PhotonPath(tracer, origin, ep, chain[0].surface, pts[1]);
            if (manifold.sms != null && (smsChain || photonSingle || (n == 1 && manifold.sms.Knows(shadowSurface))))
            {
                if (!photonSingle && !ManifoldSolver.SameObject(walkIntr[0], shadowSurface.intr))
                {
                    ManifoldStats.Count("inf-fail-7");
                    return false;
                }
                smsHitPending = true;
                smsHitCaster = photonSingle ? chain[0].surface : n == 1 && chain[0].surface.reflects ? shadowSurface.Reflecting() : shadowSurface;
                smsHitEndpoint = ep;
                smsHitFound = new Point3f[n];
                for (int k = 0; k < n; ++k)
                {
                    smsHitFound[k] = pts[k + 1];
                }
                smsHitChooser = unblockedLine && n == 1 && !photonSingle ? 1f / manifold.sms.casterCount : 1;
                lightDensity *= smsHitChooser;
                return scatterDensity > 0 && lightDensity > 0 && !std.isnan(scatterDensity) && !std.isnan(lightDensity);
            }
            if (unblockedLine || !ManifoldReproduces(tracer, origin, ep, shadowSurface, pts, n))
            {
                ManifoldStats.Count("inf-fail-7");
                return false;
            }
            return scatterDensity > 0 && lightDensity > 0 && !std.isnan(scatterDensity) && !std.isnan(lightDensity);
        }

        // The density with which the sampling of the lights gives a direction to the infinite lights (all of them: the path's geometry has the sum)
        protected Float InfiniteLightDensity(LightSampleContext context, Vector3f direction)
        {
            Float total = 0;
            foreach (Light infinite in infiniteLightList)
            {
                total += SpecularLightPmf(context, infinite) * infinite.PDF_Li(context, direction, allowIncompletePdf);
            }
            return total;
        }

        // The weight of a path of the scattering function that left the scene through the delta surfaces to an infinite light, against the manifold estimate
        protected Float ManifoldEscapeWeight(VolumeContext ctx, Interaction origin, Float originPdf, List<SurfaceInteraction> walkIntr, List<BSDF> walkBsdf, Vector3f direction,
                                             Light light, SampledWavelengths lambda)
        {
            if (!ManifoldPairDensitiesInfinite(origin, originPdf, walkIntr, walkBsdf, direction, light, lambda, out Float scatterDensity, out Float lightDensity))
            {
                return 1;
            }
            if (smsHitPending)
            {
                Services rs = NewServices(null, default, new RNG(Hash(origin.p()), Hash(direction)));
                return SmsHitWeight(origin, scatterDensity, lightDensity, lambda, rs, ctx.chainBudget);
            }
            return PowerHeuristic(1, scatterDensity, 1, lightDensity);
        }

        // The weight of a path of the scattering function that specular manifold sampling samples too: the balance heuristic for p_k = 1, times the walks of
        // the series that estimates the reciprocal of the sum of the densities (the share of the connection is the probability that the roulette goes on)
        // (`budget`: the most vertices that the connection of the origin could have had, by the depth that the path had left there: its walks, and so
        // the probability of its solution, are those of walks limited so)
        Float SmsHitWeight(Interaction origin, Float scatterDensity, Float lightDensity, SampledWavelengths lambda, Services rs, int budget)
        {
            Float share = lightDensity / (lightDensity + scatterDensity);
            IntegratorManifoldTracer tracer = new IntegratorManifoldTracer(this, lambda);
            Float trials = manifold.sms.CountTrials(tracer, origin, smsHitEndpoint, smsHitCaster, smsHitFound, share, manifold.maxIterations, rs,
                                                    Math.Min(Math.Min(manifold.maxSpecular, ManifoldSolver.MaxChainVertices), budget));
            return (1 - share) * trials;
        }

        // The density, over the area of the surface at x0, with which the walk of a light subpath would reach x0 through the chain: the density of
        // the direction that the light emits towards the first surface, times the probability of each interface to give the chain's event (the
        // transmittance of a dielectric, 1 for a conductor), times the geometric term (the solid angle at the light per the area perpendicular at x0)
        // and the cosine at x0. The choice of the light is not in it (both strategies have it). 0 where it cannot be had (a light that is not at a position).
        Float EffectiveDensity(Light light, ManifoldEndpoint ep, ManifoldChainVertex[] chain, int n, Point3f[] pts, Interaction x0, Interaction y,
                               Float geometricTerm, SampledWavelengths lambda)
        {
            Float pdfPos, pdfDir;
            Float lightSampling = 1;
            if (ep.isDir)
            {
                // A light at infinity: the light subpath starts at a point of the disk that faces the direction (the area density pdfPos), and
                // the area of the disk that reaches an area of x0 is G cos(x0) (G is dA_disk over dA_perpendicular at x0). A distant light has a
                // fixed direction, an infinite light chooses it with pdfDir, where the estimate that samples the direction has the density of
                // the light's sampling of that direction
                Ray emitted = new Ray(new Point3f(0, 0, 0), -ep.dir, x0.time);
                if (light.Type() == LightType.Infinite)
                {
                    // (the infinite lights are one light of the path's geometry, as in the strategies of the bidirectional path tracer: the sums over them,
                    // each with the probability that the sampler gives it)
                    LightSampleContext infiniteContext = new LightSampleContext(x0);
                    Float emission = 0;
                    lightSampling = 0;
                    foreach (Light infinite in infiniteLightList)
                    {
                        Float choice = SpecularLightPmf(infiniteContext, infinite);
                        infinite.PDF_Le(emitted, &pdfPos, &pdfDir);
                        emission += choice * pdfPos * pdfDir;
                        lightSampling += choice * infinite.PDF_Li(infiniteContext, ep.dir, allowIncompletePdf);
                    }
                    if (!(lightSampling > 0))
                    {
                        return 0;
                    }
                    pdfDir = emission;
                }
                else
                {
                    light.PDF_Le(emitted, &pdfPos, &pdfDir);
                    pdfDir = pdfPos;
                }
            }
            else if (light.Type() == LightType.Area)
            {
                Vector3f towardChain = Normalize(pts[n] - ep.pos);
                // The light subpath chooses the point and the direction (cosine); the estimate that samples the point from x0 has the density of the
                // straight line to the point, which the light subpath does not have: the point's density is the one of the estimate's
                light.PDF_Le(y, towardChain, &pdfPos, &pdfDir);
                Vector3f straight = Normalize(ep.pos - pts[0]);
                lightSampling = manifold.sms != null
                    ? pdfPos
                    : light.PDF_Li(new LightSampleContext(x0), straight, allowIncompletePdf) * AbsDot(straight, y.n) / DistanceSquared(pts[0], ep.pos);
                if (!(lightSampling > 0))
                {
                    return 0;
                }
                pdfDir *= pdfPos;
            }
            else
            {
                Vector3f towardChain = Normalize(pts[n] - ep.pos);
                light.PDF_Le(new Ray(ep.pos, towardChain, x0.time), &pdfPos, &pdfDir);
            }
            Float probability = ChainProbability(chain, n, pts);
            // (a point of a medium: the density is per volume, the ray bundle has no angle to a surface)
            Float cosX0 = x0 is MediumInteraction ? 1 : AbsDot(Normalize(pts[1] - pts[0]), x0.n);
            Float density = pdfDir * probability * geometricTerm * cosX0 / lightSampling;
            return density > 0 && !std.isnan(density) && !std.isinf(density) ? density : 0;
        }

        // The light that reaches the camera vertex `pt` through the chain the manifold found, with the density of EffectiveDensity (0 when there is no
        // connection); `lit` is what SampleLd returns: the scattering at the vertex included, over the density of the choice of the light.
        public SampledSpectrum ManifoldEyeConnect(Vertex pt, SurfaceInteraction blocker, Ray blockerRay, Light light, Float pLight, LightLiSample ls,
                                                  SampledWavelengths lambda, bool polarised, out Float density, out Float scatterRatio, out PLight arriving,
                                                  bool unblocked, bool chains, ManifoldEyeWeight eyeWeight)
        {
            density = 0;
            scatterRatio = 0;
            arriving = default;
            smsPendingActive = false;
            smsPendingComplete = false;
            eyeChooser = 1;
            bool throughLine = false;
            ManifoldStats.Count("eye-enter");
            bool inMedium = pt.type == VertexType.Medium && pt.mi != null && pt.mi.phase != null;
            if (manifold == null || (blocker == null && !unblocked && !chains) || !ManifoldNee.TakesLight(light) ||
                (!inMedium && (pt.type != VertexType.Surface || pt.bsdf == null)))
            {
                return new SampledSpectrum(0f);
            }
            if (unblocked)
            {
                // ("sms") Where a surface of the line to the light bends the light, the connection through it is the one of the blocked line
                bool toInfinity = light.Type() == LightType.DeltaDirection || light.Type() == LightType.Infinite;
                Vector3f lineDirection = toInfinity ? Normalize(ls.wi) : ls.pLight.p() - pt.p();
                if (manifold.sms == null)
                {
                    return new SampledSpectrum(0f);
                }
                SurfaceInteraction lineBlocker = StraightSpecularBlocker(pt.GetInteraction(), lineDirection, toInfinity ? Infinity : 1 - ShadowEpsilon, out Ray lineRay);
                if (lineBlocker != null)
                {
                    // (the connection through the surface of the line is taken here, with the sample of this call: for an area light the point of
                    // SampleSpecularLightPoint; the ordinary connection of the vertex takes none)
                    blocker = lineBlocker;
                    blockerRay = lineRay;
                    unblocked = false;
                    throughLine = true;
                }
            }
            Services rs = NewServices(null, pt.stack, new RNG(Hash(pt.p()), Hash(ls.pLight.p())));
            VolumeContext ctx = new VolumeContext();
            ctx.lambda = lambda;
            ctx.time = pt.time();
            ctx.r = new SampledSpectrum(1f);
            ctx.blocker = blocker;
            ctx.blockerRay = blockerRay;
            ctx.manifoldDensity = 0;
            // ("sms") The connections of the sampler have their share among all the strategies of the path and the factor of their series in the estimate
            ctx.eyeWeight = manifold.sms != null ? eyeWeight : null;
            ctx.manifoldBalance = !(SmsBatchEyeComplete || ctx.eyeWeight != null);
            if (polarised)
            {
                ctx.polar = new PolarisedGather();
            }
            int family = manifoldFamily;
            if (throughLine)
            {
                manifoldFamily = 0;
            }
            SampledSpectrum lit;
            try
            {
                lit = chains
                    ? (inMedium ? SampleLdSpecularChains(rs, ctx, pt.mi, default, pt.mi.phase, light, pLight, ls) : SampleLdSpecularChains(rs, ctx, pt.si, pt.bsdf, null, light, pLight, ls))
                    : unblocked
                    ? (inMedium ? SampleLdUnblockedSpecular(rs, ctx, pt.mi, default, pt.mi.phase, light, pLight, ls) : SampleLdUnblockedSpecular(rs, ctx, pt.si, pt.bsdf, null, light, pLight, ls))
                    : inMedium ? SampleLdThroughSpecular(rs, ctx, pt.mi, default, pt.mi.phase, light, pLight, ls) : SampleLdThroughSpecular(rs, ctx, pt.si, pt.bsdf, null, light, pLight, ls);
            }
            finally
            {
                manifoldFamily = family;
            }
            if (!(bool)lit || !(ctx.manifoldDensity > 0))
            {
                ManifoldStats.Count("eye-nolit");
                return new SampledSpectrum(0f);
            }
            ManifoldStats.Count("eye-lit");
            density = ctx.manifoldDensity;
            scatterRatio = ctx.manifoldScatterRatio;
            if (polarised)
            {
                arriving = ctx.polar.Take(lit);
            }
            manifoldFirstSurface = ctx.manifoldFirst;
            manifoldChainCount = ctx.manifoldChain;
            eyeChooser = ctx.smsActive ? ctx.smsChooser : 1;
            smsPendingActive = ctx.smsActive;
            smsPendingComplete = ctx.smsActive && (SmsBatchEyeComplete || ctx.smsComplete || ctx.eyeWeight != null);
            smsPendingCaster = ctx.smsCaster;
            smsPendingEndpoint = ctx.smsEndpoint;
            return lit;
        }

        // ("sms") The connection of the last ManifoldEyeConnect was found by specular manifold sampling: the solved vertex, the object and the end,
        // for the series of walks that the integrator takes after the weight of the strategy (SmsSeriesFactor)
        // (the probability that the connection of the last ManifoldEyeConnect chose its object: 1 for a line that has a surface that bends the light)
        [ThreadStatic] public static Float eyeChooser;
        [ThreadStatic] protected static bool smsPendingActive;
        [ThreadStatic] protected static bool smsPendingComplete;
        [ThreadStatic] protected static ManifoldSurface smsPendingCaster;
        [ThreadStatic] protected static ManifoldEndpoint smsPendingEndpoint;
        [ThreadStatic] protected static Point3f[] smsPendingFound;

        // (the first surface of the chain of the last ManifoldEyeConnect, for the density that the vertex before x0 would have from it)
        [ThreadStatic] public static SurfaceInteraction manifoldFirstSurface;
        // (the vertices of the chain of the last ManifoldEyeConnect: they count in the depth of the path)
        [ThreadStatic] public static int manifoldChainCount;

        // The vertices of a light subpath that the manifold next event estimation reaches from the other side (the light, delta specular surfaces that
        // it can solve, a diffuse vertex): `manifoldSlot` of the vertex is the density that the walk gave it over the density of the chain, which turns
        // the density of the walk into the true one in the weights (the walk's is the density of the last segment, the delta vertices count one).
        // ("sms") The set of paths of the connection that the call takes: 0 the paths of one specular vertex (specular manifold sampling, or all of them
        // without it), 1 the chains of 2 or more vertices of the deterministic solver
        [ThreadStatic] public static int manifoldFamily;

        // ("sms") Whether the connections of 2 or more vertices are a second estimator beside specular manifold sampling
        public bool SpecularManifoldChains
        {
            get
            {
                return manifold != null && manifold.sms != null && (manifold.maxSpecular > 1 || manifold.sms.photonCount > 0);
            }
        }

        // ("sms") Whether the connections of one vertex are taken by the batch method (the connection alone has the paths through the vertex: the other
        // strategies of the path have no weight)
        public bool SpecularManifoldBatch
        {
            get
            {
                return manifold != null && manifold.sms != null && manifold.sms.batch > 1;
            }
        }

        // ("sms" with "smsbatch") Whether the connection from the camera subpath takes its share of the paths and the series of walks itself: the weight that the
        // integrator gives it is 1
        public bool SmsBatchEyeComplete
        {
            get
            {
                return manifold != null && manifold.sms != null && manifold.sms.batch > 1;
            }
        }

        // ("sms") Whether the paths of the sampler's connections are shared by the connection and the camera subpath that hits the light alone
        public bool SmsPartition
        {
            get
            {
                return manifold != null && manifold.sms != null;
            }
        }

        // (the last ManifoldEyeConnect was a connection of the sampler that has its share and its series of walks in itself)
        public bool SmsEyeIsComplete
        {
            get
            {
                return smsPendingComplete;
            }
        }

        // (the last ManifoldEyeConnect was a connection of the sampler)
        public bool SmsEyePending
        {
            get
            {
                return smsPendingActive;
            }
        }

        // (the last ManifoldUnidirectionalRatio found a path that the sampler's connection takes)
        public bool SmsHitIsPending
        {
            get
            {
                return smsHitPending;
            }
        }

        // ("smslighttracing") Whether the light subpaths share the paths of the sampler's connections
        public bool SmsLightTracing
        {
            get
            {
                return manifold != null && manifold.lightTracing;
            }
        }

        // ("sms") Whether the manifold connects by specular manifold sampling
        public bool SpecularManifoldSampling
        {
            get
            {
                return manifold != null && manifold.sms != null;
            }
        }

        // The factor of the series of walks that estimate 1 / p_k of a connection of x0 to `found` on the object `caster`, with the share of the series (as
        // SpecularManifoldSampler.CountTrials); 1 where there is no series
        Float SmsSeries(Vertex x0, ManifoldSurface caster, ManifoldEndpoint ep, Point3f[] found, Float share, SampledWavelengths lambda)
        {
            if (!(share > 0) || caster == null)
            {
                return 1;
            }
            IntegratorManifoldTracer tracer = new IntegratorManifoldTracer(this, lambda);
            Services rs = NewServices(null, x0.stack, new RNG(Hash(x0.p()), Hash(found[found.Length - 1])));
            return manifold.sms.CountTrials(tracer, x0.GetInteraction(), ep, caster, found, Math.Min(share, 1f), manifold.maxIterations, rs,
                                            Math.Min(manifold.maxSpecular, ManifoldSolver.MaxChainVertices));
        }

        // (the connection of the camera vertex to the light of ManifoldEyeConnect)
        public Float SmsEyeSeries(Vertex pt, Float share, SampledWavelengths lambda)
        {
            return smsPendingActive ? SmsSeries(pt, smsPendingCaster, smsPendingEndpoint, smsPendingFound, share, lambda) : 1;
        }

        // (the camera subpath that hit the light through the specular vertex of ManifoldUnidirectionalRatio)
        public Float SmsHitSeries(Vertex x0, Float share, SampledWavelengths lambda)
        {
            return smsHitPending ? SmsSeries(x0, smsHitCaster, smsHitEndpoint, smsHitFound, share, lambda) : 1;
        }

        // (the light subpath whose third vertex has a slot)
        public Float SmsSlotSeries(Vertex x0, Float share, SampledWavelengths lambda)
        {
            return SmsSeries(x0, x0.smsCaster, x0.smsEndpoint, x0.smsFound, share, lambda);
        }

        public void AssignManifoldSlots(Vertex[] path, int count, SampledWavelengths lambda, Camera camera)
        {
            if (manifold == null || count < 3)
            {
                return;
            }
            Vertex source = path[0];
            if (source.type != VertexType.Light || source.ei == null || source.ei.light == null || !ManifoldNee.TakesLight(source.ei.light))
            {
                return;
            }
            bool sourceAtInfinity = source.ei.light.Type() == LightType.DeltaDirection || source.ei.light.Type() == LightType.Infinite;
            IntegratorManifoldTracer tracer = new IntegratorManifoldTracer(this, lambda);
            for (int index = 2; index < count && index - 1 <= manifold.maxSpecular; ++index)
            {
                Vertex previous = path[index - 1];
                if (previous.type != VertexType.Surface || !previous.delta || previous.bsdf == null)
                {
                    return;
                }
                Vertex x0 = path[index];
                if (x0.delta)
                {
                    continue;
                }
                bool x0InMedium = x0.type == VertexType.Medium && x0.mi != null && x0.mi.phase != null;
                if (!x0InMedium && (x0.type != VertexType.Surface || x0.bsdf == null))
                {
                    return;
                }
                int n = index - 1;
                ManifoldChainVertex[] chain = new ManifoldChainVertex[ManifoldSolver.MaxChainVertices];
                Point3f[] pts = new Point3f[ManifoldSolver.MaxChainVertices + 2];
                pts[0] = x0.p();
                bool valid = true;
                for (int k = 0; k < n && valid; ++k)
                {
                    Vertex v = path[index - 1 - k];
                    ManifoldSurface surface = ManifoldSurface.Create(v.si, v.bsdf, lambda, lambda);
                    valid = ManifoldSolver.ChainVertexInit(surface, out chain[k]);
                    pts[k + 1] = v.p();
                }
                if (!valid)
                {
                    ManifoldStats.Count("slot-vertex-invalid");
                    return;
                }
                // (a light at infinity: the emitted direction is that of the ray from the point of the disk to the first vertex, the direction to the light its opposite)
                Vector3f towardSource = sourceAtInfinity ? Normalize(path[1].p() - source.p()) * -1 : new Vector3f(0, 0, 0);
                pts[n + 1] = sourceAtInfinity ? pts[n] + towardSource : source.p();
                // (the walk took each interface's event: the dielectrics must have refracted, the mirrors reflected)
                for (int k = 0; k < n && valid; ++k)
                {
                    Float cosI = Dot(chain[k].v.gn, Normalize(pts[k] - pts[k + 1]));
                    Float cosO = Dot(chain[k].v.gn, Normalize(pts[k + 2] - pts[k + 1]));
                    if (n == 1)
                    {
                        chain[k].surface = chain[k].surface.ForSides(cosI * cosO);
                        chain[k].etaVertex = chain[k].surface.etaVertex;
                        chain[k].v.eta = chain[k].etaVertex;
                    chain[k].v.eta = chain[k].etaVertex;
                        chain[k].dispersive = chain[k].surface.dispersive;
                    }
                    valid = chain[k].surface.IsMirror() ? cosI * cosO > 0 : cosI * cosO < 0;
                }
                if (!valid)
                {
                    ManifoldStats.Count("slot-mode-invalid");
                    return;
                }
                ManifoldEndpoint ep = new ManifoldEndpoint();
                ep.pos = sourceAtInfinity ? new Point3f(0, 0, 0) : source.p();
                ep.isDir = sourceAtInfinity;
                ep.dir = sourceAtInfinity ? towardSource : new Vector3f(0, 0, 0);
                if (!ManifoldSolver.ChainGeometry(tracer, x0.time(), x0.p(), ep, chain, n, out Float geometricTerm))
                {
                    ManifoldStats.Count("slot-geometry-failed");
                    return;
                }
                Float density = EffectiveDensity(source.ei.light, ep, chain, n, pts, x0.GetInteraction(), source.GetInteraction(), geometricTerm, lambda);
                Point3f straightTarget = sourceAtInfinity ? x0.p() + Distance(x0.p(), source.p()) * towardSource : source.p();
                bool smsPath = manifold.sms != null && (n >= 2 ? AllKnownChain(chain, n) : manifold.sms.Knows(chain[0].surface));
                Float chooser = 1;
                // (photon driven manifold sampling: a path of one vertex that the walks of the photons sample is sampled from every line, as a chain)
                bool photonSingle = density > 0 && smsPath && n == 1 && manifold.sms.photonCount > 0 &&
                                    manifold.sms.PhotonPath(tracer, x0.GetInteraction(), ep, chain[0].surface, pts[1]);
                if (density > 0 && smsPath && (n >= 2 || photonSingle))
                {
                    // (a chain of the sampler is sampled from every line: the choice of its objects is in its probability;)
                }
                else if (density > 0 && smsPath)
                {
                    // ("sms") A line with a surface that bends the light has the connection through the surface of the line; a line with none has the connection
                    // through an object chosen among all
                    SurfaceInteraction lineBlocker = StraightSpecularBlocker(x0.GetInteraction(), straightTarget - x0.p(), 1 - ShadowEpsilon, out Ray lineRay);
                    if (lineBlocker == null)
                    {
                        chooser = 1f / manifold.sms.casterCount;
                    }
                    else if (!ManifoldSolver.SameObject(lineBlocker, chain[0].surface.intr))
                    {
                        ManifoldStats.Count("slot-other-object");
                        return;
                    }
                }
                else if (density > 0 && !BlockedBySpecular(x0.GetInteraction(), straightTarget))
                {
                    // (the camera's vertex at x0 sees the light's point straight: its manifold connection does not run, no alternative)
                    ManifoldStats.Count("slot-not-blocked");
                    return;
                }
                if (density > 0)
                {
                    x0.manifoldSlot = chooser * (x0.pdfFwd != 0 ? x0.pdfFwd : 1) / density;
                    x0.smsActive = false;
                    if (smsPath)
                    {
                        x0.smsChooser = chooser;
                        x0.smsActive = true;
                        // (for the weight of the camera subpath that reaches the light through the chain: MISSum)
                        x0.smsScatterKnown = false;
                        if (!sourceAtInfinity && source.ei.light.Type() == LightType.Area)
                        {
                            Vector3f towardLight = Normalize(source.p() - pts[n]);
                            Float cosLight = AbsDot(towardLight, source.GetInteraction().n);
                            Float connectionDensity = SpecularLightPmf(new LightSampleContext(x0.GetInteraction()), source.ei.light) *
                                                      SpecularLightPointDensity(source.ei.light, source.GetInteraction(), -towardLight) * chooser;
                            if (connectionDensity > 0)
                            {
                                x0.smsScatterKnown = true;
                                x0.smsScatterBase = ChainProbability(chain, n, pts) * geometricTerm * cosLight / connectionDensity;
                                x0.smsFirstDirection = Normalize(pts[1] - pts[0]);
                            }
                        }
                        x0.smsCaster = chain[0].surface;
                        x0.smsEndpoint = ep;
                        x0.smsFound = new Point3f[n];
                        for (int k = 0; k < n; ++k)
                        {
                            x0.smsFound[k] = path[index - 1 - k].p();
                        }
                    }
                    ManifoldStats.Count("slot-set");
                }
                else
                {
                    ManifoldStats.Count("slot-density-zero");
                }
                return;
            }
        }

        // The polarised form of what a solved chain connects: the light that the point light emits towards the last vertex, through the Mueller
        // matrix of each specular interface (the Fresnel matrix of the vertex over its first element, which the scalar factor carries: the way
        // the walk of the path takes the matrix of a sampled specular scattering), then through the scattering at x0. A matrix that is not known
        // leaves what was gathered unpolarised.
        void RecordPolarised(VolumeContext ctx, Interaction x0, BSDF bsdf, PhaseFunction phase, Light light, LightLiSample lightSample, ManifoldEndpoint ep,
                             ManifoldChainVertex[] chain, int n, Point3f[] pts, Vector3f wiFirst, SampledSpectrum lit)
        {
            Vector3f towardLight = ep.isDir ? ep.dir : Normalize(ep.pos - pts[n]);
            PLight arriving = light.Type() == LightType.Infinite ? PolarisedEmission.AtInfinity(light, -towardLight, ctx.lambda, lit)
                                                                : PolarisedEmission.AtPoint(light, lightSample.pLight, -towardLight, ctx.lambda, lit);
            for (int i = n - 1; i >= 0; --i)
            {
                ManifoldSurface surface = chain[i].surface;
                Vector3f woVertex = Normalize(pts[i] - pts[i + 1]);
                Vector3f wiVertex = i == n - 1 ? towardLight : Normalize(pts[i + 2] - pts[i + 1]);
                BSDFSample sample;
                if (surface.IsMirror())
                {
                    sample = new BSDFSample(new SampledSpectrum(1f), wiVertex, 1, BxDFFlags.SpecularReflection, 1);
                }
                else
                {
                    Float cosTheta = CosTheta(surface.bsdf.RenderToLocal(woVertex));
                    Float etap = cosTheta > 0 ? surface.dielectric.Eta() : 1 / surface.dielectric.Eta();
                    sample = new BSDFSample(new SampledSpectrum(1f), wiVertex, 1, BxDFFlags.SpecularTransmission, etap);
                }
                if (!PolarisedPathIntegrator.SpecularAttenuation(surface.bsdf, surface.intr, woVertex, sample, TransportMode.Radiance, out PAttenuation matrix))
                {
                    return;
                }
                arriving = matrix * SafeDiv(new SampledSpectrum(1f), matrix.GetIntensity()) * arriving;
            }
            if (phase != null)
            {
                if (PolarisedGather.PhaseMatrix(phase, x0.wo, wiFirst, out PAttenuation towardsLight))
                {
                    ctx.polar.Add(lit, towardsLight * arriving);
                }
                return;
            }
            ctx.polar.Add(lit, PolarisedPathIntegrator.ConnectionAttenuation(bsdf, (SurfaceInteraction)x0, x0.wo, wiFirst, TransportMode.Radiance) * arriving);
        }
    }
}
