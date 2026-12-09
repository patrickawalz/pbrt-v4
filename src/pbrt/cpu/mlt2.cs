// (not in pbrt-v4) cpu/mlt2.cs
//
// "mlt2": Metropolis light transport in primary sample space whose state is a whole bidirectional path sample, as in the
// renderer "invmap_pssmlt" of Lightmetrica v2: one state holds the primary samples of a camera subpath and of a light subpath
// of maxdepth + 2 vertices, and a state has the strategies of all the depths. Every strategy (s, t) of the two subpaths, with
// its MIS weight, is a contribution of the state and is splatted at its own film position (a strategy with a camera subpath
// of one vertex lands where the light vertex sees the camera, the others where the camera ray started). The importance of
// the state is the luminance of the sum of them, wherever they land, and each contribution is splatted with b / importance.
// (with "string pathestimator" "volpath" the integrator is that of "mlt", see the integrators)
// "mlt" has two states, one that sums the strategies with a camera subpath of two vertices or more and one that picks a single
// light-to-camera strategy at random; mlt2 has one state, so a light-to-camera path is found together with the strategies of
// the same subpaths, and none is picked at random.
//
// The parameters are those of "mlt" that this uses: maxdepth, bootstrapsamples, chains, mutationsperpixel, sigma,
// largestepprobability, regularize, gathermediumemission. The path estimator is bdpt, not polarised, with no light path AOVs.

using System;
using System.Collections.Generic;
using System.Threading;

namespace pbrt
{
    using static pbrt;

    // MLT2Integrator Definition
    public sealed unsafe class MLT2Integrator : Integrator
    {
        // STAT_PERCENT("Integrator/Acceptance rate", acceptedMutations, totalMutations);
        [ThreadStatic] static long acceptedMutations, totalMutations;
        static StatRegisterer STATS_REG = new StatRegisterer((StatsAccumulator accum) =>
        {
            accum.ReportPercentage("Integrator/Acceptance rate (mlt2)", acceptedMutations, totalMutations);
            acceptedMutations = totalMutations = 0;
        });

        // What a state of a chain is worth: the contributions of its strategies, each with its film position, the wavelengths
        // they share, and the importance of the state (the luminance of their sum)
        sealed class StateContribution
        {
            public List<Point2f> positions = new List<Point2f>();
            public List<SampledSpectrum> values = new List<SampledSpectrum>();
            // The light layer of each contribution, or the shares of its layers (null if it is all in the layer)
            public List<int> layers = new List<int>();
            public List<LightLayerSplit> splits = new List<LightLayerSplit>();
            public SampledWavelengths lambda;
            public Float importance;
        }

        public MLT2Integrator(Camera camera, Primitive aggregate, List<Light> lights, int maxDepth, int nBootstrap, int nChains,
                              int mutationsPerPixel, Float sigma, Float largeStepProbability, bool regularize,
                              bool gatherMediumEmission, ProductionPathIntegrator volumes = null)
            : base(aggregate, volumes != null ? lights : BDPTIntegrator.EmissionLightsForBDPT(lights))
        {
            this.volumes = volumes;
            this.gatherMediumEmission = gatherMediumEmission && volumes == null;
            this.lightSampler = new PowerLightSampler(this.lights.ToArray(), new Allocator());
            this.camera = camera;
            this.maxDepth = maxDepth;
            this.nBootstrap = nBootstrap;
            this.nChains = nChains;
            this.mutationsPerPixel = mutationsPerPixel;
            this.sigma = sigma;
            this.largeStepProbability = largeStepProbability;
            this.regularize = regularize;
        }

        // The state of the values of the sampler: every strategy of the camera subpath and the light subpath that they define
        StateContribution Evaluate(ScratchBuffer scratchBuffer, MLTSampler sampler)
        {
            StateContribution state = new StateContribution();
            if (lights.Count == 0)
                return state;
            sampler.StartStream(MLTPathEvaluator.cameraStreamIndex);
            SampledWavelengths lambda = default;
            if (!MLTPathEvaluator.SampleCameraRay(camera, sampler, out Point2f pRaster, ref lambda, out RayDifferential crdRay,
                                                  out SampledSpectrum _))
                return state;
            state.lambda = lambda;

            Vertex[] cameraVertices = new Vertex[maxDepth + 2];
            for (int i = 0; i < cameraVertices.Length; ++i) cameraVertices[i] = new Vertex();
            List<MediumEmissionEnd> emissionEnds = gatherMediumEmission ? new List<MediumEmissionEnd>() : null;
            BDPTEquiangularSink gathered = volumes != null ? new BDPTEquiangularSink(maxDepth) : null;
            int nCamera = BDPT.GenerateCameraSubpath(this, crdRay, ref lambda, sampler, scratchBuffer, maxDepth + 2, camera,
                                                     cameraVertices, regularize, false, emissionEnds, gathered);
            if (nCamera == 0)
                return state;

            sampler.StartStream(MLTPathEvaluator.lightStreamIndex);
            Vertex[] lightVertices = new Vertex[maxDepth + 1];
            for (int i = 0; i < lightVertices.Length; ++i) lightVertices[i] = new Vertex();
            int nLight = BDPT.GenerateLightSubpath(this, ref lambda, sampler, camera, scratchBuffer, maxDepth + 1,
                                                   cameraVertices[0].time(), lightSampler, lightVertices, regularize, false);

            sampler.StartStream(MLTPathEvaluator.connectionStreamIndex);
            SampledSpectrum cameraSum = new SampledSpectrum(0.0f);
            StrategyLayers cameraLayers = new StrategyLayers();
            for (int t = 2; t <= nCamera; ++t)
            {
                for (int s = 0; s <= nLight; ++s)
                {
                    if (t + s - 2 > maxDepth)
                        continue;
                    pstd.optional<Point2f> pRasterConnection = default;
                    Float misWeight = 0;
                    SampledSpectrum strategyL = BDPT.ConnectBDPT(this, ref lambda, lightVertices, cameraVertices, s, t,
                                                                 lightSampler, camera, sampler, ref pRasterConnection,
                                                                 ref misWeight, null, -crdRay.d, null);
                    cameraLayers.Add(strategyL);
                    cameraSum += strategyL;
                }
            }
            if (gathered != null && (bool)gathered.L)
            {
                cameraLayers.Add(gathered.L);
                cameraSum += gathered.L;
            }
            // The emission that the camera subpath gathered in media: each end is a path of its own
            if (emissionEnds != null)
            {
                foreach (MediumEmissionEnd end in emissionEnds)
                {
                    int depth = end.index - 1;
                    if (end.index > nCamera || depth < 0 || depth > maxDepth)
                        continue;
                    SampledSpectrum endL = BDPT.ConnectEmissionEnd(this, ref lambda, cameraVertices, end, lightSampler, camera,
                                                                   sampler, null, -crdRay.d, null);
                    cameraLayers.Add(endL);
                    cameraSum += endL;
                }
            }
            if ((bool)cameraSum)
            {
                state.positions.Add(pRaster);
                state.values.Add(cameraSum);
                state.layers.Add(cameraLayers.OnlyLayer);
                state.splits.Add(cameraLayers.Split(cameraSum));
            }

            // The strategies with a camera subpath of one vertex: each lands where its light vertex sees the camera, inside the
            // pixel bounds, while the camera rays of the chains start in the sample bounds (larger by the radius of the filter),
            // so these are scaled by the ratio of the areas, as in mlt
            Film film = camera.GetFilm();
            Float areaRatio = (Float)film.PixelBounds().Area() / (Float)film.SampleBounds().Area();
            for (int s = 1; s <= nLight; ++s)
            {
                // (a light subpath of one vertex connects to the camera only when the vertex is the emission of a medium)
                if (s == 1 && !BDPT.IsVolumeEmission(lightVertices[0]))
                    continue;
                if (s - 1 > maxDepth)
                    break;
                pstd.optional<Point2f> pRasterNew = default;
                Float misWeight = 0;
                SampledSpectrum cameraConnection = BDPT.ConnectBDPT(this, ref lambda, lightVertices, cameraVertices, s, 1,
                                                                    lightSampler, camera, sampler, ref pRasterNew,
                                                                    ref misWeight, null, -crdRay.d, null);
                if ((bool)cameraConnection && pRasterNew)
                {
                    state.positions.Add(pRasterNew.value());
                    state.values.Add(cameraConnection * areaRatio);
                    state.layers.Add(LightLayers.SampledLayer());
                    state.splits.Add(LightLayers.SampledSplit());
                }
            }

            double sum = 0;
            for (int i = 0; i < state.values.Count; ++i)
                sum += state.values[i].y(lambda);
            state.importance = (Float)sum;
            return state;
        }

        // The film gets L * (weight / importance) of every contribution of a state
        void Splat(Film film, StateContribution state, Float weight)
        {
            Float quotient = weight / state.importance;
            for (int i = 0; i < state.values.Count; ++i)
            {
                SampledSpectrum value = Float.IsFinite(quotient) ? state.values[i] * quotient
                                                                  : state.values[i] / state.importance * weight;
                if (state.splits[i] == null)
                {
                    film.AddSplat(state.positions[i], value, state.lambda, state.layers[i]);
                }
                else
                {
                    for (int k = 0; k < state.splits[i].layers.Length; ++k)
                        film.AddSplat(state.positions[i], value * state.splits[i].shares[k], state.lambda, state.splits[i].layers[k]);
                }
            }
        }

        public override void Render()
        {
            Timer timer = new Timer();
            Film film = camera.GetFilm();
            ThreadLocal<ScratchBuffer> threadScratchBuffers = new ThreadLocal<ScratchBuffer>(() => new ScratchBuffer());

            // Generate bootstrap samples in parallel: the importance of the state of each, whose mean is the integral b
            Float[] bootstrapImportance = new Float[nBootstrap];
            ProgressReporter progress = new ProgressReporter(nBootstrap, "Generating bootstrap paths", Options.quiet);
            ParallelFor(0, nBootstrap, (long start, long end) =>
            {
                ScratchBuffer buf = threadScratchBuffers.Get();
                for (long i = start; i < end; ++i)
                {
                    MLTSampler sampler = new MLTSampler(mutationsPerPixel, (int)i, sigma, largeStepProbability,
                                                        MLTPathEvaluator.nSampleStreams);
                    bootstrapImportance[i] = Evaluate(buf, sampler).importance;
                    buf.Reset();
                }
                progress.Update(end - start);
            });
            progress.Done();

            double bootstrapSum = 0;
            for (int i = 0; i < nBootstrap; ++i)
                bootstrapSum += bootstrapImportance[i];
            if (bootstrapSum == 0.0)
                ErrorExit("No light carrying paths found during bootstrap sampling! " +
                          "Are you trying to render a black image?");
            AliasTable bootstrapTable = new AliasTable(new pstd.span<Float>(bootstrapImportance));
            Float b = (Float)(bootstrapSum / nBootstrap);

            AovCapture.GeometryPass(this, camera, 8);
            int passes = RenderPasses(film, bootstrapTable, b, threadScratchBuffers);

            ImageMetadata metadata = new ImageMetadata();
            metadata.renderTimeSeconds = (float)timer.ElapsedSeconds();
            camera.InitMetadata(metadata);
            metadata.samplesPerPixel = passes;
            if (passes > 0)
                film.WriteImage(metadata, (Float)1 / passes);
        }

        // The Markov chains, in passes of one mutation a pixel shared among them (as "mlt" does, see MLTIntegrator.RenderPasses)
        int RenderPasses(Film film, AliasTable bootstrapTable, Float b, ThreadLocal<ScratchBuffer> threadScratchBuffers)
        {
            MLTSampler[] samplers = new MLTSampler[nChains];
            RNG[] rngs = new RNG[nChains];
            StateContribution[] currents = new StateContribution[nChains];
            int64_t passMutations = (int64_t)film.SampleBounds().Area();
            int64_t pixelArea = (int64_t)film.PixelBounds().Area();

            RenderSession session = RenderSession.Begin(film, mutationsPerPixel);
            ProgressReporter progressRender = new ProgressReporter(Options.haltSpp > 0 ? Options.haltSpp : mutationsPerPixel, "Rendering",
                                                                   Options.quiet || (Options.haltSpp == 0 && Options.haltTime > 0));
            int pass = 0;
            while (session.NextPass(pass))
            {
                bool first = pass == 0;
                int64_t passCopy = pass;
                ParallelFor(0, nChains, (int i) =>
                {
                    ScratchBuffer scratchBuffer = threadScratchBuffers.Get();
                    int64_t soFar = passCopy * passMutations, withThis = soFar + passMutations;
                    int64_t nChainMutations = ((i + 1) * withThis / nChains - i * withThis / nChains) -
                                              ((i + 1) * soFar / nChains - i * soFar / nChains);
                    if (passMutations < nChains)
                        nChainMutations = (withThis + i) / nChains - (soFar + i) / nChains;

                    if (first)
                    {
                        // Select initial state from the set of bootstrap samples
                        rngs[i] = new RNG((uint64_t)i);
                        int bootstrapIndex = bootstrapTable.Sample(rngs[i].Uniform<double>());
                        samplers[i] = new MLTSampler(mutationsPerPixel, bootstrapIndex, sigma, largeStepProbability,
                                                     MLTPathEvaluator.nSampleStreams);
                        currents[i] = Evaluate(scratchBuffer, samplers[i]);
                    }
                    MLTSampler sampler = samplers[i];
                    StateContribution current = currents[i];
                    ref RNG rng = ref rngs[i];

                    for (int64_t j = 0; j < nChainMutations; ++j)
                    {
                        sampler.StartIteration();
                        StateContribution proposed = Evaluate(scratchBuffer, sampler);
                        Float accept = std.min<Float>(1, proposed.importance / current.importance);

                        // Splat both current and proposed states to _film_ (f / I, times b)
                        if (accept > 0)
                            Splat(film, proposed, accept * b);
                        Splat(film, current, (1 - accept) * b);

                        if (rng.Uniform<Float>() < accept)
                        {
                            current = proposed;
                            sampler.Accept();
                            ++acceptedMutations;
                        }
                        else
                            sampler.Reject();

                        ++totalMutations;
                        scratchBuffer.Reset();
                    }
                    currents[i] = current;
                    film.CountSamples(std.min((i + 1) * pixelArea / nChains, pixelArea) - i * pixelArea / nChains);
                });
                ++pass;
                session.PassDone(pass);
                progressRender.Update(1);
            }
            progressRender.Done();
            session.End();
            return pass;
        }

        public static MLT2Integrator Create(ParameterDictionary parameters, Camera camera, Primitive aggregate,
                                            List<Light> lights, FileLoc loc)
        {
            if (!(camera is PerspectiveCamera))
                ErrorExit("Only the \"perspective\" camera is currently supported with the \"mlt2\" integrator.");
            if (parameters.GetOneBool("polarised", false))
                ErrorExit(loc, "\"mlt2\" does not do polarised bdpt; use \"mlt\".");
            int maxDepth = parameters.GetOneInt("maxdepth", 5);
            int nBootstrap = parameters.GetOneInt("bootstrapsamples", 100000);
            int nChains = parameters.GetOneInt("chains", 1000);
            int mutationsPerPixel = parameters.GetOneInt("mutationsperpixel", 100);
            if (Options.pixelSamples)
                mutationsPerPixel = Options.pixelSamples.value();
            Float largeStepProbability = parameters.GetOneFloat("largestepprobability", 0.3f);
            Float sigma = parameters.GetOneFloat("sigma", .01f);
            if (Options.quickRender)
            {
                mutationsPerPixel = std.max(1, mutationsPerPixel / 16);
                nBootstrap = std.max(1, nBootstrap / 16);
            }
            bool regularize = parameters.GetOneBool("regularize", false);
            bool gatherMediumEmission = parameters.GetOneBool("gathermediumemission", true);
            ProductionPathIntegrator volumes = ProductionPathIntegrator.Create(parameters, camera, null, aggregate, lights, loc);
            return new MLT2Integrator(camera, aggregate, lights, maxDepth, nBootstrap, nChains, mutationsPerPixel, sigma,
                                      largeStepProbability, regularize, gatherMediumEmission, volumes);
        }

        public override string ToString()
        {
            return StringPrintf("[ MLT2Integrator maxDepth: %d nBootstrap: %d nChains: %d mutationsPerPixel: %d sigma: %f largeStepProbability: %f ]",
                                maxDepth, nBootstrap, nChains, mutationsPerPixel, sigma, largeStepProbability);
        }

        // MLT2Integrator Private Members
        Camera camera;
        LightSampler lightSampler;
        int maxDepth;
        int nBootstrap;
        int nChains;
        int mutationsPerPixel;
        Float sigma, largeStepProbability;
        bool regularize;
    }
}
