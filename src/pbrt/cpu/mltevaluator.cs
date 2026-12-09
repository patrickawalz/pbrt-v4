// (not in pbrt-v4) cpu/mltevaluator.cs
//
// What Metropolis light transport mutates: a path that is a function of the sampler alone. The integrator keeps the chains, the
// bootstrap and the acceptance; an MLTPathEvaluator turns the values of an MLTSampler into the contribution of one path, its
// position on the film and its wavelengths. bdpt (a strategy of a given depth) and volpath (a whole walk) are two evaluators
// that share how the camera sample is drawn, how the wavelengths are drawn and how the weight of the camera ray enters.

using System;
using System.Collections.Generic;

namespace pbrt
{
    using static pbrt;

    // MLTPathEvaluator Definition
    public abstract unsafe class MLTPathEvaluator
    {
        // The streams of the sampler: the values of the camera sample and the camera subpath, of the light subpath and of the connection
        public const int cameraStreamIndex = 0;
        public const int lightStreamIndex = 1;
        public const int connectionStreamIndex = 2;
        public const int nSampleStreams = 3;

        // The number of states of the bootstrap, each a chain of its own (the depths of bdpt, a single one for volpath)
        public abstract int StateCount { get; }

        // The contribution of the path that the values of _sampler_ define in _state_, with its film position and wavelengths
        // (not in pbrt-v4) and the light path and Stokes AOVs of the path (null if the film has none, or the path has no light)
        public abstract SampledSpectrum Evaluate(ScratchBuffer scratchBuffer, MLTSampler sampler, int state,
                                                 out Point2f pRaster, out SampledWavelengths lambda, out AovSample aov);

        // The wavelengths and the camera ray of a path, drawn from the sampler in this order: wavelengths, position on the film,
        // time, lens. False if the camera gives no ray. Shared by every evaluator, so they differ only in what they do with it.
        internal static bool SampleCameraRay(Camera camera, MLTSampler sampler, out Point2f pRaster,
                                              ref SampledWavelengths lambda, out RayDifferential ray,
                                              out SampledSpectrum weight)
        {
            ray = default;
            weight = default;
            // Sample wavelengths for MLT path
            if (Options.disableWavelengthJitter)
                lambda = camera.GetFilm().SampleWavelengths(0.5f);
            else
                lambda = camera.GetFilm().SampleWavelengths(sampler.Get1D());

            // Compute camera sample for MLT camera path
            Bounds2f sampleBounds = camera.GetFilm().SampleBounds();
            pRaster = sampleBounds.Lerp(sampler.GetPixel2D());
            CameraSample cameraSample = new CameraSample();
            cameraSample.pFilm = pRaster;
            cameraSample.time = sampler.Get1D();
            cameraSample.pLens = sampler.Get2D();

            // Generate camera ray for MLT camera path
            pstd.optional<CameraRayDifferential> crd = camera.GenerateRayDifferential(cameraSample, ref lambda);
            if (!crd || !crd.value().weight)
                return false;
            Float rayDiffScale = std.max<Float>(.125f, 1 / std.sqrt((Float)sampler.SamplesPerPixel()));
            ray = crd.value().ray;
            ray.ScaleDifferentials(rayDiffScale);
            weight = crd.value().weight;
            return true;
        }
    }

    // (not in pbrt-v4) The light layers of strategies that are summed in one state. ConnectBDPT leaves the layer of the light of the
    // strategy it evaluated in LightLayers (Sampled), so after each strategy the layer is taken, and what the state has of each layer
    // is kept; Publish then gives the state the layer that all of it is in, or the shares of its layers.
    public sealed class StrategyLayers
    {
        readonly List<int> layers = new List<int>();
        readonly List<SampledSpectrum> sums = new List<SampledSpectrum>();

        public void Add(SampledSpectrum L)
        {
            if (!(bool)L)
                return;
            LightLayerSplit split = LightLayers.SampledSplit();
            if (split != null)
            {
                for (int i = 0; i < split.layers.Length; ++i)
                    AddToLayer(split.layers[i], L * split.shares[i]);
            }
            else
                AddToLayer(LightLayers.SampledLayer(), L);
        }

        void AddToLayer(int layer, SampledSpectrum L)
        {
            int at = layers.IndexOf(layer);
            if (at < 0)
            {
                layers.Add(layer);
                sums.Add(L);
            }
            else
                sums[at] += L;
        }

        // Sets the layer of the state (LightLayers.Sampled) from the layers of the strategies added
        public void Publish(SampledSpectrum total)
        {
            LightLayerSplit split = Split(total);
            if (split != null)
                LightLayers.Sampled(split);
            else
                LightLayers.Sampled(layers.Count == 1 ? layers[0] : 0);
        }

        // The shares of the layers of the total, null if the strategies are all of one layer
        public LightLayerSplit Split(SampledSpectrum total)
        {
            if (layers.Count < 2)
                return null;
            LightLayerSplit split = new LightLayerSplit();
            split.layers = layers.ToArray();
            split.shares = new SampledSpectrum[layers.Count];
            for (int i = 0; i < layers.Count; ++i)
                split.shares[i] = SafeDiv(sums[i], total);
            return split;
        }

        public int OnlyLayer { get { return layers.Count == 1 ? layers[0] : 0; } }
    }

    // BDPTPathEvaluator Definition: one connection strategy (s, t) of bidirectional path tracing, with s + t - 2 = the state
    public sealed unsafe class BDPTPathEvaluator : MLTPathEvaluator
    {
        public BDPTPathEvaluator(Integrator integrator, Camera camera, LightSampler lightSampler, int maxDepth, bool regularize,
                                 PolarisedPathIntegrator.Sensor sensor)
        {
            this.integrator = integrator;
            this.camera = camera;
            this.lightSampler = lightSampler;
            this.maxDepth = maxDepth;
            this.regularize = regularize;
            this.sensor = sensor;
            hasEmissiveMedia = integrator.lights.Exists((Light light) => light is VolumeEmissionLight);
            if (sensor != null)
                sensor.cameraUp = camera.GetCameraTransform().RenderFromCamera(new Vector3f(0, 1, 0), 0);
        }

        // (not in pbrt-v4) Two states, not one per depth: the strategies of every depth with a camera subpath of two vertices or more,
        // summed from the same two subpaths as the integrator does, and the strategies that connect a light subpath to the camera.
        // pbrt has a state for each depth and picks one strategy of the depth in it. In a scene with glass a small change of the
        // sample changes the length of a path (a reflection instead of a refraction), a state of a depth then has next to no
        // neighbours with any light, and at most of the strategies of a path through glass have none (a connection needs a vertex
        // that is not specular): the bootstrap of the depths is sparse, the integral of its depths comes out too low, and the
        // chains of a depth get stuck, so the image is darker and noisier than the integrator's. A state of all the depths is what
        // the path tracer has, whose chains do not have this.
        public override int StateCount { get { return 2; } }

        public override SampledSpectrum Evaluate(ScratchBuffer scratchBuffer, MLTSampler sampler, int state,
                                                 out Point2f pRaster, out SampledWavelengths lambda, out AovSample aov)
        {
            return state == 0 ? EvaluateCameraStrategies(scratchBuffer, sampler, out pRaster, out lambda, out aov)
                              : EvaluateCameraConnection(scratchBuffer, sampler, out pRaster, out lambda, out aov);
        }

        // Every strategy with a camera subpath of two vertices or more, of every depth; the film position is that of the camera ray
        SampledSpectrum EvaluateCameraStrategies(ScratchBuffer scratchBuffer, MLTSampler sampler,
                                                 out Point2f pRaster, out SampledWavelengths lambda, out AovSample aov)
        {
            pRaster = default;
            lambda = default;
            aov = null;
            sampler.StartStream(cameraStreamIndex);
            if (!SampleCameraRay(camera, sampler, out pRaster, ref lambda, out RayDifferential crdRay, out SampledSpectrum _))
                return new SampledSpectrum(0.0f);

            Vertex[] cameraVertices = new Vertex[maxDepth + 2];
            for (int i = 0; i < cameraVertices.Length; ++i) cameraVertices[i] = new Vertex();
            List<MediumEmissionEnd> emissionEnds = integrator.gatherMediumEmission ? new List<MediumEmissionEnd>() : null;
            // (not in pbrt-v4) "mlt3": the camera subpath ends at its first non-specular vertex (see Integrator.EyeLimit)
            // (production volumes: what the volumes gather along the camera ray by themselves is a path of its own)
            BDPTEquiangularSink gathered = integrator.volumes != null ? new BDPTEquiangularSink(maxDepth) : null;
            int nCamera = BDPT.GenerateCameraSubpath(integrator, crdRay, ref lambda, sampler, scratchBuffer, maxDepth + 2, camera,
                                                     cameraVertices, regularize, sensor != null, emissionEnds,
                                                     gathered, integrator.maxEyeVertices == int.MaxValue ? 0 : integrator.maxEyeVertices - 1);
            if (nCamera == 0)
                return new SampledSpectrum(0.0f);

            sampler.StartStream(lightStreamIndex);
            Vertex[] lightVertices = new Vertex[maxDepth + 1];
            for (int i = 0; i < lightVertices.Length; ++i) lightVertices[i] = new Vertex();
            int nLight = BDPT.GenerateLightSubpath(integrator, ref lambda, sampler, camera, scratchBuffer, maxDepth + 1,
                                                   cameraVertices[0].time(), lightSampler, lightVertices,
                                                   regularize, sensor != null);

            sampler.StartStream(connectionStreamIndex);
            SampledSpectrum Lval = new SampledSpectrum(0.0f);
            AovBuffer aovBuffer = camera.GetFilm().GetAovBuffer();
            AovSample pathAov = aovBuffer != null ? aovBuffer.CreateSample() : null;
            StrategyLayers strategyLayers = new StrategyLayers();
            for (int t = 2; t <= nCamera; ++t)
            {
                for (int s = 0; s <= nLight; ++s)
                {
                    int depth = t + s - 2;
                    if (depth > maxDepth)
                        continue;
                    if (!integrator.StrategyAllowed(s, t, integrator.EyeLimit(cameraVertices, t, lightVertices, s)))
                        continue;
                    pstd.optional<Point2f> pRasterConnection = default;
                    Float misWeight = 0;
                    SampledSpectrum strategyL = BDPT.ConnectBDPT(integrator, ref lambda, lightVertices, cameraVertices, s, t,
                                                                 lightSampler, camera, sampler, ref pRasterConnection,
                                                                 ref misWeight, sensor, -crdRay.d, pathAov);
                    strategyLayers.Add(strategyL);
                    Lval += strategyL;
                }
            }
            if (gathered != null && (bool)gathered.L)
            {
                SampledSpectrum gatheredL = sensor != null
                    ? PolarisedPathIntegrator.MeasureCameraRay(camera, new Ray(crdRay), lambda[0], gathered.Lp, sensor.analyser, sensor.analyserAngle,
                                                               sensor.measurement, -crdRay.d, sensor.cameraUp)
                    : gathered.L;
                strategyLayers.Add(gatheredL);
                Lval += gatheredL;
            }
            // The emission that the camera subpath gathered in media: each end is a path of its own
            if (emissionEnds != null)
            {
                foreach (MediumEmissionEnd end in emissionEnds)
                {
                    int depth = end.index - 1;
                    if (end.index > nCamera || depth < 0 || depth > maxDepth)
                        continue;
                    SampledSpectrum endL = BDPT.ConnectEmissionEnd(integrator, ref lambda, cameraVertices, end, lightSampler, camera,
                                                                   sampler, sensor, -crdRay.d, pathAov);
                    strategyLayers.Add(endL);
                    Lval += endL;
                }
            }
            // (the state has the light layers of its strategies)
            strategyLayers.Publish(Lval);
            if ((bool)Lval)
            {
                aov = pathAov;
            }
            return Lval;
        }

        // The strategies that connect a light subpath to the camera: one of them, picked from the sample (they land at different
        // places of the film), with the weight of its share
        SampledSpectrum EvaluateCameraConnection(ScratchBuffer scratchBuffer, MLTSampler sampler,
                                                 out Point2f pRaster, out SampledWavelengths lambda, out AovSample aov)
        {
            pRaster = default;
            lambda = default;
            aov = null;
            sampler.StartStream(cameraStreamIndex);
            // A light subpath of one vertex connects to the camera only when the vertex is the emission of a medium
            int firstS = hasEmissiveMedia ? 1 : 2;
            int nStrategies = maxDepth + 2 - firstS;
            if (nStrategies <= 0)
                return new SampledSpectrum(0.0f);
            int s = firstS + std.min<int>((int)(sampler.Get1D() * nStrategies), nStrategies - 1);

            if (!SampleCameraRay(camera, sampler, out pRaster, ref lambda, out RayDifferential crdRay, out SampledSpectrum _))
                return new SampledSpectrum(0.0f);

            Vertex[] cameraVertices = new Vertex[1];
            cameraVertices[0] = new Vertex();
            int nCamera = BDPT.GenerateCameraSubpath(integrator, crdRay, ref lambda, sampler, scratchBuffer, 1, camera,
                                                     cameraVertices, regularize, sensor != null, null);
            if (nCamera != 1)
                return new SampledSpectrum(0.0f);

            sampler.StartStream(lightStreamIndex);
            Vertex[] lightVertices = new Vertex[s];
            for (int i = 0; i < s; ++i) lightVertices[i] = new Vertex();
            if (BDPT.GenerateLightSubpath(integrator, ref lambda, sampler, camera, scratchBuffer, s,
                                          cameraVertices[0].time(), lightSampler, lightVertices,
                                          regularize, sensor != null) != s)
                return new SampledSpectrum(0.0f);
            if (s == 1 && !BDPT.IsVolumeEmission(lightVertices[0]))
                return new SampledSpectrum(0.0f);

            sampler.StartStream(connectionStreamIndex);
            pstd.optional<Point2f> pRasterNew = default;
            Float misWeight = 0;
            AovBuffer aovBuffer = camera.GetFilm().GetAovBuffer();
            AovSample pathAov = aovBuffer != null ? aovBuffer.CreateSample() : null;
            SampledSpectrum Lval = BDPT.ConnectBDPT(integrator, ref lambda, lightVertices, cameraVertices, s, 1,
                                                    lightSampler, camera, sampler, ref pRasterNew,
                                                    ref misWeight, sensor, -crdRay.d, pathAov);
            Lval *= (Float)nStrategies;
            pathAov?.Scale((Float)nStrategies);
            if (pRasterNew)
            {
                pRaster = pRasterNew.value();
                // (not in pbrt-v4) The camera paths of the chains have their film position drawn from the sample bounds, which the
                // filter radius makes larger than the pixel bounds, but a connection to the camera lands inside the pixel bounds:
                // its density over the film is that of the pixel area, so the contribution is scaled by the ratio of the areas
                Film film = camera.GetFilm();
                Float areaRatio = (Float)film.PixelBounds().Area() / (Float)film.SampleBounds().Area();
                Lval *= areaRatio;
                pathAov?.Scale(areaRatio);
            }
            if ((bool)Lval)
            {
                aov = pathAov;
            }
            return Lval;
        }

        Integrator integrator;
        Camera camera;
        LightSampler lightSampler;
        int maxDepth;
        bool regularize;
        bool hasEmissiveMedia;
        PolarisedPathIntegrator.Sensor sensor;
    }

    // VolPathPathEvaluator Definition: a whole walk of the volumetric path tracer, with its own MIS between phase function and
    // light sampling, so there is no choice of a strategy and a single state
    public sealed unsafe class VolPathPathEvaluator : MLTPathEvaluator
    {
        public VolPathPathEvaluator(RayIntegrator volpath, Camera camera)
        {
            this.volpath = volpath;
            this.camera = camera;
        }

        public override int StateCount { get { return 1; } }

        public override SampledSpectrum Evaluate(ScratchBuffer scratchBuffer, MLTSampler sampler, int state,
                                                 out Point2f pRaster, out SampledWavelengths lambda, out AovSample aov)
        {
            pRaster = default;
            lambda = default;
            aov = null;
            sampler.StartStream(cameraStreamIndex);
            if (!SampleCameraRay(camera, sampler, out pRaster, ref lambda, out RayDifferential crdRay,
                                 out SampledSpectrum weight))
                return new SampledSpectrum(0.0f);
            // (not in pbrt-v4) The walk records its light paths and Stokes vector in the sample of a visible surface
            AovBuffer aovBuffer = camera.GetFilm().GetAovBuffer();
            VisibleSurface visibleSurface = null;
            if (aovBuffer != null)
            {
                visibleSurface = new VisibleSurface();
                visibleSurface.skipAlbedo = true;
                visibleSurface.aov = aovBuffer.CreateSample();
            }
            // (not in pbrt-v4) What the walk has of each light layer is in the scratch of the thread; the state is split by it
            LightLayers.Clear();
            SampledSpectrum Lwalk = volpath.Li(crdRay, ref lambda, sampler, scratchBuffer, visibleSurface);
            SampledSpectrum Lval = weight * Lwalk;
            if (Lval.HasNaNs() || IsInf(Lval.y(lambda)))
            {
                LightLayers.Clear();
                LightLayers.Sampled(0);
                return new SampledSpectrum(0.0f);
            }
            LightLayers.Sampled(SplitOfWalk(Lwalk));
            LightLayers.Clear();
            if (visibleSurface != null)
            {
                visibleSurface.aov.Scale(weight);
                aov = visibleSurface.aov;
            }
            return Lval;
        }

        // The layers of a walk, by the share of its light that each has (the default layer has the rest); null when all of it
        // is the default's
        static LightLayerSplit SplitOfWalk(SampledSpectrum total)
        {
            SampledSpectrum[] scratch = LightLayers.Scratch();
            if (scratch == null)
            {
                return null;
            }
            System.Collections.Generic.List<int> layers = new System.Collections.Generic.List<int>();
            System.Collections.Generic.List<SampledSpectrum> shares = new System.Collections.Generic.List<SampledSpectrum>();
            SampledSpectrum rest = new SampledSpectrum(1.0f);
            for (int i = 1; i < scratch.Length; ++i)
            {
                SampledSpectrum share = SafeDiv(scratch[i], total);
                bool any = false;
                for (int k = 0; k < NSpectrumSamples; ++k)
                {
                    if (share[k] != 0)
                    {
                        any = true;
                    }
                }
                if (any)
                {
                    layers.Add(i);
                    shares.Add(share);
                    rest -= share;
                }
            }
            if (layers.Count == 0)
            {
                return null;
            }
            for (int k = 0; k < NSpectrumSamples; ++k)
            {
                if (rest[k] < 0)
                {
                    rest[k] = 0;
                }
            }
            layers.Add(0);
            shares.Add(rest);
            LightLayerSplit split = new LightLayerSplit();
            split.layers = layers.ToArray();
            split.shares = shares.ToArray();
            return split;
        }

        RayIntegrator volpath;
        Camera camera;
    }

}  // namespace pbrt
