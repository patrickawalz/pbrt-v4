// (not in pbrt-v4) EMLT: a copy of the MLTIntegrator for media whose majorants are learned (the unbiased progressive null-tracking of texturemedium.cs).
//
// The render is a sequence of epochs. Every epoch has fixed majorants, its own bootstrap (with random numbers that no epoch before has used, so that the
// states it starts from do not depend on the majorants that the earlier epochs found), its own normalisation b and its own Markov chains; the image is the
// average of the epochs by their mutations. Every epoch is unbiased given its majorants, which are functions of the epochs before it only, so the image is
// unbiased. At the end of an epoch the densities that its lookups found take effect (TextureMedium.EndProgressivePass).
// The null coefficient of such a medium is signed, so a path can have a negative contribution: the chains follow |c| (the absolute luminance) and the
// splat has the sign of the contribution in it (f / |c|), as signed Metropolis light transport does.

using System;
using System.Collections.Generic;
using System.IO;
using PLight = pbrt.PolarisedLightSystem.Light;
using PAttenuation = pbrt.PolarisedLightSystem.Attenuation;

namespace pbrt
{
    // EMLTIntegrator Definition
    public sealed unsafe class EMLTIntegrator : Integrator
    {
        // STAT_PERCENT("Integrator/Acceptance rate", acceptedMutations, totalMutations);
        [ThreadStatic] static long acceptedMutations, totalMutations;
        static StatRegisterer STATS_REG = new StatRegisterer((StatsAccumulator accum) =>
        {
            accum.ReportPercentage("Integrator/Acceptance rate", acceptedMutations, totalMutations);
            acceptedMutations = totalMutations = 0;
        });

        // EMLTIntegrator Public Methods
        public EMLTIntegrator(Camera camera, Primitive aggregate, List<Light> lights, int maxDepth,
                             int nBootstrap, int nChains, int mutationsPerPixel, Float sigma,
                             Float largeStepProbability, bool regularize, RayIntegrator volpath = null,
                             PolarisedPathIntegrator.Sensor sensor = null,
                             bool noiseImportance = false, int stages = 4, Float noiseExponent = 1, Float noiseEpsilon = 0.05f,
                             int noiseBlurRadius = 3, Float importanceRange = 16, bool writeImportance = false,
                             int noiseGroups = 8, bool noiseRobust = true, Float stageGrowth = 2,
                             MLTStageKind[] schedule = null, Float tailExponent = 0.75f, Float tailStepProbability = 0.5f,
                             Float mixturePilot = 0.2f, Float mixtureNoise = 0.5f, Float mixtureTail = 0.3f,
                             string algorithm = "mlt", int chainLength = 16, Float mutationsPerBase = 32, bool perDepthEnergy = true,
                             Float depthExponent = 1, int population = 2000, int mutationsPerIteration = 16,
                             Float restoreRate = 1, Float mltRatio = 1, Float outlierFloor = 1, bool outlierNoise = false,
                             MLTNoiseVariant noiseVariant = MLTNoiseVariant.Mask, Float fireflyShare = 0.5f, Float noiseSigma = 1,
                             MLTChainStarts chainStarts = MLTChainStarts.Hilbert, bool progressiveNoise = false, int progressiveFirstEpoch = 16,
                             string importanceMask = "", Float importanceMaskBlend = 0.5f,
                             Float fireflyBoost = 0, int fireflyGrow = 2, ProductionPathIntegrator volumes = null)
            : base(aggregate, lights)
        {
            // (not in pbrt-v4) The states are walks and strategies on the production volumes (productionvolume.cs)
            this.volumes = volumes;
            this.noiseImportance = noiseImportance; this.stages = stages; this.noiseExponent = noiseExponent;
            this.noiseEpsilon = noiseEpsilon; this.noiseBlurRadius = noiseBlurRadius; this.importanceRange = importanceRange;
            this.writeImportance = writeImportance;
            this.noiseVariant = noiseVariant; this.fireflyShare = fireflyShare; this.noiseSigma = noiseSigma;
            this.noiseGroups = Math.Max(2, noiseGroups); this.noiseRobust = noiseRobust; this.stageGrowth = stageGrowth;
            this.algorithm = algorithm; this.chainLength = Math.Max(1, chainLength); this.mutationsPerBase = Math.Max(1, mutationsPerBase);
            this.perDepthEnergy = perDepthEnergy; this.depthExponent = depthExponent;
            this.outlierFloor = outlierFloor; this.outlierNoise = outlierNoise;
            this.restoreRate = Math.Max(1e-3f, restoreRate); this.mltRatio = Math.Max(0, mltRatio);
            this.population = Math.Max(1, population); this.mutationsPerIteration = Math.Max(1, mutationsPerIteration);
            this.mixturePilot = mixturePilot; this.mixtureNoise = mixtureNoise; this.mixtureTail = mixtureTail;
            this.schedule = schedule; this.tailExponent = tailExponent; this.tailStepProbability = tailStepProbability;
            this.lightSampler = new PowerLightSampler(this.lights.ToArray(), new Allocator());
            this.camera = camera;
            this.maxDepth = maxDepth;
            this.nBootstrap = nBootstrap;
            this.chainStarts = chainStarts;
            this.progressiveNoise = progressiveNoise;
            this.importanceMaskFilename = importanceMask; this.importanceMaskBlend = importanceMaskBlend;
            this.fireflyBoost = fireflyBoost; this.fireflyGrow = fireflyGrow;
            this.progressiveFirstEpoch = Math.Max(1, progressiveFirstEpoch);
            this.nChains = nChains;
            this.mutationsPerPixel = mutationsPerPixel;
            this.sigma = sigma;
            this.largeStepProbability = largeStepProbability;
            this.regularize = regularize;
            // (not in pbrt-v4) What a state of the chains is: a strategy of bdpt or a walk of volpath
            if (volpath != null)
                this.evaluator = new VolPathPathEvaluator(volpath, camera);
            else
                this.evaluator = new BDPTPathEvaluator(this, camera, lightSampler, maxDepth, regularize, sensor);
        }

        // (not in pbrt-v4) The mutations per pixel of a stage: the stages are in the ratio stageGrowth^stage, and the last one takes
        // what the rounding leaves, so that they add up to mutationsPerPixel
        int StageMutations(int stage, int stageCount)
        {
            double total = 0;
            for (int i = 0; i < stageCount; ++i)
                total += Math.Pow(stageGrowth, i);
            int before = 0;
            for (int i = 0; i < stage; ++i)
                before += Math.Max(1, (int)Math.Round(mutationsPerPixel * Math.Pow(stageGrowth, i) / total));
            if (stage == stageCount - 1)
                return mutationsPerPixel - before;
            return Math.Max(1, (int)Math.Round(mutationsPerPixel * Math.Pow(stageGrowth, stage) / total));
        }

        // (not in pbrt-v4) L weight / importance, what a state adds to the film. pbrt-v4 writes L * (weight / importance); for a
        // state so dark that its importance is a denormal number the quotient overflows, and infinity times the components of
        // L that are zero is not a number. L / importance is of the order of one whatever the state, so then that goes first.
        static SampledSpectrum SplatValue(SampledSpectrum L, Float weight, Float importance)
        {
            if (!(importance > 0) || weight == 0)
            {
                // (a state of no importance has no weight in the splat: its light is zero)
                return new SampledSpectrum(0.0f);
            }
            Float quotient = weight / importance;
            if (Float.IsFinite(quotient))
            {
                return L * quotient;
            }
            return L / importance * weight;
        }

        // EMLTIntegrator Method Definitions
        SampledSpectrum L(ScratchBuffer scratchBuffer, MLTSampler sampler, int depth, out Point2f pRaster,
                          out SampledWavelengths lambda, out AovSample aov)
        {
            pRaster = default;
            lambda = default;
            aov = null;
            if (lights.Count == 0 && !Medium.AnyEmission())
                return new SampledSpectrum(0.0f);
            // (not in pbrt-v4) "samplertracking": the volumes of the path take their numbers from the sampler (cpu/trackingstream.cs)
            TrackingStream.Begin(sampler);
            // (the realization of the Gaussian process surfaces is a function of the numbers of the sampler too: gpisshape.cs)
            GpisRealizations.Begin(sampler);
            try
            {
                return evaluator.Evaluate(scratchBuffer, sampler, depth, out pRaster, out lambda, out aov);
            }
            finally
            {
                GpisRealizations.End();
                TrackingStream.End();
            }
        }

        // (not in pbrt-v4) Splats the light path and Stokes AOVs of a state of a chain with the factor that its radiance has
        // in the splat of the beauty
        void SplatAov(AovSample aov, Point2f pFilm, double factor, SampledWavelengths lambda)
        {
            if (aov == null || !double.IsFinite(factor))
            {
                return;
            }
            camera.GetFilm().GetAovBuffer().CountSplat(pFilm);
            camera.GetFilm().GetAovBuffer().AddSplat(pFilm, aov, camera.GetFilm(), lambda, (Float)factor);
        }

        // (not in pbrt-v4) The factor SplatValue gives the radiance of a state
        static double SplatFactor(Float weight, Float importance)
        {
            return (double)weight / (double)importance;
        }

        // (not in pbrt-v4) The geometry AOVs of a film that only has splats (see AovCapture.GeometryPass)
        void RecordGeometryAovs()
        {
            AovCapture.GeometryPass(this, camera, geometryAovSamples);
        }

        const int geometryAovSamples = 8;

        // the absolute luminance: the contribution of a path can be negative (a signed null coefficient), the chains follow its size and the splat carries its sign
        static Float c(SampledSpectrum L, SampledWavelengths lambda) { return MathF.Abs(L.y(lambda)); }
        static Point2i PI2(Point2f p) { return new Point2i((int)p.x, (int)p.y); }

        public override void Render()
        {
            // Handle statistics and debugstart for EMLTIntegrator
            if (Options.recordPixelStatistics)
                StatsEnablePixelStats(camera.GetFilm().PixelBounds(),
                                      RemoveExtension(camera.GetFilm().GetFilename()));

            if (Options.debugStart.Length != 0)
            {
                string[] cc = Options.debugStart.Split(',');
                if (cc.Length == 0)
                    ErrorExit(StringPrintf("Didn't find comma-separated values after --debugstart: %s",
                                           Options.debugStart));

                int depthDbg;
                if (!int.TryParse(cc[0], out depthDbg))
                    ErrorExit(StringPrintf("Unable to decode first --debugstart value: %s", cc[0]));

                string[] rest = new string[cc.Length - 1];
                Array.Copy(cc, 1, rest, 0, rest.Length);
                DebugMLTSampler dsampler = DebugMLTSampler.Create(new pstd.span<string>(rest), TrackingStream.SampleStreams);

                Point2f pRasterDbg;
                SampledWavelengths lambdaDbg;
                ScratchBuffer sb = new ScratchBuffer(65536);
                L(sb, dsampler, depthDbg, out pRasterDbg, out lambdaDbg, out AovSample _);
                return;
            }

            // Generate bootstrap samples; their luminances and positions are kept, since the importance of a stage only weights them
            Timer timer = new Timer();
            int nBootstrapSamples = nBootstrap * nDepths;
            Float[] bootstrapLuminance = new Float[nBootstrapSamples];
            Point2f[] bootstrapRaster = new Point2f[nBootstrapSamples];
            // Allocate scratch buffers for MLT samples
            ThreadLocal<ScratchBuffer> threadScratchBuffers = new ThreadLocal<ScratchBuffer>(() => new ScratchBuffer());

            // Generate bootstrap samples in parallel (the random numbers of the samples of an epoch are those of its own range of indices)
            Action<int> generateBootstrap = (int indexBase) =>
            {
                ProgressReporter progress = new ProgressReporter(nBootstrap, "Generating bootstrap paths", Options.quiet);
                ParallelFor(0, nBootstrap, (long start, long end) =>
                {
                    ScratchBuffer buf = threadScratchBuffers.Get();
                    for (long i = start; i < end; ++i)
                    {
                        // Generate _i_th bootstrap sample
                        for (int depth = 0; depth < nDepths; ++depth)
                        {
                            int rngIndex = (int)(i * nDepths + depth);
                            MLTSampler sampler = new MLTSampler(mutationsPerPixel, indexBase + rngIndex, sigma,
                                                                largeStepProbability, TrackingStream.SampleStreams);
                            // Evaluate path radiance using _sampler_ and update the bootstrap arrays
                            Point2f pRaster;
                            SampledWavelengths lambda;
                            SampledSpectrum L_i = L(buf, sampler, depth, out pRaster, out lambda, out AovSample _);
                            bootstrapLuminance[rngIndex] = c(L_i, lambda);
                            bootstrapRaster[rngIndex] = pRaster;

                            buf.Reset();
                        }
                    }
                    progress.Update(end - start);
                });
                progress.Done();
            };
            generateBootstrap(0);

            // (not in pbrt-v4) The bootstrap samples in the order of a Hilbert curve of their film positions
            int[] hilbertOrder = null;
            Action sortHilbert = () =>
            {
                if (chainStarts != MLTChainStarts.Hilbert)
                {
                    return;
                }
                Bounds2f filmBounds = camera.GetFilm().SampleBounds();
                uint64_t[] hilbertKeys = new uint64_t[nBootstrapSamples];
                hilbertOrder = new int[nBootstrapSamples];
                for (int i = 0; i < nBootstrapSamples; ++i)
                {
                    Float fx = (bootstrapRaster[i].x - filmBounds.pMin.x) / (filmBounds.pMax.x - filmBounds.pMin.x);
                    Float fy = (bootstrapRaster[i].y - filmBounds.pMin.y) / (filmBounds.pMax.y - filmBounds.pMin.y);
                    hilbertKeys[i] = HilbertKey(fx, fy);
                    hilbertOrder[i] = i;
                }
                Array.Sort(hilbertKeys, hilbertOrder);
            };
            sortHilbert();

            // Set up connection to display server, if enabled
            if (Options.displayServer.Length != 0)
                ErrorExit("--display-server is not supported by Magi.");

            if (algorithm != "mlt")
            {
                RenderSelectiveRedistribution(camera.GetFilm(), bootstrapLuminance, bootstrapRaster, threadScratchBuffers, timer);
                return;
            }

            // (not in pbrt-v4) The chains follow the importance I(x) = c(x) w(pixel of x); w is one in the first stage (the luminance), and
            // with the noise importance the following stages use the noise of the stage before (see mltimportance.cs). Every stage
            // adds its samples with the integral b of its importance in them, so the image is the average of the stages, by their mutations.
            Film film = camera.GetFilm();
            MLTImportanceMap importance = new MLTImportanceMap(film.PixelBounds(), importanceRange);
            importance.SetFireflyBoost(fireflyBoost, fireflyGrow);
            if (importanceMaskFilename != "")
            {
                // (not in pbrt-v4) The image that the user painted: black where no extra samples are wanted, white where most are
                importance.SetUserMask(ReadImportanceMask(film.PixelBounds()), importanceMaskBlend);
            }
            PublishImportanceLayers(importance);
            Point2i boundsMin = film.PixelBounds().pMin;
            int passes = mutationsPerPixel;
            bool geometryRecorded = false;
            // (EMLT) One stage for every epoch, of equal size
            int stageCount = Math.Max(1, Math.Min(epochs, mutationsPerPixel));
            {
                // (EMLT) The render is a series of epochs, each of epochPasses passes (one mutation a pixel each) with a bootstrap and chains
                // of its own: the chains of an epoch follow a function of the sample vector that no majorant of a later epoch changes. The
                // majorants that the lookups of an epoch found take effect when the epoch is over (TextureMedium.EndProgressivePass), and
                // the image is the mean of the passes of all epochs, as in the passes of mlt, so it is shown while the render goes.
                importance.Select(MLTStageKind.Pilot);
                RecordGeometryAovs();
                geometryRecorded = true;
                RenderSession session = RenderSession.Begin(film, mutationsPerPixel);
                if (noiseImportance)
                {
                    session.DeclareNoiseAware(luminanceScale);
                }
                ProgressReporter progressRender = new ProgressReporter(Options.haltSpp > 0 ? Options.haltSpp : mutationsPerPixel, "Rendering",
                                                                       Options.quiet || (Options.haltSpp == 0 && Options.haltTime > 0));
                passes = 0;
                int epoch = 0;
                while (session.NextPass(passes))
                {
                    if (epoch > 0)
                    {
                        generateBootstrap(epoch * nBootstrapSamples);
                        sortHilbert();
                    }
                    if (noiseImportance && epoch > 0)
                    {
                        // (not in pbrt-v4) What the viewer has set while the epoch before was rendered, taken between the epochs: the mask that was
                        // painted, the firefly settings, the shares of the mixture and what the chains follow
                        if (session.UserMask != null && session.UserMask(out Float[] paintedBetween, out Float paintedBlendBetween))
                        {
                            importance.ReplaceUserMask(paintedBetween, paintedBlendBetween);
                        }
                        if (session.NoiseSettings != null && session.NoiseSettings(out float setBoost, out int setGrow, out float setPilot, out float setNoise, out float setTail))
                        {
                            importance.SetFireflyBoost(setBoost, setGrow);
                            if (setPilot + setNoise + setTail > 0)
                            {
                                mixturePilot = setPilot;
                                mixtureNoise = setNoise;
                                mixtureTail = setTail;
                            }
                            luminanceScale = session.ResolveLuminanceScale(luminanceScale);
                        }
                    }
                    // (not in pbrt-v4) With the noise importance the first epoch is the pilot and the epochs after it follow the schedule: a noise epoch
                    // c w(robust variance), a tail epoch c^beta w(plain variance) with more large steps, a mixture of the three with one target for the epoch
                    MLTStageKind epochKind = !noiseImportance || epoch == 0 ? MLTStageKind.Pilot :
                                             (schedule != null ? schedule[Math.Min(epoch, schedule.Length - 1)] : MLTStageKind.Noise);
                    importance.Select(epochKind);
                    bool epochMixture = epochKind == MLTStageKind.Mixture;
                    Float epochBeta = epochKind == MLTStageKind.Tail ? tailExponent : importanceExponent;
                    Float epochLargeStepProbability = epochKind == MLTStageKind.Tail ? tailStepProbability : largeStepProbability;
                    Float alphaPilot = 0, alphaNoise = 0, alphaTail = 0, integralPilot = 1, integralNoise = 1, integralTail = 1;
                    if (epochMixture)
                    {
                        Float alphaSum = mixturePilot + mixtureNoise + mixtureTail;
                        alphaPilot = mixturePilot / alphaSum;
                        alphaNoise = mixtureNoise / alphaSum;
                        alphaTail = mixtureTail / alphaSum;
                        double sumPilot = 0, sumNoise = 0, sumTail = 0;
                        for (int i = 0; i < nBootstrapSamples; ++i)
                        {
                            importance.PixelWeights(bootstrapRaster[i], out Float bootNoiseWeight, out Float bootTailWeight);
                            sumPilot += Target(bootstrapLuminance[i], 1) * importance.UserWeight(bootstrapRaster[i]);
                            sumNoise += Target(bootstrapLuminance[i], 1) * bootNoiseWeight;
                            sumTail += Target(bootstrapLuminance[i], tailExponent) * bootTailWeight;
                        }
                        integralPilot = (Float)(sumPilot / nBootstrapSamples);
                        integralNoise = (Float)(sumNoise / nBootstrapSamples);
                        integralTail = (Float)(sumTail / nBootstrapSamples);
                        epochLargeStepProbability = (1 - alphaTail) * largeStepProbability + alphaTail * tailStepProbability;
                    }
                    Func<Float, Point2f, Float> epochBase = (Float cValue, Point2f p) =>
                    {
                        if (epochMixture)
                        {
                            importance.PixelWeights(p, out Float noiseWeight, out Float tailWeight);
                            return alphaPilot * Target(cValue, 1) * importance.UserWeight(p) / integralPilot + alphaNoise * Target(cValue, 1) * noiseWeight / integralNoise +
                                   alphaTail * Target(cValue, tailExponent) * tailWeight / integralTail;
                        }
                        return Target(cValue, epochBeta) * importance.Weight(p);
                    };
                    MLTNoiseEstimate epochNoise = noiseImportance ? new MLTNoiseEstimate(importance, noiseGroups) : null;
                    Float[] epochWeights = new Float[nBootstrapSamples];
                    double epochSum = 0;
                    for (int i = 0; i < nBootstrapSamples; ++i)
                    {
                        epochWeights[i] = epochBase(bootstrapLuminance[i], bootstrapRaster[i]);
                        epochSum += epochWeights[i];
                    }
                    if (epochSum == 0.0)
                    {
                        ErrorExit("No light carrying paths found during bootstrap sampling! Are you trying to render a black image?");
                    }
                    // (EMLT) A share of the mean importance is added to the importance of every state, so that no state is left out: the chains
                    // visit the pixels that they would pass by. The target is positive wherever the contribution is not zero, as it must be, and its
                    // integral b is that of the bootstrap with the share in it, so the image is unbiased for any share.
                    Float epochFloor = importanceFloor > 0 ? (Float)(importanceFloor * epochSum / nBootstrapSamples) : 0;
                    if (epochFloor > 0)
                    {
                        epochSum = 0;
                        for (int i = 0; i < nBootstrapSamples; ++i)
                        {
                            epochWeights[i] += epochFloor;
                            epochSum += epochWeights[i];
                        }
                    }
                    AliasTable epochTable = new AliasTable(new pstd.span<Float>(epochWeights));
                    double[] epochCdf = null;
                    if (hilbertOrder != null)
                    {
                        epochCdf = new double[epochWeights.Length];
                        double running = 0;
                        for (int i = 0; i < epochWeights.Length; ++i)
                        {
                            running += epochWeights[hilbertOrder[i]];
                            epochCdf[i] = running;
                        }
                    }
                    // (every epoch is epochGrowth times as long as the one before, so the bootstraps are rare, the image that is shown
                    // changes less and less from one epoch to the next, and the majorants are learned early, from the short epochs)
                    int thisEpochPasses = (int)Math.Min((double)int.MaxValue / 2, epochPasses * Math.Pow(epochGrowth, Math.Min(epoch, 30)));
                    Float epochB = (Float)nDepths / epochWeights.Length * (Float)epochSum;
                    Func<Float, Point2f, Float> epochImportance = (Float cValue, Point2f p) => epochBase(cValue, p) + epochFloor;
                    int epochFirstPass = passes;
                    passes = RenderPasses(film, epochTable, epochCdf, hilbertOrder, epochB, epochImportance, epochLargeStepProbability, threadScratchBuffers,
                                          session, progressRender, epoch, passes, thisEpochPasses, epochNoise);
                    if (epochNoise != null && passes > epochFirstPass)
                    {
                        // The epoch is over: the map of the next one from its noise
                        importance.UpdateFromStage(epochNoise, passes - epochFirstPass, noiseExponent, noiseEpsilon, noiseBlurRadius, noiseRobust, tailExponent, null,
                                                   noiseVariant, fireflyShare, noiseSigma);
                        PublishImportanceLayers(importance);
                    }
                    // The densities that the lookups of the epoch found take effect for the epochs after it
                    if (TextureMedium.AnyProgressive())
                    {
                        TextureMedium.EndProgressivePass();
                    }
                    ++epoch;
                }
                progressRender.Done();
                session.End();
                stageCount = 0;
            }
            if (noiseImportance && progressiveNoise)
            {
                // (not in pbrt-v4) The noise importance in passes, for progressive rendering: no stage loop
                // (the geometry AOVs do not depend on the chains: recorded before the passes)
                RecordGeometryAovs();
                geometryRecorded = true;
                passes = RenderNoisePasses(film, importance, hilbertOrder, bootstrapLuminance, bootstrapRaster, threadScratchBuffers);
                stageCount = 0;
            }
            for (int stage = 0; stage < stageCount; ++stage)
            {
                // The stages grow (the first one is a pilot that sets the first weights): their sizes are in the ratio stageGrowth
                int stageMutationsPerPixel = StageMutations(stage, stageCount);
                if (stageMutationsPerPixel <= 0)
                    continue;
                // What the stage tackles: the pilot follows the luminance, a noise stage c w(robust variance), a tail stage
                // c^beta w(plain variance) with more large steps; the importance of a state is c^beta w
                MLTStageKind kind = !noiseImportance || stage == 0 ? MLTStageKind.Pilot :
                                    (schedule != null ? schedule[stage] : MLTStageKind.Noise);
                importance.Select(kind);
                if (stage > 0)
                {
                    // (EMLT) The epoch has its own bootstrap, with random numbers that no epoch before has used
                    generateBootstrap(stage * nBootstrapSamples);
                    sortHilbert();
                }
                Float beta = kind == MLTStageKind.Tail ? tailExponent : 1;
                Float stageLargeStepProbability = kind == MLTStageKind.Tail ? tailStepProbability : largeStepProbability;
                bool mixture = kind == MLTStageKind.Mixture;
                // The mixture follows I = alphaPilot c / bPilot + alphaNoise c wNoise / bNoise + alphaTail c^beta wTail / bTail, where
                // every b is the integral of its function (from the bootstrap): the chain has one target for the whole stage, so the
                // image is unbiased, and it visits what any of the importance functions favors, with the probabilities alpha.
                Float alphaPilot = 0, alphaNoise = 0, alphaTail = 0, integralPilot = 1, integralNoise = 1, integralTail = 1;
                if (mixture)
                {
                    Float alphaSum = mixturePilot + mixtureNoise + mixtureTail;
                    alphaPilot = mixturePilot / alphaSum;
                    alphaNoise = mixtureNoise / alphaSum;
                    alphaTail = mixtureTail / alphaSum;
                    double sumPilot = 0, sumNoise = 0, sumTail = 0;
                    for (int i = 0; i < nBootstrapSamples; ++i)
                    {
                        importance.PixelWeights(bootstrapRaster[i], out Float bootNoiseWeight, out Float bootTailWeight);
                        sumPilot += Target(bootstrapLuminance[i], 1) * importance.UserWeight(bootstrapRaster[i]);
                        sumNoise += Target(bootstrapLuminance[i], 1) * bootNoiseWeight;
                        sumTail += Target(bootstrapLuminance[i], tailExponent) * bootTailWeight;
                    }
                    integralPilot = (Float)(sumPilot / nBootstrapSamples);
                    integralNoise = (Float)(sumNoise / nBootstrapSamples);
                    integralTail = (Float)(sumTail / nBootstrapSamples);
                    stageLargeStepProbability = (1 - alphaTail) * largeStepProbability + alphaTail * tailStepProbability;
                }
                // The importance of a state with luminance cValue at the raster position p
                Func<Float, Point2f, Float> importanceOf = (Float cValue, Point2f p) =>
                {
                    if (mixture)
                    {
                        importance.PixelWeights(p, out Float noiseWeight, out Float tailWeight);
                        return alphaPilot * Target(cValue, 1) * importance.UserWeight(p) / integralPilot + alphaNoise * Target(cValue, 1) * noiseWeight / integralNoise +
                               alphaTail * Target(cValue, tailExponent) * tailWeight / integralTail;
                    }
                    return Target(cValue, beta) * importance.Weight(p);
                };

                // The weights of the bootstrap samples under the importance of the stage, and the integral b of the importance
                Float[] bootstrapWeights = new Float[nBootstrapSamples];
                double bootstrapSum = 0;
                for (int i = 0; i < nBootstrapSamples; ++i)
                {
                    bootstrapWeights[i] = importanceOf(bootstrapLuminance[i], bootstrapRaster[i]);
                    bootstrapSum += bootstrapWeights[i];
                }
                if (bootstrapSum == 0.0)
                    ErrorExit("No light carrying paths found during bootstrap sampling! " +
                              "Are you trying to render a black image?");
                AliasTable bootstrapTable = new AliasTable(new pstd.span<Float>(bootstrapWeights));
                double[] bootstrapCdf = null;
                if (hilbertOrder != null)
                {
                    bootstrapCdf = new double[bootstrapWeights.Length];
                    double running = 0;
                    for (int i = 0; i < bootstrapWeights.Length; ++i)
                    {
                        running += bootstrapWeights[hilbertOrder[i]];
                        bootstrapCdf[i] = running;
                    }
                }
                Float b = (Float)nDepths / bootstrapWeights.Length * (Float)bootstrapSum;
                MLTNoiseEstimate noise = null;

                // (not in pbrt-v4) A render of one stage is rendered in passes
                if (stageCount == 1)
                {
                    // (the geometry AOVs do not depend on the chains: recorded before the passes, so that an image that is shown while
                    // the render goes already has them)
                    RecordGeometryAovs();
                    geometryRecorded = true;
                    passes = RenderPasses(film, bootstrapTable, bootstrapCdf, hilbertOrder, b, importanceOf, stageLargeStepProbability, threadScratchBuffers,
                                          null, null, 0, 0, 0);
                    break;
                }

                // Follow _nChains_ Markov chains to render image
                int64_t nTotalMutations = (int64_t)film.SampleBounds().Area() * (int64_t)stageMutationsPerPixel;
                ProgressReporter progressRender = new ProgressReporter(nChains, stageCount > 1 ? "Rendering stage " + (stage + 1) + " of " + stageCount : "Rendering", Options.quiet);
                // Run _nChains_ Markov chains in parallel
                ParallelFor(0, nChains, (int i) =>
                {
                    ScratchBuffer scratchBuffer = threadScratchBuffers.Get();
                    // Compute number of mutations to apply in current Markov chain
                    int64_t nChainMutations = std.min((i + 1) * nTotalMutations / nChains, nTotalMutations) -
                                              i * nTotalMutations / nChains;

                    // Select initial state from the set of bootstrap samples
                    RNG rng = new RNG((uint64_t)(i + (int64_t)stage * nChains));
                    double startUniform = rng.Uniform<double>();
                    int bootstrapIndex = bootstrapCdf != null ? hilbertOrder[SampleCumulative(bootstrapCdf, (i + startUniform) / nChains)]
                                                              : bootstrapTable.Sample(startUniform);
                    int depth = bootstrapIndex % nDepths;
                    int half = i % noiseGroups;

                    // Initialize local variables for selected state
                    MLTSampler sampler = new MLTSampler(mutationsPerPixel, stage * nBootstrapSamples + bootstrapIndex, sigma, stageLargeStepProbability,
                                                        TrackingStream.SampleStreams);
                    Point2f pCurrent;
                    SampledWavelengths lambdaCurrent;
                    SampledSpectrum LCurrent = L(scratchBuffer, sampler, depth, out pCurrent, out lambdaCurrent, out AovSample aovCurrent);

                    // Run the Markov chain for _nChainMutations_ steps
                    for (int64_t j = 0; j < nChainMutations; ++j)
                    {
                        StatsReportPixelStart(PI2(pCurrent));
                        sampler.StartIteration();
                        // Generate proposed sample and compute its radiance
                        Point2f pProposed;
                        SampledWavelengths lambdaProposed;
                        SampledSpectrum LProposed = L(scratchBuffer, sampler, depth, out pProposed, out lambdaProposed, out AovSample aovProposed);

                        // Compute acceptance probability for proposed sample from the importance
                        Float cProposed = c(LProposed, lambdaProposed);
                        Float cCurrent = c(LCurrent, lambdaCurrent);
                        Float iProposed = importanceOf(cProposed, pProposed);
                        Float iCurrent = importanceOf(cCurrent, pCurrent);
                        Float accept = std.min<Float>(1, iProposed / iCurrent);

                        // Splat both current and proposed samples to _film_ (f / I, times b)
                        if (accept > 0)
                        {
                            film.AddSplat(pProposed, SplatValue(LProposed, accept * b, iProposed), lambdaProposed);
                            SplatAov(aovProposed, pProposed, SplatFactor(accept * b, iProposed), lambdaProposed);
                            noise?.Add((int)pProposed.x - boundsMin.x, (int)pProposed.y - boundsMin.y, half, accept, accept * b * cProposed / iProposed);
                        }
                        film.AddSplat(pCurrent, SplatValue(LCurrent, (1 - accept) * b, iCurrent), lambdaCurrent);
                        SplatAov(aovCurrent, pCurrent, SplatFactor((1 - accept) * b, iCurrent), lambdaCurrent);
                        noise?.Add((int)pCurrent.x - boundsMin.x, (int)pCurrent.y - boundsMin.y, half, 1 - accept, (1 - accept) * b * cCurrent / iCurrent);

                        // Accept or reject the proposal
                        if (rng.Uniform<Float>() < accept)
                        {
                            StatsReportPixelEnd(PI2(pCurrent));
                            StatsReportPixelStart(PI2(pProposed));
                            pCurrent = pProposed;
                            LCurrent = LProposed;
                            aovCurrent = aovProposed;
                            lambdaCurrent = lambdaProposed;
                            sampler.Accept();
                            ++acceptedMutations;
                        }
                        else
                            sampler.Reject();

                        ++totalMutations;
                        scratchBuffer.Reset();
                        StatsReportPixelEnd(PI2(pCurrent));
                    }

                    progressRender.Update(1);
                });

                progressRender.Done();
                // (EMLT) The densities that the lookups of the epoch found take effect for the epochs after it
                if (TextureMedium.AnyProgressive())
                {
                    TextureMedium.EndProgressivePass();
                }
                if (noise != null)
                    importance.UpdateFromStage(noise, stageMutationsPerPixel, noiseExponent, noiseEpsilon, noiseBlurRadius, noiseRobust, tailExponent, null, noiseVariant, fireflyShare, noiseSigma);
                    PublishImportanceLayers(importance);
                    if (!Options.quiet)
                        Console.WriteLine(StringPrintf("stage %d: the firefly mask flags %d pixels", stage + 1, importance.LastFlaggedPixels));
            }
            if (writeImportance)
            {
                importance.WritePFM(RemoveExtension(film.GetFilename()) + ".importance.pfm", MLTStageKind.Noise);
                importance.WritePFM(RemoveExtension(film.GetFilename()) + ".tail.pfm", MLTStageKind.Tail);
            }

            // Store final image computed with MLT
            ImageMetadata metadata = new ImageMetadata();
            metadata.renderTimeSeconds = (float)timer.ElapsedSeconds();
            camera.InitMetadata(metadata);
            metadata.samplesPerPixel = passes;
            if (passes > 0)
            {
                if (!geometryRecorded)
                {
                    RecordGeometryAovs();
                }
                camera.GetFilm().WriteImage(metadata, (Float)1 / passes);
            }
        }

        // (not in pbrt-v4) A splat of the light of a path, to the light layer of the path, or to its layers by their shares
        static void AddLayeredSplat(Film film, Point2f p, SampledSpectrum L, SampledWavelengths lambda, int layer, LightLayerSplit split)
        {
            if (split == null)
            {
                film.AddSplat(p, L, lambda, layer);
                return;
            }
            for (int i = 0; i < split.layers.Length; ++i)
                film.AddSplat(p, L * split.shares[i], lambda, split.layers[i]);
        }

        // (not in pbrt-v4) The Markov chains of mlt, in passes, for progressive rendering (progressive.cs). A pass is one
        // mutation a pixel, shared among the chains as pbrt-v4 shares the whole render among them; the chains are kept from
        // pass to pass, each with its sampler, its state and its random numbers, so a chain goes through the states it would
        // have gone through in one run. The render goes on for as long as the session says: its sample count, where the render
        // made the session itself, is mutationsPerPixel, and the image is that of pbrt-v4. The splats of a pass have the integral
        // b of the importance in them, and the image is their sum over the passes. A state carries the light layer of its path.
        // Returns the number of passes.
        int RenderPasses(Film film, AliasTable bootstrapTable, double[] bootstrapCdf, int[] hilbertOrder, Float b, Func<Float, Point2f, Float> importanceOf,
                         Float stageLargeStepProbability, ThreadLocal<ScratchBuffer> threadScratchBuffers,
                         RenderSession session, ProgressReporter progressRender, int epoch, int firstPass, int epochPasses, MLTNoiseEstimate noise = null)
        {
            Point2i noiseOrigin = film.PixelBounds().pMin;
            MLTSampler[] samplers = new MLTSampler[nChains];
            RNG[] rngs = new RNG[nChains];
            Point2f[] pCurrents = new Point2f[nChains];
            SampledSpectrum[] LCurrents = new SampledSpectrum[nChains];
            SampledWavelengths[] lambdaCurrents = new SampledWavelengths[nChains];
            int[] depths = new int[nChains];
            int[] layerCurrents = new int[nChains];
            AovSample[] aovCurrents = new AovSample[nChains];
            LightLayerSplit[] splitCurrents = new LightLayerSplit[nChains];
            int64_t passMutations = (int64_t)film.SampleBounds().Area();
            int64_t pixelArea = (int64_t)film.PixelBounds().Area();

            int pass = firstPass;
            while (pass - firstPass < epochPasses && session.NextPass(pass))
            {
                // Run _nChains_ Markov chains in parallel
                bool first = pass == firstPass;
                int64_t passCopy = pass - firstPass;
                ParallelFor(0, nChains, (int i) =>
                {
                    ScratchBuffer scratchBuffer = threadScratchBuffers.Get();
                    // Compute number of mutations to apply in current Markov chain, in this pass: what brings the chain to
                    // its share of the mutations of the passes so far, which after mutationsPerPixel passes is pbrt-v4's
                    int64_t soFar = passCopy * passMutations, withThis = soFar + passMutations;
                    int64_t nChainMutations = ((i + 1) * withThis / nChains - i * withThis / nChains) -
                                              ((i + 1) * soFar / nChains - i * soFar / nChains);
                    if (passMutations < nChains)
                    {
                        // (a pass with fewer mutations than there are chains: the share of pbrt-v4 can then fall by one from a
                        // pass to the next, so the difference above was negative for some chains and too large for the others,
                        // and such an image, of fewer pixels than chains, was up to twice too bright. Here chain i has made
                        // (total + i) / nChains of the mutations so far: these never fall, and add up to the total.)
                        nChainMutations = (withThis + i) / nChains - (soFar + i) / nChains;
                    }

                    if (first)
                    {
                        // Select initial state from the set of bootstrap samples
                        rngs[i] = new RNG((uint64_t)(i + (int64_t)epoch * nChains));
                        double startUniform = rngs[i].Uniform<double>();
                        int bootstrapIndex = bootstrapCdf != null ? hilbertOrder[SampleCumulative(bootstrapCdf, (i + startUniform) / nChains)]
                                                                  : bootstrapTable.Sample(startUniform);
                        depths[i] = bootstrapIndex % nDepths;

                        // Initialize the state of the chain
                        samplers[i] = new MLTSampler(mutationsPerPixel, epoch * nBootstrap * nDepths + bootstrapIndex, sigma, stageLargeStepProbability,
                                                     TrackingStream.SampleStreams);
                        LCurrents[i] = L(scratchBuffer, samplers[i], depths[i], out pCurrents[i], out lambdaCurrents[i], out aovCurrents[i]);
                        layerCurrents[i] = LightLayers.SampledLayer();
                        splitCurrents[i] = LightLayers.SampledSplit();
                    }
                    MLTSampler sampler = samplers[i];
                    int depth = depths[i];
                    Point2f pCurrent = pCurrents[i];
                    SampledSpectrum LCurrent = LCurrents[i];
                    SampledWavelengths lambdaCurrent = lambdaCurrents[i];
                    int layerCurrent = layerCurrents[i];
                    AovSample aovCurrent = aovCurrents[i];
                    LightLayerSplit splitCurrent = splitCurrents[i];
                    ref RNG rng = ref rngs[i];

                    // Run the Markov chain for _nChainMutations_ steps
                    for (int64_t j = 0; j < nChainMutations; ++j)
                    {
                        StatsReportPixelStart(PI2(pCurrent));
                        sampler.StartIteration();
                        // Generate proposed sample and compute its radiance
                        Point2f pProposed;
                        SampledWavelengths lambdaProposed;
                        SampledSpectrum LProposed = L(scratchBuffer, sampler, depth, out pProposed, out lambdaProposed, out AovSample aovProposed);
                        int layerProposed = LightLayers.SampledLayer();
                        LightLayerSplit splitProposed = LightLayers.SampledSplit();

                        // Compute acceptance probability for proposed sample from the importance
                        Float cProposed = c(LProposed, lambdaProposed);
                        Float cCurrent = c(LCurrent, lambdaCurrent);
                        Float iProposed = importanceOf(cProposed, pProposed);
                        Float iCurrent = importanceOf(cCurrent, pCurrent);
                        Float accept = std.min<Float>(1, iProposed / iCurrent);

                        // Splat both current and proposed samples to _film_ (f / I, times b)
                        if (accept > 0)
                        {
                            AddLayeredSplat(film, pProposed, SplatValue(LProposed, accept * b, iProposed), lambdaProposed, layerProposed, splitProposed);
                            SplatAov(aovProposed, pProposed, SplatFactor(accept * b, iProposed), lambdaProposed);
                            noise?.Add((int)pProposed.x - noiseOrigin.x, (int)pProposed.y - noiseOrigin.y, i % noiseGroups, accept, accept * b * cProposed / iProposed);
                        }
                        AddLayeredSplat(film, pCurrent, SplatValue(LCurrent, (1 - accept) * b, iCurrent), lambdaCurrent, layerCurrent, splitCurrent);
                        SplatAov(aovCurrent, pCurrent, SplatFactor((1 - accept) * b, iCurrent), lambdaCurrent);
                        noise?.Add((int)pCurrent.x - noiseOrigin.x, (int)pCurrent.y - noiseOrigin.y, i % noiseGroups, 1 - accept, (1 - accept) * b * cCurrent / iCurrent);

                        // Accept or reject the proposal
                        if (rng.Uniform<Float>() < accept)
                        {
                            StatsReportPixelEnd(PI2(pCurrent));
                            StatsReportPixelStart(PI2(pProposed));
                            pCurrent = pProposed;
                            LCurrent = LProposed;
                            lambdaCurrent = lambdaProposed;
                            layerCurrent = layerProposed;
                            aovCurrent = aovProposed;
                            splitCurrent = splitProposed;
                            sampler.Accept();
                            ++acceptedMutations;
                        }
                        else
                            sampler.Reject();

                        ++totalMutations;
                        scratchBuffer.Reset();
                        StatsReportPixelEnd(PI2(pCurrent));
                    }
                    pCurrents[i] = pCurrent;
                    LCurrents[i] = LCurrent;
                    lambdaCurrents[i] = lambdaCurrent;
                    layerCurrents[i] = layerCurrent;
                    aovCurrents[i] = aovCurrent;
                    splitCurrents[i] = splitCurrent;
                    // (the share of the chain in the samples of the pass, for the images made while the render runs)
                    film.CountSamples(std.min((i + 1) * pixelArea / nChains, pixelArea) - i * pixelArea / nChains);
                });
                ++pass;
                session.PassDone(pass);
                progressRender.Update(1);
            }
            return pass;
        }

        // (not in pbrt-v4) The noise importance of mlt in passes, for progressive rendering (progressive.cs). A pass is one mutation
        // a pixel, as in RenderPasses. The render is a series of epochs of growing length (progressiveFirstEpoch passes, then
        // stageGrowth times as many, and so on); the importance map is fixed within an epoch and is updated from the noise of the
        // epoch when it ends, as at the end of a stage. The first epoch follows the luminance. In the epochs after it every
        // chain has a kind, chosen by the probabilities mixturepilot, mixturenoise and mixturetail (the same share of every kind in
        // every group of chains): a pilot chain follows c, a noise chain c w(noise) and a tail chain c^beta w(tail), each from its own
        // bootstrap table with its own integral b. A chain keeps its state from pass to pass within the epoch and starts again from
        // the bootstrap at the start of the next one, so every chain is in equilibrium of its importance from its first step, and
        // the splats of every chain add up to an unbiased image whatever the mix of kinds, since a map is made from the epochs before
        // the one it is used in and the kind of a chain does not depend on any sample. Returns the number of passes.
        int RenderNoisePasses(Film film, MLTImportanceMap importance, int[] hilbertOrder, Float[] bootstrapLuminance, Point2f[] bootstrapRaster,
                              ThreadLocal<ScratchBuffer> threadScratchBuffers)
        {
            int bootstrapCount = bootstrapLuminance.Length;
            Point2i boundsMin = film.PixelBounds().pMin;
            MLTSampler[] samplers = new MLTSampler[nChains];
            RNG[] rngs = new RNG[nChains];
            Point2f[] pCurrents = new Point2f[nChains];
            SampledSpectrum[] LCurrents = new SampledSpectrum[nChains];
            SampledWavelengths[] lambdaCurrents = new SampledWavelengths[nChains];
            int[] depths = new int[nChains];
            int[] layerCurrents = new int[nChains];
            AovSample[] aovCurrents = new AovSample[nChains];
            LightLayerSplit[] splitCurrents = new LightLayerSplit[nChains];
            MLTStageKind[] chainKinds = new MLTStageKind[nChains];
            int64_t passMutations = (int64_t)film.SampleBounds().Area();
            int64_t pixelArea = (int64_t)film.PixelBounds().Area();

            // The kinds: 0 pilot, 1 noise, 2 tail
            MLTStageKind[] kinds = { MLTStageKind.Pilot, MLTStageKind.Noise, MLTStageKind.Tail };
            Float[] kindShares = new Float[3];
            Float[] kindB = new Float[3];
            AliasTable[] kindTables = new AliasTable[3];
            double[][] kindCdfs = new double[3][];
            Float[] kindStepProbability = { largeStepProbability, largeStepProbability, tailStepProbability };

            RenderSession session = RenderSession.Begin(film, mutationsPerPixel);
            session.DeclareNoiseAware(luminanceScale);
            ProgressReporter progressRender = new ProgressReporter(Options.haltSpp > 0 ? Options.haltSpp : mutationsPerPixel, "Rendering",
                                                                   Options.quiet || (Options.haltSpp == 0 && Options.haltTime > 0));
            int pass = 0;
            int epoch = 0;
            int epochStart = 0;
            int epochPasses = progressiveFirstEpoch;
            int plannedPasses = progressiveFirstEpoch;
            MLTNoiseEstimate noise = null;
            // (not in pbrt-v4) A mask that the viewer painted waits for the end of the epoch (the integral of an epoch is that of its own
            // importance), which comes early when there is one
            Float[] pendingMask = null;
            Float pendingBlend = 0.5f;
            bool pendingFirefly = false;
            Float pendingFireflyBoost = fireflyBoost;
            int pendingFireflyGrow = fireflyGrow;
            Float pendingPilot = mixturePilot, pendingNoise = mixtureNoise, pendingTail = mixtureTail;
            while (session.NextPass(pass))
            {
                bool first = pass == epochStart;
                if (first)
                {
                    // The kinds of this epoch: the first one is the pilot, the others the mixture of the three
                    if (epoch == 0)
                    {
                        kindShares[0] = 1;
                        kindShares[1] = 0;
                        kindShares[2] = 0;
                    }
                    else
                    {
                        Float shareSum = mixturePilot + mixtureNoise + mixtureTail;
                        kindShares[0] = mixturePilot / shareSum;
                        kindShares[1] = mixtureNoise / shareSum;
                        kindShares[2] = mixtureTail / shareSum;
                    }
                    for (int k = 0; k < 3; ++k)
                    {
                        kindTables[k] = null;
                        kindCdfs[k] = null;
                        if (!(kindShares[k] > 0))
                        {
                            continue;
                        }
                        Float[] weights = new Float[bootstrapCount];
                        double weightSum = 0;
                        for (int i = 0; i < bootstrapCount; ++i)
                        {
                            weights[i] = KindImportance(importance, k, bootstrapLuminance[i], bootstrapRaster[i]);
                            weightSum += weights[i];
                        }
                        if (weightSum == 0.0)
                        {
                            ErrorExit("No light carrying paths found during bootstrap sampling! Are you trying to render a black image?");
                        }
                        kindB[k] = (Float)nDepths / bootstrapCount * (Float)weightSum;
                        kindTables[k] = new AliasTable(new pstd.span<Float>(weights));
                        if (hilbertOrder != null)
                        {
                            kindCdfs[k] = new double[bootstrapCount];
                            double running = 0;
                            for (int i = 0; i < bootstrapCount; ++i)
                            {
                                running += weights[hilbertOrder[i]];
                                kindCdfs[k][i] = running;
                            }
                        }
                    }
                    // The same mix of kinds in every group of chains (chain i is in group i % noiseGroups)
                    int chainsPerGroup = (nChains + noiseGroups - 1) / noiseGroups;
                    for (int i = 0; i < nChains; ++i)
                    {
                        Float u = (Float)((i / noiseGroups) + 0.5) / chainsPerGroup;
                        chainKinds[i] = u < kindShares[0] ? kinds[0] : (u < kindShares[0] + kindShares[1] ? kinds[1] : kinds[2]);
                    }
                    noise = new MLTNoiseEstimate(importance, noiseGroups);
                }
                int64_t passCopy = pass;
                int epochCopy = epoch;
                MLTNoiseEstimate noiseCopy = noise;
                ParallelFor(0, nChains, (int i) =>
                {
                    ScratchBuffer scratchBuffer = threadScratchBuffers.Get();
                    int64_t soFar = passCopy * passMutations, withThis = soFar + passMutations;
                    int64_t nChainMutations = ((i + 1) * withThis / nChains - i * withThis / nChains) -
                                              ((i + 1) * soFar / nChains - i * soFar / nChains);
                    if (passMutations < nChains)
                    {
                        nChainMutations = (withThis + i) / nChains - (soFar + i) / nChains;
                    }
                    int kindIndex = chainKinds[i] == MLTStageKind.Pilot ? 0 : (chainKinds[i] == MLTStageKind.Noise ? 1 : 2);
                    Float b = kindB[kindIndex];

                    if (first)
                    {
                        // Select the initial state from the bootstrap samples, in proportion to the importance of the kind of the chain
                        rngs[i] = new RNG((uint64_t)(i + (int64_t)epochCopy * nChains));
                        double startUniform = rngs[i].Uniform<double>();
                        int bootstrapIndex = kindCdfs[kindIndex] != null ? hilbertOrder[SampleCumulative(kindCdfs[kindIndex], (i + startUniform) / nChains)]
                                                                         : kindTables[kindIndex].Sample(startUniform);
                        depths[i] = bootstrapIndex % nDepths;
                        samplers[i] = new MLTSampler(mutationsPerPixel, bootstrapIndex, sigma, kindStepProbability[kindIndex],
                                                     TrackingStream.SampleStreams);
                        LCurrents[i] = L(scratchBuffer, samplers[i], depths[i], out pCurrents[i], out lambdaCurrents[i], out aovCurrents[i]);
                        layerCurrents[i] = LightLayers.SampledLayer();
                        splitCurrents[i] = LightLayers.SampledSplit();
                    }
                    MLTSampler sampler = samplers[i];
                    int depth = depths[i];
                    Point2f pCurrent = pCurrents[i];
                    SampledSpectrum LCurrent = LCurrents[i];
                    SampledWavelengths lambdaCurrent = lambdaCurrents[i];
                    int layerCurrent = layerCurrents[i];
                    AovSample aovCurrent = aovCurrents[i];
                    LightLayerSplit splitCurrent = splitCurrents[i];
                    ref RNG rng = ref rngs[i];
                    int half = i % noiseGroups;

                    for (int64_t j = 0; j < nChainMutations; ++j)
                    {
                        StatsReportPixelStart(PI2(pCurrent));
                        sampler.StartIteration();
                        Point2f pProposed;
                        SampledWavelengths lambdaProposed;
                        SampledSpectrum LProposed = L(scratchBuffer, sampler, depth, out pProposed, out lambdaProposed, out AovSample aovProposed);
                        int layerProposed = LightLayers.SampledLayer();
                        LightLayerSplit splitProposed = LightLayers.SampledSplit();

                        Float cProposed = c(LProposed, lambdaProposed);
                        Float cCurrent = c(LCurrent, lambdaCurrent);
                        Float iProposed = KindImportance(importance, kindIndex, cProposed, pProposed);
                        Float iCurrent = KindImportance(importance, kindIndex, cCurrent, pCurrent);
                        Float accept = std.min<Float>(1, iProposed / iCurrent);

                        if (accept > 0)
                        {
                            AddLayeredSplat(film, pProposed, SplatValue(LProposed, accept * b, iProposed), lambdaProposed, layerProposed, splitProposed);
                            SplatAov(aovProposed, pProposed, SplatFactor(accept * b, iProposed), lambdaProposed);
                            noiseCopy.Add((int)pProposed.x - boundsMin.x, (int)pProposed.y - boundsMin.y, half, accept, accept * b * cProposed / iProposed);
                        }
                        AddLayeredSplat(film, pCurrent, SplatValue(LCurrent, (1 - accept) * b, iCurrent), lambdaCurrent, layerCurrent, splitCurrent);
                        SplatAov(aovCurrent, pCurrent, SplatFactor((1 - accept) * b, iCurrent), lambdaCurrent);
                        noiseCopy.Add((int)pCurrent.x - boundsMin.x, (int)pCurrent.y - boundsMin.y, half, 1 - accept, (1 - accept) * b * cCurrent / iCurrent);

                        if (rng.Uniform<Float>() < accept)
                        {
                            StatsReportPixelEnd(PI2(pCurrent));
                            StatsReportPixelStart(PI2(pProposed));
                            pCurrent = pProposed;
                            LCurrent = LProposed;
                            lambdaCurrent = lambdaProposed;
                            layerCurrent = layerProposed;
                            aovCurrent = aovProposed;
                            splitCurrent = splitProposed;
                            sampler.Accept();
                            ++acceptedMutations;
                        }
                        else
                            sampler.Reject();

                        ++totalMutations;
                        scratchBuffer.Reset();
                        StatsReportPixelEnd(PI2(pCurrent));
                    }
                    pCurrents[i] = pCurrent;
                    LCurrents[i] = LCurrent;
                    lambdaCurrents[i] = lambdaCurrent;
                    layerCurrents[i] = layerCurrent;
                    aovCurrents[i] = aovCurrent;
                    splitCurrents[i] = splitCurrent;
                    film.CountSamples(std.min((i + 1) * pixelArea / nChains, pixelArea) - i * pixelArea / nChains);
                });
                ++pass;
                // (not in pbrt-v4) Progressive null-tracking media take the majorants that the lookups of the pass found
                if (TextureMedium.AnyProgressive())
                {
                    TextureMedium.EndProgressivePass();
                }
                session.PassDone(pass);
                progressRender.Update(1);

                if (session.UserMask != null && session.UserMask(out Float[] painted, out Float paintedBlend))
                {
                    pendingMask = painted;
                    pendingBlend = paintedBlend;
                }
                if (session.NoiseSettings != null && session.NoiseSettings(out float setBoost, out int setGrow, out float setPilot, out float setNoise, out float setTail))
                {
                    pendingFirefly = true;
                    pendingFireflyBoost = setBoost;
                    pendingFireflyGrow = setGrow;
                    pendingPilot = setPilot;
                    pendingNoise = setNoise;
                    pendingTail = setTail;
                }
                bool paintedEnd = (pendingMask != null || pendingFirefly) && pass - epochStart >= 2 && pass - epochStart < epochPasses;
                bool endedEarly = false;
                if (paintedEnd)
                {
                    epochPasses = pass - epochStart;
                    endedEarly = true;
                }
                if (pass - epochStart == epochPasses)
                {
                    // The epoch is over: the map of the next one from its noise
                    importance.UpdateFromStage(noise, epochPasses, noiseExponent, noiseEpsilon, noiseBlurRadius, noiseRobust, tailExponent, null,
                                               noiseVariant, fireflyShare, noiseSigma);
                    if (pendingMask != null)
                    {
                        importance.ReplaceUserMask(pendingMask, pendingBlend);
                        pendingMask = null;
                    }
                    if (pendingFirefly)
                    {
                        importance.SetFireflyBoost(pendingFireflyBoost, pendingFireflyGrow);
                        luminanceScale = session.ResolveLuminanceScale(luminanceScale);
                        if (pendingPilot + pendingNoise + pendingTail > 0)
                        {
                            // (the shares of the mixture that the next epoch draws its chains from)
                            mixturePilot = pendingPilot;
                            mixtureNoise = pendingNoise;
                            mixtureTail = pendingTail;
                        }
                        pendingFirefly = false;
                    }
                    PublishImportanceLayers(importance);
                    if (!Options.quiet)
                    {
                        Console.WriteLine(StringPrintf("epoch %d (%d passes): the firefly mask flags %d pixels", epoch + 1, epochPasses, importance.LastFlaggedPixels));
                    }
                    ++epoch;
                    epochStart = pass;
                    if (!endedEarly)
                    {
                        plannedPasses = Math.Max(1, (int)Math.Round(plannedPasses * stageGrowth));
                    }
                    epochPasses = plannedPasses;
                }
            }
            progressRender.Done();
            session.End();
            return pass;
        }

        // The importance of a state with luminance c at a raster position for a kind of chain: 0 pilot c, 1 noise c w, 2 tail c^beta w
        // (not in pbrt-v4) The part of the importance that is the contribution of the state: c^(exponent s), where s is "luminancescale" (1: as the
        // importance of mlt, 0: one where the state carries light and zero where it does not, so that the chains visit the pixels in proportion
        // to the weight alone). The image is unbiased for any s, since the importance is positive wherever the contribution is.
        Float Target(Float cValue, Float exponent)
        {
            if (luminanceScale >= 1)
            {
                return exponent == 1 ? cValue : MathF.Pow(cValue, exponent);
            }
            if (!(cValue > 0))
            {
                return 0;
            }
            return luminanceScale <= 0 ? 1 : MathF.Pow(cValue, exponent * luminanceScale);
        }

        Float KindImportance(MLTImportanceMap importance, int kind, Float cValue, Point2f pRaster)
        {
            if (kind == 0)
            {
                return Target(cValue, 1) * importance.UserWeight(pRaster);
            }
            importance.PixelWeights(pRaster, out Float noiseWeight, out Float tailWeight);
            return kind == 1 ? Target(cValue, 1) * noiseWeight : Target(cValue, tailExponent) * tailWeight;
        }


        // (not in pbrt-v4) Jump Restore light transport (Holl, Seidel and Singh, "Jump Restore Light Transport", 2024) and Selectively
        // Metropolised Monte Carlo (Bitterli and Jarosz, ACM Transactions on Graphics 38(6), 2019) in primary sample space, per depth (the
        // multiplexed strategies of the evaluator). Every path has the weight w of the outlier detector (cascaded per-pixel luminance
        // counts): one for an outlier, the floor nu for the others (nu is 0 in "smmc" and "jrsmmc", 1 when the detector is not in the importance).
        // A plain Monte Carlo estimate takes the part f (1 - w) of every candidate (a uniform primary sample), and Markov chains the part
        // f w, which they follow with the importance I = c^beta m(pixel) w, where m is the importance map of the noise and tail stages of mlt (the
        // detector also keeps the outliers out of the variance that the noise map follows: the clean estimate has the deposits of the
        // paths that are not outliers, the tail map still sees them all). "smmc": seeds in proportion to I from the candidates, chains of
        // chainLength small steps. "jrlt": every candidate with I > 0 starts a tour of small steps that ends at random with the rate
        // K(x) = K0 P / I(x), and the time of a tour at every state, the mean 1 / (1 + K) of its exponential hold, is deposited as
        // L w / I K0 P (the density of the tours is I / (K0 P), so the estimate is unbiased for any normaliser P that does not depend on
        // the tour; P is the mean of I over the independent bootstrap samples, not below the mean of I of the stage before). "jrsmmc" starts the
        // tours of Jump Restore from the outliers of the split, with P cross-fitted: the candidates of even and odd index are two independent
        // halves, and the tours of one half use the mean of I over the other. The stages are unbiased estimates of the image, averaged by their
        // budgets; the detector learns from the candidates of the stages before (it is committed when a stage ends), so the classification
        // of a stage is fixed and the split is exact. The number of candidates of a stage follows from the budget and the evaluations per
        // candidate that the stage before measured (smmc: mltRatio), so it does not depend on the random numbers of the stage.
        void RenderSelectiveRedistribution(Film film, Float[] bootstrapLuminance, Point2f[] bootstrapRaster,
                                           ThreadLocal<ScratchBuffer> threadScratchBuffers, Timer timer)
        {
            bool jumpRestore = algorithm == "jrlt" || algorithm == "jrsmmc";
            bool hardSplit = algorithm == "smmc" || algorithm == "jrsmmc";
            Float floorWeight = hardSplit ? 0 : Math.Clamp(outlierFloor, 0, 1);
            bool detectorInImportance = floorWeight < 1;
            bool detectorInNoise = noiseImportance && (hardSplit || outlierNoise);
            bool useDetector = detectorInImportance || detectorInNoise;
            int depthCount = nDepths;
            double[] meanEnergy = new double[depthCount];
            for (int i = 0; i < bootstrapLuminance.Length; ++i)
            {
                meanEnergy[i % depthCount] += bootstrapLuminance[i];
            }
            double shareSum = 0;
            double[] share = new double[depthCount];
            for (int d = 0; d < depthCount; ++d)
            {
                meanEnergy[d] /= nBootstrap;
                share[d] = meanEnergy[d] > 0 ? Math.Pow(meanEnergy[d], depthExponent) : 0;
                shareSum += share[d];
            }
            if (!(shareSum > 0))
                ErrorExit("No light carrying paths found during bootstrap sampling! Are you trying to render a black image?");

            long pixelCount = (long)film.SampleBounds().Area();
            Point2i boundsMin = film.PixelBounds().pMin;
            MLTImportanceMap importance = new MLTImportanceMap(film.PixelBounds(), importanceRange);
            importance.SetFireflyBoost(fireflyBoost, fireflyGrow);
            if (importanceMaskFilename != "")
            {
                // (not in pbrt-v4) The image that the user painted: black where no extra samples are wanted, white where most are
                importance.SetUserMask(ReadImportanceMask(film.PixelBounds()), importanceMaskBlend);
            }
            MLTOutlierDetector detector = useDetector ? new MLTOutlierDetector(film.PixelBounds()) : null;
            int stageCount = Math.Max(1, Math.Min(stages, mutationsPerPixel));
            // The evaluations a candidate takes besides its own: the steps of its tour, or of the chains of the outliers per candidate
            double extraPerCandidate = jumpRestore ? 1.0 / restoreRate : mltRatio;
            long nextIndex = (long)nBootstrap * nDepths;
            // The mean of I over the candidates of the stage before for every depth: P of the tours is not below it, since the bootstrap
            // alone has few samples of rare outliers, and a P far below the integral of I makes the tours of the outliers very long
            double[] previousMean = new double[depthCount];
            long totalOutliers = 0;
            long totalCandidates = 0;
            // (progressive.cs) A pass is one mutation a pixel: a stage of m mutations a pixel is m passes, each a slice of its candidates and
            // an unbiased image of its own, so the image of the session is the mean of the passes, which are the stages by their budgets.
            // A render that is not limited goes on past the last stage with the importance of that stage.
            // (the geometry AOVs do not depend on the chains: recorded before the passes, so that an image shown while the render goes has them)
            RecordGeometryAovs();
            RenderSession session = RenderSession.Begin(film, mutationsPerPixel);
            if (noiseImportance)
            {
                session.DeclareNoiseAware(luminanceScale);
            }
            long pixelArea = film.PixelBounds().Area();
            // (the passes are the progress, as in mlt: one line for the render, which the stage and the depth do not rewrite)
            ProgressReporter progressRender = new ProgressReporter(Options.haltSpp > 0 ? Options.haltSpp : mutationsPerPixel, "Rendering",
                                                                   Options.quiet || (Options.haltSpp == 0 && Options.haltTime > 0));
            int pass = 0;
            // (not in pbrt-v4) What the viewer painted or set while the render goes waits for the end of the stage, which comes early
            // when there is one (after two passes of it, as in the passes of mlt)
            Float[] pendingMask = null;
            Float pendingBlend = 0.5f;
            bool pendingFirefly = false;
            Float pendingFireflyBoost = fireflyBoost;
            int pendingFireflyGrow = fireflyGrow;
            for (int stage = 0; session.NextPass(pass); ++stage)
            {
                int planStage = Math.Min(stage, stageCount - 1);
                int stageMutationsPerPixel = StageMutations(planStage, stageCount);
                if (stageMutationsPerPixel <= 0)
                {
                    if (stage >= stageCount)
                    {
                        break;
                    }
                    continue;
                }
                MLTStageKind kind = !noiseImportance || planStage == 0 ? MLTStageKind.Pilot :
                                    (schedule != null ? schedule[planStage] : MLTStageKind.Noise);
                importance.Select(kind);
                Float beta = kind == MLTStageKind.Tail ? tailExponent : 1;
                // The weight of the detector and the importance I = c^beta m w of a path with the luminance cValue at the raster position p
                Func<Float, Point2f, Float> detectorWeight = (Float cValue, Point2f p) =>
                {
                    if (!detectorInImportance)
                    {
                        return 1;
                    }
                    return detector.IsOutlier(p, cValue) ? 1 : floorWeight;
                };
                Func<Float, Point2f, Float, Float> importanceOf = (Float cValue, Point2f p, Float weight) =>
                {
                    return weight > 0 && cValue > 0 ? Target(cValue, beta) * importance.Weight(p) * weight : 0;
                };
                int parts = stageMutationsPerPixel;
                const int subParts = 8;
                double stageCandidates = (double)pixelCount * stageMutationsPerPixel / (1.0 + extraPerCandidate);
                long[] tourEvaluations = new long[1];
                long[] stageOutliers = new long[1];
                long stageCandidateCount = 0;
                // (the render that is not over after this stage learns from its noise too)
                MLTNoiseEstimate noise = noiseImportance && session.NextPass(pass + stageMutationsPerPixel) ? new MLTNoiseEstimate(importance, noiseGroups) : null;
                MLTNoiseEstimate clean = noise != null && detectorInNoise ? new MLTNoiseEstimate(importance, noiseGroups) : null;
                long[] depthCandidates = new long[depthCount];
                long[] depthDone = new long[depthCount];
                long stageCandidatesDone = 0;
                int partsDone = 0;
                long[] depthFirst = new long[depthCount];
                double[] depthNormaliser = new double[depthCount];
                double[] depthImportanceSum = new double[depthCount];
                for (int depth = 0; depth < depthCount; ++depth)
                {
                    if (!(share[depth] > 0))
                    {
                        continue;
                    }
                    long candidates = Math.Max(1, (long)Math.Round(stageCandidates * share[depth] / shareSum));
                    stageCandidateCount += candidates;
                    depthCandidates[depth] = candidates;
                    int depthIndex = depth;
                    // The normaliser P of the tours: the mean of I over the bootstrap samples of the depth (independent of the stage)
                    // under the classification of the stage
                    double normaliser = 0;
                    for (int i = 0; i < nBootstrap; ++i)
                    {
                        int index = i * depthCount + depthIndex;
                        Float luminance = bootstrapLuminance[index];
                        if (luminance > 0)
                        {
                            normaliser += importanceOf(luminance, bootstrapRaster[index], detectorWeight(luminance, bootstrapRaster[index]));
                        }
                    }
                    depthNormaliser[depth] = Math.Max(Math.Max(normaliser / nBootstrap, meanEnergy[depthIndex] / nBootstrap * (detectorInImportance ? floorWeight : 1)),
                                                      previousMean[depthIndex]);
                    depthFirst[depth] = nextIndex;
                    nextIndex += candidates;
                }
                for (int part = 0; part < parts && session.NextPass(pass); ++part)
                {
                // (a pass is rendered in subParts slices of its candidates, and the film is told of each, so that the image that is shown
                // while the render goes has the samples of the slices that are done, as in mlt: 12.43 samples a pixel, not 12 or 13)
                for (int subPart = 0; subPart < subParts; ++subPart)
                {
                for (int depth = 0; depth < depthCount; ++depth)
                {
                    if (!(share[depth] > 0))
                    {
                        continue;
                    }
                    long candidates = depthCandidates[depth];
                    long sliceFirst = candidates * (part * subParts + subPart) / ((long)parts * subParts), sliceEnd = candidates * (part * subParts + subPart + 1) / ((long)parts * subParts);
                    long sliceCount = sliceEnd - sliceFirst;
                    if (sliceCount <= 0)
                    {
                        continue;
                    }
                    int depthIndex = depth;
                    // What a unit of weight is worth: the candidates are uniform primary samples, the image is their mean times the pixels;
                    // scaleNoise is the same without the weight of the stage (the noise of the stage is that of an image of its own); the
                    // pass has a share of the candidates of the stage and is an image of its own
                    double scaleNoise = (double)pixelCount / candidates;
                    double scale = scaleNoise * parts;
                    double normaliser = depthNormaliser[depth];
                    System.Collections.Concurrent.ConcurrentBag<(int index, Float importanceValue)> seeds =
                        new System.Collections.Concurrent.ConcurrentBag<(int index, Float importanceValue)>();
                    double[] importanceSum = new double[1];
                    long firstIndex = depthFirst[depth];
                    stageCandidatesDone += sliceCount;
                    depthDone[depth] += sliceCount;
                    // What a state adds to the noise estimates (the luminance that it splats to its pixel in an image of the stage)
                    void Note(int group, Point2f pState, double luminance, bool outlierState)
                    {
                        int x = (int)pState.x - boundsMin.x;
                        int y = (int)pState.y - boundsMin.y;
                        noise?.Add(x, y, group, 1, stageMutationsPerPixel * luminance);
                        if (!outlierState)
                        {
                            clean?.Add(x, y, group, 1, stageMutationsPerPixel * luminance);
                        }
                    }
                    // A tour of Jump Restore: at every state the hold of mean 1 / (1 + K) is deposited, then the tour ends with the
                    // probability K / (1 + K) and otherwise takes a small step, accepted with min(1, I' / I)
                    void RunTour(ScratchBuffer scratchBuffer, MLTSampler sampler, Point2f pCurrent, SampledSpectrum LCurrent,
                                 AovSample aovCurrent, SampledWavelengths lambdaCurrent, Float cCurrent, Float weightCurrent, int rngIndex, double tourNormaliser,
                                 int layerCurrent, LightLayerSplit splitCurrent)
                    {
                        RNG rng = new RNG((uint64_t)rngIndex ^ 0x2545F4914F6CDD1DUL);
                        int group = rngIndex % noiseGroups;
                        Float iCurrent = importanceOf(cCurrent, pCurrent, weightCurrent);
                        long evaluations = 0;
                        while (true)
                        {
                            double kill = restoreRate * tourNormaliser / iCurrent;
                            double hold = 1.0 / (1.0 + kill);
                            double factor = restoreRate * tourNormaliser * hold * weightCurrent / iCurrent;
                            AddLayeredSplat(film, pCurrent, LCurrent * (Float)(scale * factor), lambdaCurrent, layerCurrent, splitCurrent);
                            SplatAov(aovCurrent, pCurrent, scale * factor, lambdaCurrent);
                            if (noise != null)
                            {
                                Note(group, pCurrent, cCurrent * scaleNoise * factor, detectorInNoise && detector.IsOutlier(pCurrent, cCurrent));
                            }
                            if (rng.Uniform<Float>() < (Float)(kill * hold))
                            {
                                break;
                            }
                            sampler.StartIteration();
                            Point2f pProposed;
                            SampledWavelengths lambdaProposed;
                            SampledSpectrum LProposed = L(scratchBuffer, sampler, depthIndex, out pProposed, out lambdaProposed, out AovSample aovProposed);
                            int layerProposed = LightLayers.SampledLayer();
                            LightLayerSplit splitProposed = LightLayers.SampledSplit();
                            ++evaluations;
                            Float cProposed = c(LProposed, lambdaProposed);
                            Float weightProposed = detectorWeight(cProposed, pProposed);
                            Float iProposed = importanceOf(cProposed, pProposed, weightProposed);
                            Float accept = std.min<Float>(1, iProposed / iCurrent);
                            if (rng.Uniform<Float>() < accept)
                            {
                                pCurrent = pProposed;
                                LCurrent = LProposed;
                                aovCurrent = aovProposed;
                                lambdaCurrent = lambdaProposed;
                                layerCurrent = layerProposed;
                                splitCurrent = splitProposed;
                                cCurrent = cProposed;
                                weightCurrent = weightProposed;
                                iCurrent = iProposed;
                                sampler.Accept();
                            }
                            else
                            {
                                sampler.Reject();
                            }
                            scratchBuffer.Reset();
                        }
                        System.Threading.Interlocked.Add(ref tourEvaluations[0], evaluations);
                    }
                    ParallelFor(sliceFirst, sliceEnd, (long j) =>
                    {
                        ScratchBuffer scratchBuffer = threadScratchBuffers.Get();
                        int rngIndex = unchecked((int)(firstIndex + j));
                        MLTSampler sampler = new MLTSampler(mutationsPerPixel, rngIndex, sigma, 0, TrackingStream.SampleStreams);
                        Point2f pCurrent;
                        SampledWavelengths lambdaCurrent;
                        SampledSpectrum LCurrent = L(scratchBuffer, sampler, depthIndex, out pCurrent, out lambdaCurrent, out AovSample aovCurrent);
                        int layerCurrent = LightLayers.SampledLayer();
                        LightLayerSplit splitCurrent = LightLayers.SampledSplit();
                        Float cCurrent = c(LCurrent, lambdaCurrent);
                        scratchBuffer.Reset();
                        if (useDetector)
                        {
                            detector.Record(pCurrent, cCurrent);
                        }
                        if (!(cCurrent > 0))
                        {
                            return;
                        }
                        Float weight = detectorWeight(cCurrent, pCurrent);
                        bool outlier = detectorInNoise && detector.IsOutlier(pCurrent, cCurrent);
                        int group = rngIndex % noiseGroups;
                        if (weight < 1)
                        {
                            // The Monte Carlo part f (1 - w): the paths that are not outliers count as they are
                            AddLayeredSplat(film, pCurrent, LCurrent * (Float)(scale * (1 - weight)), lambdaCurrent, layerCurrent, splitCurrent);
                            SplatAov(aovCurrent, pCurrent, scale * (1 - weight), lambdaCurrent);
                            if (noise != null)
                            {
                                Note(group, pCurrent, cCurrent * scaleNoise * (1 - weight), outlier);
                            }
                        }
                        Float iCandidate = importanceOf(cCurrent, pCurrent, weight);
                        if (iCandidate > 0)
                        {
                            AtomicAdd(ref importanceSum[0], iCandidate);
                            if (hardSplit)
                            {
                                seeds.Add((rngIndex, iCandidate));
                            }
                            else if (jumpRestore)
                            {
                                RunTour(scratchBuffer, sampler, pCurrent, LCurrent, aovCurrent, lambdaCurrent, cCurrent, weight, rngIndex, normaliser, layerCurrent, splitCurrent);
                            }
                        }
                    });
                    stageOutliers[0] += hardSplit ? seeds.Count : 0;
                    depthImportanceSum[depthIndex] += importanceSum[0];

                    if (jumpRestore && hardSplit && seeds.Count > 0)
                    {
                        // The tours of the outlier candidates, with the normaliser cross-fitted: the tours of one half of the candidates use the
                        // mean of I over the other half, far better than the bootstrap for rare outliers and independent of the tour
                        (int index, Float importanceValue)[] tourSeeds = seeds.ToArray();
                        double[] halfSum = new double[2];
                        foreach ((int index, Float importanceValue) tourSeed in tourSeeds)
                        {
                            halfSum[tourSeed.index & 1] += tourSeed.importanceValue;
                        }
                        double halfCandidates = sliceCount / 2.0;
                        ParallelFor(0, tourSeeds.Length, (long k) =>
                        {
                            ScratchBuffer scratchBuffer = threadScratchBuffers.Get();
                            int seedIndex = tourSeeds[k].index;
                            double tourNormaliser = Math.Max(normaliser, halfSum[1 - (seedIndex & 1)] / halfCandidates);
                            MLTSampler sampler = new MLTSampler(mutationsPerPixel, seedIndex, sigma, 0, TrackingStream.SampleStreams);
                            Point2f pSeed;
                            SampledWavelengths lambdaSeed;
                            SampledSpectrum LSeed = L(scratchBuffer, sampler, depthIndex, out pSeed, out lambdaSeed, out AovSample aovSeed);
                            int layerSeed = LightLayers.SampledLayer();
                            LightLayerSplit splitSeed = LightLayers.SampledSplit();
                            Float cSeed = c(LSeed, lambdaSeed);
                            scratchBuffer.Reset();
                            RunTour(scratchBuffer, sampler, pSeed, LSeed, aovSeed, lambdaSeed, cSeed, detectorWeight(cSeed, pSeed), seedIndex, tourNormaliser, layerSeed, splitSeed);
                        });
                    }

                    if (!jumpRestore && seeds.Count > 0 && mltRatio > 0)
                    {
                        // The Metropolis part of smmc: seeds in proportion to I from the candidates; the integral of I is their sum over
                        // the candidates, and every step of a chain deposits L w / I times it
                        (int index, Float importanceValue)[] seedList = seeds.ToArray();
                        Float[] seedWeights = new Float[seedList.Length];
                        double seedTotal = 0;
                        for (int i = 0; i < seedList.Length; ++i)
                        {
                            seedWeights[i] = seedList[i].importanceValue;
                            seedTotal += seedList[i].importanceValue;
                        }
                        AliasTable seedTable = new AliasTable(new pstd.span<Float>(seedWeights));
                        long chains = Math.Max(1, (long)Math.Round(mltRatio * sliceCount / chainLength));
                        double stepScale = scale * seedTotal / ((double)chains * chainLength);
                        double stepScaleNoise = scaleNoise * seedTotal / ((double)chains * chainLength);
                        long chainOffset = nextIndex;
                        nextIndex += chains;
                        ParallelFor(0, chains, (long chain) =>
                        {
                            ScratchBuffer scratchBuffer = threadScratchBuffers.Get();
                            RNG rng = new RNG(MixBits((uint64_t)(chainOffset + chain)) ^ 0x9E3779B97F4A7C15UL);
                            int group = (int)(chain % noiseGroups);
                            int seedIndex = seedList[seedTable.Sample(rng.Uniform<double>())].index;
                            MLTSampler sampler = new MLTSampler(mutationsPerPixel, seedIndex, sigma, 0, TrackingStream.SampleStreams);
                            Point2f pCurrent;
                            SampledWavelengths lambdaCurrent;
                            SampledSpectrum LCurrent = L(scratchBuffer, sampler, depthIndex, out pCurrent, out lambdaCurrent, out AovSample aovCurrent);
                            int layerCurrent = LightLayers.SampledLayer();
                            LightLayerSplit splitCurrent = LightLayers.SampledSplit();
                            Float cCurrent = c(LCurrent, lambdaCurrent);
                            Float weightCurrent = detectorWeight(cCurrent, pCurrent);
                            Float iCurrent = importanceOf(cCurrent, pCurrent, weightCurrent);
                            scratchBuffer.Reset();
                            for (int step = 0; step < chainLength; ++step)
                            {
                                sampler.StartIteration();
                                Point2f pProposed;
                                SampledWavelengths lambdaProposed;
                                SampledSpectrum LProposed = L(scratchBuffer, sampler, depthIndex, out pProposed, out lambdaProposed, out AovSample aovProposed);
                                int layerProposed = LightLayers.SampledLayer();
                                LightLayerSplit splitProposed = LightLayers.SampledSplit();
                                Float cProposed = c(LProposed, lambdaProposed);
                                Float weightProposed = detectorWeight(cProposed, pProposed);
                                Float iProposed = importanceOf(cProposed, pProposed, weightProposed);
                                Float accept = std.min<Float>(1, iProposed / iCurrent);
                                if (accept > 0)
                                {
                                    double factorProposed = accept * weightProposed / iProposed;
                                    AddLayeredSplat(film, pProposed, LProposed * (Float)(stepScale * factorProposed), lambdaProposed, layerProposed, splitProposed);
                                    SplatAov(aovProposed, pProposed, stepScale * factorProposed, lambdaProposed);
                                    if (noise != null)
                                    {
                                        Note(group, pProposed, cProposed * stepScaleNoise * factorProposed, detectorInNoise && detector.IsOutlier(pProposed, cProposed));
                                    }
                                }
                                double factorCurrent = (1 - accept) * weightCurrent / iCurrent;
                                AddLayeredSplat(film, pCurrent, LCurrent * (Float)(stepScale * factorCurrent), lambdaCurrent, layerCurrent, splitCurrent);
                                SplatAov(aovCurrent, pCurrent, stepScale * factorCurrent, lambdaCurrent);
                                if (noise != null)
                                {
                                    Note(group, pCurrent, cCurrent * stepScaleNoise * factorCurrent, detectorInNoise && detector.IsOutlier(pCurrent, cCurrent));
                                }
                                if (rng.Uniform<Float>() < accept)
                                {
                                    pCurrent = pProposed;
                                    LCurrent = LProposed;
                                    aovCurrent = aovProposed;
                                    lambdaCurrent = lambdaProposed;
                                    layerCurrent = layerProposed;
                                    splitCurrent = splitProposed;
                                    cCurrent = cProposed;
                                    weightCurrent = weightProposed;
                                    iCurrent = iProposed;
                                    sampler.Accept();
                                }
                                else
                                {
                                    sampler.Reject();
                                }
                                scratchBuffer.Reset();
                            }
                        });
                    }
                }
                // The share of every pixel in the samples of the slice
                film.CountSamples(pixelArea * (subPart + 1) / subParts - pixelArea * subPart / subParts);
                }
                ++pass;
                ++partsDone;
                // (not in pbrt-v4) Progressive null-tracking media take the majorants that the lookups of the pass found
                if (TextureMedium.AnyProgressive())
                {
                    TextureMedium.EndProgressivePass();
                }
                session.PassDone(pass);
                progressRender.Update(1);
                if (session.UserMask != null && session.UserMask(out Float[] painted, out Float paintedBlend))
                {
                    pendingMask = painted;
                    pendingBlend = paintedBlend;
                }
                if (session.NoiseSettings != null && session.NoiseSettings(out float setBoost, out int setGrow, out float setPilot, out float setNoise, out float setTail))
                {
                    pendingFirefly = true;
                    pendingFireflyBoost = setBoost;
                    pendingFireflyGrow = setGrow;
                }
                if ((pendingMask != null || pendingFirefly) && partsDone >= 2)
                {
                    break;
                }
                }
                for (int depth = 0; depth < depthCount; ++depth)
                {
                    if (depthDone[depth] > 0)
                    {
                        previousMean[depth] = depthImportanceSum[depth] / depthDone[depth];
                    }
                }
                // (EMLT) The densities that the lookups of the stage found take effect for the stages after it: the candidates and the
                // tours of a stage see one set of majorants, and the normaliser of its tours comes from the stages before
                if (TextureMedium.AnyProgressive())
                {
                    TextureMedium.EndProgressivePass();
                }
                totalCandidates += stageCandidatesDone;
                totalOutliers += stageOutliers[0];
                if (useDetector)
                {
                    detector.Commit((double)stageCandidatesDone / pixelCount);
                }
                if (jumpRestore && tourEvaluations[0] > 0 && stageCandidatesDone > 0)
                {
                    // The evaluations per candidate of this stage plan the next one
                    extraPerCandidate = Math.Max(0.05, (double)tourEvaluations[0] / stageCandidatesDone);
                }
                if (noise != null && partsDone > 0)
                {
                    // (a stage that ended early has the noise of the passes that it had: they are its mutations a pixel)
                    importance.UpdateFromStage(noise, partsDone, noiseExponent, noiseEpsilon, noiseBlurRadius, noiseRobust, tailExponent, clean, noiseVariant, fireflyShare, noiseSigma);
                }
                if (pendingMask != null)
                {
                    importance.ReplaceUserMask(pendingMask, pendingBlend);
                    pendingMask = null;
                }
                if (pendingFirefly)
                {
                    importance.SetFireflyBoost(pendingFireflyBoost, pendingFireflyGrow);
                    luminanceScale = session.ResolveLuminanceScale(luminanceScale);
                    pendingFirefly = false;
                }
                if (noiseImportance)
                {
                    PublishImportanceLayers(importance);
                }
                if (!Options.quiet && stage < stageCount)
                {
                    Console.WriteLine(StringPrintf("%s stage %d (%s): %d candidates, %d outliers (%f%%), %f tour evaluations per candidate",
                                                   algorithm, stage + 1, kind.ToString(), stageCandidateCount, stageOutliers[0],
                                                   100.0 * stageOutliers[0] / Math.Max(1, stageCandidateCount), extraPerCandidate));
                }
            }
            if (writeImportance)
            {
                importance.WritePFM(RemoveExtension(film.GetFilename()) + ".importance.pfm", MLTStageKind.Noise);
                importance.WritePFM(RemoveExtension(film.GetFilename()) + ".tail.pfm", MLTStageKind.Tail);
            }

            progressRender.Done();
            session.End();
            ImageMetadata metadata = new ImageMetadata();
            metadata.renderTimeSeconds = (float)timer.ElapsedSeconds();
            camera.InitMetadata(metadata);
            metadata.samplesPerPixel = pass;
            if (pass > 0)
            {
                camera.GetFilm().WriteImage(metadata, (Float)1 / pass);
            }
        }

        static void AtomicAdd(ref double target, double value)
        {
            double initial, computed;
            do
            {
                initial = System.Threading.Volatile.Read(ref target);
                computed = initial + value;
            }
            while (System.Threading.Interlocked.CompareExchange(ref target, computed, initial) != initial);
        }

        public override string ToString()
        {
            return StringPrintf("[ EMLTIntegrator camera: %s maxDepth: %d nBootstrap: %d " +
                                "nChains: %d mutationsPerPixel: %d sigma: %f " +
                                "largeStepProbability: %f lightSampler: %s regularize: %s ]",
                                camera, maxDepth, nBootstrap, nChains, mutationsPerPixel, sigma,
                                largeStepProbability, lightSampler, regularize);
        }

        public static EMLTIntegrator Create(ParameterDictionary parameters, Camera camera, Primitive aggregate,
                                           List<Light> lights, FileLoc loc, string algorithm = "mlt")
        {
            if (!(camera is PerspectiveCamera))
                ErrorExit("Only the \"perspective\" camera is currently supported with the " +
                          "\"mlt\" integrator.");
            int maxDepth = parameters.GetOneInt("maxdepth", 5);
            int nBootstrap = parameters.GetOneInt("bootstrapsamples", 100000);
            int64_t nChains = parameters.GetOneInt("chains", 1000);
            int mutationsPerPixel = parameters.GetOneInt("mutationsperpixel", 100);
            // (not in pbrt-v4) The numbers of the tracking of the volumes from the sample vector of the chains (cpu/trackingstream.cs)
            TrackingStream.Configure(parameters.GetOneBool("samplertracking", false), parameters.GetOneInt("trackingdimensions", 16));
            if (Options.pixelSamples)
                mutationsPerPixel = Options.pixelSamples.value();
            Float largeStepProbability = parameters.GetOneFloat("largestepprobability", algorithm == "mlt" ? 0.3f : 0.1f);
            Float sigma = parameters.GetOneFloat("sigma", .01f);
            if (Options.quickRender)
            {
                mutationsPerPixel = std.max(1, mutationsPerPixel / 16);
                nBootstrap = std.max(1, nBootstrap / 16);
            }
            bool regularize = parameters.GetOneBool("regularize", false);
            // (not in pbrt-v4) "bdpt" mutates the strategies of bidirectional path tracing, "volpath" the paths of the volumetric
            // path tracer (which then also reads its parameters: lightsampler, polarised, the sensor)
            string pathEstimator = parameters.GetOneString("pathestimator", "bdpt");
            RayIntegrator volpath = null;
            ProductionPathIntegrator volumes = null;
            // (not in pbrt-v4) The sensor of polarised bdpt: the strategies carry the Stokes vector and the sensor measures it
            PolarisedPathIntegrator.Sensor sensor = null;
            if ((pathEstimator == "bdpt" || pathEstimator == "integralbdpt") && parameters.GetOneBool("polarised", false))
            {
                PolarisedPathIntegrator.ParseSensor(parameters, loc, out bool analyser, out Float analyserAngle,
                                                    out PolarisedPathIntegrator.Measurement measurement);
                sensor = new PolarisedPathIntegrator.Sensor();
                sensor.analyser = analyser;
                sensor.analyserAngle = analyserAngle;
                sensor.measurement = measurement;
            }
            // (the volumes of both estimators are the production volumes: the walk is the production path tracer, the strategies are those of prodbidir)
            if (pathEstimator == "integralvolpath")
                volpath = IntegralVolPathIntegrator.Create(parameters, camera, null, aggregate, lights, loc);
            else if (pathEstimator == "volpath")
                volpath = ProductionPathIntegrator.Create(parameters, camera, null, aggregate, lights, loc);
            else if (pathEstimator == "bdpt" || pathEstimator == "integralbdpt")
            {
                volumes = ProductionPathIntegrator.Create(parameters, camera, null, aggregate, lights, loc);
                // (not in pbrt-v4) "sms": the strategies of the estimator take the manifold next event estimation
                volumes.EnableManifold(parameters, aggregate, loc);
            }
            else
                ErrorExit(loc, StringPrintf("%s: unknown \"pathestimator\" for \"mlt\"; use \"bdpt\", \"volpath\", \"integralbdpt\" or \"integralvolpath\".", pathEstimator));
            // (not in pbrt-v4) "importance" "noise" follows Hoberock and Hart (2010): the chains visit the pixels in proportion to the
            // relative noise that the stages before measured, from "noisegroups" groups of chains, robust to fireflies ("noiserobust") and
            // denoised by a filter of radius "noiseblur" ("stages", "stagegrowth", "noiseexponent", "noiseepsilon", "importancerange");
            // "luminance" is the importance of pbrt. "writeimportance" saves the weights of the last stage next to the image.
            string importanceName = parameters.GetOneString("importance", "luminance");
            if (importanceName != "luminance" && importanceName != "noise" && importanceName != "multistage" && importanceName != "mixture")
                ErrorExit(loc, StringPrintf("%s: unknown \"importance\" for \"mlt\"; use \"luminance\", \"noise\", \"multistage\" or \"mixture\".", importanceName));
            // "multistage" combines the stages: a pilot, then tail stages (c^"tailexponent" w from the plain variance, with the large
            // steps at "tailstepprobability") and noise stages alternate, the last one a noise stage. "stageschedule" gives the
            // stages by letters instead: p pilot, n noise, t tail, m mixture of the three with the probabilities "mixturepilot", "mixturenoise"
            // and "mixturetail" (the first is always the pilot), e.g. "pntn" or "pmm"; "importance" "mixture" is "pmmm".
            string scheduleText = parameters.GetOneString("stageschedule", "");
            int stageTotal = parameters.GetOneInt("stages", algorithm == "jrlt" ? Math.Max(1, parameters.GetOneInt("epochs", 8)) : 4);
            if (scheduleText.Length == 0)
            {
                System.Text.StringBuilder built = new System.Text.StringBuilder("p");
                for (int k = 1; k < stageTotal; ++k)
                {
                    built.Append(importanceName == "mixture" ? 'm' : (importanceName == "multistage" && (stageTotal - 1 - k) % 2 == 1 ? 't' : 'n'));
                }
                scheduleText = built.ToString();
            }
            MLTStageKind[] schedule = new MLTStageKind[scheduleText.Length];
            for (int k = 0; k < scheduleText.Length; ++k)
            {
                char letter = scheduleText[k];
                if (letter != 'p' && letter != 'n' && letter != 't' && letter != 'm')
                    ErrorExit(loc, StringPrintf("%s: \"stageschedule\" has letters p, n, t and m only.", scheduleText));
                schedule[k] = k == 0 ? MLTStageKind.Pilot : (letter == 't' ? MLTStageKind.Tail : (letter == 'm' ? MLTStageKind.Mixture : MLTStageKind.Noise));
            }
            if ((algorithm == "jrlt" || algorithm == "smmc" || algorithm == "jrsmmc") && scheduleText.Contains('m'))
                ErrorExit(loc, StringPrintf("%s: \"stageschedule\" of \"%s\" has letters p, n and t only.", scheduleText, algorithm));
            // (not in pbrt-v4) "noisevariant" (default "mask", with "noisegroups" 8, which had the steadiest error at equal time) makes the
            // variance of the noise and tail weights: "baseline" leaves the group that is farthest
            // from the median out of every pixel, "mask" only of the pixels that a firefly mask flags (the group above the median holds
            // more than "fireflyshare" of the pixel), "maskmax" is "mask" with the larger of the pooled and the denoised variance
            string noiseVariantName = parameters.GetOneString("noisevariant", "mask");
            MLTNoiseVariant noiseVariant = noiseVariantName == "mask" ? MLTNoiseVariant.Mask :
                                           (noiseVariantName == "maskmax" ? MLTNoiseVariant.MaskMax : (noiseVariantName == "perceptual" ? MLTNoiseVariant.Perceptual : (noiseVariantName == "perceptuallog" ? MLTNoiseVariant.PerceptualLog : MLTNoiseVariant.Baseline)));
            if (noiseVariantName != "baseline" && noiseVariantName != "mask" && noiseVariantName != "maskmax" && noiseVariantName != "perceptual" && noiseVariantName != "perceptuallog")
                ErrorExit(loc, StringPrintf("%s: unknown \"noisevariant\" for \"mlt\"; use \"baseline\", \"mask\", \"maskmax\", \"perceptual\" or \"perceptuallog\".", noiseVariantName));
            // (not in pbrt-v4) "chainstarts" is "hilbert" (the default: systematic choice of the start states along a Hilbert curve of the film)
            // or "random" (pbrt's draw with the alias table)
            string chainStartsName = parameters.GetOneString("chainstarts", "hilbert");
            // (not in pbrt-v4) "importancemask" is an image of the film that the user paints (black: no extra samples, white: the most), and
            // "importancemaskblend" how much of the importance it takes (0: none, 0.5: half the mask and half a flat image, 1: only the mask)
            string importanceMask = parameters.GetOneString("importancemask", "");
            if (importanceMask != "")
                importanceMask = pbrt.ResolveFilename(importanceMask);
            if (chainStartsName != "random" && chainStartsName != "hilbert")
                ErrorExit(loc, StringPrintf("%s: unknown \"chainstarts\" for \"mlt\"; use \"random\" or \"hilbert\".", chainStartsName));
            if (volpath is VolumePathSupport volpathSupport)
            {
                volpathSupport.MakeManifoldDeterministic();
            }
            if (volumes != null)
            {
                volumes.MakeManifoldDeterministic();
            }
            EMLTIntegrator chains = new EMLTIntegrator(camera, aggregate, lights, maxDepth, nBootstrap, (int)nChains,
                                     mutationsPerPixel, sigma, largeStepProbability, regularize, volpath, sensor,
                                     importanceName != "luminance", schedule.Length,
                                     parameters.GetOneFloat("noiseexponent", 1), parameters.GetOneFloat("noiseepsilon", 0.05f),
                                     parameters.GetOneInt("noiseblur", 3), parameters.GetOneFloat("importancerange", 16),
                                     parameters.GetOneBool("writeimportance", false), parameters.GetOneInt("noisegroups", 8),
                                     parameters.GetOneBool("noiserobust", true),
                                     algorithm == "jrlt" ? Math.Max(1, parameters.GetOneFloat("epochgrowth", 2)) : 1, schedule,
                                     parameters.GetOneFloat("tailexponent", 0.75f), parameters.GetOneFloat("tailstepprobability", 0.5f),
                                     parameters.GetOneFloat("mixturepilot", 0.2f), parameters.GetOneFloat("mixturenoise", 0.5f),
                                     parameters.GetOneFloat("mixturetail", 0.3f), algorithm, parameters.GetOneInt("chainlength", algorithm == "smmc" ? 1000 : 16),
                                     parameters.GetOneFloat("mutationsperbase", 32), parameters.GetOneBool("perdepthenergy", true),
                                     parameters.GetOneFloat("depthexponent", 1), parameters.GetOneInt("population", 2000),
                                     parameters.GetOneInt("mutationsperiteration", 16),
                                     parameters.GetOneFloat("restorerate", 1), parameters.GetOneFloat("mltratio", 1),
                                     parameters.GetOneFloat("outlierfloor", 1), parameters.GetOneBool("outliernoise", false),
                                     noiseVariant, parameters.GetOneFloat("fireflyshare", 0.5f), parameters.GetOneFloat("noisesigma", 1),
                                     chainStartsName == "hilbert" ? MLTChainStarts.Hilbert : MLTChainStarts.Random,
                                     parameters.GetOneBool("progressivenoise", false), parameters.GetOneInt("progressivefirstepoch", 16),
                                     importanceMask, parameters.GetOneFloat("importancemaskblend", 0.5f),
                                     parameters.GetOneFloat("fireflyboost", 0), parameters.GetOneInt("fireflygrow", 2), volumes);
            // (not in pbrt-v4) "integralbdpt": the weights of the strategies are the running sums of the subpaths, from "minpathlength" on
            chains.epochs = Math.Max(1, parameters.GetOneInt("epochs", 8));
            chains.importanceExponent = Math.Clamp(parameters.GetOneFloat("importanceexponent", 0.75f), 0.1f, 1);
            chains.luminanceScale = Math.Clamp(parameters.GetOneFloat("luminancescale", 1), 0, 1);
            chains.importanceFloor = Math.Max(0, parameters.GetOneFloat("importancefloor", 0));
            chains.epochGrowth = Math.Max(1, parameters.GetOneFloat("epochgrowth", 2));
            chains.epochPasses = Math.Max(1, parameters.GetOneInt("epochpasses", Math.Max(1, mutationsPerPixel / chains.epochs)));
            if (pathEstimator == "integralbdpt")
            {
                chains.onlineMis = true;
                chains.minPathDepth = Math.Max(0, parameters.GetOneInt("minpathlength", 0));
            }
            return chains;
        }

        // EMLTIntegrator Private Members
        // The number of states of the bootstrap: one for each depth of bdpt, one for volpath
        int nDepths { get { return evaluator.StateCount; } }

        // (not in pbrt-v4) The position along the Hilbert curve of a grid of 1024 by 1024 cells of the point (x, y) of the unit square
        static uint64_t HilbertKey(Float x, Float y)
        {
            int side = 1024;
            int cellX = Math.Min(side - 1, Math.Max(0, (int)(x * side)));
            int cellY = Math.Min(side - 1, Math.Max(0, (int)(y * side)));
            uint64_t key = 0;
            for (int step = side / 2; step > 0; step /= 2)
            {
                int bitX = (cellX & step) > 0 ? 1 : 0;
                int bitY = (cellY & step) > 0 ? 1 : 0;
                key += (uint64_t)step * (uint64_t)step * (uint64_t)((3 * bitX) ^ bitY);
                if (bitY == 0)
                {
                    if (bitX == 1)
                    {
                        cellX = side - 1 - cellX;
                        cellY = side - 1 - cellY;
                    }
                    int swap = cellX;
                    cellX = cellY;
                    cellY = swap;
                }
            }
            return key;
        }

        // The index of the first entry of the cumulative sums whose sum is above u times the total
        static int SampleCumulative(double[] cumulative, double u)
        {
            double target = u * cumulative[cumulative.Length - 1];
            int low = 0;
            int high = cumulative.Length - 1;
            while (low < high)
            {
                int middle = (low + high) / 2;
                if (cumulative[middle] > target)
                {
                    high = middle;
                }
                else
                {
                    low = middle + 1;
                }
            }
            return low;
        }
        // (not in pbrt-v4) The mask is resampled to the pixels of the film by the position in the image (the nearest pixel), and read as a
        // linear grey (no sRGB curve), so that a mid grey is half as important as white
        Float[] ReadImportanceMask(Bounds2i pixelBounds)
        {
            ImageAndMetadata mask = Image.Read(importanceMaskFilename, null, ColorEncoding.Linear);
            Image image = mask.image;
            int width = pixelBounds.pMax.x - pixelBounds.pMin.x;
            int height = pixelBounds.pMax.y - pixelBounds.pMin.y;
            Point2i resolution = image.Resolution();
            Float[] values = new Float[width * height];
            for (int y = 0; y < height; ++y)
            {
                for (int x = 0; x < width; ++x)
                {
                    int ix = Math.Min(resolution.x - 1, (int)((x + 0.5f) * resolution.x / width));
                    int iy = Math.Min(resolution.y - 1, (int)((y + 0.5f) * resolution.y / height));
                    values[y * width + x] = image.GetChannels(new Point2i(ix, iy)).Average();
                }
            }
            return values;
        }
        // (not in pbrt-v4) The maps of the importance as layers of the film (the AOVs "variance", "firefly", "noise_importance",
        // "tail_importance" and "user_mask"), for the layers that the viewer lists; the ones that the film does not ask for are skipped
        void PublishImportanceLayers(MLTImportanceMap importance)
        {
            AovBuffer buffer = camera.GetFilm().GetAovBuffer();
            if (buffer == null)
            {
                return;
            }
            foreach (string name in new string[] { "variance", "firefly", "noise_importance", "tail_importance", "user_mask", "painted_mask" })
            {
                if (buffer.HasLayer(name))
                {
                    buffer.SetLayer(name, importance.LayerCopy(name));
                }
            }
            if (buffer.HasLayer("importance"))
            {
                buffer.SetLayer("importance", importance.MixedCopy(mixturePilot, mixtureNoise, mixtureTail));
            }
            if (buffer.HasLayer("target_importance"))
            {
                buffer.SetLayer("target_importance", importance.TargetCopy(mixturePilot, mixtureNoise, mixtureTail, luminanceScale));
            }
        }
        string importanceMaskFilename;
        Float importanceMaskBlend;
        Float fireflyBoost;
        int fireflyGrow;
        MLTPathEvaluator evaluator;
        Camera camera;
        bool regularize;
        LightSampler lightSampler;
        int maxDepth, nBootstrap;
        int mutationsPerPixel;
        Float sigma, largeStepProbability;
        int nChains;
        // (EMLT) The number of epochs
        int epochs = 8;
        int epochPasses = 8;
        // (EMLT) The chains follow c^exponent: a signed estimate has states of a large |L| of either sign that cancel, and below one the chains
        // dwell less on them (the splat L b / I is unbiased for any importance I that is positive where L is not zero)
        Float importanceExponent = 0.75f;
        Float luminanceScale = 1;
        // (EMLT) The share of the mean importance that every state has besides its own, 0: none
        Float importanceFloor = 0;
        Float epochGrowth = 2;
        bool noiseImportance, writeImportance, noiseRobust;
        MLTNoiseVariant noiseVariant;
        Float fireflyShare, noiseSigma;
        MLTChainStarts chainStarts;
        bool progressiveNoise;
        int progressiveFirstEpoch;
        int stages, noiseBlurRadius, noiseGroups;
        Float noiseExponent, noiseEpsilon, importanceRange, stageGrowth, tailExponent, tailStepProbability;
        MLTStageKind[] schedule;
        string algorithm;
        int chainLength, population, mutationsPerIteration;
        Float restoreRate, mltRatio, outlierFloor;
        bool outlierNoise;
        Float mutationsPerBase, depthExponent;
        bool perDepthEnergy;
        Float mixturePilot = 0.2f, mixtureNoise = 0.5f, mixtureTail = 0.3f;
    }

}  // namespace pbrt
