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

    // The versions of the path estimator of "integralvolpath" (SmallUPBP's VolPathTracer): "mis" weighs next event estimation against the
    // scattering function, "direct" has next event estimation alone for what is lit at a scattering point, "light" has the scattering
    // function alone (a light is found by chance), "specularonly" counts a light only when a chain of specular bounces leads to it.
    public enum PathVersion
    {
        MIS,
        Direct,
        Light,
        SpecularOnly
    }

    public unsafe class ProductionPathIntegrator : RayIntegrator
    {
        private bool pathSpectralMis;
        // (SmallUPBP) What the path estimator does; the least number of scattering points before a light that counts
        protected PathVersion version = PathVersion.MIS;
        protected int minDepth = 0;

        public ProductionPathIntegrator(int maxDepth, Camera camera, Sampler sampler, Primitive aggregate, List<Light> lights, string lightSampleStrategy)
            : base(camera, sampler, aggregate, lights)
        {
            this.maxDepth = maxDepth;
            lightSampler = LightSampler.Create(lightSampleStrategy, lights.ToArray(), new Allocator());
            // The media whose emission is sampled. At a point of the path they are lights among the lights: one sample there,
            // of a light or of an emission (pointLightSampler). The volumes that light points of their own keep the lights
            // apart (lightSampler) and choose an emission by its power.
            emissionLights = Medium.EmissionLights();
            foreach (VolumeEmissionLight light in emissionLights)
            {
                emissionAtPoints |= !light.UsesFnee();
            }
            pointLightSampler = emissionLights.Count > 0
                                    ? LightSampler.Create(lightSampleStrategy, Medium.AddEmissionLights(lights).ToArray(), new Allocator())
                                    : lightSampler;
            // (not in pbrt-v4) Path-level spectral MIS at overlapping volumes of different colour: only where no strategy of the
            // path is weighed against the phase function (every light a point light, no emission of volumes)
            pathSpectralMis = emissionLights.Count == 0 && Environment.GetEnvironmentVariable("MAGI_PATHMIS") != "0";
            emissionPmf = new Float[emissionLights.Count];
            emissionBounds = new Bounds3f[emissionLights.Count];
            Float total = 0;
            for (int i = 0; i < emissionLights.Count; ++i)
            {
                emissionBounds[i] = emissionLights[i].RenderBounds();
                emissionPmf[i] = emissionLights[i].Phi(SampledWavelengths.SampleUniform(0.5f)).Average();
                total += emissionPmf[i];
            }
            for (int i = 0; i < emissionLights.Count; ++i)
            {
                emissionPmf[i] = total > 0 ? emissionPmf[i] / total : 1f / emissionLights.Count;
            }
        }

        // The probability of choosing the light of the emission of a medium; 0 for a medium that is not sampled
        private Float EmissionPmf(VolumeEmissionLight light)
        {
            for (int i = 0; i < emissionLights.Count; ++i)
            {
                if (emissionLights[i] == light)
                {
                    return emissionPmf[i];
                }
            }
            return 0;
        }

        // Forward next event estimation of the emission of a medium (Simon et al. 2017; Huang et al. 2021), at a surface or at
        // a point of a volume: f times the emission along the ray of a direction drawn towards the emission, over the density
        // of the direction, over the densities of the path and of the beam; `weighted`: with the weight against the direction that the BSDF or
        // the phase function samples. The volume of each segment answers for its emission and its transmittance. The stack is
        // a copy.
        private SampledSpectrum SampleEmission(Services rs, VolumeContext ctx, Interaction intr, bool surface, BSDF bsdf, PhaseFunction phase, Sampler sampler,
                                               BoundaryStack stack, SampledSpectrum pathR, bool weighted)
        {
            SampledSpectrum emitted = new SampledSpectrum(0f);
            if (emissionLights.Count == 0)
            {
                return emitted;
            }
            Float uChoice = sampler.Get1D();
            Point2f uPoint = sampler.Get2D();
            Float uz = sampler.Get1D();
            int index = 0;
            Float cumulative = emissionPmf[0];
            while (index + 1 < emissionLights.Count && uChoice >= cumulative)
            {
                ++index;
                cumulative += emissionPmf[index];
            }
            return SampleEmission(rs, ctx, intr, surface, bsdf, phase, uPoint, uz, stack, pathR, weighted, emissionLights[index], emissionPmf[index]);
        }

        // The same for the light of one emission, chosen with the probability pmf. "emission_nee" alone: a point of the
        // volume, with what it emits towards here and the transmittance up to it. With "emission_fnee": the direction of such
        // a point, and all that the medium emits along it (Volume.EmissionOver). Either way the other strategy for the same
        // light is the emission that a ray gathers after a direction from the scattering function, and the two differ in how
        // the direction is drawn: the density of the direction of a point of the volume (VolumeEmissionLight.PdfDirection)
        // against that of the scattering function, the balance heuristic, which does not depend on where along the direction
        // the emission is.
        private SampledSpectrum SampleEmission(Services rs, VolumeContext ctx, Interaction intr, bool surface, BSDF bsdf, PhaseFunction phase, Point2f uPoint,
                                               Float uz, BoundaryStack stack, SampledSpectrum pathR, bool weighted, VolumeEmissionLight light, Float pmf)
        {
            SampledSpectrum emitted = new SampledSpectrum(0f);
            int index = emissionLights.IndexOf(light);
            Vector3f wi;
            Float pdfDirection;
            pstd.optional<LightLiSample> atPoint = default;
            if (!(pmf > 0) || index < 0)
            {
                return emitted;
            }
            if (light.UsesFnee())
            {
                if (!light.SampleDirection(intr.p(), uPoint, uz, ctx.time, out wi, out pdfDirection))
                {
                    return emitted;
                }
            }
            else
            {
                LightSampleContext from = new LightSampleContext(new Point3fi(intr.p()), new Normal3f(0, 0, 0), new Normal3f(0, 0, 0), ctx.time);
                atPoint = light.SampleLiVolume(from, uPoint, uz, ctx.lambda);
                if (!atPoint || !(atPoint.value().pdf > 0))
                {
                    return emitted;
                }
                wi = atPoint.value().wi;
                pdfDirection = 0;
            }
            Vector3f wo = intr.wo;
            SampledSpectrum f;
            Float scatterPdf;
            if (surface)
            {
                f = bsdf.f(wo, wi) * AbsDot(wi, ((SurfaceInteraction)intr).shading.n);
                scatterPdf = bsdf.PDF(wo, wi);
            }
            else
            {
                f = phase.pSpectral(wo, wi);
                scatterPdf = phase.PDF(wo, wi);
            }
            if (!f)
            {
                return emitted;
            }
            Float p_e = pmf * pdfDirection;
            Float w = weighted ? p_e / (p_e + scatterPdf) : 1;
            if (!light.UsesFnee())
            {
                // The point: its weight against the ray that a direction from the scattering function sends through it
                // (VolumeEmissionShare), and it has to be in the medium that emits, behind whatever the ray passes on the way
                Point3f at = atPoint.value().pLight.p();
                MediumProperties there = light.Medium().SamplePoint(at, wi, ctx.lambda, ctx.time);
                VolumeEmissionShare share = new VolumeEmissionShare();
                share.origin = intr.p();
                share.scatterPdf = scatterPdf;
                share.pmf = pmf;
                share.light = light;
                share.time = ctx.time;
                w = share.OfSample(at, there.sigma_a + there.sigma_s);
                SampledSpectrum beamR;
                BoundaryStack around;
                SampledSpectrum through = ShadowTransmittance(rs, ctx, intr, atPoint.value().pLight, stack, out beamR, out around);
                SampledSpectrum density = pathR * beamR;
                if (!through || !density || MediumTracking.Current(around) != light.Medium())
                {
                    return emitted;
                }
                SampledSpectrum scatteredPoint = Scattered(ctx, intr, surface, bsdf, phase, wo, wi, w * f * atPoint.value().L * through / (pmf * atPoint.value().pdf) / density.Average());
                rs.NoteLayer(light.layer, scatteredPoint);
                return scatteredPoint;
            }
            Ray ray = intr.SpawnRay(wi);
            MediumTracking.CrossSurface(ref stack, intr, ray.d);
            SampledSpectrum savedR = ctx.r;
            Point3f savedP = ctx.P;
            Medium savedMedium = ctx.medium;
            ctx.r = new SampledSpectrum(1f);
            SampledSpectrum T = new SampledSpectrum(1f);
            while (true)
            {
                // (nothing more is gathered once the ray has left the box of the emission)
                Float t0, t1;
                if (!emissionBounds[index].IntersectP(ray.o, ray.d, Infinity, &t0, &t1))
                {
                    break;
                }
                pstd.optional<ShapeIntersection> si = Intersect(ray);
                Medium medium = MediumTracking.Current(stack);
                if (medium != null)
                {
                    Point3f end = ray.Apply(si ? si.value().tHit : Unbounded);
                    ctx.SetP(ray.o);
                    ctx.medium = medium;
                    Volume volume = Volume.Create(ctx, medium);
                    SampledSpectrum density = pathR * ctx.r;
                    if (medium == light.Medium() && (bool)density)
                    {
                        emitted += T * volume.EmissionOver(rs, ray.o, end, density);
                    }
                    if (!si || !emissionBounds[index].IntersectP(end, ray.d, Infinity, &t0, &t1))
                    {
                        break;
                    }
                    T *= volume.Transmittance(rs, ray.o, end);
                    if (!T)
                    {
                        break;
                    }
                }
                if (!si)
                {
                    break;
                }
                SurfaceInteraction isect = si.value().intr;
                if (ThinCoatMaterial.Blocks(isect, ray.d))
                {
                    break;
                }
                ray = isect.SpawnRay(wi);
                MediumTracking.CrossSurface(ref stack, isect, ray.d);
            }
            ctx.r = savedR;
            ctx.SetP(savedP);
            ctx.medium = savedMedium;
            SampledSpectrum scatteredEmission = Scattered(ctx, intr, surface, bsdf, phase, wo, wi, w * f * emitted / p_e);
            rs.NoteLayer(light.layer, scatteredEmission);
            return scatteredEmission;
        }

        // What a point scatters of the emission of a medium that it sampled, with its polarisation for the polarised path
        private SampledSpectrum Scattered(VolumeContext ctx, Interaction intr, bool surface, BSDF bsdf, PhaseFunction phase, Vector3f wo, Vector3f wi,
                                          SampledSpectrum scattered)
        {
            if (ctx.polar != null && (bool)scattered)
            {
                // The emission of a medium is unpolarised; the scattering towards the path polarises it
                if (surface)
                {
                    ctx.polar.Add(scattered, PolarisedPathIntegrator.ConnectionAttenuation(bsdf, (SurfaceInteraction)intr, wo, wi, TransportMode.Radiance) *
                                             new PLight(scattered));
                }
                else
                {
                    ctx.polar.ScatteredUnpolarised(scattered, phase, wo, wi);
                }
            }
            return scattered;
        }

        // Once-more scattered next-event estimation from a point of the path, in the volume there, by the implementation that
        // the volume asks for
        internal SampledSpectrum OnceMore(Services rs, VolumeContext ctx, Medium medium, Volume.OnceMoreStart start, PhaseFunction proposal, VolumeJoint at)
        {
            bool pathWeights = !(medium.volumeIntegrator.tracker is DecompositionTracker);
            Medium savedMedium = ctx.medium;
            ctx.medium = medium;
            Volume volume = Volume.Create(ctx, medium);
            SampledSpectrum result = medium.volumeIntegrator.onceMore == VolumeOnceMore.OnceMore ? volume.OnceMoreShare(rs, start, proposal, at, pathWeights)
                                                                                                 : volume.OnceMoreShare2(rs, start, proposal, at, pathWeights);
            ctx.medium = savedMedium;
            return result;
        }


        // A light that the shadow of the planet cuts the segments for: the sun or a distant light, whose direction does not depend on the point
        internal static bool ShadowAwareLight(Light light)
        {
            return light is SunLight || light is DistantLight;
        }

        // (prodbidir) The services of the volumes for a walk of bdpt that is given the sampler
        public Services NewServices(Sampler sampler, BoundaryStack stack, RNG random)
        {
            Services rs = new Services();
            rs.integrator = this;
            rs.sampler = sampler;
            rs.stack = stack;
            rs.rng = random;
            rs.TallyLayers(true);
            return rs;
        }

        // (prodbidir) The number of equiangular (or uniform) points that a volume draws on a ray at the depth
        public int EquiangularSamplesAt(int depth)
        {
            return depth < equiangularDepth ? equiangularSamples : 1;
        }

        // (prodbidir) Whether the volume of the medium gathers light by itself along the rays that it integrates (a single scattering volume,
        // the points that its distance sampling draws about the lights, the emission of the medium, one more scattering): the paths through
        // its points are the production path tracer's alone, with its own weights, and no light subpath connects to them
        public static bool Gathers(Medium medium)
        {
            VolumeIntegrator settings = medium.volumeIntegrator;
            return settings.scattering != VolumeScattering.Multiple || settings.MixesDistance || settings.DistanceMode != VolumeDistanceSampling.Density ||
                   settings.onceMore != VolumeOnceMore.None || settings.doubleScattering != VolumeDoubleScattering.None || medium.IsEmissive();
        }

        // (prodbidir) The transmittance of a connection between two points of a path of bdpt, through the volumes and the surfaces that only
        // bound them (zero behind a surface that stops it), with the densities of the wavelengths along it and the medium at its end
        public SampledSpectrum ConnectionTransmittance(Interaction p0, Interaction p1, BoundaryStack stack, SampledWavelengths lambda,
                                                        out SampledSpectrum beamR, out Medium endMedium)
        {
            Services rs = NewServices(null, stack, new RNG(Hash(p0.p()), Hash(p1.p())));
            VolumeContext ctx = new VolumeContext();
            ctx.lambda = lambda;
            ctx.time = p0.time;
            BoundaryStack end;
            SampledSpectrum T = ShadowTransmittance(rs, ctx, p0, p1, stack, out beamR, out end);
            endMedium = MediumTracking.Current(end);
            return T;
        }

        // The length of a ray that leaves the scene, for the volumes that are asked between two points
        private const Float Unbounded = 1e18f;

        // The services that a volume is given: the nearest hit, random numbers, and a sample of the lights
        public sealed class Services : VolumeServices
        {
            public ProductionPathIntegrator integrator;
            public Sampler sampler;
            public BoundaryStack stack;
            // (not in pbrt-v4) Whose light a point of the path gathered: what each light layer gave to what the point has gathered
            // so far (by its mean over the wavelengths), for the path of Li() with more than one layer; null otherwise
            private SampledSpectrum[] layerTally;
            private bool layerTallied;

            public void TallyLayers(bool on)
            {
                if (on && LightLayers.Scene.Count > 1)
                {
                    layerTally = new SampledSpectrum[LightLayers.Scene.Count];
                }
            }

            // What was noted that no gather took (a sample that was not used) is dropped, before something is gathered
            public void ResetLayers()
            {
                if (layerTallied)
                {
                    Array.Clear(layerTally, 0, layerTally.Length);
                    layerTallied = false;
                }
            }

            public override void NoteLayer(int layer, SampledSpectrum L)
            {
                if (layerTally != null && (bool)L)
                {
                    layerTally[layer] += L;
                    layerTallied = true;
                }
            }

            // What a point gathered, `gathered` times the throughput, is put into the layers it was gathered from, by their
            // share of the tally; what has no tally is the default layer's. The tally starts again.
            public void GiveToLayers(SampledSpectrum amount)
            {
                GiveToLayers(amount, null);
            }

            // (the layers of the light that a camera subpath gathered by itself go to the sink, which keeps one sum for each layer)
            public void GiveToLayers(SampledSpectrum amount, SampledSpectrum[] into)
            {
                if (!layerTallied)
                {
                    return;
                }
                // (by wavelength: what each layer gave of each, so that a gather that mixes lights of different colours is
                // shared exactly; a wavelength that nothing gave to is shared by the means)
                SampledSpectrum sum = new SampledSpectrum(0f);
                float meanSum = 0;
                for (int i = 0; i < layerTally.Length; ++i)
                {
                    sum += layerTally[i];
                    meanSum += layerTally[i].Average();
                }
                if (meanSum > 0)
                {
                    for (int i = 1; i < layerTally.Length; ++i)
                    {
                        if (layerTally[i].MaxComponentValue() > 0)
                        {
                            SampledSpectrum share = new SampledSpectrum(0f);
                            for (int c = 0; c < NSpectrumSamples; ++c)
                            {
                                share[c] = sum[c] > 0 ? layerTally[i][c] / sum[c] : layerTally[i].Average() / meanSum;
                            }
                            if (into != null)
                            {
                                into[i] += amount * share;
                            }
                            else
                            {
                                LightLayers.Add(i, amount * share);
                            }
                        }
                    }
                }
                for (int i = 0; i < layerTally.Length; ++i)
                {
                    layerTally[i] = new SampledSpectrum(0f);
                }
                layerTallied = false;
            }

            public override bool GetNearestHit(Ray ray, out Point3f P, out Float distance, out VolumeGeometry g)
            {
                g = null;
                pstd.optional<ShapeIntersection> si = integrator.Intersect(ray);
                if (!si)
                {
                    P = ray.o;
                    distance = Infinity;
                    return false;
                }
                distance = si.value().tHit;
                P = ray.Apply(distance);
                g = new VolumeGeometry();
                g.isSurface = true;
                g.surface = si.value();
                return true;
            }

            public override Float GenerateRandomNumber() { return sampler != null ? sampler.Get1D() : rng.Uniform<Float>(); }

            // The light and the point on it of the light sample that is returned, for the polarisation of what it emits
            // (PolarisedGather.emitter)
            private static void Emitter(VolumeContext ctx, Light light, Interaction point)
            {
                if (ctx.polar != null)
                {
                    ctx.polar.emitter.light = light;
                    ctx.polar.emitter.point = point;
                }
            }

            public override bool GenerateLightSample(VolumeContext ctx, MediumInteraction point, PhaseFunction phase, out Vector3f wi, out SampledSpectrum L,
                                                     out SampledSpectrum beamTransmittance, out SampledSpectrum beamR)
            {
                wi = default;
                L = default;
                beamTransmittance = default;
                beamR = new SampledSpectrum(1f);
                LightSampleContext lightContext = new LightSampleContext(point);
                pstd.optional<SampledLight> sampledLight = integrator.lightSampler.Sample(lightContext, sampler.Get1D());
                Point2f uLight = sampler.Get2D();
                if (!sampledLight)
                {
                    return false;
                }
                Light light = sampledLight.value().light;
                // (the whole light by this sample alone: no part of it is left to another strategy)
                pstd.optional<LightLiSample> ls = light.SampleLi(lightContext, uLight, ctx.lambda, false);
                if (!ls || !(bool)ls.value().L || ls.value().pdf == 0)
                {
                    return false;
                }
                wi = ls.value().wi;
                Emitter(ctx, light, ls.value().pLight);
                Float p_l = sampledLight.value().p * ls.value().pdf;
                // (a volume that is scattered in once has no other way to the light: no heuristic)
                L = ls.value().L / p_l;
                NoteLayer(light.layer, L);
                beamTransmittance = integrator.ShadowTransmittance(this, ctx, point, ls.value().pLight, stack, out beamR);
                return (bool)beamTransmittance;
            }

            public override bool GenerateLightSample(VolumeContext ctx, MediumInteraction point, out Vector3f wi, out SampledSpectrum L)
            {
                wi = default;
                L = default;
                LightSampleContext lightContext = new LightSampleContext(point);
                pstd.optional<SampledLight> sampledLight = integrator.lightSampler.Sample(lightContext, sampler.Get1D());
                Point2f uLight = sampler.Get2D();
                if (!sampledLight)
                {
                    return false;
                }
                pstd.optional<LightLiSample> ls = sampledLight.value().light.SampleLi(lightContext, uLight, ctx.lambda, false);
                if (!ls || !(bool)ls.value().L || ls.value().pdf == 0)
                {
                    return false;
                }
                wi = ls.value().wi;
                Emitter(ctx, sampledLight.value().light, ls.value().pLight);
                L = ls.value().L / (sampledLight.value().p * ls.value().pdf);
                NoteLayer(sampledLight.value().light.layer, L);
                return true;
            }

            public override bool GenerateLightSample(VolumeContext ctx, MediumInteraction point, out Vector3f wi, out SampledSpectrum L, out Float lightPdf,
                                                     out bool delta, out SampledSpectrum beamTransmittance, out SampledSpectrum beamR)
            {
                wi = default;
                L = default;
                lightPdf = 0;
                delta = false;
                beamTransmittance = default;
                beamR = new SampledSpectrum(1f);
                LightSampleContext lightContext = new LightSampleContext(point);
                pstd.optional<SampledLight> sampledLight = integrator.lightSampler.Sample(lightContext, sampler.Get1D());
                Point2f uLight = sampler.Get2D();
                if (!sampledLight)
                {
                    return false;
                }
                Light light = sampledLight.value().light;
                // (the whole light where the light alone is sampled; with the heuristic, the part that the other strategy may find too)
                pstd.optional<LightLiSample> ls = light.SampleLi(lightContext, uLight, ctx.lambda, ctx.medium != null && ctx.medium.volumeIntegrator.phaseSampling);
                if (!ls || !(bool)ls.value().L || ls.value().pdf == 0)
                {
                    return false;
                }
                wi = ls.value().wi;
                Emitter(ctx, light, ls.value().pLight);
                lightPdf = sampledLight.value().p * ls.value().pdf;
                delta = IsDeltaLight(light.Type());
                L = ls.value().L / lightPdf;
                NoteLayer(light.layer, L);
                beamTransmittance = integrator.ShadowTransmittance(this, ctx, point, ls.value().pLight, stack, out beamR);
                return (bool)beamTransmittance;
            }

            // The direction is followed through the volumes and the surfaces that only bound them, to the first surface that
            // stops it or out of the scene
            public override bool EvaluateLightSample(VolumeContext ctx, MediumInteraction point, Vector3f wi, Float scatterPdf, out SampledSpectrum L,
                                                     out SampledSpectrum beamTransmittance, out SampledSpectrum beamR, out SampledSpectrum emitted)
            {
                L = new SampledSpectrum(0f);
                emitted = new SampledSpectrum(0f);
                Emitter(ctx, null, null);
                SampledSpectrum T = new SampledSpectrum(1f);
                BoundaryStack local = stack;
                LightSampleContext lightContext = new LightSampleContext(point);
                Ray ray = point.SpawnRay(wi);
                SampledSpectrum savedR = ctx.r;
                Point3f savedP = ctx.P;
                Medium savedMedium = ctx.medium;
                ctx.r = new SampledSpectrum(1f);
                bool reached = false;
                while (true)
                {
                    pstd.optional<ShapeIntersection> si = integrator.Intersect(ray);
                    Medium medium = MediumTracking.Current(local);
                    if (medium != null)
                    {
                        Point3f end = ray.Apply(si ? si.value().tHit : Unbounded);
                        ctx.SetP(ray.o);
                        ctx.medium = medium;
                        Volume volume = Volume.Create(ctx, medium);
                        if (medium.IsEmissive() && (bool)ctx.r)
                        {
                            // (a medium whose emission is also sampled from the point, SampleEmission: the share of this direction)
                            // (a medium whose emission is also sampled from the point, SampleEmission: at a point of its volume,
                            // each point of this ray has its weight; along its directions, the share of this direction, or
                            // nothing where that sample was the whole)
                            Float share = 1;
                            VolumeEmissionLight sampled = medium.EmissionLight();
                            Float pmf = integrator.EmissionPmf(sampled);
                            if (pmf > 0 && !sampled.UsesFnee())
                            {
                                ctx.emissionPoint = new VolumeEmissionShare();
                                ctx.emissionPoint.origin = point.p();
                                ctx.emissionPoint.scatterPdf = scatterPdf;
                                ctx.emissionPoint.pmf = pmf;
                                ctx.emissionPoint.light = sampled;
                                ctx.emissionPoint.time = ctx.time;
                            }
                            else if (pmf > 0)
                            {
                                share = ctx.unsampledEmissionOnly ? 0 : scatterPdf / (scatterPdf + pmf * sampled.PdfDirection(point.p(), wi, ctx.time));
                            }
                            if (share > 0)
                            {
                                SampledSpectrum fromMedium = share * T * volume.Emission(this, ray.o, end) / ctx.r.Average();
                                emitted += fromMedium;
                                NoteLayer(medium.layer, fromMedium);
                            }
                            ctx.emissionPoint = null;
                        }
                        T *= volume.Transmittance(this, ray.o, end);
                        if (!T)
                        {
                            break;
                        }
                    }
                    if (!si)
                    {
                        foreach (Light light in integrator.infiniteLights)
                        {
                            SampledSpectrum Le = light.Le(ray, ctx.lambda);
                            if ((bool)Le)
                            {
                                Float p_l = integrator.lightSampler.PMF(lightContext, light) * light.PDF_Li(lightContext, wi, true);
                                SampledSpectrum fromLight = PowerHeuristic(1, scatterPdf, 1, p_l) * Le;
                                L += fromLight;
                                NoteLayer(light.layer, fromLight);
                                reached = true;
                            }
                        }
                        break;
                    }
                    SurfaceInteraction isect = si.value().intr;
                    // (a surface that only bounds a volume can glow as well: the path gathers its emission as it crosses it, so this
                    // strategy has to as well, or the light sample's weight against it takes light away)
                    bool blocks = ThinCoatMaterial.Blocks(isect, ray.d);
                    SampledSpectrum surfaceLe = isect.Le(-ray.d, ctx.lambda);
                    if ((bool)surfaceLe)
                    {
                        Float p_l = isect.areaLight == null ? 0 : integrator.lightSampler.PMF(lightContext, isect.areaLight) * isect.areaLight.PDF_Li(lightContext, wi, true);
                        SampledSpectrum fromSurface = PowerHeuristic(1, scatterPdf, 1, p_l) * surfaceLe;
                        L += fromSurface;
                        NoteLayer(isect.areaLight != null ? isect.areaLight.layer : 0, fromSurface);
                        reached = true;
                        Emitter(ctx, isect.areaLight, isect);
                    }
                    if (blocks)
                    {
                        break;
                    }
                    ray = isect.SpawnRay(wi);
                    MediumTracking.CrossSurface(ref local, isect, ray.d);
                }
                beamTransmittance = T;
                beamR = ctx.r;
                ctx.r = savedR;
                ctx.SetP(savedP);
                ctx.medium = savedMedium;
                return reached && (bool)T;
            }

            public override bool EmissionSampledAtPoints()
            {
                return integrator.emissionAtPoints;
            }

            public override bool SampleEmission(VolumeContext ctx, MediumInteraction point, PhaseFunction phase, SampledSpectrum r, bool weighted,
                                                out SampledSpectrum emitted)
            {
                emitted = new SampledSpectrum(0f);
                if (integrator.emissionLights.Count == 0)
                {
                    return false;
                }
                emitted = integrator.SampleEmission(this, ctx, point, false, default, phase, sampler, stack, r, weighted);
                return (bool)emitted;
            }

            // The light that the sampler of the lights chooses for where the ray starts, with a point of it
            public override bool ChooseLight(VolumeContext ctx, out VolumeLight chosen)
            {
                chosen = null;
                LightSampleContext lightContext = new LightSampleContext(new Point3fi(ctx.P), new Normal3f(0, 0, 0), new Normal3f(0, 0, 0), ctx.time);
                // Half of the time by the sampler of the lights, half of the time any light alike. The sampler chooses for where
                // the ray starts, and the light serves points all along the ray: one that matters little at the start may be
                // the one that the ray passes, and what is gathered about it is divided by the probability of having chosen it.
                int count = integrator.lights.Count;
                if (count == 0)
                {
                    return false;
                }
                Float uChoice = sampler.Get1D();
                Point2f uLight = sampler.Get2D();
                Light light;
                if (uChoice < 0.5f)
                {
                    pstd.optional<SampledLight> sampledLight = integrator.lightSampler.Sample(lightContext, 2 * uChoice);
                    if (!sampledLight)
                    {
                        return false;
                    }
                    light = sampledLight.value().light;
                }
                else
                {
                    light = integrator.lights[Math.Min((int)((2 * uChoice - 1) * count), count - 1)];
                }
                chosen = new VolumeLight();
                chosen.light = light;
                chosen.probability = 0.5f * integrator.lightSampler.PMF(lightContext, light) + 0.5f / count;
                LightType type = light.Type();
                if (integrator.shadowAware && ProductionPathIntegrator.ShadowAwareLight(light))
                {
                    // The sun or a distant light: the direction to it from where the ray starts, for the density that cuts the planet's shadow out
                    pstd.optional<LightLiSample> toSun = light.SampleLi(lightContext, uLight, ctx.lambda, true);
                    if (toSun && (bool)toSun.value().L && toSun.value().pdf > 0)
                    {
                        chosen.shadow = true;
                        chosen.toLight = toSun.value().wi;
                    }
                    return true;
                }
                if (type != LightType.DeltaPosition && type != LightType.Area)
                {
                    return true;
                }
                // (a laser has no point to give, and from where the ray starts it need not light anything: the beam gives the densities)
                if (light is GaussianBeamLight)
                {
                    chosen.beam = true;
                    return true;
                }
                pstd.optional<LightLiSample> ls = light.SampleLi(lightContext, uLight, ctx.lambda, false);
                if (ls)
                {
                    chosen.hasPoint = true;
                    chosen.fixedPoint = GaussianBeamLight.IsPointLight(light);
                    chosen.point = ls.value().pLight.p();
                }
                return true;
            }

            public override bool Connect(VolumeContext ctx, MediumInteraction from, Point3f to, out SampledSpectrum beamTransmittance, out SampledSpectrum beamR,
                                         out VolumePlace place)
            {
                place = new VolumePlace();
                MediumInteraction target = new MediumInteraction(to, new Vector3f(0, 0, 1), from.time, null, null);
                beamTransmittance = integrator.ShadowTransmittance(this, ctx, from, target, stack, out beamR, out place.stack);
                place.medium = MediumTracking.Current(place.stack);
                return (bool)beamTransmittance;
            }

            public override bool EvaluateLight(VolumeContext ctx, VolumeLight light, VolumePlace place, MediumInteraction point, out Vector3f wi, out SampledSpectrum L,
                                               out SampledSpectrum beamTransmittance, out SampledSpectrum beamR)
            {
                wi = default;
                L = default;
                beamTransmittance = default;
                beamR = new SampledSpectrum(1f);
                LightSampleContext lightContext = new LightSampleContext(point);
                pstd.optional<LightLiSample> ls = light.light.SampleLi(lightContext, sampler.Get2D(), ctx.lambda, false);
                if (!ls || !(bool)ls.value().L || ls.value().pdf == 0)
                {
                    return false;
                }
                wi = ls.value().wi;
                Emitter(ctx, light.light, ls.value().pLight);
                L = ls.value().L / (light.probability * ls.value().pdf);
                NoteLayer(light.light.layer, L);
                BoundaryStack unused;
                beamTransmittance = integrator.ShadowTransmittance(this, ctx, point, ls.value().pLight, place != null ? place.stack : stack, out beamR, out unused);
                return (bool)beamTransmittance;
            }
        }

        // The transmittance from a point of the path to a point of a light, through the volumes and the surfaces that only
        // bound them. The volume of each segment answers for it. The stack is a copy.
        private SampledSpectrum ShadowTransmittance(Services rs, VolumeContext ctx, Interaction origin, Interaction target, BoundaryStack stack, out SampledSpectrum beamR)
        {
            BoundaryStack end;
            return ShadowTransmittance(rs, ctx, origin, target, stack, out beamR, out end);
        }

        // (`end`: the stack of the volumes around the target)
        private SampledSpectrum ShadowTransmittance(Services rs, VolumeContext ctx, Interaction origin, Interaction target, BoundaryStack stack, out SampledSpectrum beamR,
                                                    out BoundaryStack end)
        {
            beamR = new SampledSpectrum(1f);
            SampledSpectrum T = new SampledSpectrum(1f);
            Ray ray = origin.SpawnRayTo(target);
            end = stack;
            if (LengthSquared(ray.d) == 0)
            {
                return T;
            }
            MediumTracking.CrossSurface(ref stack, origin, ray.d);
            SampledSpectrum savedR = ctx.r;
            Point3f savedP = ctx.P;
            Medium savedMedium = ctx.medium;
            ctx.r = new SampledSpectrum(1f);
            while (true)
            {
                pstd.optional<ShapeIntersection> si = Intersect(ray, 1 - ShadowEpsilon);
                if (si && ThinCoatMaterial.Blocks(si.value().intr, ray.d))
                {
                    T = new SampledSpectrum(0f);
                    break;
                }
                Medium medium = MediumTracking.Current(stack);
                if (medium != null)
                {
                    Float tMax = si ? si.value().tHit : (1 - ShadowEpsilon);
                    ctx.SetP(ray.o);
                    ctx.medium = medium;
                    T *= Volume.Create(ctx, medium).Transmittance(rs, ray.o, ray.Apply(tMax));
                    if (!T)
                    {
                        break;
                    }
                }
                if (!si)
                {
                    break;
                }
                ray = si.value().intr.SpawnRayTo(target);
                MediumTracking.CrossSurface(ref stack, si.value().intr, ray.d);
            }
            end = stack;
            beamR = ctx.r;
            ctx.r = savedR;
            ctx.SetP(savedP);
            ctx.medium = savedMedium;
            return T;
        }

        // Next event estimation at a surface or at a point of a volume: f L T / p, with the weight of the heuristic, divided by
        // the mean density of the path over the wavelengths
        // The weight of the light of one light at the collision of a volume that lit a point of its own from the lights
        // (VolumeDirectWeight): by a point of the light, drawn as the volume draws the point that it samples about
        internal Float DirectWeight(VolumeDirectWeight direct, Light light, Sampler sampler, SampledWavelengths lambda)
        {
            if (direct == null)
            {
                return 1;
            }
            LightType type = light.Type();
            if (direct.uniform)
            {
                return direct.For(true, false, default);
            }
            if (shadowAware && ProductionPathIntegrator.ShadowAwareLight(light))
            {
                LightSampleContext start = new LightSampleContext(new Point3fi(direct.ray.o), new Normal3f(0, 0, 0), new Normal3f(0, 0, 0), direct.ray.time);
                pstd.optional<LightLiSample> toSun = light.SampleLi(start, sampler.Get2D(), lambda, true);
                if (!toSun || !(bool)toSun.value().L || !(toSun.value().pdf > 0))
                {
                    return 1;
                }
                direct.shadow = true;
                direct.toLight = toSun.value().wi;
                direct.lambda = lambda;
                return direct.For(true, false, default);
            }
            if (type != LightType.DeltaPosition && type != LightType.Area)
            {
                return 1;
            }
            if (light is GaussianBeamLight)
            {
                direct.beam = (GaussianBeamLight)light;
                return direct.For(true, false, default);
            }
            LightSampleContext origin = new LightSampleContext(new Point3fi(direct.ray.o), new Normal3f(0, 0, 0), new Normal3f(0, 0, 0), direct.ray.time);
            pstd.optional<LightLiSample> pivot = light.SampleLi(origin, sampler.Get2D(), lambda, false);
            direct.beam = light as GaussianBeamLight;
            return pivot ? direct.For(true, GaussianBeamLight.IsPointLight(light), pivot.value().pLight.p()) : 1;
        }

        private SampledSpectrum SampleLd(Services rs, VolumeContext ctx, Interaction intr, bool surface, BSDF bsdf, PhaseFunction phase, Sampler sampler, VolumeDirectWeight direct, bool lightsOnly = false)
        {
            LightSampleContext lightContext;
            if (surface)
            {
                SurfaceInteraction isect = (SurfaceInteraction)intr;
                lightContext = new LightSampleContext(isect);
                BxDFFlags flags = bsdf.Flags();
                if (IsReflective(flags) && !IsTransmissive(flags))
                {
                    lightContext.pi = isect.OffsetRayOrigin(isect.wo);
                }
                else if (IsTransmissive(flags) && !IsReflective(flags))
                {
                    lightContext.pi = isect.OffsetRayOrigin(-isect.wo);
                }
            }
            else
            {
                lightContext = new LightSampleContext(intr);
            }
            if (version == PathVersion.Light || version == PathVersion.SpecularOnly)
            {
                return new SampledSpectrum(0f);
            }
            pstd.optional<SampledLight> sampledLight = pointLightSampler.Sample(lightContext, sampler.Get1D());
            Point2f uLight = sampler.Get2D();
            if (!sampledLight)
            {
                return new SampledSpectrum(0f);
            }
            Light light = sampledLight.value().light;
            if (light is VolumeEmissionLight emission)
            {
                // (the emission of a medium, in the place of a light: no point of a volume was lit from it, so `direct`
                // has nothing to weigh)
                return SampleEmission(rs, ctx, intr, surface, bsdf, phase, uLight, sampler.Get1D(), rs.stack, ctx.r, true, emission, sampledLight.value().p);
            }
            pstd.optional<LightLiSample> ls = light.SampleLi(lightContext, uLight, ctx.lambda, !lightsOnly);
            if (!ls || !(bool)ls.value().L || ls.value().pdf == 0)
            {
                return new SampledSpectrum(0f);
            }
            Vector3f wo = intr.wo, wi = ls.value().wi;
            ctx.lastLightDirection = wi;
            SampledSpectrum f;
            Float scatterPdf;
            if (surface)
            {
                f = bsdf.f(wo, wi) * AbsDot(wi, ((SurfaceInteraction)intr).shading.n);
                scatterPdf = bsdf.PDF(wo, wi);
            }
            else
            {
                f = phase.pSpectral(wo, wi);
                scatterPdf = phase.PDF(wo, wi);
            }
            if (!f)
            {
                return new SampledSpectrum(0f);
            }
            SampledSpectrum beamR;
            SampledSpectrum T = ShadowTransmittance(rs, ctx, intr, ls.value().pLight, rs.stack, out beamR);
            if (!T)
            {
                return new SampledSpectrum(0f);
            }
            Float p_l = sampledLight.value().p * ls.value().pdf;
            Float w = lightsOnly || version == PathVersion.Direct || IsDeltaLight(light.Type()) ? 1 : PowerHeuristic(1, p_l, 1, scatterPdf);
            SampledSpectrum r = ctx.r * beamR;
            if (!r)
            {
                return new SampledSpectrum(0f);
            }
            SampledSpectrum lit = DirectWeight(direct, light, sampler, ctx.lambda) * w * f * ls.value().L * T / p_l / r.Average();
            rs.NoteLayer(light.layer, lit);
            if (ctx.polar != null && (bool)lit)
            {
                // What the light emits towards the point, through the scattering there towards the path
                PLight arriving = PolarisedEmission.AtPoint(light, ls.value().pLight, -wi, ctx.lambda, lit);
                if (surface)
                {
                    ctx.polar.Add(lit, PolarisedPathIntegrator.ConnectionAttenuation(bsdf, (SurfaceInteraction)intr, wo, wi, TransportMode.Radiance) * arriving);
                }
                else if (PolarisedGather.PhaseMatrix(phase, wo, wi, out PAttenuation towardsLight))
                {
                    ctx.polar.Add(lit, towardsLight * arriving);
                }
            }
            return lit;
        }

        // The weight of a light that the scattering function found, against next event estimation, in the version of the estimator
        private Float HitWeight(Float p_b, Float p_l)
        {
            switch (version)
            {
                case PathVersion.Direct:
                case PathVersion.SpecularOnly:
                    return 0;
                case PathVersion.Light:
                    return 1;
                default:
                    return PowerHeuristic(1, p_b, 1, p_l);
            }
        }

        // What a point of the path gathered goes into the light of the path, times the throughput: `gathered` as a spectrum,
        // and, for the polarised path, as polarised light through the Mueller matrices of the path so far (`relative`: each
        // over its first element, which the throughput has). What the strategies recorded since the last time is the
        // polarised part of `gathered`, the rest is unpolarised (PolarisedGather).
        private void Gather(Services rs, ref SampledSpectrum L, ref PLight Lp, SampledSpectrum beta, PAttenuation relative, VolumeContext ctx, SampledSpectrum gathered)
        {
            L += beta * gathered;
            // (not in pbrt-v4) and whose light it was
            rs.GiveToLayers(beta * gathered);
            if (ctx.polar != null)
            {
                Lp += relative * (ctx.polar.Take(gathered) * beta);
            }
        }

        // The state of a collision whose light is gathered at the end of the path (lightsegments "path")
        private sealed class PendingLight
        {
            public PendingLight(VolumeContext ctx, MediumInteraction point, PhaseFunction phase, SampledSpectrum beta, BoundaryStack stack, bool lightsOnly)
            {
                this.ctx = ctx;
                this.point = point;
                this.phase = phase;
                this.beta = beta;
                this.stack = stack;
                this.lightsOnly = lightsOnly;
            }

            public VolumeContext ctx;
            public MediumInteraction point;
            public PhaseFunction phase;
            public SampledSpectrum beta;
            public BoundaryStack stack;
            public bool lightsOnly;
        }

        private struct SavedStack
        {
            public SavedStack(BoundaryStack stack) { this.stack = stack; }
            public void Restore(ref BoundaryStack into) { into = stack; }
            private BoundaryStack stack;
        }

        // The light that a pending collision gathers (before its throughput)
        private SampledSpectrum LightOf(Services rs, PendingLight collision, Sampler sampler)
        {
            rs.stack = collision.stack;
            rs.ResetLayers();
            return SampleLd(rs, collision.ctx, collision.point, false, default, collision.phase, sampler, null, collision.lightsOnly);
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
                    Volume volume = Volume.Create(ctx, medium);
                    SampledSpectrum Lv, transmittance, weight;
                    Ray wo;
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
                            Float p_l = pointLightSampler.PMF(prevIntrCtx, light) * light.PDF_Li(prevIntrCtx, ray.d, true);
                            found = straightToLightCounts ? HitWeight(p_b, p_l) * Le0 / ctx.r.Average() : new SampledSpectrum(0f);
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
                            Float p_l = pointLightSampler.PMF(prevIntrCtx, areaLight) * areaLight.PDF_Li(prevIntrCtx, ray.d, true);
                            seen = !straightToLightCounts ? new SampledSpectrum(0f) : DirectWeight(direct, areaLight, sampler, ctx.lambda) * HitWeight(p_b, p_l) * Le / ctx.r.Average();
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
                    ray = isect.SpawnRay(ray, bsdf, bs.value().wi, bs.value().flags, bs.value().eta);
                    MediumTracking.CrossSurface(ref rs.stack, isect, ray.d);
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
                                                      FileLoc loc, bool integral = false)
        {
            ProductionPathIntegrator integrator = integral
                ? new IntegralVolPathIntegrator(parameters.GetOneInt("maxdepth", 5), camera, sampler, aggregate, lights, parameters.GetOneString("lightsampler", "bvh"))
                : new ProductionPathIntegrator(parameters.GetOneInt("maxdepth", 5), camera, sampler, aggregate, lights,
                                                                               parameters.GetOneString("lightsampler", "bvh"));
            // ("bool polarised": the path carries the polarisation of the light, and the sensor measures what "analyser" and
            // "measure" say, as "polpath" does)
            LightCacheSampler lightCache = integrator.lightSampler as LightCacheSampler;
            if (lightCache != null)
            {
                lightCache.Build(aggregate, camera, parameters.GetOneInt("lightcachepoints", 2048), parameters.GetOneInt("lightcachepaths", 4096),
                                 parameters.GetOneInt("lightcacherays", 16), parameters.GetOneFloat("lightcachevisibilityfloor", 0.05f));
            }
            integrator.ParseVersion(parameters, loc);
            integrator.polarised = parameters.GetOneBool("polarised", false);
            integrator.regularize = parameters.GetOneBool("regularize", false);
            // "bool shadowaware": the volumes of an atmosphere also sample the distance of the scattering point among the points of the ray that the
            // sun or a distant light can see, Breyer and Zirr 2022 (ShadowAwareDistance), as volpath does
            integrator.shadowAware = parameters.GetOneBool("shadowaware", false);
            // The distance sampling of the volumes that do not say ("distancesampling"): "bool equiangular" (equiangular points beside the tracked
            // ones, weighed by the heuristic: "mis") or "bool uniformdistance" (uniform points; with both, "mis"), "integer equiangularsamples" points
            // on a ray down to the depth "integer equiangulardepth" (volpath's names)
            bool equiangular = parameters.GetOneBool("equiangular", false);
            bool uniformDistance = parameters.GetOneBool("uniformdistance", false);
            VolumeIntegrator.GlobalDistanceSampling = equiangular ? VolumeDistanceSampling.MIS : uniformDistance ? VolumeDistanceSampling.Uniform : (VolumeDistanceSampling?)null;
            if (integrator.shadowAware && !equiangular && !uniformDistance)
            {
                VolumeIntegrator.GlobalDistanceSampling = VolumeDistanceSampling.MIS;
            }
            integrator.equiangularSamples = Math.Max(1, parameters.GetOneInt("equiangularsamples", 1));
            integrator.equiangularDepth = parameters.GetOneInt("equiangulardepth", int.MaxValue);
            PolarisedPathIntegrator.ParseSensor(parameters, loc, out integrator.analyser, out integrator.analyserAngle, out integrator.measurement);
            integrator.cameraUp = camera.GetCameraTransform().RenderFromCamera(new Vector3f(0, 1, 0), 0);
            return integrator;
        }

        // "string version" "mis" | "direct" | "light" | "specularonly", "integer minpathlength" (the least number of scattering points
        // before a light that counts; for the lights of surfaces and of the sky, and for the light that a volume gathers from its first point)
        protected void ParseVersion(ParameterDictionary parameters, FileLoc loc)
        {
            string name = parameters.GetOneString("version", "mis");
            if (name == "mis")
            {
                version = PathVersion.MIS;
            }
            else if (name == "direct")
            {
                version = PathVersion.Direct;
            }
            else if (name == "light")
            {
                version = PathVersion.Light;
            }
            else if (name == "specularonly")
            {
                version = PathVersion.SpecularOnly;
            }
            else
            {
                ErrorExit(loc, StringPrintf("%s: unknown version. The versions are \"mis\", \"direct\", \"light\" and \"specularonly\".", name));
            }
            minDepth = Math.Max(0, parameters.GetOneInt("minpathlength", 0));
        }

        private bool polarised, regularize, shadowAware;
        private int equiangularSamples = 1, equiangularDepth = int.MaxValue;
        private bool analyser;
        private Float analyserAngle;
        private PolarisedPathIntegrator.Measurement measurement;
        private Vector3f cameraUp;

        private int maxDepth;
        private LightSampler lightSampler;
        private LightSampler pointLightSampler;
        private bool emissionAtPoints;
        private List<VolumeEmissionLight> emissionLights;
        private Float[] emissionPmf;
        private Bounds3f[] emissionBounds;
    }
}
