// (not in pbrt-v4) cpu/integralbdpt.cs
//
// Integrator "integralbdpt": bidirectional path tracing with vertex connections only, the way SmallUPBP's vertex connection and merging
// (Renderers/VertexCM.hxx; Vevoda, Sik, Davidovic, Georgiev, Krivanek and Georgiev et al.; MIT licence) weighs them without merging: the
// weight of a connection is not found by a pass over the vertices of the two subpaths, but from sums that the walks of the subpaths carry
// from vertex to vertex (Vertex.misSum, BDPT.ComputeMisSums), as VertexCM's dVCM and dVC do. It is an integrator of its own:
//
//   * a camera subpath and a light subpath for each sample; the strategies are all of them: the camera subpath that hits a light (s = 0), the
//     light sampled at each of its vertices (s = 1), the light subpath connected to each of its vertices (s >= 2, t >= 2) and to the camera
//     (t = 1, the light splatted on the film); "integer minpathlength" is the least number of segments of a path that counts;
//   * the subpaths go through the production volumes, as those of "bdpt" do (their trackers, what a volume gathers along the camera ray by
//     itself, the transmittance of a connection with the spectral ratios of the volumes), and the vertices of a medium weigh like those of a
//     surface with the density of their phase function (SmallUPBP's VolBidirPT stores a density for each segment of a volume: the production
//     volumes have no such density, the ratios of the subpaths are theirs);
//   * the subpaths are polarised ("bool polarised": the Stokes vector of the light subpath, the Mueller matrices of the camera subpath and the sensor),
//     the light of every light layer is kept apart and the AOVs of the film have the paths of the strategies;
//   * the MIS weights are checked against the pass over the vertices with the environment variable MAGI_CHECK_ONLINE_MIS.
//
// What it does not have of "bdpt": "visualizestrategies", "visualizeweights", "strategies" "unidirectional", "maxeyevertices" and
// "eyeprobability" (each is an error here).

using System;
using System.Collections.Generic;

namespace pbrt
{
    using static pbrt;

    public sealed unsafe class IntegralBDPTIntegrator : VolumePathSupport
    {
        public IntegralBDPTIntegrator(int maxDepth, Camera camera, Sampler sampler, Primitive aggregate, List<Light> lights, PolarisedPathIntegrator.Sensor sensor)
            : base(maxDepth, camera, sampler, aggregate, lights, "power")
        {
            // (the walks of the subpaths integrate the volumes with the services of this integrator)
            volumes = this;
            onlineMis = true;
            this.sensor = sensor;
            if (sensor != null)
            {
                sensor.cameraUp = camera.GetCameraTransform().RenderFromCamera(new Vector3f(0, 1, 0), 0);
            }
        }

        PolarisedPathIntegrator.Sensor sensor;

        protected override bool RecordsAovs()
        {
            return true;
        }

        public override SampledSpectrum Li(RayDifferential ray, ref SampledWavelengths lambda, Sampler sampler, ScratchBuffer scratchBuffer,
                                           VisibleSurface visibleSurface)
        {
            // Trace the camera and light subpaths (index 0 of the arrays is the first vertex)
            Vertex[] cameraVertices = new Vertex[maxDepth + 2];
            for (int i = 0; i < cameraVertices.Length; ++i) cameraVertices[i] = new Vertex();
            BDPTVolumeSink volumeSink = new BDPTVolumeSink(maxDepth);
            int nCamera = BDPT.GenerateCameraSubpath(this, ray, ref lambda, sampler, scratchBuffer, maxDepth + 2, camera, cameraVertices, regularize,
                                                     sensor != null, volumeSink, 0);
            AovSample aov = visibleSurface?.aov;
            if (aov != null && nCamera > 1 && cameraVertices[1].type == VertexType.Surface && cameraVertices[1].bsdf != null)
            {
                AovCapture.Surface(visibleSurface, cameraVertices[1].si, cameraVertices[1].bsdf, lambda,
                                   Distance(cameraVertices[0].p(), cameraVertices[1].p()));
            }
            Vertex[] lightVertices = new Vertex[maxDepth + 1];
            for (int i = 0; i < lightVertices.Length; ++i) lightVertices[i] = new Vertex();
            int nLight = BDPT.GenerateLightSubpath(this, ref lambda, sampler, camera, scratchBuffer, maxDepth + 1, cameraVertices[0].time(), lightSampler,
                                                   lightVertices, regularize, sensor != null);

            SampledSpectrum L = new SampledSpectrum(0.0f);
            // Execute all the connection strategies
            for (int t = 1; t <= nCamera; ++t)
            {
                for (int s = 0; s <= nLight; ++s)
                {
                    int depth = t + s - 2;
                    if ((s == 1 && t == 1) || depth < 0 || depth > maxDepth || (depth < minPathDepth && !ManifoldMayPassMinDepth(s, t, camera)))
                    {
                        continue;
                    }
                    // (the footprint heuristic: no connection of two or more light vertices where the footprint is small; the weights of the other strategies of
                    // the path leave it out, see BDPT.MISSum)
                    if (footprint && s >= 2 && t >= 2 && cameraVertices[t - 1].footprintOff)
                    {
                        continue;
                    }
                    pstd.optional<Point2f> pFilmNew = default;
                    Float misWeight = 0.0f;
                    AovSample strategyAov = t == 1 && camera.GetFilm().GetAovBuffer() != null ? camera.GetFilm().GetAovBuffer().CreateSample() : aov;
                    SampledSpectrum Lpath = BDPT.ConnectBDPT(this, ref lambda, lightVertices, cameraVertices, s, t, lightSampler, camera, sampler,
                                                            ref pFilmNew, ref misWeight, sensor, -ray.d, strategyAov);
                    if (t != 1)
                    {
                        L += Lpath;
                        LightLayers.AddSampled(Lpath);
                    }
                    else if ((bool)Lpath)
                    {
                        CHECK(pFilmNew.has_value());
                        AddCameraSplat(camera, pFilmNew.value(), Lpath, lambda, sampler, LightLayers.SampledLayer());
                        if (strategyAov != null)
                        {
                            camera.GetFilm().GetAovBuffer().AddSplat(pFilmNew.value(), strategyAov, camera.GetFilm(), lambda);
                        }
                    }
                }
            }

            // (not in pbrt-v4, "proxytracing") The strategy that retraces the light vertex of a glossy surface from the eye vertex
            if (proxy != null)
            {
                SampledSpectrum Lproxy = proxy.Sample(cameraVertices, nCamera, ref lambda, sampler, scratchBuffer, -ray.d, sensor, out bool proxyAny);
                if (proxyAny)
                {
                    L += Lproxy;
                    LightLayers.AddSampled(Lproxy);
                }
            }
            if (proxyChain != null)
            {
                SampledSpectrum Lproxy = proxyChain.Sample(cameraVertices, nCamera, ref lambda, sampler, scratchBuffer, -ray.d, sensor, out bool proxyAny);
                if (proxyAny)
                {
                    L += Lproxy;
                    LightLayers.AddSampled(Lproxy);
                }
            }
            if (proxyDiffuse != null)
            {
                SampledSpectrum Lproxy = proxyDiffuse.Sample(cameraVertices, nCamera, ref lambda, sampler, scratchBuffer, -ray.d, sensor, out bool proxyAny);
                if (proxyAny)
                {
                    L += Lproxy;
                    LightLayers.AddSampled(Lproxy);
                }
            }

            // (what the volumes gathered by themselves is a path of its own: the camera, the medium, the light)
            if (aov != null && (bool)volumeSink.L)
            {
                aov.AddPath(volumeSink.L, "C__SVDL__");
                if (sensor != null)
                {
                    StokesVector equiangularStokes = PolarisedPathIntegrator.SensorStokes(camera, new Ray(ray), lambda[0], volumeSink.Lp, -ray.d,
                                                                                          sensor.cameraUp);
                    aov.AddStokes(equiangularStokes.s0, equiangularStokes.s1, equiangularStokes.s2, equiangularStokes.s3);
                }
                else
                {
                    aov.AddStokes(volumeSink.L, new SampledSpectrum(0.0f), new SampledSpectrum(0.0f), new SampledSpectrum(0.0f));
                }
            }
            // (the polarised light that the volumes gathered, as the sensor measures it)
            L += sensor != null
                ? PolarisedPathIntegrator.MeasureCameraRay(camera, new Ray(ray), lambda[0], volumeSink.Lp, sensor.analyser, sensor.analyserAngle,
                                                           sensor.measurement, -ray.d, sensor.cameraUp)
                : volumeSink.L;
            volumeSink.GiveToSample(new SampledSpectrum(1f));
            if (proxy != null)
            {
                proxy.RecordTotal(cameraVertices, nCamera, L);
            }
            if (proxyDiffuse != null)
            {
                proxyDiffuse.RecordTotal(cameraVertices, nCamera, L);
            }
            if (proxyChain != null)
            {
                proxyChain.RecordTotal(cameraVertices, nCamera, L);
            }
            return L;
        }

        protected override void PreparePass(int pass)
        {
            if (proxy != null)
            {
                proxy.PreparePass(pass, sensor);
            }
            if (proxyDiffuse != null)
            {
                proxyDiffuse.PreparePass(pass, sensor);
            }
            if (proxyChain != null)
            {
                proxyChain.PreparePass(pass, sensor);
            }
        }

        protected override void FinishRender()
        {
            if (proxy != null)
            {
                proxy.Report();
            }
            if (proxyDiffuse != null)
            {
                proxyDiffuse.Report();
            }
            if (proxyChain != null)
            {
                proxyChain.Report();
            }
        }

        // A sample without a camera ray still has its light subpath and its connections to the camera
        protected override void NoCameraRay(CameraSample cameraSample, ref SampledWavelengths lambda, Sampler sampler, ScratchBuffer scratchBuffer)
        {
            Vertex[] cameraVertices = new Vertex[maxDepth + 2];
            for (int i = 0; i < cameraVertices.Length; ++i) cameraVertices[i] = new Vertex();
            Vertex[] lightVertices = new Vertex[maxDepth + 1];
            for (int i = 0; i < lightVertices.Length; ++i) lightVertices[i] = new Vertex();
            int nLight = BDPT.GenerateLightSubpath(this, ref lambda, sampler, camera, scratchBuffer, maxDepth + 1, camera.SampleTime(cameraSample.time),
                                                   lightSampler, lightVertices, regularize, sensor != null);
            for (int s = 0; s <= nLight; ++s)
            {
                int depth = s - 1;
                if (s == 1 || depth < 0 || depth > maxDepth || (depth < minPathDepth && !ManifoldMayPassMinDepth(s, 1, camera)))
                {
                    continue;
                }
                pstd.optional<Point2f> pFilmNew = default;
                Float misWeight = 0.0f;
                AovSample splatAov = camera.GetFilm().GetAovBuffer() != null ? camera.GetFilm().GetAovBuffer().CreateSample() : null;
                SampledSpectrum Lpath = BDPT.ConnectBDPT(this, ref lambda, lightVertices, cameraVertices, s, 1, lightSampler, camera, sampler, ref pFilmNew,
                                                        ref misWeight, sensor, default, splatAov);
                if ((bool)Lpath)
                {
                    CHECK(pFilmNew.has_value());
                    AddCameraSplat(camera, pFilmNew.value(), Lpath, lambda, sampler);
                    if (splatAov != null)
                    {
                        camera.GetFilm().GetAovBuffer().AddSplat(pFilmNew.value(), splatAov, camera.GetFilm(), lambda);
                    }
                }
            }
        }

        public override string ToString()
        {
            return StringPrintf("[ IntegralBDPTIntegrator maxDepth: %d minPathLength: %d regularize: %s ]", maxDepth, minPathDepth, regularize);
        }

        public static IntegralBDPTIntegrator Create(ParameterDictionary parameters, Camera camera, Sampler sampler, Primitive aggregate, List<Light> lights,
                                                    FileLoc loc)
        {
            if (!(camera is PerspectiveCamera) && !(camera is RealisticCamera))
            {
                ErrorExit("Only the \"perspective\" and \"realistic\" cameras are currently supported with the \"integralbdpt\" integrator.");
            }
            foreach (string unsupported in new string[] { "visualizestrategies", "visualizeweights", "maxeyevertices", "eyeprobability" })
            {
                if (parameters.GetParameterVector().Exists((ParsedParameter parameter) => parameter.name == unsupported))
                {
                    ErrorExit(loc, StringPrintf("\"integralbdpt\" has no \"%s\" (it is an option of \"bdpt\").", unsupported));
                }
            }
            if (parameters.GetOneString("strategies", "all") != "all")
            {
                ErrorExit(loc, "\"integralbdpt\" has the strategies \"all\" only (\"unidirectional\" is \"integralvolpath\"'s).");
            }
            PolarisedPathIntegrator.Sensor sensor = null;
            PolarisedPathIntegrator.ParseSensor(parameters, loc, out bool analyser, out Float analyserAngle, out PolarisedPathIntegrator.Measurement measurement);
            if (parameters.GetOneBool("polarised", false))
            {
                sensor = new PolarisedPathIntegrator.Sensor();
                sensor.analyser = analyser;
                sensor.analyserAngle = analyserAngle;
                sensor.measurement = measurement;
            }
            IntegralBDPTIntegrator integrator = new IntegralBDPTIntegrator(parameters.GetOneInt("maxdepth", 5), camera, sampler, aggregate, lights, sensor);
            integrator.ParseOptions(parameters, camera, aggregate, loc);
            integrator.ParseManifold(parameters, aggregate, loc);
            integrator.UseBidirectionalPdfs();
            integrator.russianRoulette = parameters.GetOneBool("russianroulette", false);
            integrator.minPathDepth = Math.Max(0, parameters.GetOneInt("minpathlength", 0));
            if (parameters.GetOneBool("proxytracing", false))
            {
                if (integrator.ManifoldEnabled)
                {
                    ErrorExit(loc, "\"proxytracing\" and \"mnee\" are options of \"integralbdpt\" that are not used together (each is a strategy for the paths of specular and glossy surfaces; use one).");
                }
                ProxyTracer proxy = new ProxyTracer(integrator, camera, integrator.lightSampler, sensor != null);
                proxy.lightPaths = Math.Max(1, parameters.GetOneInt("proxylightpaths", proxy.lightPaths));
                proxy.poolSize = Math.Max(1, parameters.GetOneInt("proxypoolsize", proxy.poolSize));
                proxy.repeats = Math.Max(1, parameters.GetOneInt("proxyrepeats", proxy.repeats));
                proxy.specularSubspaces = Math.Max(1, parameters.GetOneInt("proxyspecularsubspaces", proxy.specularSubspaces));
                proxy.eyeSubspaces = Math.Max(1, parameters.GetOneInt("proxyeyesubspaces", proxy.eyeSubspaces));
                proxy.retainedPerSubspace = parameters.GetOneInt("proxyretained", proxy.retainedPerSubspace);
                proxy.pretraceLightPaths = Math.Max(1, parameters.GetOneInt("proxypretrace", proxy.pretraceLightPaths));
                proxy.pairsPerPointPerRound = Math.Max(1, parameters.GetOneInt("proxypairs", proxy.pairsPerPointPerRound));
                proxy.samplesPerPath = Math.Max(1, parameters.GetOneInt("proxysamples", proxy.samplesPerPath));
                proxy.useGrid = parameters.GetOneBool("proxygrid", proxy.useGrid);
                integrator.proxy = proxy;
                if (parameters.GetOneBool("proxydiffuse", false))
                {
                    // the paths L D S: a tracer of their own, with the same options
                    ProxyTracer diffuse = new ProxyTracer(integrator, camera, integrator.lightSampler, sensor != null);
                    diffuse.prefix = 1;
                    diffuse.lightPaths = proxy.lightPaths;
                    diffuse.poolSize = proxy.poolSize;
                    diffuse.repeats = proxy.repeats;
                    diffuse.specularSubspaces = proxy.specularSubspaces;
                    diffuse.eyeSubspaces = proxy.eyeSubspaces;
                    diffuse.retainedPerSubspace = proxy.retainedPerSubspace;
                    diffuse.pretraceLightPaths = proxy.pretraceLightPaths;
                    diffuse.pairsPerPointPerRound = proxy.pairsPerPointPerRound;
                    diffuse.samplesPerPath = proxy.samplesPerPath;
                    diffuse.useGrid = proxy.useGrid;
                    integrator.proxyDiffuse = diffuse;
                }
                if (parameters.GetOneBool("proxychain", false))
                {
                    // the paths L S S
                    ProxyTracer chain = new ProxyTracer(integrator, camera, integrator.lightSampler, sensor != null);
                    chain.chain = 2;
                    chain.lightPaths = proxy.lightPaths;
                    // (the estimate of 1 / P(S) of S after two glossy vertices needs thousands of draws: a smaller pool, and one estimate for each vertex)
                    chain.poolSize = Math.Max(1, parameters.GetOneInt("proxychainpool", 100));
                    chain.repeats = Math.Max(1, parameters.GetOneInt("proxychainrepeats", 1));
                    chain.specularSubspaces = proxy.specularSubspaces;
                    chain.eyeSubspaces = proxy.eyeSubspaces;
                    chain.retainedPerSubspace = proxy.retainedPerSubspace;
                    chain.pretraceLightPaths = proxy.pretraceLightPaths;
                    chain.pairsPerPointPerRound = proxy.pairsPerPointPerRound;
                    chain.samplesPerPath = proxy.samplesPerPath;
                    chain.useGrid = proxy.useGrid;
                    integrator.proxyChain = chain;
                }
                // (the weights of the strategies include the one of proxy tracing: they are found by the pass over the vertices)
                integrator.onlineMis = false;
            }
            // (not in pbrt-v4) "footprint": the heuristic of Yazici, Grittmann and Slusallek (EGSR 2025) that skips the connections where the footprint of the
            // scattering is small, with its scale S_r ("footprintscale", 2 in the paper)
            if (parameters.GetOneBool("footprint", false))
            {
                if (integrator.ManifoldEnabled || integrator.proxy != null || integrator.nextNextEvent || integrator.subdivisionNee)
                {
                    ErrorExit(loc, "\"footprint\" is not used with \"sms\", \"mnee\", \"specularnee\", \"proxytracing\", \"nnee\" or \"snee\" (each has weights of its own for the strategies it adds to the connections).");
                }
                integrator.footprint = true;
                integrator.footprintScale = Math.Max((Float)1e-3, parameters.GetOneFloat("footprintscale", 2));
            }
            return integrator;
        }
    }
}
