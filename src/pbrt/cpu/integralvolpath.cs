// (not in pbrt-v4) cpu/integralvolpath.cs
//
// Integrator "integralvolpath": the path estimator of VolPathTracer in SmallUPBP (Vevoda, Sik, Davidovic, Georgiev, Krivanek; MIT licence,
// SmallUPBP/src/Renderers/VolPathTracer.hxx), over the production volumes. It is an integrator of its own (VolumePathSupport is what it
// shares with the other path integrators over the production volumes), and it is the one loop of VolPathTracer:
//
//   * one ray after the other; a ray that is in a volume is integrated by the volume (Volume.Integrate: the free flight, the emission along
//     it, the point where it scatters), a ray that is not goes to the nearest surface;
//   * what a point gathers by next event estimation, and the light that the scattering function finds, are weighed against each other by
//     the heuristic ("version" "mis": kMIS), or one of them alone ("direct": kDirect, the scattering function alone; "light": kLight, next
//     event estimation alone, a light that the scattering function finds counts only from the camera or after a specular bounce;
//     "specularonly": kSpecOnly, a light counts only at the end of a chain of specular bounces, and a point in a volume ends the path);
//   * "integer minpathlength" is mMinPathLength: the least number of segments of a path that ends at a light (SmallUPBP does not count
//     the emission along the segments of a volume against it);
//   * the path is polarised ("bool polarised": the light that it gathers and the Mueller matrices of its scatterings, as PolarisedGather),
//     the light of every light layer is kept apart (rs.NoteLayer), and its sample of a pixel can be steered by the noise of the
//     progressive render (it is a RayIntegrator like volpath).
//
// What is not SmallUPBP's, because the volumes are the production volumes: the weights are those of the spectral ratios of the path
// (ctx.r) and not scalar densities, the distance sampling is the tracker of each volume (Volume.Integrate, its "string tracker"), the
// light is chosen by the light sampler ("string lightsampler"), the roulette is the throughput rule of volpath, and the heuristic that
// weighs the two strategies is the power heuristic of the volumes. What the production volumes add to a path and VolPathTracer has not (a
// volume that draws two points jointly or puts one more scattering before a light, VolumeGeometry.joint; "shadechoice" stochastic; the
// light of the collisions of "lightsegments" "path"; the path-level spectral MIS of a mixture phase function) is carried as the volumes
// ask for it, so that every setting of a volume that volpath takes works here as well.

using System;
using System.Collections.Generic;

using PLight = pbrt.PolarisedLightSystem.Light;
using PAttenuation = pbrt.PolarisedLightSystem.Attenuation;

namespace pbrt
{
    using static pbrt;

    public sealed unsafe class IntegralVolPathIntegrator : VolumePathSupport
    {
        protected override bool AllowsGpisEnsemble()
        {
            return true;
        }

        public IntegralVolPathIntegrator(int maxDepth, Camera camera, Sampler sampler, Primitive aggregate, List<Light> lights, string lightSampleStrategy)
            : base(maxDepth, camera, sampler, aggregate, lights, lightSampleStrategy)
        {
        }

        protected override bool RecordsAovs() { return true; }

        public override SampledSpectrum Li(RayDifferential ray, ref SampledWavelengths lambda, Sampler sampler, ScratchBuffer scratchBuffer, VisibleSurface visibleSurf)
        {
            SampledSpectrum L = new SampledSpectrum(0f), beta = new SampledSpectrum(1f);
            // The polarised path: the light of the path as polarised light, and the product of the Mueller matrices of the path
            // so far, each over its first element (Gather)
            PLight Lp = PLight.Zero();
            PAttenuation relative = PAttenuation.Identity();
            Vector3f cameraDirection = -ray.d;
            Ray cameraRay = new Ray(ray);
            AovSample aov = visibleSurf != null ? visibleSurf.aov : null;
            // The number of scatterings so far (SmallUPBP's pathLength is this plus one: the number of segments of the path up to the next point)
            int depth = 0;
            Float p_b = 0, etaScale = 1;
            // What weighs the light that arrives straight from a light at the last point of a volume, where the volume gathered a share of that
            // light by itself (VolumeGeometry.direct); null where it did not
            VolumeDirectWeight direct = null;
            // The collision of a volume that the next ray leaves from, where the volume draws two points jointly (VolumeGeometry.joint)
            VolumeJoint joint = null;
            // The probability that the light of the next surface hit is gathered (shadechoice "stochastic")
            Float surfaceShade = 1;
            // False right after a direction drawn with path-level spectral MIS: a light reached straight from there was sampled
            bool straightToLightCounts = true;
            bool specularBounce = true;
            bool anyNonSpecularBounces = false;
            // (not in pbrt-v4, "mnee") The last point that scattered without a delta and the delta surfaces after it: the path that the manifold next event
            // estimation of the point shares with the scattering function
            Interaction chainOrigin = null;
            Float chainOriginPdf = 0;
            // (not in pbrt-v4, "specularnee") The last surface point that connected by specular next event estimation, the density of the direction
            // that the path left it in, and the direction
            SurfaceInteraction specularNeeOrigin = null;
            // ("omvnee") the scattering function of that point, and of the point that the point before connected through
            BSDF specularNeeOriginBsdf = default, specularNeeMiddleBsdf = default;
            bool twoPoint = (manifold != null && manifold.specularNee) || geometrySampler != null;
            Float specularNeeOriginPdf = 0;
            Vector3f specularNeeDirection = new Vector3f(0, 0, 1);
            // (the surface point after it, where the path came straight to it, with its depth: the light that the scattering from there hits is
            // weighed against the connection too)
            SurfaceInteraction specularNeeMiddle = null, specularNeeMiddleOrigin = null;
            Float specularNeeMiddlePdf = 0;
            int specularNeeMiddleDepth = -1;
            List<SurfaceInteraction> chainIntr = new List<SurfaceInteraction>();
            List<BSDF> chainBsdf = new List<BSDF>();
            // (not in pbrt-v4, "nnee") The points that next-next event estimation drew on this path; the last point of a medium where it drew
            // one, with its depth and how many points were kept before it; and the point of a medium that came straight after such a point,
            // for the light that its scattering reaches
            List<NextNextEventRecord> nneeRecords = nextNextEvent ? new List<NextNextEventRecord>() : null;
            MediumInteraction nneePrev = null, nneeHitCentre = null;
            PhaseFunction nneePrevPhase = null, nneeHitPhase = null;
            BoundaryStack nneePrevStack = default, nneeHitStack = default;
            int nneePrevCount = 0, nneePrevDepth = -1, nneeHitCount = 0, nneeHitDepth = -1;
            Point3f nneeHitPoint = default;
            // (the throughput, the densities of the wavelengths and the polarisation of the path at that point before it scattered there, what
            // Russian roulette has divided by since, for the resampling of the next point)
            SampledSpectrum nneeBetaP = default, nneeRP = default;
            PAttenuation nneeRelativeP = PAttenuation.Identity();
            Float nneeRrScale = 1;
            bool nneeResampled = true;
            // (not in pbrt-v4, "snee") The last two points of a medium, with the depth of each, and whether subdivision next event estimation
            // connected from it; and the surface point that came straight after them, for the light that its scattering reaches
            MediumInteraction subdivisionLast = null, subdivisionBefore = null;
            PhaseFunction subdivisionLastPhase = null, subdivisionBeforePhase = null;
            BoundaryStack subdivisionLastStack = default, subdivisionBeforeStack = default;
            int subdivisionLastDepth = -1, subdivisionBeforeDepth = -1;
            bool subdivisionLastActive = false, subdivisionBeforeActive = false;
            SurfaceInteraction subdivisionSurface = null;
            BSDF subdivisionSurfaceBsdf = default;
            MediumInteraction subdivisionSurfaceI = null, subdivisionSurfaceJ = null;
            PhaseFunction subdivisionSurfacePhaseI = null, subdivisionSurfacePhaseJ = null;
            BoundaryStack subdivisionSurfaceStack = default;
            int subdivisionSurfaceDepth = -1;
            LightSampleContext prevIntrCtx = default;
            // ("scgpis") the ensemble BxDF of the last scattering of the path, whose next event estimation the light found by the path is weighed against
            ScEnsembleBxDF prevEnsemble = null;
            // (lightsegments "path") the collisions of a volume whose light is gathered later
            PendingLight lastCollision = null;
            List<PendingLight> middleCollisions = null;
            int volumeCollisions = 0;
            VolumeContext ctx = new VolumeContext();
            ctx.lambda = lambda;
            ctx.time = ray.time;
            if (polarised)
            {
                ctx.polar = new PolarisedGather();
            }
            Services rs = new Services();
            rs.integrator = this;
            rs.sampler = sampler;
            rs.stack = MediumTracking.StartAtCamera(camera);
            rs.rng = TrackingStream.Generator(Hash(ray.o, ray.d), Hash(sampler.Get1D()));
            rs.TallyLayers(true);

            while (true)
            {
                rs.ResetLayers();
                // The next point of the path: the nearest surface, or what the volume that the ray is in says
                Float length = Length(ray.d);
                Ray unit = new Ray(ray.o, ray.d / length, ray.time);
                unit.cameraRay = ray.cameraRay;
                Point3f P;
                VolumeGeometry g;
                bool hit;
                VolumeJoint pending = joint;
                VolumeJoint surfaceJoint = null;
                joint = null;
                Medium medium = MediumTracking.Current(rs.stack);
                // What the volume gathered along the ray (its emission), and the throughput before the ray
                SampledSpectrum Lv = new SampledSpectrum(0f);
                SampledSpectrum betaBeforeRay = beta;
                SampledSpectrum segmentWeight = new SampledSpectrum(1f);
                if (medium != null)
                {
                    ctx.SetP(ray.o);
                    ctx.medium = medium;
                    ctx.lambda = lambda;
                    ctx.mayScatter = depth < maxDepth;
                    ctx.equiangularSamples = depth < equiangularDepth ? equiangularSamples : 1;
                    ctx.mayScatterTwice = depth + 1 < maxDepth;
                    ctx.depth = depth;
                    ctx.throughput = beta;
                    ctx.joint = pending;
                    // The emission that the ray gathers in a medium that the last point of the path also sampled
                    ctx.emissionWeight = 1;
                    ctx.emissionPoint = null;
                    if (depth > 0 && !specularBounce && p_b > 0)
                    {
                        VolumeEmissionLight sampled = medium.EmissionLight();
                        Float pmf = sampled != null && emissionLights.Count > 0 ? pointLightSampler.PMF(prevIntrCtx, sampled) : 0;
                        if (pmf > 0 && sampled.UsesFnee())
                        {
                            ctx.emissionWeight = p_b / (p_b + pmf * sampled.PdfDirection(prevIntrCtx.p(), unit.d, ray.time));
                        }
                        else if (pmf > 0)
                        {
                            ctx.emissionPoint = new VolumeEmissionShare();
                            ctx.emissionPoint.origin = prevIntrCtx.p();
                            ctx.emissionPoint.scatterPdf = p_b;
                            ctx.emissionPoint.pmf = pmf;
                            ctx.emissionPoint.light = sampled;
                            ctx.emissionPoint.time = ray.time;
                        }
                    }
                    // (shadechoice "stochastic") Where the ray of a single scattering volume ends on a surface, the light of the volume is
                    // gathered with the probability of its optical depth and the light of the surface with that of the transmittance
                    surfaceShade = 1;
                    Float volumeShade = 1;
                    VolumeIntegrator choice = medium.volumeIntegrator;
                    bool mayScatterBefore = ctx.mayScatter;
                    if (choice.stochasticShading && choice.scattering != VolumeScattering.Multiple && !medium.IsEmissive() && ctx.mayScatter)
                    {
                        Point3f nearP;
                        Float nearDistance;
                        VolumeGeometry nearG;
                        if (rs.GetNearestHit(unit, out nearP, out nearDistance, out nearG) && nearG.isSurface && !IsInf(nearDistance))
                        {
                            MediumProperties here = medium.SamplePoint(ctx.P, unit.d, lambda, ray.time);
                            Float tau = (here.sigma_a + here.sigma_s).Average() * nearDistance;
                            Float transparent = std.exp(-tau);
                            Float pVolume = Clamp(1 - transparent, 0.1f, 1f);
                            surfaceShade = Clamp(transparent, 0.1f, 1f);
                            if (sampler.Get1D() < pVolume)
                            {
                                volumeShade = 1 / pVolume;
                            }
                            else
                            {
                                volumeShade = 0;
                                ctx.mayScatter = false;
                            }
                        }
                    }
                    if (depth == 0 && aov != null && medium.HasHoldout())
                    {
                        // (Kulla 2017, holdouts) What the volume holds out of the camera ray, for the alpha of the film; the weight
                        // is the transmittance of the ray so far (the path carries it)
                        Point3f holdoutPoint;
                        Float holdoutDistance;
                        VolumeGeometry holdoutGeometry;
                        Float holdoutEnd = rs.GetNearestHit(unit, out holdoutPoint, out holdoutDistance, out holdoutGeometry) ?
                                           holdoutDistance : Infinity;
                        Float held = VolumeHoldout.BackgroundVisibility(unit, medium, holdoutEnd, ref rs.rng, rs.rng.Uniform<Float>(), lambda);
                        aov.AddHoldout(beta.Average() / ctx.r.Average() * held);
                    }
                    Volume volume = Volume.Create(ctx, medium);
                    SampledSpectrum transmittance, weight;
                    Ray wo;
                    // (Metropolis light transport with "samplertracking": each segment has its own numbers of the sampler)
                    if (TrackingStream.Active)
                    {
                        rs.rng = TrackingStream.NextBlock();
                    }
                    hit = volume.Integrate(rs, unit, out Lv, out transmittance, out weight, out P, out wo, out g);
                    ctx.mayScatter = mayScatterBefore;
                    Lv *= volumeShade;
                    segmentWeight = weight * transmittance;
                }
                else
                {
                    Float distance;
                    hit = rs.GetNearestHit(unit, out P, out distance, out g);
                }

                // (not in pbrt-v4, "nnee") The next point of the path is resampled among the one that the path drew and the kept points
                Float nneeScale = 1;
                if (nneePrev != null && nneePrevDepth == depth && nneeResample && medium != null && !nneeResampled)
                {
                    // (once for the point of the path: a ray that goes on through a surface that only bounds a volume is the same candidate)
                    nneeResampled = true;
                    bool classicInMedium = hit && !g.isSurface;
                    NextNextEventRecord taken = NneeResample(rs, ctx, nneePrev, nneePrevPhase, nneePrevStack, nneeRecords, nneePrevCount, nneePrevDepth, classicInMedium,
                                                             classicInMedium ? g.scatter.p() : default, beta * segmentWeight, ctx.r, nneeBetaP * nneeRrScale, nneeRP,
                                                             out nneeScale, out SampledSpectrum betaTaken, out SampledSpectrum rTaken);
                    if (taken != null)
                    {
                        // (the path goes on from the kept point, as a point of the medium that it scattered to from the point before)
                        Vector3f toTaken = Normalize(taken.point - nneePrev.p());
                        taken.selectedDepth = nneePrevDepth;
                        g = new VolumeGeometry();
                        g.isSurface = false;
                        g.scatter = new MediumInteraction(taken.point, -toTaken, nneePrev.time, taken.medium, taken.phase);
                        g.phase = taken.phase;
                        hit = true;
                        P = taken.point;
                        beta = betaTaken;
                        segmentWeight = new SampledSpectrum(1f);
                        ctx.r = rTaken;
                        rs.stack = taken.stack;
                        nneeScale = 1;
                        if (polarised)
                        {
                            relative = nneeRelativeP * (PolarisedGather.PhaseMatrix(nneePrevPhase, nneePrev.wo, toTaken, out PAttenuation toTakenMatrix)
                                ? toTakenMatrix : PAttenuation.Lambert(new SampledSpectrum(1f)));
                        }
                    }
                }

                // Whether the segment ends at a light, which the scattering function found: in the version "light" (next event estimation alone) what
                // a volume emits on such a segment is not counted, as the emission of the light itself is not
                bool endsAtLight = (!hit && infiniteLights.Count > 0) ||
                                   (hit && g.isSurface && g.surface.intr.areaLight != null);
                if (medium != null)
                {
                    if (!(version == PathVersion.Light && depth > 0 && !specularBounce && endsAtLight))
                    {
                        Gather(rs, ref L, ref Lp, betaBeforeRay, relative, ctx, Lv);
                        if (aov != null)
                        {
                            aov.AddLight(betaBeforeRay * Lv, false, true, BxDFFlags.Diffuse, true);
                        }
                    }
                    beta *= segmentWeight;
                    beta *= nneeScale;
                    if (!beta || !ctx.r)
                    {
                        break;
                    }
                }

                if (!hit)
                {
                    foreach (Light light in infiniteLights)
                    {
                        SampledSpectrum Le0 = light.Le(new Ray(ray), lambda);
                        SampledSpectrum found;
                        if (depth == 0 || specularBounce)
                        {
                            found = Le0 / ctx.r.Average();
                            if (manifold != null && depth > 0 && chainOrigin != null && light.Type() == LightType.Infinite)
                            {
                                found *= ManifoldEscapeWeight(ctx, chainOrigin, chainOriginPdf, chainIntr, chainBsdf, ray.d, light, lambda);
                            }
                            if (depth > 0 && subdivisionSurface != null && subdivisionSurfaceDepth == depth)
                            {
                                found *= SubdivisionShare(ctx, subdivisionSurfaceI, subdivisionSurfacePhaseI, subdivisionSurfaceStack, subdivisionSurfaceJ, subdivisionSurfacePhaseJ,
                                                          subdivisionSurface, subdivisionSurfaceBsdf, light, ray.d,
                                                          pointLightSampler.PMF(prevIntrCtx, light) * light.PDF_Li(prevIntrCtx, ray.d, true));
                            }
                        }
                        else
                        {
                            Float p_l = prevEnsemble != null ? EnsembleLightPdf(prevEnsemble, prevIntrCtx, light, ray.d) : pointLightSampler.PMF(prevIntrCtx, light) * light.PDF_Li(prevIntrCtx, ray.d, true);
                            found = straightToLightCounts ? (prevEnsemble != null ? EnsembleHitWeight(p_b, p_l) : HitWeight(p_b, p_l)) * Le0 / ctx.r.Average() : new SampledSpectrum(0f);
                            if (nneeHitCentre != null && nneeHitDepth == depth)
                            {
                                found *= NneeForwardShare(ctx, nneeHitCentre, nneeHitPhase, nneeHitStack, nneeRecords, nneeHitCount, nneeHitDepth - 1, nneeHitPoint, light);
                            }
                            // ("specularnee") the point before the last connected to this light of the surroundings through the last point too
                            if (specularNeeMiddle != null && specularNeeMiddleDepth == depth && manifold != null && manifold.specularNee)
                            {
                                found *= SpecularNeeScatterWeight(ctx, specularNeeMiddleOrigin, specularNeeMiddlePdf, specularNeeMiddle, light, pointLightSampler.PMF(prevIntrCtx, light), ray.d);
                            }
                            // ("omvnee") and through one more point of the surfaces
                            if (specularNeeMiddle != null && specularNeeMiddleDepth == depth && geometrySampler != null)
                            {
                                found *= OmvScatterWeight(ctx, specularNeeMiddleOrigin, specularNeeMiddleBsdf, specularNeeMiddleOrigin.wo, specularNeeMiddlePdf, specularNeeMiddle, light, pointLightSampler.PMF(prevIntrCtx, light), ray.d);
                            }
                            if (subdivisionSurface != null && subdivisionSurfaceDepth == depth)
                            {
                                found *= SubdivisionShare(ctx, subdivisionSurfaceI, subdivisionSurfacePhaseI, subdivisionSurfaceStack, subdivisionSurfaceJ, subdivisionSurfacePhaseJ,
                                                          subdivisionSurface, subdivisionSurfaceBsdf, light, ray.d, p_l);
                            }
                        }
                        // (the path of fewer segments than "minpathlength" ends at no light)
                        if (depth + 1 < minDepth)
                        {
                            found = new SampledSpectrum(0f);
                        }
                        rs.NoteLayer(light.layer, found);
                        // (the polarisation of what the light gives there: a sky)
                        if (ctx.polar != null)
                        {
                            ctx.polar.Add(found, PolarisedEmission.AtInfinity(light, -ray.d, lambda, found));
                        }
                        Gather(rs, ref L, ref Lp, beta, relative, ctx, found);
                        if (aov != null)
                        {
                            aov.AddLight(beta * found, false, false, BxDFFlags.Unset, false);
                        }
                    }
                    break;
                }

                if (!g.isSurface)
                {
                    if (depth == 0 && aov != null)
                    {
                        aov.SetVolumeHit();
                    }
                    // A point of a volume: its "BSDF" is the phase function
                    if (version == PathVersion.SpecularOnly)
                    {
                        break;
                    }
                    if (depth++ >= maxDepth)
                    {
                        break;
                    }
                    MediumInteraction point = g.scatter;
                    direct = g.direct;
                    rs.ResetLayers();
                    // Where the direction is drawn from the mixture of the first wavelength (path-level spectral MIS), the lights are sampled
                    // alone here, and a direction that reaches a light straight from here counts for nothing (the light has it all)
                    bool lightsOnly = pathSpectralMis && g.phase is MixturePhaseFunction chooser && chooser.FirstWavelengthChoosesEvery()
                                      && !polarised && aov == null && g.joint == null && direct == null;
                    ++volumeCollisions;
                    bool byPath = point.medium != null && point.medium.volumeIntegrator.pathSegments && volumeCollisions > 1 && !polarised && aov == null &&
                                  g.joint == null && direct == null && depth + 1 >= minDepth;
                    // ("nnee") the point of a medium straight before this one drew points for the light of this one too
                    nneeHitCentre = null;
                    if (nneePrev != null && nneePrevDepth == depth - 1)
                    {
                        nneeHitCentre = nneePrev;
                        nneeHitPhase = nneePrevPhase;
                        nneeHitStack = nneePrevStack;
                        nneeHitCount = nneePrevCount;
                        nneeHitDepth = depth;
                        nneeHitPoint = point.p();
                        ctx.nneePrev = nneePrev;
                        ctx.nneePrevPhase = nneePrevPhase;
                        ctx.nneePrevStack = nneePrevStack;
                        ctx.nneeRecords = nneeRecords;
                        ctx.nneePrevCount = nneePrevCount;
                    }
                    if (byPath)
                    {
                        // (the collision before this one is now between the first and the last; this one may be the last)
                        if (lastCollision != null)
                        {
                            (middleCollisions ??= new List<PendingLight>()).Add(lastCollision);
                        }
                        lastCollision = new PendingLight(ctx.Copy(), point, g.phase, beta, rs.stack, lightsOnly);
                    }
                    else
                    {
                        ctx.pathDepth = depth;
                        SampledSpectrum volumeLd = SampleLd(rs, ctx, point, false, default, g.phase, sampler, direct, lightsOnly);
                        // (next event estimation is for the paths that are long enough: the shadow segment counts)
                        if (depth + 1 < minDepth)
                        {
                            volumeLd = new SampledSpectrum(0f);
                        }
                        Gather(rs, ref L, ref Lp, beta, relative, ctx, volumeLd);
                        if (aov != null)
                        {
                            aov.AddLight(beta * volumeLd, false, true, BxDFFlags.Diffuse, true);
                        }
                    }
                    ctx.nneePrev = null;
                    // (not in pbrt-v4, "nnee") Next-next event estimation: the light through one more point of the medium, drawn towards the light
                    nneePrev = null;
                    if (nextNextEvent && version == PathVersion.MIS && depth + 1 <= maxDepth && !lightsOnly && g.joint == null && direct == null &&
                        (point.medium == null || !point.medium.volumeIntegrator.pathSegments))
                    {
                        int kept = nneeRecords.Count;
                        nneeBetaP = beta;
                        nneeRP = ctx.r;
                        nneeRelativeP = relative;
                        nneeRrScale = 1;
                        nneeResampled = false;
                        rs.ResetLayers();
                        SampledSpectrum nextNext = SampleLdNextNextEvent(rs, ctx, point, g.phase, nneeRecords, depth);
                        if (depth + 2 < minDepth)
                        {
                            nextNext = new SampledSpectrum(0f);
                        }
                        Gather(rs, ref L, ref Lp, beta, relative, ctx, nextNext);
                        if (aov != null)
                        {
                            aov.AddLight(beta * nextNext, false, true, BxDFFlags.Diffuse, true);
                        }
                        // (the point drew one where the kept points grew)
                        if (nneeRecords.Count > kept)
                        {
                            nneePrev = point;
                            nneePrevPhase = g.phase;
                            nneePrevStack = rs.stack;
                            nneePrevCount = kept;
                            nneePrevDepth = depth;
                        }
                    }
                    // (not in pbrt-v4, "snee") Subdivision next event estimation: the light through one more point of the medium and its boundary
                    subdivisionBefore = subdivisionLast;
                    subdivisionBeforePhase = subdivisionLastPhase;
                    subdivisionBeforeStack = subdivisionLastStack;
                    subdivisionBeforeDepth = subdivisionLastDepth;
                    subdivisionBeforeActive = subdivisionLastActive;
                    subdivisionLast = point;
                    subdivisionLastPhase = g.phase;
                    subdivisionLastStack = rs.stack;
                    subdivisionLastDepth = depth;
                    subdivisionLastActive = subdivisionNee && version == PathVersion.MIS && depth + 2 <= maxDepth && !lightsOnly;
                    if (subdivisionLastActive)
                    {
                        rs.ResetLayers();
                        SampledSpectrum subdivided = SampleLdSubdivision(rs, ctx, point, g.phase);
                        if (depth + 3 < minDepth)
                        {
                            subdivided = new SampledSpectrum(0f);
                        }
                        Gather(rs, ref L, ref Lp, beta, relative, ctx, subdivided);
                        if (aov != null)
                        {
                            aov.AddLight(beta * subdivided, false, true, BxDFFlags.Diffuse, true);
                        }
                    }
                    // One more scattering between this collision and a light at a position, where the volume asks for it (Volume.OnceMoreShare)
                    if (g.joint != null && g.joint.onceMore != VolumeOnceMore.None && depth < maxDepth)
                    {
                        Medium here = MediumTracking.Current(rs.stack);
                        if (here != null)
                        {
                            Volume.OnceMoreStart start = new Volume.OnceMoreStart();
                            start.point = point;
                            start.phase = g.phase;
                            rs.ResetLayers();
                            SampledSpectrum volumeOnceMore = OnceMore(rs, ctx, here, start, g.phase, g.joint);
                            Gather(rs, ref L, ref Lp, beta, relative, ctx, volumeOnceMore);
                            if (aov != null)
                            {
                                aov.AddLight(beta * volumeOnceMore, false, true, BxDFFlags.Diffuse, true);
                            }
                        }
                    }
                    if (lightsOnly && ((MixturePhaseFunction)g.phase).SampleFirstWavelength(point.wo, sampler.Get2D(), out Vector3f mixedDirection, out Float mixedPdf, out SampledSpectrum mixedPdfs))
                    {
                        joint = null;
                        straightToLightCounts = false;
                        beta *= g.phase.pSpectral(point.wo, mixedDirection) / mixedPdf;
                        ctx.r *= mixedPdfs / mixedPdf;
                        p_b = mixedPdf;
                        specularBounce = false;
                        anyNonSpecularBounces = true;
                        chainOrigin = null;
                        prevIntrCtx = new LightSampleContext(point);
                        prevEnsemble = null;
                        ray = point.SpawnRay(mixedDirection);
                    }
                    else
                    {
                        pstd.optional<PhaseFunctionSample> ps = g.phase.Sample_p(point.wo, sampler.Get2D());
                        if (!ps || ps.value().pdf == 0)
                        {
                            break;
                        }
                        straightToLightCounts = true;
                        joint = g.joint;
                        if (joint != null)
                        {
                            joint.phasePdf = ps.value().pdf;
                        }
                        // (the value of the phase function for every wavelength, where it depends on the wavelength: the direction
                        // was drawn with the first)
                        beta *= g.phase.pSpectral(point.wo, ps.value().wi) / ps.value().pdf;
                        if (polarised)
                        {
                            // (only the Rayleigh part of a phase function polarises; the others depolarise)
                            relative *= PolarisedGather.PhaseMatrix(g.phase, point.wo, ps.value().wi, out PAttenuation scatteredPhase)
                                ? scatteredPhase : PAttenuation.Lambert(new SampledSpectrum(1f));
                        }
                        p_b = ps.value().pdf;
                        specularBounce = false;
                        anyNonSpecularBounces = true;
                        // (the manifold next event estimation starts from the point of a medium as from a surface)
                        chainOrigin = manifold != null ? point : null;
                        chainOriginPdf = p_b;
                        ctx.chainBudget = maxDepth - depth;
                        chainIntr.Clear();
                        chainBsdf.Clear();
                        if (aov != null)
                        {
                            aov.AddScattering(false, true, BxDFFlags.Diffuse);
                        }
                        prevIntrCtx = new LightSampleContext(point);
                        prevEnsemble = null;
                        ray = point.SpawnRay(ps.value().wi);
                    }
                }
                else
                {
                    ShapeIntersection si = g.surface;
                    SurfaceInteraction isect = si.intr;
                    // (the distance of the hit in the units of the ray that the interaction is given)
                    Float tHit = si.tHit / length;
                    SampledSpectrum Le = isect.Le(-ray.d, lambda);
                    if ((bool)Le)
                    {
                        SampledSpectrum seen;
                        if (depth == 0 || specularBounce || isect.areaLight == null)
                        {
                            seen = Le / ctx.r.Average();
                            if (manifold != null && depth > 0 && specularBounce && isect.areaLight != null && chainOrigin != null)
                            {
                                seen *= ManifoldHitWeight(ctx, chainOrigin, chainOriginPdf, chainIntr, chainBsdf, isect, isect.areaLight, lambda);
                            }
                        }
                        else
                        {
                            Light areaLight = isect.areaLight;
                            Float p_l = prevEnsemble != null ? EnsembleLightPdf(prevEnsemble, prevIntrCtx, areaLight, ray.d) : pointLightSampler.PMF(prevIntrCtx, areaLight) * areaLight.PDF_Li(prevIntrCtx, ray.d, true);
                            seen = !straightToLightCounts ? new SampledSpectrum(0f) : DirectWeight(direct, areaLight, sampler, ctx.lambda) * (prevEnsemble != null ? EnsembleHitWeight(p_b, p_l) : HitWeight(p_b, p_l)) * Le / ctx.r.Average();
                            // ("specularnee") the point before the last connected to this light through the last point too
                            if (specularNeeMiddle != null && specularNeeMiddleDepth == depth && manifold != null && manifold.specularNee)
                            {
                                seen *= SpecularNeeScatterWeight(ctx, specularNeeMiddleOrigin, specularNeeMiddlePdf, specularNeeMiddle, areaLight, pointLightSampler.PMF(prevIntrCtx, areaLight), ray.d);
                            }
                            // ("omvnee") and through one more point of the surfaces
                            if (specularNeeMiddle != null && specularNeeMiddleDepth == depth && geometrySampler != null)
                            {
                                seen *= OmvScatterWeight(ctx, specularNeeMiddleOrigin, specularNeeMiddleBsdf, specularNeeMiddleOrigin.wo, specularNeeMiddlePdf, specularNeeMiddle, areaLight, pointLightSampler.PMF(prevIntrCtx, areaLight), ray.d);
                            }
                        }
                        // ("nnee") the point of a medium before the last drew points for this light too
                        if (nneeHitCentre != null && nneeHitDepth == depth && !(depth == 0 || specularBounce))
                        {
                            seen *= NneeForwardShare(ctx, nneeHitCentre, nneeHitPhase, nneeHitStack, nneeRecords, nneeHitCount, nneeHitDepth - 1, nneeHitPoint, isect.areaLight);
                        }
                        // ("snee") the point of a medium two points before the last connected to this light through the last two points
                        if (subdivisionSurface != null && subdivisionSurfaceDepth == depth && depth > 0)
                        {
                            seen *= SubdivisionShare(ctx, subdivisionSurfaceI, subdivisionSurfacePhaseI, subdivisionSurfaceStack, subdivisionSurfaceJ, subdivisionSurfacePhaseJ,
                                                     subdivisionSurface, subdivisionSurfaceBsdf, isect.areaLight, ray.d,
                                                     pointLightSampler.PMF(prevIntrCtx, isect.areaLight) * isect.areaLight.PDF_Li(prevIntrCtx, ray.d, true));
                        }
                        // (the path of fewer segments than "minpathlength" ends at no light)
                        if (depth + 1 < minDepth)
                        {
                            seen = new SampledSpectrum(0f);
                        }
                        rs.NoteLayer(isect.areaLight != null ? isect.areaLight.layer : 0, seen);
                        if (polarised)
                        {
                            // (the light of a glowing surface is polarised: PolarisedEmission)
                            ctx.polar.Add(seen, PolarisedEmission.AtHit(isect, -ray.d, lambda, seen));
                        }
                        Gather(rs, ref L, ref Lp, beta, relative, ctx, seen);
                        if (aov != null)
                        {
                            aov.AddLight(beta * seen, false, false, BxDFFlags.Unset, false);
                        }
                    }
                    BSDF bsdf = isect.GetBSDF(ray, ref lambda, camera, scratchBuffer, sampler);
                    ctx.lambda = lambda;
                    if (!bsdf)
                    {
                        // a surface that only bounds a volume
                        if (polarised && PolarisedPathIntegrator.PassedCoat(isect, -ray.d, TransportMode.Radiance, out PAttenuation coat))
                        {
                            relative *= coat;
                        }
                        isect.SkipIntersection(ref ray, tHit);
                        MediumTracking.CrossSurface(ref rs.stack, isect, ray.d);
                        continue;
                    }
                    AovCapture.Surface(visibleSurf, isect, bsdf, lambda, tHit);
                    if (depth++ >= maxDepth)
                    {
                        break;
                    }
                    // Possibly regularize the BSDF (as volpath does)
                    if (regularize && anyNonSpecularBounces)
                    {
                        bsdf.Regularize();
                    }
                    // ("snee") the two points of a medium straight before this one, where the first connected through this surface
                    subdivisionSurface = null;
                    if (subdivisionBeforeActive && subdivisionLastDepth == depth - 1 && subdivisionBeforeDepth == depth - 2)
                    {
                        subdivisionSurface = isect;
                        subdivisionSurfaceBsdf = bsdf;
                        subdivisionSurfaceI = subdivisionBefore;
                        subdivisionSurfacePhaseI = subdivisionBeforePhase;
                        subdivisionSurfaceStack = subdivisionBeforeStack;
                        subdivisionSurfaceJ = subdivisionLast;
                        subdivisionSurfacePhaseJ = subdivisionLastPhase;
                        subdivisionSurfaceDepth = depth;
                    }
                    if (IsNonSpecular(bsdf.Flags()))
                    {
                        rs.ResetLayers();
                        ctx.pathDepth = depth;
                        // ("specularnee") this point connects through the rough conductors; the point before did where the path came straight from it
                        ctx.specularNeeHere = manifold != null && manifold.specularNee;
                        SurfaceInteraction straightFrom = twoPoint && specularNeeOrigin != null && Dot(Normalize(isect.p() - specularNeeOrigin.p()), specularNeeDirection) > 0.999999f ? specularNeeOrigin : null;
                        ctx.specularNeePrev = ctx.specularNeeHere ? straightFrom : null;
                        ctx.specularNeePrevPdf = specularNeeOriginPdf;
                        ctx.specularNeePrevDirection = specularNeeDirection;
                        // ("omvnee") this point connects through one more point of the surfaces; the point before did
                        ctx.omvHere = geometrySampler != null;
                        ctx.omvPrev = ctx.omvHere ? straightFrom : null;
                        ctx.omvPrevBsdf = specularNeeOriginBsdf;
                        ctx.omvPrevPdf = specularNeeOriginPdf;
                        // (the point that the point before connected through: for the light that the scattering from here hits)
                        specularNeeMiddle = straightFrom != null ? isect : null;
                        specularNeeMiddleOrigin = straightFrom;
                        specularNeeMiddleBsdf = specularNeeOriginBsdf;
                        specularNeeMiddlePdf = specularNeeOriginPdf;
                        specularNeeMiddleDepth = depth;
                        if (subdivisionSurface != null)
                        {
                            ctx.subdivisionI = subdivisionSurfaceI;
                            ctx.subdivisionPhaseI = subdivisionSurfacePhaseI;
                            ctx.subdivisionStackI = subdivisionSurfaceStack;
                            ctx.subdivisionJ = subdivisionSurfaceJ;
                            ctx.subdivisionPhaseJ = subdivisionSurfacePhaseJ;
                        }
                        SampledSpectrum surfaceLd = SampleLd(rs, ctx, isect, true, bsdf, null, sampler, null);
                        ctx.subdivisionI = null;
                        ctx.specularNeeHere = false;
                        ctx.specularNeePrev = null;
                        ctx.omvHere = false;
                        ctx.omvPrev = null;
                        // (next event estimation is for the paths that are long enough: the shadow segment counts)
                        if (depth + 1 < minDepth)
                        {
                            surfaceLd = new SampledSpectrum(0f);
                        }
                        if (surfaceShade < 1)
                        {
                            surfaceLd = sampler.Get1D() < surfaceShade ? surfaceLd / surfaceShade : new SampledSpectrum(0f);
                        }
                        Gather(rs, ref L, ref Lp, beta, relative, ctx, surfaceLd);
                        if (aov != null)
                        {
                            bool lightTransmission = Dot(ctx.lastLightDirection, isect.n) * Dot(isect.wo, isect.n) < 0;
                            aov.AddSurfaceLight(beta * surfaceLd, lightTransmission, bsdf, isect.wo, ctx.lastLightDirection);
                        }
                        // One more scattering between this point and a light at a position, in the volume that the path came through, where
                        // that volume asks for it (Volume.OnceMoreShare)
                        Medium around = MediumTracking.Current(rs.stack);
                        if (around != null && around.volumeIntegrator.onceMore != VolumeOnceMore.None && around.volumeIntegrator.scattering == VolumeScattering.Multiple &&
                            depth < maxDepth)
                        {
                            MediumProperties mp = around.SamplePoint(isect.p(), ray.d, lambda, ray.time);
                            if (mp.phase != null)
                            {
                                surfaceJoint = new VolumeJoint();
                                surfaceJoint.side = FaceForward(isect.n, isect.wo);
                                surfaceJoint.ray = new Ray(isect.p(), -isect.wo, ray.time);
                                surfaceJoint.t = 0;
                                surfaceJoint.product = 1;
                                surfaceJoint.phase = mp.phase;
                                surfaceJoint.onceMore = around.volumeIntegrator.onceMore;
                                surfaceJoint.sided = true;
                                Volume.OnceMoreStart start = new Volume.OnceMoreStart();
                                start.point = isect;
                                start.bsdf = bsdf;
                                start.surface = true;
                                start.side = surfaceJoint.side;
                                start.place = new VolumePlace();
                                start.place.medium = around;
                                start.place.stack = rs.stack;
                                rs.ResetLayers();
                                SampledSpectrum surfaceOnceMore = OnceMore(rs, ctx, around, start, mp.phase, null);
                                Gather(rs, ref L, ref Lp, beta, relative, ctx, surfaceOnceMore);
                                if (aov != null)
                                {
                                    aov.AddLight(beta * surfaceOnceMore, false, true, BxDFFlags.Diffuse, true);
                                }
                            }
                        }
                    }
                    Vector3f wo = -ray.d;
                    Float u = sampler.Get1D();
                    // (the polarised path asks the BxDFs that follow one path for the matrix of the path itself)
                    bool pathPolarised = false;
                    PAttenuation pathMatrix = default;
                    Point2f u2 = sampler.Get2D();
                    pstd.optional<BSDFSample> bs = polarised
                        ? bsdf.Sample_f(wo, u, u2, TransportMode.Radiance, BxDFReflTransFlags.All, out pathPolarised, out pathMatrix)
                        : bsdf.Sample_f(wo, u, u2);
                    if (!bs)
                    {
                        break;
                    }
                    beta *= bs.value().f * AbsDot(bs.value().wi, isect.shading.n) / bs.value().pdf;
                    if (polarised)
                    {
                        // The matrix of the scattering over its first element (the throughput has that)
                        PAttenuation scattered;
                        if (pathPolarised)
                        {
                            relative *= pathMatrix;
                        }
                        else if (PolarisedPathIntegrator.SpecularAttenuation(bsdf, isect, wo, bs.value(), TransportMode.Radiance, out scattered))
                        {
                            relative *= scattered * SafeDiv(new SampledSpectrum(1f), scattered.GetIntensity());
                        }
                        else if (PolarisedPathIntegrator.RoughAttenuation(bsdf, isect, wo, bs.value().wi, new SampledSpectrum(1f), TransportMode.Radiance,
                                                                          out scattered))
                        {
                            relative *= scattered;
                        }
                        else
                        {
                            relative *= PAttenuation.Lambert(new SampledSpectrum(1f));
                        }
                    }
                    p_b = bs.value().pdfIsProportional ? bsdf.PDF(wo, bs.value().wi) : bs.value().pdf;
                    specularBounce = bs.value().IsSpecular();
                    anyNonSpecularBounces |= !specularBounce;
                    // ("specularnee") the point that connected, for the next point of the path
                    specularNeeOrigin = twoPoint && !specularBounce && IsNonSpecular(bsdf.Flags()) ? isect : null;
                    specularNeeOriginBsdf = bsdf;
                    specularNeeOriginPdf = p_b;
                    specularNeeDirection = bs.value().wi;
                    if (manifold != null)
                    {
                        if (!specularBounce)
                        {
                            chainOrigin = isect;
                            chainOriginPdf = p_b;
                            ctx.chainBudget = maxDepth - depth;
                            chainIntr.Clear();
                            chainBsdf.Clear();
                        }
                        else if (chainOrigin != null)
                        {
                            chainIntr.Add(isect);
                            chainBsdf.Add(bsdf);
                        }
                    }
                    straightToLightCounts = true;
                    if (aov != null)
                    {
                        aov.AddSurfaceScattering(bsdf, wo, bs.value().wi, bs.value().IsTransmission(), bs.value().flags, bs.value().label);
                    }
                    direct = null;
                    // (the ray that leaves from here is a rival of the scattering that was put between here and a light)
                    if (surfaceJoint != null && !specularBounce)
                    {
                        joint = surfaceJoint;
                        joint.phasePdf = p_b;
                    }
                    if (bs.value().IsTransmission())
                    {
                        etaScale *= Sqr(bs.value().eta);
                    }
                    prevIntrCtx = new LightSampleContext(isect);
                    prevEnsemble = bsdf.GetBxDF() as ScEnsembleBxDF;
                    // (the subsurface material of pbrt-v4: asked with the ray that arrived)
                    BSSRDF bssrdf = isect.GetBSSRDF(ray, ref lambda, camera, scratchBuffer);
                    ctx.lambda = lambda;
                    ray = isect.SpawnRay(ray, bsdf, bs.value().wi, bs.value().flags, bs.value().eta);
                    MediumTracking.CrossSurface(ref rs.stack, isect, ray.d);
                    if (bssrdf != null && bs.value().IsTransmission())
                    {
                        // Account for attenuated subsurface scattering (pbrt-v4 VolPathIntegrator): a probe segment finds the exit point
                        Float uProbe = sampler.Get1D();
                        Point2f upProbe = sampler.Get2D();
                        pstd.optional<BSSRDFProbeSegment> probeSegment = bssrdf.SampleSp(uProbe, upProbe);
                        if (!probeSegment)
                        {
                            break;
                        }
                        // Sample random intersection along the BSSRDF probe segment
                        uint64_t seed = MixBits(FloatToBits((float)sampler.Get1D()));
                        WeightedReservoirSampler<SubsurfaceInteraction> interactionSampler = new WeightedReservoirSampler<SubsurfaceInteraction>(seed);
                        Interaction baseIntr = new Interaction(probeSegment.value().p0, ray.time, (Medium)null);
                        while (true)
                        {
                            Ray probeRay = baseIntr.SpawnRayTo(probeSegment.value().p1);
                            if (probeRay.d == new Vector3f(0, 0, 0))
                            {
                                break;
                            }
                            pstd.optional<ShapeIntersection> siProbe = aggregate.Intersect(probeRay, 1);
                            if (!siProbe)
                            {
                                break;
                            }
                            baseIntr = siProbe.value().intr;
                            if (siProbe.value().intr.material == isect.material)
                            {
                                interactionSampler.Add(new SubsurfaceInteraction(siProbe.value().intr), 1.0f);
                            }
                        }
                        if (interactionSampler.HasSample() == 0)
                        {
                            break;
                        }
                        // Convert the probe intersection to a BSSRDFSample
                        SubsurfaceInteraction exitPoint = interactionSampler.GetSample();
                        BSSRDFSample bssrdfSample = bssrdf.ProbeIntersectionToSample(exitPoint, scratchBuffer);
                        if (!bssrdfSample.Sp || !bssrdfSample.pdf)
                        {
                            break;
                        }
                        // Update the path state for subsurface scattering (the densities of the wavelengths join the ratio of the path)
                        Float subsurfacePdf = interactionSampler.SampleProbability() * bssrdfSample.pdf[0];
                        beta *= bssrdfSample.Sp / subsurfacePdf;
                        ctx.r *= bssrdfSample.pdf / bssrdfSample.pdf[0];
                        if (polarised)
                        {
                            relative *= PAttenuation.Lambert(new SampledSpectrum(1f));
                        }
                        SurfaceInteraction exitIntr = exitPoint;
                        exitIntr.wo = bssrdfSample.wo;
                        BSDF Sw = bssrdfSample.Sw;
                        anyNonSpecularBounces = true;
                        if (regularize)
                        {
                            Sw.Regularize();
                        }
                        // Account for attenuated direct illumination subsurface scattering
                        rs.ResetLayers();
                        ctx.pathDepth = depth;
                        SampledSpectrum subsurfaceLd = SampleLd(rs, ctx, exitIntr, true, Sw, null, sampler, null);
                        if (depth + 1 < minDepth)
                        {
                            subsurfaceLd = new SampledSpectrum(0f);
                        }
                        if (surfaceShade < 1)
                        {
                            subsurfaceLd = sampler.Get1D() < surfaceShade ? subsurfaceLd / surfaceShade : new SampledSpectrum(0f);
                        }
                        Gather(rs, ref L, ref Lp, beta, relative, ctx, subsurfaceLd);
                        // Sample the ray for indirect subsurface scattering (the depth does not grow)
                        Float uSw = sampler.Get1D();
                        pstd.optional<BSDFSample> bsSw = Sw.Sample_f(exitIntr.wo, uSw, sampler.Get2D());
                        if (!bsSw)
                        {
                            break;
                        }
                        beta *= bsSw.value().f * AbsDot(bsSw.value().wi, exitIntr.shading.n) / bsSw.value().pdf;
                        if (polarised)
                        {
                            relative *= PAttenuation.Lambert(new SampledSpectrum(1f));
                        }
                        p_b = bsSw.value().pdfIsProportional ? Sw.PDF(exitIntr.wo, bsSw.value().wi) : bsSw.value().pdf;
                        straightToLightCounts = true;
                        specularBounce = bsSw.value().IsSpecular();
                        joint = null;
                        direct = null;
                        prevIntrCtx = new LightSampleContext(exitIntr);
                        prevEnsemble = null;
                        ray = new RayDifferential(exitIntr.SpawnRay(bsSw.value().wi));
                        MediumTracking.CrossSurface(ref rs.stack, exitIntr, ray.d);
                    }
                }

                // (SmallUPBP's kSpecOnly: a path that scatters other than by a specular bounce ends)
                if (!beta || (version == PathVersion.SpecularOnly && !specularBounce))
                {
                    break;
                }
                SampledSpectrum rrBeta = beta * etaScale / ctx.r.Average();
                if (rrBeta.MaxComponentValue() < 1 && depth > 1)
                {
                    Float q = std.max<Float>(0, 1 - rrBeta.MaxComponentValue());
                    if (sampler.Get1D() < q)
                    {
                        break;
                    }
                    beta /= 1 - q;
                    nneeRrScale /= 1 - q;
                }
            }
            if (lastCollision != null)
            {
                // The last collision always gathers its light; one of the collisions between the first and the last gathers its, chosen by
                // the CDF of their throughputs (mixed with a uniform choice), and counts for all of them
                SavedStack saved = new SavedStack(rs.stack);
                Gather(rs, ref L, ref Lp, lastCollision.beta, relative, lastCollision.ctx, LightOf(rs, lastCollision, sampler));
                if (middleCollisions != null)
                {
                    double total = 0;
                    Float[] weights = new Float[middleCollisions.Count];
                    for (int i = 0; i < weights.Length; ++i)
                    {
                        weights[i] = 0.5f * middleCollisions[i].beta.Average() / std.max(middleCollisions[i].ctx.r.Average(), 1e-20f) + 0.5f;
                        total += weights[i];
                    }
                    double u = sampler.Get1D() * total, sum = 0;
                    int chosen = weights.Length - 1;
                    for (int i = 0; i < weights.Length; ++i)
                    {
                        sum += weights[i];
                        if (u < sum)
                        {
                            chosen = i;
                            break;
                        }
                    }
                    Float probability = (Float)(weights[chosen] / total);
                    SampledSpectrum lit = LightOf(rs, middleCollisions[chosen], sampler) / probability;
                    Gather(rs, ref L, ref Lp, middleCollisions[chosen].beta, relative, middleCollisions[chosen].ctx, lit);
                }
                saved.Restore(ref rs.stack);
            }
            if (aov != null)
            {
                if (polarised)
                {
                    StokesVector stokes = PolarisedPathIntegrator.SensorStokes(camera, cameraRay, lambda[0], Lp, cameraDirection, cameraUp);
                    aov.SetStokes(stokes.s0, stokes.s1, stokes.s2, stokes.s3);
                }
                else
                {
                    aov.SetStokes(L, new SampledSpectrum(0.0f), new SampledSpectrum(0.0f), new SampledSpectrum(0.0f));
                }
            }
            if (polarised)
            {
                return PolarisedPathIntegrator.MeasureCameraRay(camera, cameraRay, lambda[0], Lp, analyser, analyserAngle, measurement, cameraDirection,
                                                                cameraUp);
            }
            return L;
        }

        public override string ToString()
        {
            return StringPrintf("[ IntegralVolPathIntegrator maxDepth: %d version: %d minPathLength: %d lightSampler: %s ]", maxDepth, (int)version, minDepth,
                                lightSampler);
        }

        public static IntegralVolPathIntegrator Create(ParameterDictionary parameters, Camera camera, Sampler sampler, Primitive aggregate, List<Light> lights,
                                                       FileLoc loc)
        {
            IntegralVolPathIntegrator integrator = new IntegralVolPathIntegrator(parameters.GetOneInt("maxdepth", 5), camera, sampler, aggregate, lights,
                                                                                 parameters.GetOneString("lightsampler", "bvh"));
            integrator.ParseOptions(parameters, camera, aggregate, loc);
            integrator.ParseManifold(parameters, aggregate, loc);
            integrator.ParseVersion(parameters, loc);
            return integrator;
        }
    }
}
