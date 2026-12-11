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
            TraceLightPath(ref lambda, sampler, scratchBuffer, ray.time, 0, out SampledSpectrum _, out Point2f _, out AovSample _);
            return new SampledSpectrum(0.0f);
        }

        // (a sample without a camera ray has its light subpath as well)
        protected override void NoCameraRay(CameraSample cameraSample, ref SampledWavelengths lambda, Sampler sampler, ScratchBuffer scratchBuffer)
        {
            TraceLightPath(ref lambda, sampler, scratchBuffer, camera.SampleTime(cameraSample.time), 0, out SampledSpectrum _, out Point2f _, out AovSample _);
        }

        // The light subpath of a sample. With target 0 each of its points is connected to the camera and splatted on the film; with a target
        // (a path estimator of Metropolis light transport, which has a path with a film position of its own) only the point of that
        // number is connected, and its contribution is returned with its film position, and nothing is splatted.
        internal SampledSpectrum TraceLightPath(ref SampledWavelengths lambda, Sampler sampler, ScratchBuffer scratchBuffer, Float time, int target,
                                                out SampledSpectrum contribution, out Point2f pRaster, out AovSample aov)
        {
            contribution = new SampledSpectrum(0.0f);
            pRaster = default;
            aov = null;
            if (maxDepth < 1)
            {
                return contribution;
            }
            // The light and its first ray (as BDPT.GenerateLightSubpath)
            pstd.optional<SampledLight> sampledLight = lightSampler.Sample(sampler.Get1D());
            if (!sampledLight)
            {
                return contribution;
            }
            Light light = sampledLight.value().light;
            Float lightSamplePDF = sampledLight.value().p;
            Point2f ul0 = sampler.Get2D();
            Point2f ul1 = sampler.Get2D();
            pstd.optional<LightLeSample> les = light.SampleLe(ul0, ul1, ref lambda, time);
            if (!les || les.value().pdfPos == 0 || les.value().pdfDir == 0 || !les.value().L)
            {
                return contribution;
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
            LightTraceWalk walk = new LightTraceWalk(this, lightVertex, target);
            try
            {
                PathWalk.Run(ctx, walk);
            }
            finally
            {
                lambda = ctx.lambda;
            }
            contribution = walk.captured;
            pRaster = walk.capturedRaster;
            aov = walk.capturedAov;
            return contribution;
        }

        // What the walk of the light subpath does at its points: connect each to the camera
        sealed class LightTraceWalk : PathWalkHook
        {
            public LightTraceWalk(IntegralLightIntegrator integrator, Vertex lightVertex, int target)
            {
                this.integrator = integrator;
                this.lightVertex = lightVertex;
                this.target = target;
                captured = new SampledSpectrum(0.0f);
            }

            // The point that is connected alone (0: all of them), and what the connection of it gave
            int target;
            public SampledSpectrum captured;
            public Point2f capturedRaster;
            public AovSample capturedAov;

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
                if (bounces + 1 < integrator.minDepth || (target > 0 && bounces != target))
                {
                    return;
                }
                AovSample splatAov = integrator.camera.GetFilm().GetAovBuffer() != null ? integrator.camera.GetFilm().GetAovBuffer().CreateSample() : null;
                SampledWavelengths lambda = ctx.lambda;
                if (BDPT.ConnectToCamera(integrator, ref lambda, vertex, lightVertex, integrator.camera, ctx.sampler, integrator.sensor, splatAov,
                                         out SampledSpectrum contribution, out Point2f pRaster) && (bool)contribution)
                {
                    if (target > 0)
                    {
                        captured = contribution;
                        capturedRaster = pRaster;
                        capturedAov = splatAov;
                    }
                    else
                    {
                        AddCameraSplat(integrator.camera, pRaster, contribution, lambda, ctx.sampler);
                        if (splatAov != null)
                        {
                            integrator.camera.GetFilm().GetAovBuffer().AddSplat(pRaster, splatAov, integrator.camera.GetFilm(), lambda);
                        }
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
                return bounces < integrator.maxDepth && (target == 0 || bounces < target);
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
                return bounces < integrator.maxDepth && (target == 0 || bounces < target);
            }

            public override bool OnSurfaceScattered(WalkContext ctx, ShapeIntersection si, SurfaceInteraction isect, BSDF bsdf, BSDFSample bs)
            {
                anyNonSpecularBounces |= !bs.IsSpecular();
                return true;
            }
        }

        // The path estimator of Metropolis light transport (and the other chains) that is the light tracer: one state, a light subpath whose
        // point (picked from the sample) is connected to the camera. The film position is that of the connection.
        public sealed class PathEvaluator : MLTPathEvaluator
        {
            public PathEvaluator(IntegralLightIntegrator tracer, Camera camera)
            {
                this.tracer = tracer;
                this.camera = camera;
            }

            IntegralLightIntegrator tracer;
            Camera camera;

            public override int StateCount { get { return 1; } }

            public override SampledSpectrum Evaluate(ScratchBuffer scratchBuffer, MLTSampler sampler, int state, out Point2f pRaster,
                                                     out SampledWavelengths lambda, out AovSample aov)
            {
                pRaster = default;
                aov = null;
                sampler.StartStream(cameraStreamIndex);
                lambda = camera.GetFilm().SampleWavelengths(Options.disableWavelengthJitter ? 0.5f : sampler.Get1D());
                Float time = camera.SampleTime(sampler.Get1D());
                int points = tracer.maxDepth;
                if (points < 1)
                {
                    return new SampledSpectrum(0.0f);
                }
                // One point of the subpath for each path: the point is a choice of the sample, with the weight of its share
                int target = 1 + std.min<int>((int)(sampler.Get1D() * points), points - 1);
                sampler.StartStream(lightStreamIndex);
                LightLayers.Clear();
                SampledSpectrum value = tracer.TraceLightPath(ref lambda, sampler, scratchBuffer, time, target, out SampledSpectrum contribution,
                                                              out Point2f raster, out AovSample pathAov);
                if (!(bool)contribution)
                {
                    LightLayers.Clear();
                    return new SampledSpectrum(0.0f);
                }
                contribution *= (Float)points;
                pathAov?.Scale((Float)points);
                // (the camera paths of the chains have their film position drawn from the sample bounds, which the filter radius makes larger
                // than the pixel bounds, but a connection to the camera lands inside the pixel bounds: its density over the film is that of
                // the pixel area, so the contribution is scaled by the ratio of the areas)
                Film film = camera.GetFilm();
                Float areaRatio = (Float)film.PixelBounds().Area() / (Float)film.SampleBounds().Area();
                contribution *= areaRatio;
                pathAov?.Scale(areaRatio);
                pRaster = raster;
                aov = pathAov;
                return contribution;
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
