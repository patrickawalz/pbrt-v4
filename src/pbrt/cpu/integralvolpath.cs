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
// weighs the two strategies is the power heuristic of the volumes. The settings of a volume that make it draw two points jointly or put
// one more scattering before a light (VolumeGeometry.joint) are the production path tracer's and are an error here.

using System;
using System.Collections.Generic;

using PLight = pbrt.PolarisedLightSystem.Light;
using PAttenuation = pbrt.PolarisedLightSystem.Attenuation;

namespace pbrt
{
    using static pbrt;

    public sealed unsafe class IntegralVolPathIntegrator : VolumePathSupport
    {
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
            bool specularBounce = true;
            bool anyNonSpecularBounces = false;
            LightSampleContext prevIntrCtx = default;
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
            rs.stack = MediumTracking.Start(camera.GetMedium());
            rs.rng = new RNG(Hash(ray.o, ray.d), Hash(sampler.Get1D()));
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
                    ctx.mayScatterTwice = false;
                    ctx.depth = depth;
                    ctx.throughput = beta;
                    ctx.joint = null;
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
                    Volume volume = Volume.Create(ctx, medium);
                    SampledSpectrum transmittance, weight;
                    Ray wo;
                    hit = volume.Integrate(rs, unit, out Lv, out transmittance, out weight, out P, out wo, out g);
                    segmentWeight = weight * transmittance;
                    if (hit && g.joint != null)
                    {
                        ErrorExit("\"integralvolpath\": a volume draws two points jointly or puts one more scattering before a light (\"doublescattering\", \"oncemore\", \"lightsegments\"); VolPathTracer has no such thing, use \"volpath\".");
                    }
                }
                else
                {
                    Float distance;
                    hit = rs.GetNearestHit(unit, out P, out distance, out g);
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
                        }
                        else
                        {
                            Float p_l = pointLightSampler.PMF(prevIntrCtx, light) * light.PDF_Li(prevIntrCtx, ray.d, true);
                            found = HitWeight(p_b, p_l) * Le0 / ctx.r.Average();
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
                    SampledSpectrum volumeLd = SampleLd(rs, ctx, point, false, default, g.phase, sampler, direct);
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
                    pstd.optional<PhaseFunctionSample> ps = g.phase.Sample_p(point.wo, sampler.Get2D());
                    if (!ps || ps.value().pdf == 0)
                    {
                        break;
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
                    ray = point.SpawnRay(ps.value().wi);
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
                            Float p_l = pointLightSampler.PMF(prevIntrCtx, areaLight) * areaLight.PDF_Li(prevIntrCtx, ray.d, true);
                            seen = DirectWeight(direct, areaLight, sampler, ctx.lambda) * HitWeight(p_b, p_l) * Le / ctx.r.Average();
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
                    if (IsNonSpecular(bsdf.Flags()))
                    {
                        rs.ResetLayers();
                        SampledSpectrum surfaceLd = SampleLd(rs, ctx, isect, true, bsdf, null, sampler, null);
                        // (next event estimation is for the paths that are long enough: the shadow segment counts)
                        if (depth + 1 < minDepth)
                        {
                            surfaceLd = new SampledSpectrum(0f);
                        }
                        Gather(rs, ref L, ref Lp, beta, relative, ctx, surfaceLd);
                        if (aov != null)
                        {
                            bool lightTransmission = Dot(ctx.lastLightDirection, isect.n) * Dot(isect.wo, isect.n) < 0;
                            aov.AddSurfaceLight(beta * surfaceLd, lightTransmission, bsdf, isect.wo, ctx.lastLightDirection);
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
                    if (aov != null)
                    {
                        aov.AddSurfaceScattering(bsdf, wo, bs.value().wi, bs.value().IsTransmission(), bs.value().flags, bs.value().label);
                    }
                    direct = null;
                    if (bs.value().IsTransmission())
                    {
                        etaScale *= Sqr(bs.value().eta);
                    }
                    prevIntrCtx = new LightSampleContext(isect);
                    ray = isect.SpawnRay(ray, bsdf, bs.value().wi, bs.value().flags, bs.value().eta);
                    MediumTracking.CrossSurface(ref rs.stack, isect, ray.d);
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
                }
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
            integrator.ParseVersion(parameters, loc);
            return integrator;
        }
    }
}
