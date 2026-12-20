// (not in pbrt-v4) cpu/productionpath.cs
//
// Integrator "production": the path tracer of Fong et al., "Production Volume Rendering" (SIGGRAPH 2017 course), section 3.
// It is a surface path tracer (next event estimation and BSDF sampling, combined by the power heuristic) that knows nothing
// of how a volume is integrated: when the ray is inside a surface whose material has a volume, it asks for that volume and
// calls Volume.Integrate(), which returns the next point of the path (a surface, or a point of the volume with its phase
// function), what was gathered on the way and the weight of the step; its shadow rays call Volume.Transmittance(). Each
// volume is integrated the way its medium asks ("string scattering": every scattering, one, or absorption alone), so one
// image can hold all three (productionvolume.cs).
//
// The volumes come from the materials, as on the rest of this branch (Material.GetVolume, "string volume" on a material, the
// BoundaryStack with its priorities and overlaps); a MediumInterface of pbrt-v4 is read as one.
//
//   integer maxdepth       scatterings at surfaces and in volumes (5)
//   string lightsampler    as "path"
//
// A medium whose emission is sampled as a light ("bool emission_nee" on the medium, media_emission_light.cs) is a light among
// the lights at every point of the path: one sample there, of a light or of an emission (pointLightSampler). The sample is
// a point of the volume, with what it emits and the transmittance up to it; with "bool emission_fnee" it is the direction
// of such a point, and the emission is gathered along the whole ray (Volume.EmissionOver). The emission that the path
// gathers along its own ray (Volume.Integrate) is the other strategy for the same integral. Against the sample of a point
// each point of the ray has its own weight (VolumeEmissionShare); against the sample of a direction the two share by the
// densities of the direction (VolumeContext.emissionWeight). The volumes that light points of their own sample an
// emission beside the lights, chosen by its power, the same two ways (SampleEmission).
//
// "bool polarised": the path carries the polarisation of the light (Li, PolarisedGather), and the sensor measures what
// "analyser" and "measure" say, as "polpath" does. "bool regularize" regularises the BSDFs after a non-specular bounce, as volpath does.
// ("prodvolpath" is this integrator with volpath's parameters: the volpath's equiangular sampling is done by the volumes, "distancesampling")

using System;
using System.Collections.Generic;

using PLight = pbrt.PolarisedLightSystem.Light;
using PAttenuation = pbrt.PolarisedLightSystem.Attenuation;

namespace pbrt
{
    using static pbrt;

    public unsafe class ProductionPathIntegrator : VolumePathSupport
    {
        protected override bool AllowsGpisEnsemble()
        {
            return true;
        }

        public ProductionPathIntegrator(int maxDepth, Camera camera, Sampler sampler, Primitive aggregate, List<Light> lights, string lightSampleStrategy)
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
            // (not in pbrt-v4) The arbitrary output variables of the film
            AovSample aov = visibleSurf != null ? visibleSurf.aov : null;
            int depth = 0;
            Float p_b = 0, etaScale = 1;
            // What weighs the light that arrives straight from a light at the last point of a volume, where the volume gathered
            // a share of that light by itself (VolumeGeometry.direct); null where it did not
            VolumeDirectWeight direct = null;
            // The collision of a volume that the next ray leaves from, where the volume draws two points jointly
            // (VolumeGeometry.joint); null otherwise
            VolumeJoint joint = null;
            bool specularBounce = true;
            // The probability that the light of the next surface hit is gathered (shadechoice "stochastic")
            Float surfaceShade = 1;
            // False right after a direction drawn with path-level spectral MIS: a light reached straight from there was sampled
            bool straightToLightCounts = true;
            bool anyNonSpecularBounces = false;
            LightSampleContext prevIntrCtx = default;
            // ("scgpis") the ensemble BxDF of the last scattering of the path, whose next event estimation the light found by the path is weighed against
            ScEnsembleBxDF prevEnsemble = null;
            VolumeContext ctx = new VolumeContext();
            ctx.lambda = lambda;
            ctx.time = ray.time;
            if (polarised)
            {
                ctx.polar = new PolarisedGather();
            }
            // (lightsegments "path", course section 4.3) the collisions of a volume whose light is gathered later: the one that may
            // be the last, and the ones between the first and the last, one of which is chosen
            PendingLight lastCollision = null;
            List<PendingLight> middleCollisions = null;
            int volumeCollisions = 0;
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
                Point3f P;
                VolumeGeometry g;
                bool hit;
                VolumeJoint pending = joint;
                VolumeJoint surfaceJoint = null;
                joint = null;
                Medium medium = MediumTracking.Current(rs.stack);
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
                    // (the point that this ray leaves from, where a volume draws two points jointly or puts one more scattering
                    // before a light: for this ray only)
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
                    // (shadechoice "stochastic", course section 4.2.5) Where the ray of a single scattering volume ends on a surface, the light of
                    // the volume is gathered with the probability of its optical depth and the light of the surface with that of the
                    // transmittance, each divided by it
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
                    SampledSpectrum Lv, transmittance, weight;
                    Ray wo;
                    // (Metropolis light transport with "samplertracking": each segment has its own numbers of the sampler)
                    if (TrackingStream.Active)
                    {
                        rs.rng = TrackingStream.NextBlock();
                    }
                    hit = volume.Integrate(rs, unit, out Lv, out transmittance, out weight, out P, out wo, out g);
                    ctx.mayScatter = mayScatterBefore;
                    Lv *= volumeShade;
                    if (depth + 1 < minDepth)
                    {
                        Lv = new SampledSpectrum(0f);
                    }
                    Gather(rs, ref L, ref Lp, beta, relative, ctx, Lv);
                    if (aov != null)
                    {
                        // (the emission of the volume along the segment, and the light that its points sample)
                        aov.AddLight(beta * Lv, false, true, BxDFFlags.Diffuse, true);
                    }
                    beta *= weight * transmittance;
                    if (!beta || !ctx.r)
                    {
                        break;
                    }
                }
                else
                {
                    Float distance;
                    hit = rs.GetNearestHit(unit, out P, out distance, out g);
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
                        }
                        else
                        {
                            Float p_l = prevEnsemble != null ? EnsembleLightPdf(prevEnsemble, prevIntrCtx, light, ray.d) : pointLightSampler.PMF(prevIntrCtx, light) * light.PDF_Li(prevIntrCtx, ray.d, true);
                            found = straightToLightCounts ? (prevEnsemble != null ? EnsembleHitWeight(p_b, p_l) : HitWeight(p_b, p_l)) * Le0 / ctx.r.Average() : new SampledSpectrum(0f);
                        }
                        if (depth < minDepth)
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
                    if (depth++ >= maxDepth)
                    {
                        break;
                    }
                    MediumInteraction point = g.scatter;
                    direct = g.direct;
                    rs.ResetLayers();
                    // Where the direction is drawn from the mixture of the first wavelength (path-level spectral MIS), the lights are
                    // sampled alone here: what weighs a light against the phase function is not the same for every wavelength, and a
                    // direction that reaches a light straight from here counts for nothing (the light has it all)
                    bool lightsOnly = pathSpectralMis && g.phase is MixturePhaseFunction chooser && chooser.FirstWavelengthChoosesEvery()
                                      && !polarised && aov == null && g.joint == null && direct == null;
                    ++volumeCollisions;
                    bool byPath = point.medium != null && point.medium.volumeIntegrator.pathSegments && volumeCollisions > 1 && !polarised && aov == null &&
                                  g.joint == null && direct == null;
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
                        Gather(rs, ref L, ref Lp, beta, relative, ctx, volumeLd);
                        if (aov != null)
                        {
                            aov.AddLight(beta * volumeLd, false, true, BxDFFlags.Diffuse, true);
                        }
                    }
                    // One more scattering between this collision and a light at a position, where the volume asks for it
                    // (Volume.OnceMoreShare): the light of the next collision, which the path may still reach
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
                        }
                        else
                        {
                            Light areaLight = isect.areaLight;
                            Float p_l = prevEnsemble != null ? EnsembleLightPdf(prevEnsemble, prevIntrCtx, areaLight, ray.d) : pointLightSampler.PMF(prevIntrCtx, areaLight) * areaLight.PDF_Li(prevIntrCtx, ray.d, true);
                            seen = !straightToLightCounts ? new SampledSpectrum(0f) : DirectWeight(direct, areaLight, sampler, ctx.lambda) * (prevEnsemble != null ? EnsembleHitWeight(p_b, p_l) : HitWeight(p_b, p_l)) * Le / ctx.r.Average();
                        }
                        if (depth < minDepth)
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
                    if (IsNonSpecular(bsdf.Flags()))
                    {
                        rs.ResetLayers();
                        ctx.pathDepth = depth;
                        SampledSpectrum surfaceLd = SampleLd(rs, ctx, isect, true, bsdf, null, sampler, null);
                        if (depth < minDepth)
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
                        // One more scattering between this point and a light at a position, in the volume that the path
                        // came through, where that volume asks for it (Volume.OnceMoreShare)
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
                    straightToLightCounts = true;
                    specularBounce = bs.value().IsSpecular();
                    anyNonSpecularBounces |= !specularBounce;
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
                        if (depth < minDepth)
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
                }
            }
            if (lastCollision != null)
            {
                // The last collision always gathers its light; one of the collisions between the first and the last gathers its,
                // chosen by the CDF of their throughputs (mixed with a uniform choice), and counts for all of them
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

        public override string ToString() { return StringPrintf("[ ProductionPathIntegrator maxDepth: %d lightSampler: %s ]", maxDepth, lightSampler); }

        public static ProductionPathIntegrator Create(ParameterDictionary parameters, Camera camera, Sampler sampler, Primitive aggregate, List<Light> lights,
                                                      FileLoc loc)
        {
            ProductionPathIntegrator integrator = new ProductionPathIntegrator(parameters.GetOneInt("maxdepth", 5), camera, sampler, aggregate, lights,
                                                                               parameters.GetOneString("lightsampler", "bvh"));
            integrator.ParseOptions(parameters, camera, aggregate, loc);
            return integrator;
        }

    }
}
