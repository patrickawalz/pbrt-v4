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
// Options of the integrator: "bool mnee" (false), "integer mneemaxiterations" (12), "integer mneemaxspecular" (1 = one vertex; up to 4 = chains),
// "bool mneeseedcache" (true), "bool ssp" (true: the tail of the specular surfaces of the camera subpath serves the connections of the light
// subpaths of "integralbdpt"; effective only with "mnee"). A path that is polarised is not handled (the Mueller matrices of a chain are not made).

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
        public ManifoldSeedCache cache;
        public Float cellSize = 1e-4f;
        public bool ssp = true;

        // null where "mnee" is off
        public static ManifoldNee Create(ParameterDictionary parameters, Primitive aggregate, FileLoc loc)
        {
            bool enable = parameters.GetOneBool("mnee", false);
            int iterations = Math.Max(1, parameters.GetOneInt("mneemaxiterations", ManifoldSolver.DefaultMaxIterations));
            int specular = Math.Max(1, Math.Min(ManifoldSolver.MaxChainVertices, parameters.GetOneInt("mneemaxspecular", 1)));
            bool seedCache = parameters.GetOneBool("mneeseedcache", true);
            bool ssp = parameters.GetOneBool("ssp", true);
            if (!enable)
            {
                return null;
            }
            ManifoldNee manifold = new ManifoldNee();
            manifold.maxIterations = iterations;
            manifold.maxSpecular = specular;
            manifold.ssp = ssp;
            if (seedCache)
            {
                manifold.cache = new ManifoldSeedCache();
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
            manifoldLightOption = parameters.GetOneBool("mneelight", true);
        }

        // The estimator of an integrator that owns it (the production volumes of "mlt"'s bidirectional estimators) takes the options of "mnee"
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
        protected SampledSpectrum SampleLdThroughSpecular(Services rs, VolumeContext ctx, Interaction x0, BSDF bsdf, PhaseFunction phase, Light light, Float pLight,
                                                          LightLiSample ls)
        {
            SampledSpectrum none = new SampledSpectrum(0f);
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
            // The seed cache: the cache is an accelerator of the choice of the basin, it never decides which root is found. A mirror takes the
            // vertex of the cache at once (it saves the trace of the seed); the glass solves from the line first (its basin is the reference one)
            // and consults the cache only as a rescue of a failure. The entries of the cache are of the endpoint, the occluder and the side that the
            // connection arrived at.
            ManifoldNee options = manifold;
            uint seedLightIndex = ManifoldNee.Identifier(light);
            uint seedMesh = ManifoldNee.Identifier(blocker.material) * 2u + (Dot(Normalize(blockerRay.d), blocker.n) > 0 ? 1u : 0u);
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
            if (!ManifoldSolver.ChainGeometricTerm(x0p, ep, chain, n, geoBlocks, out Float chainG, out string geoFail))
            {
                ManifoldStats.Count("chain-geo-fail-" + geoFail);
                return none;
            }
            SampledSpectrum chainLit = AssembleThroughSpecular(rs, ctx, x0, bsdf, phase, light, sampleDensity, ls, ep, chain, n, chainG, false);
            ManifoldStats.Count((bool)chainLit ? "chain-ok" : "chain-assemble-reject");
            return chainLit;
        }

        // The estimate of a solved chain: the checks of the mode of each vertex, the product of the specular factors, the light at the last vertex,
        // the transmittance of the segments, the scattering function at x0, the geometric term. `chain` has the solved vertices of the surfaces.
        SampledSpectrum AssembleThroughSpecular(Services rs, VolumeContext ctx, Interaction x0, BSDF bsdf, PhaseFunction phase, Light light, Float pLight,
                                                LightLiSample sampled, ManifoldEndpoint ep, ManifoldChainVertex[] chain, int n, Float geometricTerm, bool singleVertex)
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
                if (!ctx.manifoldBalance)
                {
                    lit *= PowerHeuristic(1, lightDensityOfPath, 1, scatterDensity);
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
            return PowerHeuristic(1, scatterDensity, 1, lightDensity);
        }

        // The ratio of the densities of the manifold's estimate and of the camera subpath, for the camera subpath that ends on an area light after delta
        // surfaces (0 where the estimate does not reach the path): what the weight of that strategy has besides the strategies of the walks
        public Float ManifoldUnidirectionalRatio(Vertex[] cameraVertices, int t, SampledWavelengths lambda)
        {
            unidirectionalDensity = 0;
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

        bool ManifoldReproduces(IntegratorManifoldTracer tracer, Interaction origin, ManifoldEndpoint ep, ManifoldSurface shadowSurface, Point3f[] pts, int n)
        {
            ManifoldNee options = manifold;
            Float tolerance = 2e-3f * (1 + Distance(pts[0], pts[n + 1]));
            Point3f x0p = origin.p();
            Float etaVertex = shadowSurface.etaVertex;
            bool singleOk = ManifoldSolver.SolveSingleVertex(tracer, origin, origin.time, ep, shadowSurface, etaVertex, options.maxIterations, false, default,
                                                             out ManifoldVertex vtx, out SurfaceInteraction finalIntr, out BSDF finalBsdf, out Float solvedG,
                                                             out Float solvedDet1, out Float solvedDet2);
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
            for (int guard = 0; guard < 16; ++guard)
            {
                pstd.optional<ShapeIntersection> si = Intersect(ray, 1 - ShadowEpsilon);
                if (!si)
                {
                    break;
                }
                if (ThinCoatMaterial.Blocks(si.value().intr, ray.d))
                {
                    blocker = si.value().intr;
                    break;
                }
                ray = si.value().intr.SpawnRayTo(target);
            }
            if (blocker == null)
            {
                ManifoldStats.Count("pair-fail-2");
                return false;
            }
            SampledWavelengths lambdaWork = lambda;
            BSDF blockerBsdf = blocker.material != null ? blocker.GetBSDF(ray.d, ref lambdaWork, new ScratchBuffer()) : default;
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
            Float pmf = pointLightSampler.PMF(lightContext, light);
            lightDensity = pmf * light.PDF_Li(lightContext, straight, allowIncompletePdf) * AbsDot(straight, hit.n) / DistanceSquared(origin.p(), y);
            // The estimate of the manifold shares the path only where its solver, run from the origin to this point of the light, finds this very chain
            pairEffectiveDensity = EffectiveDensity(light, ep, chain, n, pts, origin, hit, geometricTerm, lambda);
            if (!ManifoldReproduces(tracer, origin, ep, shadowSurface, pts, n))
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
            for (int guard = 0; guard < 16; ++guard)
            {
                pstd.optional<ShapeIntersection> si = Intersect(ray, Infinity);
                if (!si)
                {
                    break;
                }
                if (ThinCoatMaterial.Blocks(si.value().intr, ray.d))
                {
                    blocker = si.value().intr;
                    break;
                }
                ray = si.value().intr.SpawnRay(direction);
            }
            if (blocker == null)
            {
                ManifoldStats.Count("inf-fail-2");
                return false;
            }
            SampledWavelengths lambdaWork = lambda;
            BSDF blockerBsdf = blocker.material != null ? blocker.GetBSDF(ray.d, ref lambdaWork, new ScratchBuffer()) : default;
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
            if (!ManifoldReproduces(tracer, origin, ep, shadowSurface, pts, n))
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
                total += pointLightSampler.PMF(context, infinite) * infinite.PDF_Li(context, direction, allowIncompletePdf);
            }
            return total;
        }

        // The weight of a path of the scattering function that left the scene through the delta surfaces to an infinite light, against the manifold estimate
        protected Float ManifoldEscapeWeight(Interaction origin, Float originPdf, List<SurfaceInteraction> walkIntr, List<BSDF> walkBsdf, Vector3f direction,
                                             Light light, SampledWavelengths lambda)
        {
            if (!ManifoldPairDensitiesInfinite(origin, originPdf, walkIntr, walkBsdf, direction, light, lambda, out Float scatterDensity, out Float lightDensity))
            {
                return 1;
            }
            return PowerHeuristic(1, scatterDensity, 1, lightDensity);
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
                        Float choice = pointLightSampler.PMF(infiniteContext, infinite);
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
                lightSampling = light.PDF_Li(new LightSampleContext(x0), straight, allowIncompletePdf) * AbsDot(straight, y.n) / DistanceSquared(pts[0], ep.pos);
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
                                                  SampledWavelengths lambda, bool polarised, out Float density, out Float scatterRatio, out PLight arriving)
        {
            density = 0;
            scatterRatio = 0;
            arriving = default;
            ManifoldStats.Count("eye-enter");
            bool inMedium = pt.type == VertexType.Medium && pt.mi != null && pt.mi.phase != null;
            if (manifold == null || blocker == null || !ManifoldNee.TakesLight(light) ||
                (!inMedium && (pt.type != VertexType.Surface || pt.bsdf == null)))
            {
                return new SampledSpectrum(0f);
            }
            Services rs = NewServices(null, pt.stack, new RNG(Hash(pt.p()), Hash(ls.pLight.p())));
            VolumeContext ctx = new VolumeContext();
            ctx.lambda = lambda;
            ctx.time = pt.time();
            ctx.r = new SampledSpectrum(1f);
            ctx.blocker = blocker;
            ctx.blockerRay = blockerRay;
            ctx.manifoldDensity = 0;
            ctx.manifoldBalance = true;
            if (polarised)
            {
                ctx.polar = new PolarisedGather();
            }
            SampledSpectrum lit = inMedium ? SampleLdThroughSpecular(rs, ctx, pt.mi, default, pt.mi.phase, light, pLight, ls) : SampleLdThroughSpecular(rs, ctx, pt.si, pt.bsdf, null, light, pLight, ls);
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
            return lit;
        }

        // (the first surface of the chain of the last ManifoldEyeConnect, for the density that the vertex before x0 would have from it)
        [ThreadStatic] public static SurfaceInteraction manifoldFirstSurface;
        // (the vertices of the chain of the last ManifoldEyeConnect: they count in the depth of the path)
        [ThreadStatic] public static int manifoldChainCount;

        // The vertices of a light subpath that the manifold next event estimation reaches from the other side (the light, delta specular surfaces that
        // it can solve, a diffuse vertex): `manifoldSlot` of the vertex is the density that the walk gave it over the density of the chain, which turns
        // the density of the walk into the true one in the weights (the walk's is the density of the last segment, the delta vertices count one).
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
                if (density > 0 && !BlockedBySpecular(x0.GetInteraction(), straightTarget))
                {
                    // (the camera's vertex at x0 sees the light's point straight: its manifold connection does not run, no alternative)
                    ManifoldStats.Count("slot-not-blocked");
                    return;
                }
                if (density > 0)
                {
                    x0.manifoldSlot = (x0.pdfFwd != 0 ? x0.pdfFwd : 1) / density;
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
