// (not in pbrt-v4) onlinemltintegrator.cs: "onlinemlt", the progressive mlt of Magi (the chains of cpu/integrators.cs, in passes, with the noise aware importance
// of the epochs) with an online bootstrap. Every option below is off by default, and then the render is that of "mlt" (with "progressivenoise" on).
//   "bool onlinepool" true: every large step that a chain proposes, accepted or not, is a uniform sample of the paths, like a bootstrap sample. It
//       joins the pool that the chains start from (a seed makes its path again), so the pool grows while the render goes and finds the paths
//       that the first "bootstrapsamples" missed. "poolmax" is the size at which the pool is thinned by half (at random, by the seed);
//       "poolinterval" the passes between the rebuilds of the start tables; "reseedshare" the share of the chains that start again from the
//       pool in every pass (0.1); "bool poolb" (true): the integral b is the mean of the pool and not of the bootstrap alone.
//   "float defensive" e: the chains follow I' = (1 - e) I + e b / (states), a mixture with the uniform, so the weight L b / I' of a state that the
//       importance gives little to is bounded. The integral of I' is that of I.
//   "string kernel" "multiscale": every small step has the standard deviation sigma times one of "kernelscales" numbers that are
//       "kernelrange" apart (geometric around one), drawn for the step; "float imagesigma": the standard deviation of the steps of the film position.

using System;
using System.Collections.Generic;
using System.Threading;
using PLight = pbrt.PolarisedLightSystem.Light;
using PAttenuation = pbrt.PolarisedLightSystem.Attenuation;

namespace pbrt
{
    // A uniform sample of the paths of a state (a depth of the strategies, or the walk): what makes it again, and what the importance needs of it
    public struct OnlinePoolEntry
    {
        public Float luminance;
        public Point2f raster;
        public ulong seed;
        public ulong key;
        public int depth;
        public bool bootstrap;
    }

    // OnlineBootstrapPool Definition
    public sealed class OnlineBootstrapPool
    {
        // OnlineBootstrapPool Public Methods
        public OnlineBootstrapPool(OnlinePoolEntry[] initial, int depthCount, int capacity, bool ordered)
        {
            this.entries = initial;
            this.count = initial.Length;
            this.scratch = new OnlinePoolEntry[Math.Max(capacity, initial.Length * 2)];
            this.capacity = Math.Max(capacity, initial.Length * 2);
            if (this.entries.Length < this.capacity)
            {
                OnlinePoolEntry[] grown = new OnlinePoolEntry[this.capacity];
                Array.Copy(initial, grown, initial.Length);
                this.entries = grown;
            }
            this.depthCount = depthCount;
            this.ordered = ordered;
            Count();
        }

        public int Size { get { return count; } }

        public OnlinePoolEntry this[int i] { get { return entries[i]; } }

        // The number of entries of a depth, and of those that came from the bootstrap
        public long DepthEntries(int depth) { return depthEntries[depth]; }
        public long DepthBootstrapEntries(int depth) { return depthBootstrapEntries[depth]; }

        // (after a pass) The large steps that the chains proposed join the pool, in the order of the chains; above the capacity the pool is
        // thinned by half, at random (by the seed of an entry), which leaves the entries uniform samples
        public void Merge(List<OnlinePoolEntry>[] batches)
        {
            int added = 0;
            for (int i = 0; i < batches.Length; ++i)
            {
                added += batches[i].Count;
            }
            if (added == 0)
            {
                return;
            }
            OnlinePoolEntry[] fresh = new OnlinePoolEntry[added];
            int at = 0;
            for (int i = 0; i < batches.Length; ++i)
            {
                batches[i].CopyTo(fresh, at);
                at += batches[i].Count;
                batches[i].Clear();
            }
            if (count + added > capacity)
            {
                Thin();
            }
            if (count + added > capacity)
            {
                // (the capacity is kept: the oldest of the fresh ones are not taken)
                added = capacity - count;
            }
            if (ordered)
            {
                ulong[] keys = new ulong[fresh.Length];
                for (int i = 0; i < fresh.Length; ++i)
                {
                    keys[i] = fresh[i].key;
                }
                Array.Sort(keys, fresh);
                int a = 0;
                int b = 0;
                int o = 0;
                while (a < count && b < added)
                {
                    if (fresh[b].key < entries[a].key)
                    {
                        scratch[o++] = fresh[b++];
                    }
                    else
                    {
                        scratch[o++] = entries[a++];
                    }
                }
                while (a < count)
                {
                    scratch[o++] = entries[a++];
                }
                while (b < added)
                {
                    scratch[o++] = fresh[b++];
                }
                OnlinePoolEntry[] swap = entries;
                entries = scratch;
                scratch = swap;
                count = o;
            }
            else
            {
                Array.Copy(fresh, 0, entries, count, added);
                count += added;
            }
            Count();
        }

        // OnlineBootstrapPool Private Methods
        private void Thin()
        {
            int kept = 0;
            for (int i = 0; i < count; ++i)
            {
                if ((MixBits(entries[i].seed ^ 0x5851F42D4C957F2DUL) & 1) == 0)
                {
                    entries[kept++] = entries[i];
                }
            }
            count = kept;
        }

        private void Count()
        {
            depthEntries = new long[depthCount];
            depthBootstrapEntries = new long[depthCount];
            for (int i = 0; i < count; ++i)
            {
                ++depthEntries[entries[i].depth];
                if (entries[i].bootstrap)
                {
                    ++depthBootstrapEntries[entries[i].depth];
                }
            }
        }

        // OnlineBootstrapPool Private Members
        private OnlinePoolEntry[] entries;
        private OnlinePoolEntry[] scratch;
        private int count;
        private readonly int capacity;
        private readonly int depthCount;
        private readonly bool ordered;
        private long[] depthEntries;
        private long[] depthBootstrapEntries;
    }

    // The options of "onlinemlt"
    public sealed class OnlineMLTOptions
    {
        public bool pool;
        public int poolMax = 1048576;
        public int poolInterval = 1;
        public Float reseedShare;
        public bool poolB = true;
        public Float defensive;
        public Float[] kernelScales;
        public Float imageSigma;
    }

    // OnlineMLTIntegrator Definition
    public sealed unsafe class OnlineMLTIntegrator : Integrator
    {
        // STAT_PERCENT("Integrator/Acceptance rate", acceptedMutations, totalMutations);
        [ThreadStatic] static long acceptedMutations, totalMutations;
        static StatRegisterer STATS_REG = new StatRegisterer((StatsAccumulator accum) =>
        {
            accum.ReportPercentage("Integrator/Acceptance rate", acceptedMutations, totalMutations);
            acceptedMutations = totalMutations = 0;
        });

        // OnlineMLTIntegrator Public Methods
        public OnlineMLTIntegrator(Camera camera, Primitive aggregate, List<Light> lights, int maxDepth,
                                   int nBootstrap, int nChains, int mutationsPerPixel, Float sigma,
                                   Float largeStepProbability, bool regularize, RayIntegrator volpath, PolarisedPathIntegrator.Sensor sensor,
                                   bool noiseImportance, int stages, Float noiseExponent, Float noiseEpsilon, int noiseBlurRadius, Float importanceRange,
                                   int noiseGroups, bool noiseRobust, Float stageGrowth, MLTStageKind[] schedule, Float tailExponent,
                                   Float tailStepProbability, Float mixturePilot, Float mixtureNoise, Float mixtureTail,
                                   MLTNoiseVariant noiseVariant, Float fireflyShare, Float noiseSigma, MLTChainStarts chainStarts,
                                   int progressiveFirstEpoch, string importanceMask, Float importanceMaskBlend, Float fireflyBoost, int fireflyGrow,
                                   ProductionPathIntegrator volumes, string importanceName, bool pathOutliers, int updateInterval,
                                   OnlineMLTOptions online)
            : base(aggregate, lights)
        {
            this.volumes = volumes;
            this.online = online;
            this.importanceRange = importanceRange;
            this.noiseGroups = Math.Max(2, noiseGroups);
            this.stageGrowth = stageGrowth;
            this.tailExponent = tailExponent;
            this.tailStepProbability = tailStepProbability;
            this.lightSampler = new PowerLightSampler(this.lights.ToArray(), new Allocator());
            this.camera = camera;
            this.maxDepth = maxDepth;
            this.nBootstrap = nBootstrap;
            this.chainStarts = chainStarts;
            if (noiseImportance)
            {
                NoiseAwareImportance noiseModel = new NoiseAwareImportance(1, mixturePilot, mixtureNoise, mixtureTail, fireflyBoost, fireflyGrow, importanceMask, importanceMaskBlend);
                noiseModel.NoiseExponent = noiseExponent; noiseModel.NoiseEpsilon = noiseEpsilon; noiseModel.NoiseBlurRadius = noiseBlurRadius;
                noiseModel.NoiseRobust = noiseRobust; noiseModel.NoiseVariant = noiseVariant;
                noiseModel.FireflyShare = fireflyShare; noiseModel.NoiseSigma = noiseSigma;
                noiseModel.Schedule = schedule; noiseModel.Stages = stages; noiseModel.ProgressiveStages = true;
                noiseModel.PathOutliers = pathOutliers;
                importanceModel = noiseModel;
            }
            else if (importanceName == "general")
            {
                importanceModel = new GeneralImportance(fireflyBoost, fireflyGrow, importanceMask, importanceMaskBlend);
            }
            else
            {
                importanceModel = new LuminanceImportance(fireflyBoost, fireflyGrow, importanceMask, importanceMaskBlend);
            }
            importanceModel.TailExponent = tailExponent;
            this.progressiveFirstEpoch = Math.Max(1, progressiveFirstEpoch);
            if (updateInterval > 0)
            {
                this.progressiveFirstEpoch = updateInterval;
                this.stageGrowth = 1;
            }
            this.nChains = nChains;
            this.mutationsPerPixel = mutationsPerPixel;
            this.sigma = sigma;
            this.largeStepProbability = largeStepProbability;
            this.regularize = regularize;
            if (volpath != null)
                this.evaluator = new VolPathPathEvaluator(volpath, camera);
            else
                this.evaluator = new BDPTPathEvaluator(this, camera, lightSampler, maxDepth, regularize, sensor);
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
            if (aov != null && double.IsFinite(factor))
            {
                camera.GetFilm().GetAovBuffer().CountSplat(pFilm);
                camera.GetFilm().GetAovBuffer().AddSplat(pFilm, aov, camera.GetFilm(), lambda, (Float)factor);
            }
            // (the sample is done: the pixel that the film jittered it to is not the pixel of the next one)
            SplatJitterMemory.Valid = false;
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

        static Float c(SampledSpectrum L, SampledWavelengths lambda) { return L.y(lambda); }
        static Point2i PI2(Point2f p) { return new Point2i((int)p.x, (int)p.y); }


        // OnlineMLTIntegrator Method Definitions
        public override void Render()
        {
            if (Options.recordPixelStatistics)
                StatsEnablePixelStats(camera.GetFilm().PixelBounds(),
                                      RemoveExtension(camera.GetFilm().GetFilename()));

            // Generate bootstrap samples; their luminances and positions are kept, since the importance of an epoch only weights them
            int nBootstrapSamples = nBootstrap * nDepths;
            Float[] bootstrapLuminance = new Float[nBootstrapSamples];
            Point2f[] bootstrapRaster = new Point2f[nBootstrapSamples];
            ThreadLocal<ScratchBuffer> threadScratchBuffers = new ThreadLocal<ScratchBuffer>(() => new ScratchBuffer());

            ProgressReporter progress = new ProgressReporter(nBootstrap, "Generating bootstrap paths", Options.quiet);
            ParallelFor(0, nBootstrap, (long start, long end) =>
            {
                ScratchBuffer buf = threadScratchBuffers.Get();
                for (long i = start; i < end; ++i)
                {
                    for (int depth = 0; depth < nDepths; ++depth)
                    {
                        int rngIndex = (int)(i * nDepths + depth);
                        MLTSampler sampler = MakeSampler(rngIndex, BootstrapSeed(rngIndex), rngIndex, largeStepProbability, false);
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

            // The bootstrap samples are the first entries of the pool, in the order of a Hilbert curve of their film positions
            Bounds2f filmBounds = camera.GetFilm().SampleBounds();
            OnlinePoolEntry[] initial = new OnlinePoolEntry[nBootstrapSamples];
            int[] order = new int[nBootstrapSamples];
            uint64_t[] hilbertKeys = new uint64_t[nBootstrapSamples];
            for (int i = 0; i < nBootstrapSamples; ++i)
            {
                hilbertKeys[i] = HilbertOf(bootstrapRaster[i], filmBounds);
                order[i] = i;
            }
            if (chainStarts == MLTChainStarts.Hilbert)
            {
                Array.Sort(hilbertKeys, order);
            }
            for (int j = 0; j < nBootstrapSamples; ++j)
            {
                int i = order[j];
                initial[j].luminance = bootstrapLuminance[i];
                initial[j].raster = bootstrapRaster[i];
                initial[j].seed = online.pool ? BootstrapSeed(i) : (ulong)i;
                initial[j].key = chainStarts == MLTChainStarts.Hilbert ? hilbertKeys[j] : 0;
                initial[j].depth = i % nDepths;
                initial[j].bootstrap = true;
            }
            pool = new OnlineBootstrapPool(initial, nDepths, online.poolMax, chainStarts == MLTChainStarts.Hilbert);

            if (Options.displayServer.Length != 0)
                ErrorExit("--display-server is not supported by Magi.");

            Film film = camera.GetFilm();
            MLTImportanceMap importance = importanceModel.CreateMap(film, importanceRange);
            importanceModel.PublishLayers(film, importance);
            Timer timer = new Timer();
            RecordGeometryAovs();
            int passes = RenderOnlinePasses(film, importance, threadScratchBuffers);

            ImageMetadata metadata = new ImageMetadata();
            metadata.renderTimeSeconds = (float)timer.ElapsedSeconds();
            camera.InitMetadata(metadata);
            metadata.samplesPerPixel = passes;
            if (passes > 0)
            {
                camera.GetFilm().WriteImage(metadata, (Float)1 / passes);
            }
        }

        // The seed of a bootstrap sample, and the sampler of a state: the seed makes its path again (without "onlinepool" the sampler is that of
        // mlt, made from the number of its random stream)
        static ulong BootstrapSeed(int index)
        {
            return MixBits(0x1000000000000000UL | (ulong)(uint)index);
        }

        MLTSampler MakeSampler(int rngIndex, ulong seed, long chainNumber, Float stepProbability, bool kernel = true)
        {
            MLTSampler sampler = new MLTSampler(mutationsPerPixel, rngIndex, sigma, stepProbability, TrackingStream.SampleStreams);
            if (kernel && online.imageSigma > 0)
            {
                sampler.ImageSigma = online.imageSigma;
            }
            if (kernel && online.kernelScales != null)
            {
                sampler.ScaleSet = online.kernelScales;
            }
            if (online.pool)
            {
                sampler.StartFromSeed(seed, (ulong)chainNumber);
            }
            return sampler;
        }

        static uint64_t HilbertOf(Point2f raster, Bounds2f filmBounds)
        {
            Float fx = (raster.x - filmBounds.pMin.x) / (filmBounds.pMax.x - filmBounds.pMin.x);
            Float fy = (raster.y - filmBounds.pMin.y) / (filmBounds.pMax.y - filmBounds.pMin.y);
            return HilbertKey(fx, fy);
        }

        // The importance of a state for a kind of chain: the importance model's, in a mixture with the uniform where "defensive" asks
        Float StateImportance(MLTImportanceMap importance, int kind, Float cValue, Point2f pRaster, Float[] rawIntegrals)
        {
            Float value = importanceModel.KindImportance(importance, kind, cValue, pRaster);
            if (online.defensive > 0)
            {
                value = (1 - online.defensive) * value + online.defensive * rawIntegrals[kind] / nDepths;
            }
            return value;
        }

        // The start tables of the kinds of chain from the pool, and the integral b of the importance of each: a state of a depth counts
        // 1 / (the entries of its depth), so that b is the sum over the depths of the mean weight of the depth (the bootstrap had the same
        // number of entries for every depth, the pool has not: the chains of a depth propose its large steps)
        void RebuildStarts(MLTImportanceMap importance, Float[] shares, Float[] kindB, Float[] kindRaw, AliasTable[] tables, double[][] cdfs)
        {
            int size = pool.Size;
            for (int k = 0; k < 3; ++k)
            {
                tables[k] = null;
                cdfs[k] = null;
                kindB[k] = 0;
                kindRaw[k] = 0;
                if (!(shares[k] > 0))
                {
                    continue;
                }
                Float[] weights = new Float[size];
                double[] depthSums = new double[nDepths];
                double[] depthBootstrapSums = new double[nDepths];
                for (int i = 0; i < size; ++i)
                {
                    OnlinePoolEntry entry = pool[i];
                    weights[i] = importanceModel.KindImportance(importance, k, entry.luminance, entry.raster);
                    depthSums[entry.depth] += weights[i];
                    if (entry.bootstrap)
                    {
                        depthBootstrapSums[entry.depth] += weights[i];
                    }
                }
                double integral = 0;
                if (Environment.GetEnvironmentVariable("ONLINEDBG") != null && k == 0)
                {
                    string line = "DBG b per depth (all|bootstrap|n|nb):";
                    for (int d = 0; d < nDepths; ++d)
                    {
                        line += StringPrintf(" [%d: %g | %g | %d | %d]", d, depthSums[d] / Math.Max(1, pool.DepthEntries(d)), depthBootstrapSums[d] / Math.Max(1, pool.DepthBootstrapEntries(d)), pool.DepthEntries(d), pool.DepthBootstrapEntries(d));
                    }
                    Console.WriteLine(line);
                }
                for (int d = 0; d < nDepths; ++d)
                {
                    if (online.poolB)
                    {
                        integral += pool.DepthEntries(d) > 0 ? depthSums[d] / pool.DepthEntries(d) : 0;
                    }
                    else
                    {
                        integral += pool.DepthBootstrapEntries(d) > 0 ? depthBootstrapSums[d] / pool.DepthBootstrapEntries(d) : 0;
                    }
                }
                if (integral == 0.0)
                {
                    ErrorExit("No light carrying paths found during bootstrap sampling! Are you trying to render a black image?");
                }
                kindB[k] = (Float)integral;
                kindRaw[k] = (Float)integral;
                // (the weights of the starts: the importance of the state, with the mixture, over the entries of its depth)
                Float[] startWeights = new Float[size];
                for (int i = 0; i < size; ++i)
                {
                    Float value = weights[i];
                    if (online.defensive > 0)
                    {
                        value = (1 - online.defensive) * value + online.defensive * kindRaw[k] / nDepths;
                    }
                    startWeights[i] = (Float)(value / (double)pool.DepthEntries(pool[i].depth));
                }
                if (chainStarts == MLTChainStarts.Hilbert)
                {
                    cdfs[k] = new double[size];
                    double running = 0;
                    for (int i = 0; i < size; ++i)
                    {
                        running += startWeights[i];
                        cdfs[k][i] = running;
                    }
                }
                else
                {
                    tables[k] = new AliasTable(new pstd.span<Float>(startWeights));
                }
            }
        }

        // The chains in passes, with the importance of the epochs of the noise aware importance (one epoch for the luminance). Chain starts come
        // from the pool: the bootstrap, and with "onlinepool" the large steps of the chains too. Returns the number of passes.
        static long dbgStarts, dbgMismatch;
        int RenderOnlinePasses(Film film, MLTImportanceMap importance, ThreadLocal<ScratchBuffer> threadScratchBuffers)
        {
            Point2i boundsMin = film.PixelBounds().pMin;
            Bounds2f filmBounds = film.SampleBounds();
            bool learns = importanceModel.LearnsNoise;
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
            List<OnlinePoolEntry>[] proposed = new List<OnlinePoolEntry>[nChains];
            for (int i = 0; i < nChains; ++i)
            {
                proposed[i] = new List<OnlinePoolEntry>();
            }
            int64_t passMutations = (int64_t)film.SampleBounds().Area();
            int64_t pixelArea = (int64_t)film.PixelBounds().Area();

            // The kinds: 0 pilot, 1 noise, 2 tail
            MLTStageKind[] kinds = { MLTStageKind.Pilot, MLTStageKind.Noise, MLTStageKind.Tail };
            Float[] kindShares = new Float[3];
            Float[] kindB = new Float[3];
            Float[] kindRaw = new Float[3];
            AliasTable[] kindTables = new AliasTable[3];
            double[][] kindCdfs = new double[3][];
            Float[] kindStepProbability = { largeStepProbability, largeStepProbability, tailStepProbability };
            Float reseedShare = ImportanceModel.ReseedChains ? 1 : online.reseedShare;

            RenderSession session = RenderSession.Begin(film, mutationsPerPixel);
            if (learns)
            {
                importanceModel.Declare(session);
            }
            ProgressReporter progressRender = new ProgressReporter(Options.haltSpp > 0 ? Options.haltSpp : mutationsPerPixel, "Rendering",
                                                                   Options.quiet || (Options.haltSpp == 0 && Options.haltTime > 0));
            int pass = 0;
            int epoch = 0;
            int epochStart = 0;
            int epochPasses = learns ? progressiveFirstEpoch : int.MaxValue;
            int plannedPasses = progressiveFirstEpoch;
            int lastRebuild = -1000000;
            MLTNoiseEstimate noise = null;
            while (session.NextPass(pass))
            {
                bool first = pass == epochStart;
                if (first)
                {
                    // The kinds of this epoch: the first one is the pilot, the others the mixture of the three
                    if (epoch == 0 || !learns)
                    {
                        kindShares[0] = 1;
                        kindShares[1] = 0;
                        kindShares[2] = 0;
                    }
                    else
                    {
                        importanceModel.GetShares(out kindShares[0], out kindShares[1], out kindShares[2]);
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
                if (first || (online.pool && pass - lastRebuild >= online.poolInterval))
                {
                    RebuildStarts(importance, kindShares, kindB, kindRaw, kindTables, kindCdfs);
                    lastRebuild = pass;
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

                    bool restart = first || ImportanceModel.ReseedChains;
                    if (!restart && reseedShare > 0)
                    {
                        // (a share of the chains start again from the pool in every pass: which ones is a function of the chain and the pass)
                        restart = (Float)(MixBits((ulong)(i + 1) * 0x9E3779B97F4A7C15UL ^ (ulong)(passCopy + 1) * 0xC2B2AE3D27D4EB4FUL) >> 40) * (1.0f / 16777216.0f) < reseedShare;
                    }
                    if (restart)
                    {
                        // Select the initial state from the pool, in proportion to the importance of the kind of the chain
                        rngs[i] = new RNG((uint64_t)(i + (int64_t)epochCopy * nChains + (ImportanceModel.ReseedChains ? passCopy * (int64_t)nChains * 7919 : 0)));
                        double startUniform = rngs[i].Uniform<double>();
                        int at = kindCdfs[kindIndex] != null ? SampleCumulative(kindCdfs[kindIndex], (i + startUniform) / nChains)
                                                             : kindTables[kindIndex].Sample(startUniform);
                        OnlinePoolEntry start = pool[at];
                        depths[i] = start.depth;
                        long chainNumber = passCopy * (long)nChains + i;
                        samplers[i] = MakeSampler(online.pool ? (int)(chainNumber & 0x3fffffff) : (int)start.seed, start.seed, chainNumber, kindStepProbability[kindIndex]);
                        LCurrents[i] = L(scratchBuffer, samplers[i], depths[i], out pCurrents[i], out lambdaCurrents[i], out aovCurrents[i]);
                        layerCurrents[i] = LightLayers.SampledLayer();
                        splitCurrents[i] = LightLayers.SampledSplit();
                        if (Environment.GetEnvironmentVariable("ONLINEDBG") != null)
                        {
                            Float cNow = c(LCurrents[i], lambdaCurrents[i]);
                            bool same = Math.Abs(cNow - start.luminance) <= 1e-3f * Math.Max(cNow, start.luminance);
                            Interlocked.Increment(ref dbgStarts);
                            if (!same)
                            {
                                Interlocked.Increment(ref dbgMismatch);
                                if (dbgMismatch < 8)
                                {
                                    Console.WriteLine(StringPrintf("DBG start mismatch depth %d bootstrap %d pool %f now %f", start.depth, start.bootstrap ? 1 : 0, start.luminance, cNow));
                                }
                            }
                        }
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
                        if (sampler.LargeStep)
                        {
                            if (learns)
                            {
                                importanceModel.NotePath(pProposed, cProposed, noiseCopy, boundsMin);
                            }
                            if (online.pool)
                            {
                                // A large step is a uniform sample of the paths of the depth, whether it is accepted or not
                                OnlinePoolEntry entry = new OnlinePoolEntry();
                                entry.luminance = cProposed;
                                entry.raster = pProposed;
                                entry.seed = sampler.PendingSeed;
                                entry.key = chainStarts == MLTChainStarts.Hilbert ? HilbertOf(pProposed, filmBounds) : 0;
                                entry.depth = depth;
                                entry.bootstrap = false;
                                proposed[i].Add(entry);
                            }
                        }
                        Float cCurrent = c(LCurrent, lambdaCurrent);
                        Float iProposed = StateImportance(importance, kindIndex, cProposed, pProposed, kindRaw);
                        Float iCurrent = StateImportance(importance, kindIndex, cCurrent, pCurrent, kindRaw);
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
                if (Environment.GetEnvironmentVariable("ONLINEDBG") != null)
                {
                    Console.WriteLine(StringPrintf("DBG pass %d starts %d mismatches %d", pass, dbgStarts, dbgMismatch));
                }
                if (online.pool && Environment.GetEnvironmentVariable("ONLINENOMERGE") == null)
                {
                    pool.Merge(proposed);
                }
                // (not in pbrt-v4) Progressive null-tracking media take the majorants that the lookups of the pass found
                if (TextureMedium.AnyProgressive())
                {
                    TextureMedium.EndProgressivePass();
                }
                session.PassDone(pass);
                progressRender.Update(1);

                if (!learns)
                {
                    continue;
                }
                importanceModel.Poll(session);
                bool paintedEnd = importanceModel.HasPending && pass - epochStart >= 2 && pass - epochStart < epochPasses;
                bool endedEarly = false;
                if (paintedEnd)
                {
                    epochPasses = pass - epochStart;
                    endedEarly = true;
                }
                if (pass - epochStart == epochPasses)
                {
                    // The epoch is over: the map of the next one from its noise
                    importanceModel.UpdateFromStage(importance, noise, epochPasses);
                    importanceModel.ApplyPending(session, importance);
                    importanceModel.PublishLayers(camera.GetFilm(), importance);
                    if (!Options.quiet)
                    {
                        Console.WriteLine(StringPrintf("epoch %d (%d passes): the firefly mask flags %d pixels, the pool has %d states", epoch + 1, epochPasses, importance.LastFlaggedPixels, pool.Size));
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

        public override string ToString()
        {
            return StringPrintf("[ OnlineMLTIntegrator camera: %s maxDepth: %d nBootstrap: %d nChains: %d mutationsPerPixel: %d sigma: %f " +
                                "largeStepProbability: %f lightSampler: %s regularize: %s ]",
                                camera, maxDepth, nBootstrap, nChains, mutationsPerPixel, sigma,
                                largeStepProbability, lightSampler, regularize);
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


        public static OnlineMLTIntegrator Create(ParameterDictionary parameters, Camera camera, Primitive aggregate,
                                                 List<Light> lights, FileLoc loc)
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
            Float largeStepProbability = parameters.GetOneFloat("largestepprobability", 0.3f);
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
                ErrorExit(loc, StringPrintf("%s: unknown \"pathestimator\" for \"onlinemlt\"; use \"bdpt\", \"volpath\", \"integralbdpt\" or \"integralvolpath\".", pathEstimator));
            // (not in pbrt-v4) "importance" "noise" follows Hoberock and Hart (2010): the chains visit the pixels in proportion to the
            // relative noise that the stages before measured, from "noisegroups" groups of chains, robust to fireflies ("noiserobust") and
            // denoised by a filter of radius "noiseblur" ("stages", "stagegrowth", "noiseexponent", "noiseepsilon", "importancerange");
            // "luminance" is the importance of pbrt. "writeimportance" saves the weights of the last stage next to the image.
            string importanceName = parameters.GetOneString("importance", "luminance");
            if (importanceName != "luminance" && importanceName != "general" && importanceName != "noise" && importanceName != "multistage" && importanceName != "mixture")
                ErrorExit(loc, StringPrintf("%s: unknown \"importance\" for \"onlinemlt\"; use \"general\", \"luminance\", \"noise\", \"multistage\" or \"mixture\".", importanceName));
            // "multistage" combines the stages: a pilot, then tail stages (c^"tailexponent" w from the plain variance, with the large
            // steps at "tailstepprobability") and noise stages alternate, the last one a noise stage. "stageschedule" gives the
            // stages by letters instead: p pilot, n noise, t tail, m mixture of the three with the probabilities "mixturepilot", "mixturenoise"
            // and "mixturetail" (the first is always the pilot), e.g. "pntn" or "pmm"; "importance" "mixture" is "pmmm".
            string scheduleText = parameters.GetOneString("stageschedule", "");
            int stageTotal = parameters.GetOneInt("stages", 4);
            // ("onlinemlt" renders the epochs of "progressivenoise" only, so the setting is read and has no other use)
            parameters.GetOneBool("progressivenoise", true);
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
            // (not in pbrt-v4) "noisevariant" (default "mask", with "noisegroups" 8, which had the steadiest error at equal time) makes the
            // variance of the noise and tail weights: "baseline" leaves the group that is farthest
            // from the median out of every pixel, "mask" only of the pixels that a firefly mask flags (the group above the median holds
            // more than "fireflyshare" of the pixel), "maskmax" is "mask" with the larger of the pooled and the denoised variance
            string noiseVariantName = parameters.GetOneString("noisevariant", "mask");
            MLTNoiseVariant noiseVariant = noiseVariantName == "mask" ? MLTNoiseVariant.Mask :
                                           (noiseVariantName == "maskmax" ? MLTNoiseVariant.MaskMax : (noiseVariantName == "perceptual" ? MLTNoiseVariant.Perceptual : (noiseVariantName == "perceptuallog" ? MLTNoiseVariant.PerceptualLog : MLTNoiseVariant.Baseline)));
            if (noiseVariantName != "baseline" && noiseVariantName != "mask" && noiseVariantName != "maskmax" && noiseVariantName != "perceptual" && noiseVariantName != "perceptuallog")
                ErrorExit(loc, StringPrintf("%s: unknown \"noisevariant\" for \"onlinemlt\"; use \"baseline\", \"mask\", \"maskmax\", \"perceptual\" or \"perceptuallog\".", noiseVariantName));
            // (not in pbrt-v4) "chainstarts" is "hilbert" (the default: systematic choice of the start states along a Hilbert curve of the film)
            // or "random" (pbrt's draw with the alias table)
            string chainStartsName = parameters.GetOneString("chainstarts", "hilbert");
            // (not in pbrt-v4) "importancemask" is an image of the film that the user paints (black: no extra samples, white: the most), and
            // "importancemaskblend" how much of the importance it takes (0: none, 0.5: half the mask and half a flat image, 1: only the mask)
            string importanceMask = parameters.GetOneString("importancemask", "");
            if (importanceMask != "")
                importanceMask = pbrt.ResolveFilename(importanceMask);
            if (chainStartsName != "random" && chainStartsName != "hilbert")
                ErrorExit(loc, StringPrintf("%s: unknown \"chainstarts\" for \"onlinemlt\"; use \"random\" or \"hilbert\".", chainStartsName));
            if (volpath is VolumePathSupport volpathSupport)
            {
                volpathSupport.MakeManifoldDeterministic();
            }
            if (volumes != null)
            {
                volumes.MakeManifoldDeterministic();
            }
            ImportanceModel.ReseedChains = parameters.GetOneBool("reseedchains", false);
            // (not in pbrt-v4) The options of "onlinemlt" (all off by default)
            OnlineMLTOptions online = new OnlineMLTOptions();
            online.pool = parameters.GetOneBool("onlinepool", false);
            online.poolMax = Math.Max(1024, parameters.GetOneInt("poolmax", 1048576));
            online.poolInterval = Math.Max(1, parameters.GetOneInt("poolinterval", 1));
            online.reseedShare = Math.Clamp(parameters.GetOneFloat("reseedshare", online.pool ? 0.1f : 0), 0, 1);
            online.poolB = parameters.GetOneBool("poolb", true);
            online.defensive = Math.Clamp(parameters.GetOneFloat("defensive", 0), 0, 0.95f);
            online.imageSigma = Math.Max(0, parameters.GetOneFloat("imagesigma", 0));
            string kernelName = parameters.GetOneString("kernel", "gaussian");
            if (kernelName == "multiscale")
            {
                int scaleCount = Math.Max(2, parameters.GetOneInt("kernelscales", 5));
                Float scaleRange = Math.Max(1.0001f, parameters.GetOneFloat("kernelrange", 16));
                online.kernelScales = new Float[scaleCount];
                for (int k = 0; k < scaleCount; ++k)
                {
                    online.kernelScales[k] = (Float)Math.Pow(scaleRange, (double)k / (scaleCount - 1) - 0.5);
                }
            }
            else if (kernelName != "gaussian")
                ErrorExit(loc, StringPrintf("%s: unknown \"kernel\" for \"onlinemlt\"; use \"gaussian\" or \"multiscale\".", kernelName));
            OnlineMLTIntegrator chains = new OnlineMLTIntegrator(camera, aggregate, lights, maxDepth, nBootstrap, (int)nChains,
                                     mutationsPerPixel, sigma, largeStepProbability, regularize, volpath, sensor,
                                     importanceName != "luminance" && importanceName != "general", schedule.Length,
                                     parameters.GetOneFloat("noiseexponent", 1), parameters.GetOneFloat("noiseepsilon", 0.05f),
                                     parameters.GetOneInt("noiseblur", 3), parameters.GetOneFloat("importancerange", 16),
                                     parameters.GetOneInt("noisegroups", 8),
                                     parameters.GetOneBool("noiserobust", true), parameters.GetOneFloat("stagegrowth", 2), schedule,
                                     parameters.GetOneFloat("tailexponent", 0.75f), parameters.GetOneFloat("tailstepprobability", 0.5f),
                                     parameters.GetOneFloat("mixturepilot", 0.2f), parameters.GetOneFloat("mixturenoise", 0.5f),
                                     parameters.GetOneFloat("mixturetail", 0.3f),
                                     noiseVariant, parameters.GetOneFloat("fireflyshare", 0.5f), parameters.GetOneFloat("noisesigma", 1),
                                     chainStartsName == "hilbert" ? MLTChainStarts.Hilbert : MLTChainStarts.Random,
                                     parameters.GetOneInt("progressivefirstepoch", 16),
                                     importanceMask, parameters.GetOneFloat("importancemaskblend", 0.5f),
                                     parameters.GetOneFloat("fireflyboost", 0), parameters.GetOneInt("fireflygrow", 2), volumes, importanceName,
                                     parameters.GetOneBool("pathoutliers", true), parameters.GetOneInt("updateinterval", 0), online);
            chains.importanceModel.SetLuminanceScale(Math.Clamp(parameters.GetOneFloat("luminancescale", 1), 0, 1));
            // (not in pbrt-v4) "integralbdpt": the weights of the strategies are the running sums of the subpaths, from "minpathlength" on
            if (pathEstimator == "integralbdpt")
            {
                chains.onlineMis = true;
                chains.minPathDepth = Math.Max(0, parameters.GetOneInt("minpathlength", 0));
            }
            return chains;
        }

        // OnlineMLTIntegrator Private Members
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
        MLTPathEvaluator evaluator;
        Camera camera;
        ImportanceModel importanceModel;
        OnlineMLTOptions online;
        OnlineBootstrapPool pool;

        bool regularize;
        LightSampler lightSampler;
        int maxDepth, nBootstrap;
        int mutationsPerPixel;
        Float sigma, largeStepProbability;
        int nChains;
        MLTChainStarts chainStarts;
        int progressiveFirstEpoch;
        int noiseGroups;
        Float importanceRange, stageGrowth, tailExponent, tailStepProbability;
    }
}
