// (not in pbrt-v4) cpu/volumepathsupport.cs
//
// What the path integrators over the production volumes share (VolumePathSupport): the services that a volume is given (the nearest
// hit, random numbers, the sample of a light, the light layers), the transmittance of a shadow ray through the volumes, the sample of a
// light at a point of the path (surface or volume) with the weights, the emission of media sampled as lights, the polarised gather, and
// the options that the integrators read ("polarised", "regularize", "shadowaware", the equiangular sampling, the sensor). It was the
// first part of ProductionPathIntegrator (cpu/productionpath.cs), which is now one path estimator over it; "integralvolpath" is another.

using System;
using System.Collections.Generic;

using PLight = pbrt.PolarisedLightSystem.Light;
using PAttenuation = pbrt.PolarisedLightSystem.Attenuation;

namespace pbrt
{
    using static pbrt;

    // The versions of the path estimator of "integralvolpath" (SmallUPBP's VolPathTracer::Version): "mis" (kMIS) has next event estimation and the
    // scattering function, weighed against each other; "direct" (kDirect) has the scattering function alone, a light is found by chance;
    // "light" (kLight) has next event estimation alone (a light that the scattering function finds counts only after a specular bounce or from
    // the camera); "specularonly" (kSpecOnly) counts a light only at the end of a chain of specular bounces.
    public enum PathVersion
    {
        MIS,
        Direct,
        Light,
        SpecularOnly
    }

    public abstract unsafe partial class VolumePathSupport : RayIntegrator
    {
        protected bool pathSpectralMis;
        // (SmallUPBP) What the path estimator does; the least number of scattering points before a light that counts
        protected PathVersion version = PathVersion.MIS;
        protected int minDepth = 0;

        protected VolumePathSupport(int maxDepth, Camera camera, Sampler sampler, Primitive aggregate, List<Light> lights, string lightSampleStrategy)
            : base(camera, sampler, aggregate, lights)
        {
            this.maxDepth = maxDepth;
            lightSampler = LightSampler.Create(lightSampleStrategy, lights.ToArray(), new Allocator());
            // (not in pbrt-v4, "sms") The choice of the light of the connections through the surfaces that bend the light: by power, whatever the point (a
            // sampler that knows the point gives no chance to a light that does not light it straight, and the chain may light it all the same)
            specularLightSampler = new PowerLightSampler(lights.ToArray(), new Allocator());
            foreach (Light light in lights)
            {
                if (light.Type() == LightType.DeltaDirection || light.Type() == LightType.Infinite)
                {
                    lightsAtInfinity = true;
                }
                if (light.Type() == LightType.Infinite)
                {
                    ++infiniteLightCount;
                    soleInfiniteLight = light;
                    infiniteLightList.Add(light);
                }
            }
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
        protected Float EmissionPmf(VolumeEmissionLight light)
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
        protected SampledSpectrum SampleEmission(Services rs, VolumeContext ctx, Interaction intr, bool surface, BSDF bsdf, PhaseFunction phase, Sampler sampler,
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
        protected SampledSpectrum SampleEmission(Services rs, VolumeContext ctx, Interaction intr, bool surface, BSDF bsdf, PhaseFunction phase, Point2f uPoint,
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
            bool firstPiece = true;
            ctx.kernelChainMedium = null;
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
                    // (kernelmedium.cs, freepathkernel.cs) The pieces of the ray in the medium are one segment of the kernel, from this point
                    ctx.kernelChainActive = true;
                    ctx.kernelOriginCollision = firstPiece && intr is MediumInteraction;
                    ctx.kernelTargetCollision = false;
                    if (medium == light.Medium() && (bool)density)
                    {
                        emitted += T * volume.EmissionOver(rs, ray.o, end, density);
                    }
                    if (!si || !emissionBounds[index].IntersectP(end, ray.d, Infinity, &t0, &t1))
                    {
                        ctx.kernelChainActive = false;
                        break;
                    }
                    T *= volume.Transmittance(rs, ray.o, end);
                    ctx.kernelChainActive = false;
                    if (!T)
                    {
                        break;
                    }
                }
                else
                {
                    ctx.kernelChainMedium = null;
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
                firstPiece = false;
            }
            ctx.r = savedR;
            ctx.SetP(savedP);
            ctx.medium = savedMedium;
            SampledSpectrum scatteredEmission = Scattered(ctx, intr, surface, bsdf, phase, wo, wi, w * f * emitted / p_e);
            rs.NoteLayer(light.layer, scatteredEmission);
            return scatteredEmission;
        }

        // What a point scatters of the emission of a medium that it sampled, with its polarisation for the polarised path
        protected SampledSpectrum Scattered(VolumeContext ctx, Interaction intr, bool surface, BSDF bsdf, PhaseFunction phase, Vector3f wo, Vector3f wi,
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
            // (Metropolis light transport with "samplertracking": a connection, which has no sampler, has its numbers from the sampler of the path)
            rs.rng = sampler == null && TrackingStream.Active ? TrackingStream.NextBlock() : random;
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
            // (not in pbrt-v4, UGP) A Gaussian collision has no density that a light subpath could share: the paths through one are the camera subpath's alone
            if (medium is GaussianMedium)
            {
                return true;
            }
            VolumeIntegrator settings = medium.volumeIntegrator;
            return settings.scattering != VolumeScattering.Multiple || settings.MixesDistance || settings.DistanceMode != VolumeDistanceSampling.Density ||
                   settings.onceMore != VolumeOnceMore.None || settings.doubleScattering != VolumeDoubleScattering.None || medium.IsEmissive();
        }

        // (prodbidir) The transmittance of a connection between two points of a path of bdpt, through the volumes and the surfaces that only
        // bound them (zero behind a surface that stops it), with the densities of the wavelengths along it and the medium at its end
        public SampledSpectrum ConnectionTransmittance(Interaction p0, Interaction p1, BoundaryStack stack, SampledWavelengths lambda,
                                                        out SampledSpectrum beamR, out Medium endMedium, bool laterIsTarget)
        {
            Services rs = NewServices(null, stack, new RNG(Hash(p0.p()), Hash(p1.p())));
            VolumeContext ctx = new VolumeContext();
            // (correlatedmedium.cs) Which end of the connection the light reaches last: p1 (the vertex of the camera subpath) or p0
            ctx.laterIsTarget = laterIsTarget;
            ctx.lambda = lambda;
            ctx.time = p0.time;
            // (not in pbrt-v4, UGP) A connection from or to a Gaussian collision does not meet the Gaussian of the collision
            GaussianVolume.RememberVertex(ctx, p0);
            GaussianVolume.RememberVertex(ctx, p1);
            BoundaryStack end;
            SampledSpectrum T = ShadowTransmittance(rs, ctx, p0, p1, stack, out beamR, out end);
            endMedium = MediumTracking.Current(end);
            // (not in pbrt-v4, "integralbdpt" with "mnee") The surface that stopped the connection
            lastBlocker = ctx.blocker;
            lastBlockerRay = ctx.blockerRay;
            return T;
        }

        // (not in pbrt-v4, "integralbdpt" with "mnee") The scene has a light at infinity (a distant light, an infinite light)
        protected bool lightsAtInfinity;
        // The infinite lights (a light with an environment): the strategies of the manifold take a scene that has one
        protected int infiniteLightCount;
        protected Light soleInfiniteLight;
        protected readonly List<Light> infiniteLightList = new List<Light>();

        [ThreadStatic] public static SurfaceInteraction lastBlocker;
        [ThreadStatic] public static Ray lastBlockerRay;

        // The length of a ray that leaves the scene, for the volumes that are asked between two points
        protected const Float Unbounded = 1e18f;

        // The services that a volume is given: the nearest hit, random numbers, and a sample of the lights
        public sealed class Services : VolumeServices
        {
            public VolumePathSupport integrator;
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
                bool firstPiece = true;
                ctx.kernelChainMedium = null;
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
                        // (kernelmedium.cs, freepathkernel.cs) The pieces of the beam in the medium are one segment of the kernel, from this point
                        ctx.kernelChainActive = true;
                        ctx.kernelOriginCollision = firstPiece;
                        ctx.kernelTargetCollision = false;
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
                        ctx.kernelChainActive = false;
                        if (!T)
                        {
                            break;
                        }
                    }
                    else
                    {
                        ctx.kernelChainMedium = null;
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
                    firstPiece = false;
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
        protected SampledSpectrum ShadowTransmittance(Services rs, VolumeContext ctx, Interaction origin, Interaction target, BoundaryStack stack, out SampledSpectrum beamR)
        {
            BoundaryStack end;
            return ShadowTransmittance(rs, ctx, origin, target, stack, out beamR, out end);
        }

        // (`end`: the stack of the volumes around the target)
        protected SampledSpectrum ShadowTransmittance(Services rs, VolumeContext ctx, Interaction origin, Interaction target, BoundaryStack stack, out SampledSpectrum beamR,
                                                    out BoundaryStack end)
        {
            // (macrofacet media: the photon of a connection that ends at the later end, a camera vertex, travels from the origin to the target;
            // the shadow ray of a next event estimate, whose later end is its origin, has it travel the other way)
            bool previous = MacrofacetOrientation.PhotonAlongRay;
            MacrofacetOrientation.PhotonAlongRay = ctx.laterIsTarget;
            try
            {
                return ShadowTransmittanceAlong(rs, ctx, origin, target, stack, out beamR, out end);
            }
            finally
            {
                MacrofacetOrientation.PhotonAlongRay = previous;
            }
        }

        private SampledSpectrum ShadowTransmittanceAlong(Services rs, VolumeContext ctx, Interaction origin, Interaction target, BoundaryStack stack, out SampledSpectrum beamR,
                                                    out BoundaryStack end)
        {
            beamR = new SampledSpectrum(1f);
            SampledSpectrum T = new SampledSpectrum(1f);
            Ray ray = origin.SpawnRayTo(target);
            end = stack;
            ctx.blocker = null;
            if (LengthSquared(ray.d) == 0)
            {
                return T;
            }
            MediumTracking.CrossSurface(ref stack, origin, ray.d);
            SampledSpectrum savedR = ctx.r;
            Point3f savedP = ctx.P;
            Medium savedMedium = ctx.medium;
            ctx.r = new SampledSpectrum(1f);
            bool firstPiece = true;
            ctx.kernelChainMedium = null;
            while (true)
            {
                pstd.optional<ShapeIntersection> si = Intersect(ray, 1 - ShadowEpsilon);
                if (si && ThinCoatMaterial.Blocks(si.value().intr, ray.d))
                {
                    T = new SampledSpectrum(0f);
                    // (not in pbrt-v4) The surface that stopped the shadow ray, for the manifold next event estimation (manifoldnee.cs)
                    ctx.blocker = si.value().intr;
                    ctx.blockerRay = ray;
                    break;
                }
                Medium medium = MediumTracking.Current(stack);
                if (medium != null)
                {
                    Float tMax = si ? si.value().tHit : (1 - ShadowEpsilon);
                    ctx.SetP(ray.o);
                    ctx.medium = medium;
                    // (correlatedmedium.cs) The piece that touches the end that the light reaches last, where that end is a point of a medium
                    ctx.collisionEnd = 0;
                    if (!ctx.laterIsTarget && firstPiece && origin is MediumInteraction)
                    {
                        ctx.collisionEnd = 1;
                        ctx.collisionEndWo = origin.wo;
                    }
                    else if (ctx.laterIsTarget && !si && target is MediumInteraction)
                    {
                        ctx.collisionEnd = 2;
                        ctx.collisionEndWo = target.wo;
                    }
                    // (kernelmedium.cs) What the ends of the connection are at this piece, for a medium with a kernel
                    ctx.kernelChainActive = true;
                    ctx.kernelOriginCollision = firstPiece && origin is MediumInteraction;
                    ctx.kernelTargetCollision = !si && target is MediumInteraction;
                    T *= Volume.Create(ctx, medium).Transmittance(rs, ray.o, ray.Apply(tMax));
                    ctx.kernelChainActive = false;
                    ctx.collisionEnd = 0;
                    if (!T)
                    {
                        break;
                    }
                }
                else
                {
                    // (a piece outside every medium ends the pieces that follow one another in a medium)
                    ctx.kernelChainMedium = null;
                }
                if (!si)
                {
                    break;
                }
                ray = si.value().intr.SpawnRayTo(target);
                MediumTracking.CrossSurface(ref stack, si.value().intr, ray.d);
                firstPiece = false;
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

        protected SampledSpectrum SampleLd(Services rs, VolumeContext ctx, Interaction intr, bool surface, BSDF bsdf, PhaseFunction phase, Sampler sampler, VolumeDirectWeight direct, bool lightsOnly = false)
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
            if (version == PathVersion.Direct || version == PathVersion.SpecularOnly)
            {
                return new SampledSpectrum(0f);
            }
            // (not in pbrt-v4, "sms") The light through the surfaces that bend it: an estimate of its own, with its own choice of the light and its own sample
            SampledSpectrum unblockedLit = new SampledSpectrum(0f);
            if (manifold != null && manifold.sms != null)
            {
                unblockedLit = SampleLdSpecular(rs, ctx, intr, surface ? bsdf : default, surface ? null : phase, lightContext, sampler.Get1D(), sampler.Get2D(), !lightsOnly);
            }
            // (not in pbrt-v4, "specularnee") The light through one reflection on a rough conductor, sampled on the conductor: an estimate of its own
            if (surface && ctx.specularNeeHere && manifold != null && manifold.specularNee && manifold.sms != null)
            {
                unblockedLit += SampleLdSpecularNee(rs, ctx, (SurfaceInteraction)intr, bsdf, lightContext, sampler.Get1D());
            }
            // (not in pbrt-v4, "omvnee") The light through one more point of the surfaces of the scene: an estimate of its own
            if (surface && ctx.omvHere && geometrySampler != null)
            {
                unblockedLit += SampleLdOneMoreVertex(rs, ctx, (SurfaceInteraction)intr, bsdf, lightContext, sampler.Get1D());
            }
            pstd.optional<SampledLight> sampledLight = pointLightSampler.Sample(lightContext, sampler.Get1D());
            Point2f uLight = sampler.Get2D();
            if (!sampledLight)
            {
                return unblockedLit;
            }
            Light light = sampledLight.value().light;
            if (light is VolumeEmissionLight emission)
            {
                // (the emission of a medium, in the place of a light: no point of a volume was lit from it, so `direct`
                // has nothing to weigh)
                return unblockedLit + SampleEmission(rs, ctx, intr, surface, bsdf, phase, uLight, sampler.Get1D(), rs.stack, ctx.r, true, emission, sampledLight.value().p);
            }
            // (not in pbrt-v4, "scgpis") The hit of the ensemble of a sparse convolution surface: the strategies of next event estimation of its own, combined with the scattering
            if (surface && bsdf.GetBxDF() is ScEnsembleBxDF ensembleBxDF)
            {
                return unblockedLit + SampleLdEnsemble(rs, ctx, (SurfaceInteraction)intr, bsdf, ensembleBxDF, lightContext, sampledLight.value(), uLight, sampler, lightsOnly);
            }
            pstd.optional<LightLiSample> ls = light.SampleLi(lightContext, uLight, ctx.lambda, !lightsOnly);
            if (!ls || ls.value().pdf == 0)
            {
                return unblockedLit;
            }
            if (!(bool)ls.value().L)
            {
                return unblockedLit;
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
                return unblockedLit;
            }
            SampledSpectrum beamR;
            SampledSpectrum T = ShadowTransmittance(rs, ctx, intr, ls.value().pLight, rs.stack, out beamR);
            // (not in pbrt-v4, "sms") A line to the light that no surface bends the light on: specular manifold sampling connects through one of the objects of the
            // manifold, chosen among all; a line that has such a surface (a diffuse surface in the way of the shadow ray may have stopped it first) takes the
            // connection through the surface
            if (!T)
            {
                // (not in pbrt-v4) A surface that bends the light stopped the shadow ray: the manifold next event estimation looks for
                // the path through it to a light that is a point or a direction (manifoldnee.cs)
                if (manifold != null && manifold.sms == null && ctx.blocker != null)
                {
                    return unblockedLit + SampleLdThroughSpecular(rs, ctx, intr, surface ? bsdf : default, surface ? null : phase, light,
                                                                  sampledLight.value().p * ls.value().pdf, ls.value());
                }
                return unblockedLit;
            }
            Float p_l = sampledLight.value().p * ls.value().pdf;
            Float w = lightsOnly || version == PathVersion.Light || IsDeltaLight(light.Type()) ? 1 : PowerHeuristic(1, p_l, 1, scatterPdf);
            SampledSpectrum r = ctx.r * beamR;
            if (!r)
            {
                return unblockedLit;
            }
            SampledSpectrum lit = DirectWeight(direct, light, sampler, ctx.lambda) * w * f * ls.value().L * T / p_l / r.Average();
            // (not in pbrt-v4, "specularnee") The point before connected to this light through this surface too: the two share the path
            if (surface && ctx.specularNeePrev != null && manifold != null && manifold.specularNee && manifold.sms != null)
            {
                lit *= SpecularNeeScatterWeight(ctx, ctx.specularNeePrev, ctx.specularNeePrevPdf, (SurfaceInteraction)intr, light, sampledLight.value().p, wi);
            }
            // (not in pbrt-v4, "omvnee") The point before connected to this light through this point too: the two share the path
            if (surface && ctx.omvPrev != null && geometrySampler != null)
            {
                lit *= OmvScatterWeight(ctx, ctx.omvPrev, ctx.omvPrevBsdf, ctx.omvPrev.wo, ctx.omvPrevPdf, (SurfaceInteraction)intr, light, sampledLight.value().p, wi);
            }
            // (not in pbrt-v4, "nnee") The point of a medium before drew points for this light too: the light of this point keeps its share
            if (!surface && ctx.nneePrev != null)
            {
                lit *= NneeForwardShare(ctx, ctx.nneePrev, ctx.nneePrevPhase, ctx.nneePrevStack, ctx.nneeRecords, ctx.nneePrevCount, ctx.depth, intr.p(), light);
            }
            // (not in pbrt-v4, "snee") The point of a medium two points before connected to this light through the point before and this surface
            if (surface && ctx.subdivisionI != null)
            {
                lit *= SubdivisionShare(ctx, ctx.subdivisionI, ctx.subdivisionPhaseI, ctx.subdivisionStackI, ctx.subdivisionJ, ctx.subdivisionPhaseJ,
                                        (SurfaceInteraction)intr, bsdf, light, wi, p_l);
            }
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
            return lit + unblockedLit;
        }

        // The weight of a light that the scattering function found, against next event estimation, in the version of the estimator
        protected Float HitWeight(Float p_b, Float p_l)
        {
            switch (version)
            {
                case PathVersion.Direct:
                case PathVersion.SpecularOnly:
                    return 1;
                case PathVersion.Light:
                    return 0;
                default:
                    return PowerHeuristic(1, p_b, 1, p_l);
            }
        }

        // What a point of the path gathered goes into the light of the path, times the throughput: `gathered` as a spectrum,
        // and, for the polarised path, as polarised light through the Mueller matrices of the path so far (`relative`: each
        // over its first element, which the throughput has). What the strategies recorded since the last time is the
        // polarised part of `gathered`, the rest is unpolarised (PolarisedGather).
        protected void Gather(Services rs, ref SampledSpectrum L, ref PLight Lp, SampledSpectrum beta, PAttenuation relative, VolumeContext ctx, SampledSpectrum gathered)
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
        protected sealed class PendingLight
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

        protected struct SavedStack
        {
            public SavedStack(BoundaryStack stack) { this.stack = stack; }
            public void Restore(ref BoundaryStack into) { into = stack; }
            private BoundaryStack stack;
        }

        // The light that a pending collision gathers (before its throughput)
        protected SampledSpectrum LightOf(Services rs, PendingLight collision, Sampler sampler)
        {
            rs.stack = collision.stack;
            rs.ResetLayers();
            return SampleLd(rs, collision.ctx, collision.point, false, default, collision.phase, sampler, null, collision.lightsOnly);
        }

        // The options that every path integrator over the production volumes reads ("bool polarised" and the sensor, "bool regularize",
        // "bool shadowaware", the equiangular sampling of the volumes, the light cache of the light sampler)
        protected void ParseOptions(ParameterDictionary parameters, Camera camera, Primitive aggregate, FileLoc loc)
        {
            LightCacheSampler lightCache = lightSampler as LightCacheSampler;
            if (lightCache != null)
            {
                lightCache.Build(aggregate, camera, parameters.GetOneInt("lightcachepoints", 2048), parameters.GetOneInt("lightcachepaths", 4096),
                                 parameters.GetOneInt("lightcacherays", 16), parameters.GetOneFloat("lightcachevisibilityfloor", 0.05f));
            }
            polarised = parameters.GetOneBool("polarised", false);
            regularize = parameters.GetOneBool("regularize", false);
            // "bool shadowaware": the volumes of an atmosphere also sample the distance of the scattering point among the points of the ray that the
            // sun or a distant light can see, Breyer and Zirr 2022 (ShadowAwareDistance), as volpath does
            shadowAware = parameters.GetOneBool("shadowaware", false);
            // The distance sampling of the volumes that do not say ("distancesampling"): "bool equiangular" (equiangular points beside the tracked
            // ones, weighed by the heuristic: "mis") or "bool uniformdistance" (uniform points; with both, "mis"), "integer equiangularsamples" points
            // on a ray down to the depth "integer equiangulardepth" (volpath's names)
            bool equiangular = parameters.GetOneBool("equiangular", false);
            bool uniformDistance = parameters.GetOneBool("uniformdistance", false);
            VolumeIntegrator.GlobalDistanceSampling = equiangular ? VolumeDistanceSampling.MIS : uniformDistance ? VolumeDistanceSampling.Uniform : (VolumeDistanceSampling?)null;
            if (shadowAware && !equiangular && !uniformDistance)
            {
                VolumeIntegrator.GlobalDistanceSampling = VolumeDistanceSampling.MIS;
            }
            equiangularSamples = Math.Max(1, parameters.GetOneInt("equiangularsamples", 1));
            equiangularDepth = parameters.GetOneInt("equiangulardepth", int.MaxValue);
            PolarisedPathIntegrator.ParseSensor(parameters, loc, out analyser, out analyserAngle, out measurement);
            cameraUp = camera.GetCameraTransform().RenderFromCamera(new Vector3f(0, 1, 0), 0);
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

        protected bool polarised, regularize, shadowAware;
        protected int equiangularSamples = 1, equiangularDepth = int.MaxValue;
        protected bool analyser;
        protected Float analyserAngle;
        protected PolarisedPathIntegrator.Measurement measurement;
        protected Vector3f cameraUp;

        protected int maxDepth;
        protected LightSampler lightSampler;
        protected LightSampler pointLightSampler;
        protected LightSampler specularLightSampler;
        protected bool emissionAtPoints;
        protected List<VolumeEmissionLight> emissionLights;
        protected Float[] emissionPmf;
        protected Bounds3f[] emissionBounds;
    }
}
