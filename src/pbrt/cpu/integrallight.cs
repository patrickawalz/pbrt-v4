// (not in pbrt-v4) cpu/integrallight.cs
//
// Integrator "integrallight": the light tracer of SmallUPBP (Vevoda, Sik, Davidovic, Georgiev, Krivanek; MIT licence,
// SmallUPBP/src/Renderers/VolLightTracer.hxx, the version kLightTracer), over the production volumes. It is an integrator of its own:
//
//   * a light subpath is traced from a light (one for each sample of a pixel, as VolLightTracer has one for each pixel in an iteration),
//     and each of its vertices that is not purely specular (a point of a surface, or a point of a volume with its phase function) is
//     connected to the camera on the spot: the contribution is the throughput of the subpath up to the vertex, the scattering function
//     toward the camera, the transmittance of the segment, and the importance of the camera, added to the film at the point that the
//     vertex projects to. Nothing of the subpath is kept and no strategy is weighed against another: the light tracer is the only
//     strategy ("integer minpathlength" is mMinPathLength: the least number of segments of a path);
//   * it is one of the strategies of a light tracer and no more: a light that the camera sees directly is not in its image (VolLightTracer
//     adds that only in its photon versions), nor does it have the paths of a camera subpath;
//   * the subpath is polarised ("bool polarised": the Stokes vector of the light along it and the sensor at the camera), the light of every
//     light layer is kept apart, and the subpath goes through the production volumes (their trackers, their emission-free scattering);
//   * a volume that gathers light by itself (emission, "lightsegments", the lights that it draws points for) ends the subpath at its
//     points, as it does for the light subpaths of bdpt.
//
// What is not SmallUPBP's, because the volumes are the production volumes: the weights are the spectral ratios of the subpath (its
// rProd) and not scalar densities, the distance sampling is the tracker of each volume, the light is chosen by the light sampler, and the
// roulette is the throughput rule of volpath.

using System;
using System.Collections.Generic;
using PLight = pbrt.PolarisedLightSystem.Light;
using PAttenuation = pbrt.PolarisedLightSystem.Attenuation;

namespace pbrt
{
    using static pbrt;

    public sealed unsafe class IntegralLightIntegrator : VolumePathSupport
    {
        public IntegralLightIntegrator(int maxDepth, Camera camera, Sampler sampler, Primitive aggregate, List<Light> lights, string lightSampleStrategy,
                                       PolarisedPathIntegrator.Sensor sensor)
            : base(maxDepth, camera, sampler, aggregate, lights, lightSampleStrategy)
        {
            this.sensor = sensor;
            // (the walks of the subpaths integrate the volumes with the services of this integrator)
            volumes = this;
        }

        PolarisedPathIntegrator.Sensor sensor;

        // The light subpath of a sample: the camera ray of the sample is not used
        public override SampledSpectrum Li(RayDifferential ray, ref SampledWavelengths lambda, Sampler sampler, ScratchBuffer scratchBuffer,
                                           VisibleSurface visibleSurface)
        {
            TraceLightPath(ref lambda, sampler, scratchBuffer, ray.time);
            return new SampledSpectrum(0.0f);
        }

        // (a sample without a camera ray has its light subpath as well)
        protected override void NoCameraRay(CameraSample cameraSample, ref SampledWavelengths lambda, Sampler sampler, ScratchBuffer scratchBuffer)
        {
            TraceLightPath(ref lambda, sampler, scratchBuffer, camera.SampleTime(cameraSample.time));
        }

        void TraceLightPath(ref SampledWavelengths lambda, Sampler sampler, ScratchBuffer scratchBuffer, Float time)
        {
            if (maxDepth < 1)
            {
                return;
            }
            // The light and its first ray (as BDPT.GenerateLightSubpath)
            pstd.optional<SampledLight> sampledLight = lightSampler.Sample(sampler.Get1D());
            if (!sampledLight)
            {
                return;
            }
            Light light = sampledLight.value().light;
            Float lightSamplePDF = sampledLight.value().p;
            Point2f ul0 = sampler.Get2D();
            Point2f ul1 = sampler.Get2D();
            pstd.optional<LightLeSample> les = light.SampleLe(ul0, ul1, ref lambda, time);
            if (!les || les.value().pdfPos == 0 || les.value().pdfDir == 0 || !les.value().L)
            {
                return;
            }
            BoundaryStack stack = MediumTracking.Start(les.value().medium);
            RayDifferential ray = new RayDifferential(les.value().ray);
            Float p_l = lightSamplePDF * les.value().pdfPos;
            Vertex lightVertex = les.value().intr ? Vertex.CreateLight(light, les.value().intr.value(), les.value().L, p_l)
                                                  : Vertex.CreateLight(light, new Ray(ray), les.value().L, p_l);
            SampledSpectrum beta = les.value().L * les.value().AbsCosTheta(ray.d) / (p_l * les.value().pdfDir);
            lightVertex.stack = stack;
            bool polarised = sensor != null;
            PLight emission = polarised ? BDPT.EmissionState(lightVertex, ray.d, lambda, beta) : default;

            WalkContext ctx = new WalkContext();
            ctx.integrator = this;
            ctx.lambda = lambda;
            ctx.ray = ray;
            ctx.stack = stack;
            ctx.sampler = sampler;
            ctx.camera = camera;
            ctx.scratchBuffer = scratchBuffer;
            ctx.mode = TransportMode.Importance;
            ctx.st = new PathState(beta, new PAttenuation(beta), polarised ? emission : new PLight(beta), false, polarised);
            ctx.services = NewServices(sampler, stack, new RNG(Hash(ray.o, ray.d), Hash(sampler.Get1D())));
            ctx.volume = new VolumeContext();
            ctx.volume.lambda = lambda;
            ctx.volume.time = ray.time;
            if (polarised)
            {
                ctx.volume.polar = new PolarisedGather();
            }
            LightTraceWalk walk = new LightTraceWalk(this, lightVertex);
            try
            {
                PathWalk.Run(ctx, walk);
            }
            finally
            {
                lambda = ctx.lambda;
            }
        }

        // What the walk of the light subpath does at its points: connect each to the camera
        sealed class LightTraceWalk : PathWalkHook
        {
            public LightTraceWalk(IntegralLightIntegrator integrator, Vertex lightVertex)
            {
                this.integrator = integrator;
                this.lightVertex = lightVertex;
            }

            IntegralLightIntegrator integrator;
            Vertex lightVertex;
            // The number of points of the subpath so far (the segments of the path up to the one that is connected to the camera is this plus one)
            int bounces = 0;
            bool anyNonSpecularBounces = false;

            public override int Depth() { return bounces; }
            public override int MaxDepth() { return integrator.maxDepth; }

            public override bool BeginIteration(WalkContext ctx)
            {
                if (!ctx.st.beta)
                {
                    return false;
                }
                // (the roulette of volpath: the throughput decides)
                if (bounces > 1 && ctx.st.beta.MaxComponentValue() < 1)
                {
                    Float q = std.max<Float>(0, 1 - ctx.st.beta.MaxComponentValue());
                    if (ctx.sampler.Get1D() < q)
                    {
                        return false;
                    }
                    ctx.st.SurviveRoulette(q);
                }
                return true;
            }

            // The point is connected to the camera when the path through it is long enough (SmallUPBP: the segments of the path, the one
            // to the camera included, are at least mMinPathLength)
            void ConnectToCamera(WalkContext ctx, Vertex vertex)
            {
                vertex.stack = ctx.stack;
                vertex.rProd = ctx.volume.r;
                vertex.gathering = false;
                vertex.pbeta = ctx.st.pa;
                vertex.plight = ctx.st.pl;
                if (bounces + 1 < integrator.minDepth)
                {
                    return;
                }
                AovSample splatAov = integrator.camera.GetFilm().GetAovBuffer() != null ? integrator.camera.GetFilm().GetAovBuffer().CreateSample() : null;
                SampledWavelengths lambda = ctx.lambda;
                if (BDPT.ConnectToCamera(integrator, ref lambda, vertex, lightVertex, integrator.camera, ctx.sampler, integrator.sensor, splatAov,
                                         out SampledSpectrum contribution, out Point2f pRaster) && (bool)contribution)
                {
                    AddCameraSplat(integrator.camera, pRaster, contribution, lambda, ctx.sampler);
                    if (splatAov != null)
                    {
                        integrator.camera.GetFilm().GetAovBuffer().AddSplat(pRaster, splatAov, integrator.camera.GetFilm(), lambda);
                    }
                }
                ctx.lambda = lambda;
            }

            public override bool OnScatterVertex(WalkContext ctx, Medium medium, Point3f p, MediumProperties mp, out MediumInteraction intr,
                                                 out BSDF phaseBsdf)
            {
                intr = new MediumInteraction(p, -ctx.ray.d, ctx.ray.time, medium, mp.phase);
                Vertex vertex = Vertex.CreateMedium(intr, ctx.st.beta, 0, lightVertex);
                phaseBsdf = vertex.bsdf;
                ++bounces;
                ConnectToCamera(ctx, vertex);
                return bounces < integrator.maxDepth;
            }

            public override void OnPhaseSampled(WalkContext ctx, MediumInteraction intr, Point3f p, BSDFSample ps)
            {
                ctx.ray = intr.SpawnRay(ps.wi);
                anyNonSpecularBounces = true;
            }

            public override void OnEscape(WalkContext ctx)
            {
            }

            public override bool OnBSDF(WalkContext ctx, ShapeIntersection si, SurfaceInteraction isect, BSDF bsdf)
            {
                if (integrator.regularize && anyNonSpecularBounces)
                {
                    bsdf.Regularize();
                }
                Vertex vertex = Vertex.CreateSurface(isect, bsdf, ctx.st.beta, 0, lightVertex);
                ++bounces;
                ConnectToCamera(ctx, vertex);
                return bounces < integrator.maxDepth;
            }

            public override bool OnSurfaceScattered(WalkContext ctx, ShapeIntersection si, SurfaceInteraction isect, BSDF bsdf, BSDFSample bs)
            {
                anyNonSpecularBounces |= !bs.IsSpecular();
                return true;
            }
        }

        public override string ToString()
        {
            return StringPrintf("[ IntegralLightIntegrator maxDepth: %d minPathLength: %d lightSampler: %s ]", maxDepth, minDepth, lightSampler);
        }

        public static IntegralLightIntegrator Create(ParameterDictionary parameters, Camera camera, Sampler sampler, Primitive aggregate, List<Light> lights,
                                                     FileLoc loc)
        {
            if (!(camera is PerspectiveCamera) && !(camera is RealisticCamera))
            {
                ErrorExit("Only the \"perspective\" and \"realistic\" cameras are currently supported with the \"integrallight\" integrator.");
            }
            PolarisedPathIntegrator.Sensor sensor = null;
            PolarisedPathIntegrator.ParseSensor(parameters, loc, out bool analyser, out Float analyserAngle, out PolarisedPathIntegrator.Measurement measurement);
            if (parameters.GetOneBool("polarised", false))
            {
                sensor = new PolarisedPathIntegrator.Sensor();
                sensor.analyser = analyser;
                sensor.analyserAngle = analyserAngle;
                sensor.measurement = measurement;
                sensor.cameraUp = camera.GetCameraTransform().RenderFromCamera(new Vector3f(0, 1, 0), 0);
            }
            IntegralLightIntegrator integrator = new IntegralLightIntegrator(parameters.GetOneInt("maxdepth", 5), camera, sampler, aggregate, lights,
                                                                             parameters.GetOneString("lightsampler", "bvh"), sensor);
            integrator.ParseOptions(parameters, camera, aggregate, loc);
            integrator.ParseVersion(parameters, loc);
            return integrator;
        }
    }
}
