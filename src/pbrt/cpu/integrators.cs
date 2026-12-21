// pbrt is Copyright(c) 1998-2020 Matt Pharr, Wenzel Jakob, and Greg Humphreys.
// The pbrt source code is licensed under the Apache License, Version 2.0.
// SPDX: Apache-2.0
// cpu/integrators.h / cpu/integrators.cpp
//
// Ported: Integrator, ImageTileIntegrator, RayIntegrator, Integrator::Create.
// NOT PORTED (for now): RandomWalk, SimplePath, Path, SimpleVolPath, AO, LightPath, BDPT, MLT,
// SPPM and Function integrators; Integrator::Create exits with an error for them.

using System;
using System.Collections.Generic;
using System.IO;
using PLight = pbrt.PolarisedLightSystem.Light;
using PAttenuation = pbrt.PolarisedLightSystem.Attenuation;

namespace pbrt
{

    // Integrator Definition
    public abstract unsafe class Integrator
    {
        // (not in pbrt-v4) "prodbidir": the production volumes of this integrator integrate the volumes of the paths of bdpt (the walks
        // call Volume.Integrate, the connections Volume.Transmittance); null for the integrators that track the media themselves
        public VolumePathSupport volumes;
        // (not in pbrt-v4) "integralbdpt": the weights of the strategies come from the running sums of the subpaths (Vertex.misSum, BDPT.ComputeMisSums)
        // and not from a pass over the vertices at each connection
        public bool onlineMis = false;
        // (not in pbrt-v4) "integralbdpt" with "footprint" (Yazici, Grittmann and Slusallek 2025, "Less can be more"): the connections of the light subpaths
        // of two or more vertices are skipped at the camera vertices that follow a scattering of a small footprint (BDPT.ComputeFootprint). The
        // strategies of one and no light vertex (the light samples and the hits of emitters) and the light tracing are always on, so every path has a strategy.
        public bool footprint = false;
        // (S_r of the paper, the scale of the radius of the footprint)
        public Float footprintScale = 2;
        // (not in pbrt-v4) "integralbdpt" with "proxytracing": proxy tracing (proxytracing.cs); null if it is off
        public ProxyTracer proxy;
        // (the strategy of proxy tracing for the paths L D S: its own tracer, with its own pool and statistics)
        public ProxyTracer proxyDiffuse;
        // (and for the paths L S S)
        public ProxyTracer proxyChain;
        // (the densities of the wavelengths along the last connection that TrSegments made through production volumes, relative to the hero's)
        [ThreadStatic] public static SampledSpectrum connectionR;

        // (not in pbrt-v4) The strategies of bdpt that are used: all of them, or those of a unidirectional path tracer (the
        // camera subpath's own hits of emitters, s = 0, and the light samples at its vertices, s = 1, with t >= 2)
        public bool unidirectionalStrategies = false;
        // (not in pbrt-v4) The most vertices of a camera subpath (the camera itself is the first) that the strategies of bdpt use: with 2 only
        // the light splat (t = 1) and the strategies of the first surface hit (t = 2) are used, with the light subpath walked to the full depth
        public int maxEyeVertices = int.MaxValue;

        // (not in pbrt-v4) The most camera vertices a strategy may have for a path: the camera, then the specular vertices that the eye walk goes
        // through, then maxEyeVertices - 1 vertices that are not specular (so that with 2 the eye walk ends at its first diffuse or glossy hit
        // and a glass or mirror in front of the camera is seen through). The path is the camera vertices 0 .. t - 1 and then the light vertices
        // s - 1 down to 0; the limit is a property of the path, so every strategy of the path gets the same one.
        public int EyeLimit(Vertex[] cameraVertices, int t, Vertex[] lightVertices, int s)
        {
            if (maxEyeVertices == int.MaxValue)
            {
                return int.MaxValue;
            }
            if (maxEyeVertices == 1)
            {
                return 1;
            }
            int found = 0;
            for (int k = 1; k < t; ++k)
            {
                if (!cameraVertices[k].delta && ++found == maxEyeVertices - 1)
                {
                    return k + 1;
                }
            }
            for (int m = s - 1; m >= 0; --m)
            {
                if (!lightVertices[m].delta && ++found == maxEyeVertices - 1)
                {
                    return t + (s - 1 - m) + 1;
                }
            }
            return int.MaxValue;
        }

        // (not in pbrt-v4) One-sample direction ("onesample"): each sample is either an eye sample (a camera subpath with a light sample at each of its
        // vertices and the emitters it hits: s <= 1, t >= 2), with this probability, or a light sample (a light subpath connected to the camera:
        // t = 1). The strategy of a path that was sampled is weighted by the balance heuristic over the densities of all the strategies, each
        // times the probability of choosing its technique, so that the estimate is f / sum(c p). Negative: off (bdpt).
        public Float eyeTechniqueProbability = -1;

        public Float StrategyProbability(int s, int t)
        {
            if (eyeTechniqueProbability < 0)
            {
                return 1;
            }
            return t == 1 ? 1 - eyeTechniqueProbability : eyeTechniqueProbability;
        }

        // (not in pbrt-v4, "mnee") A strategy whose connection is below the least path depth by its own vertices can still have a longer path through the chain of
        // the manifold (the strategy that connects a vertex to the light or to the camera): its estimate does the test with the path's own depth
        public bool ManifoldMayPassMinDepth(int s, int t, Camera camera)
        {
            return volumes != null && volumes.ManifoldEnabled && ((s == 1 && t >= 2));
        }

        public bool StrategyAllowed(int s, int t, int eyeLimit)
        {
            return t <= eyeLimit && StrategyAllowed(s, t);
        }

        // (not in pbrt-v4) "integralbdpt" and "integralvolpath": the least number of segments of a path that counts
        public int minPathDepth = 0;

        public bool StrategyAllowed(int s, int t)
        {
            if (eyeTechniqueProbability >= 0)
            {
                return t == 1 || s <= 1;
            }
            if (!unidirectionalStrategies)
            {
                return true;
            }
            return s <= 1 && t >= 2;
        }

        public bool Unoccluded(Interaction p0, Interaction p1)
        {
            if (!ThinCoatMaterial.anyInScene)
                return !IntersectP(p0.SpawnRayTo(p1), 1 - ShadowEpsilon);
            // (not in pbrt-v4) Thin coats stop only some of the shadow rays
            Ray ray = p0.SpawnRayTo(p1);
            while (true)
            {
                pstd.optional<ShapeIntersection> si = Intersect(ray, 1 - ShadowEpsilon);
                if (!si)
                    return true;
                if (ThinCoatMaterial.Blocks(si.value().intr, ray.d))
                    return false;
                ray = si.value().intr.SpawnRayTo(p1);
            }
        }

        public abstract void Render();

        // Integrator Utility Functions
        // STAT_COUNTER("Intersections/Regular ray intersection tests", nIntersectionTests);
        // STAT_COUNTER("Intersections/Shadow ray intersection tests", nShadowTests);
        [ThreadStatic] static long nIntersectionTests, nShadowTests;
        static StatRegisterer STATS_REG_ISECT = new StatRegisterer((StatsAccumulator accum) =>
        {
            accum.ReportCounter("Intersections/Regular ray intersection tests", nIntersectionTests);
            nIntersectionTests = 0;
            accum.ReportCounter("Intersections/Shadow ray intersection tests", nShadowTests);
            nShadowTests = 0;
        });

        // Integrator Method Definitions
        public pstd.optional<ShapeIntersection> Intersect(Ray ray, Float tMax = Infinity)
        {
            ++nIntersectionTests;
            DCHECK_NE(ray.d, new Vector3f(0, 0, 0));
            if (aggregate != null)
                return aggregate.Intersect(ray, tMax);
            else
                return default;
        }

        public bool IntersectP(Ray ray, Float tMax = Infinity)
        {
            ++nShadowTests;
            DCHECK_NE(ray.d, new Vector3f(0, 0, 0));
            if (aggregate != null)
                return aggregate.IntersectP(ray, tMax);
            else
                return false;
        }

        // (not in pbrt-v4) Russian roulette for the subpaths of BDPT and for the transmittance of its connections: the walk
        // stops with a probability that grows as its throughput drops below 1, and the transmittance estimate that has dropped
        // below 0.05 survives with probability 0.25 (as in the shadow rays of the volumetric path integrator)
        public bool russianRoulette = false;

        // (not in pbrt-v4) The context for sampling a light from a vertex: at a surface the point moves to the side of it that the
        // BSDF scatters to (shared by volpath's and bdpt's light samples)
        public static LightSampleContext LightContextAt(Interaction intr, bool onSurface, BxDFFlags flags)
        {
            if (!onSurface)
            {
                return new LightSampleContext(intr);
            }
            LightSampleContext ctx = new LightSampleContext(intr.AsSurface());
            // Try to nudge the light sampling position to correct side of the surface
            if (IsReflective(flags) && !IsTransmissive(flags))
            {
                ctx.pi = new Point3fi(intr.OffsetRayOrigin(intr.wo));
            }
            else if (IsTransmissive(flags) && !IsReflective(flags))
            {
                ctx.pi = new Point3fi(intr.OffsetRayOrigin(-intr.wo));
            }
            return ctx;
        }

        // (not in pbrt-v4) The transmittance of a connection: the volumes answer for each segment (the spectral factors of the null
        // collisions are theirs, in connectionR), and the medium that the connection ends in
        public SampledSpectrum TrSegments(Interaction p0, Interaction p1, BoundaryStack stack, SampledWavelengths lambda,
                                          out Medium endMedium, bool laterIsTarget)
        {
            return volumes.ConnectionTransmittance(p0, p1, stack, lambda, out connectionR, out endMedium, laterIsTarget);
        }

        // Integrator Public Methods
        public static Integrator Create(string name, ParameterDictionary parameters, Camera camera,
                                        Sampler sampler, Primitive aggregate, List<Light> lights,
                                        RGBColorSpace colorSpace, FileLoc loc)
        {
            // (not in pbrt-v4) Line sampling of the area lights, and of the distance in a medium (linesampling.cs), for every integrator
            LineSamplingOptions.Configure(parameters, aggregate, lights, loc);
            // (not in pbrt-v4) A part of the wavelengths of the film by what the lights emit (emitterwavelengths.cs), for every integrator
            EmitterWavelengthSampling.Configure(parameters, camera, lights, loc);
            // (Kulla 2017) Equal priorities that merge, and the probe ray that finds the volumes the camera is inside of
            MediumTracking.Configure(parameters, camera, aggregate, loc);
            Integrator integrator = null;
            // (not in pbrt-v4) Magi has four integrators: "volpath", "bdpt", "mlt" and "jrlt" (polarisation is an option of them)
            if (name == "volpath")
                integrator = ProductionPathIntegrator.Create(parameters, camera, sampler, aggregate, lights, loc);
            else if (name == "integralvolpath")
                integrator = IntegralVolPathIntegrator.Create(parameters, camera, sampler, aggregate, lights, loc);
            else if (name == "bdpt")
                integrator = BDPTIntegrator.CreateProduction(parameters, camera, sampler, aggregate, lights, loc);
            else if (name == "integralbdpt")
                integrator = IntegralBDPTIntegrator.Create(parameters, camera, sampler, aggregate, lights, loc);
            else if (name == "mlt")
                integrator = MLTIntegrator.Create(parameters, camera, aggregate, lights, loc);
            else if (name == "jrlt")
                integrator = MLTIntegrator.Create(parameters, camera, aggregate, lights, loc, name);
            else if (name == "emlt")
                integrator = EMLTIntegrator.Create(parameters, camera, aggregate, lights, loc);
            else if (name == "ejrlt")
                integrator = EMLTIntegrator.Create(parameters, camera, aggregate, lights, loc, "jrlt");
            else
                ErrorExit(loc, StringPrintf("%s: integrator type unknown. The integrators are \"volpath\", \"bdpt\", \"mlt\", \"jrlt\", \"emlt\" and \"ejrlt\".", name));

            if (integrator == null)
                ErrorExit(loc, StringPrintf("%s: unable to create integrator.", name));
            // (not in pbrt-v4) The order of the tiles of a pass and the noise aware importance of the pixels (pixelsampling.cs), for the integrators
            // that render pixel by pixel
            if (integrator is ImageTileIntegrator pixelIntegrator)
            {
                pixelIntegrator.pixelOptions = PixelSamplingOptions.Parse(parameters, camera, sampler, loc);
            }

            parameters.ReportUnused();
            return integrator;
        }

        public abstract override string ToString();

        // Integrator Public Members
        public Primitive aggregate;
        public List<Light> lights;
        public List<Light> infiniteLights = new List<Light>();

        // Integrator Protected Methods
        protected Integrator(Primitive aggregate, List<Light> lights)
        {
            this.aggregate = aggregate;
            this.lights = lights;
            // Integrator constructor implementation
            Bounds3f sceneBounds = aggregate != null ? aggregate.Bounds() : new Bounds3f();
            LOG_VERBOSE("Scene bounds %s", sceneBounds);
            foreach (Light light in lights)
            {
                light.Preprocess(sceneBounds);
                if (light.Type() == LightType.Infinite)
                    infiniteLights.Add(light);
            }
        }
    }

    // ImageTileIntegrator Definition
    public abstract unsafe class ImageTileIntegrator : Integrator
    {
        // (not in pbrt-v4, "smstiles") The pixel that the thread renders: the block of pixels that the prior of the seeds of specular manifold sampling is of
        public static Point2i CurrentPixel
        {
            get
            {
                return threadPixel;
            }
        }

        // (the stages of a pass that run before the pixels do, with the pixel that the prior of the seeds is of)
        protected static void SetCurrentPixel(Point2i pixel)
        {
            threadPixel = pixel;
        }

        // (not in pbrt-v4, "smsrestir") The light that a stage before the pass gives a pixel sample, with the wavelengths of the sample
        protected virtual SampledSpectrum ExtraRadiance(Point2i pPixel)
        {
            return new SampledSpectrum(0f);
        }

        // (not in pbrt-v4, "scgpis") Whether the integrator has the ensemble of the renewal memory models of the sparse convolution surfaces (scensemble.cs): the volume path tracer
        protected virtual bool AllowsGpisEnsemble()
        {
            return false;
        }

        // STAT_COUNTER("Integrator/Camera rays traced", nCameraRays);  (defined in integrators.cpp)
        [ThreadStatic] protected static long nCameraRays;
        static StatRegisterer STATS_REG_CAMRAYS = new StatRegisterer((StatsAccumulator accum) =>
        {
            accum.ReportCounter("Integrator/Camera rays traced", nCameraRays);
            nCameraRays = 0;
        });

        // (not in pbrt-v4) The geometry AOVs of an integrator that has no camera ray of a pixel (the light tracer), recorded before
        // the last image is written; the integrators with camera rays record them with the samples
        protected virtual void RecordGeometryAovs()
        {
        }

        // ImageTileIntegrator Public Methods
        public ImageTileIntegrator(Camera camera, Sampler sampler, Primitive aggregate,
                                   List<Light> lights)
            : base(aggregate, lights)
        {
            this.camera = camera;
            this.samplerPrototype = sampler;
        }

        [ThreadStatic] static Point2i threadPixel;
        [ThreadStatic] static int threadSampleIndex;

        public override void Render()
        {
            // Handle debugStart, if set
            if (Options.debugStart.Length != 0)
            {
                List<int> c = SplitStringToInts(Options.debugStart, ',');
                if (c.Count == 0)
                    ErrorExit(StringPrintf("Didn't find integer values after --debugstart: %s",
                                           Options.debugStart));
                if (c.Count != 3)
                    ErrorExit(StringPrintf("Didn't find three integer values after --debugstart: %s",
                                           Options.debugStart));

                Point2i pPixel = new Point2i(c[0], c[1]);
                int sampleIndex = c[2];

                ScratchBuffer scratchBuffer = new ScratchBuffer(65536);
                Sampler tileSampler = samplerPrototype.Clone(new Allocator());
                tileSampler.StartPixelSample(pPixel, sampleIndex);

                GpisRealizations.Begin(tileSampler, AllowsGpisEnsemble());
                try
                {
                    EvaluatePixelSample(pPixel, sampleIndex, tileSampler, scratchBuffer);
                }
                finally
                {
                    GpisRealizations.End();
                }

                return;
            }

            // (CheckCallbackScope is replaced by the try/catch in the tile loop below.)

            // Declare common variables for rendering image in tiles
            ThreadLocal<ScratchBuffer> scratchBuffers = new ThreadLocal<ScratchBuffer>(() => new ScratchBuffer());

            ThreadLocal<Sampler> samplers = new ThreadLocal<Sampler>(() => samplerPrototype.Clone());

            Bounds2i pixelBounds = camera.GetFilm().PixelBounds();
            int spp = samplerPrototype.SamplesPerPixel();
            // (not in pbrt-v4: the progress is that towards the sample count the render stops at, if it stops at one)
            int progressSpp = Options.haltSpp > 0 ? Options.haltSpp : spp;
            ProgressReporter progress = new ProgressReporter((int64_t)progressSpp * pixelBounds.Area(), "Rendering",
                                                             Options.quiet || (Options.haltSpp == 0 && Options.haltTime > 0));

            int waveStart = 0, waveEnd = 1, nextWaveSize = 1;

            if (Options.recordPixelStatistics)
                StatsEnablePixelStats(pixelBounds,
                                      RemoveExtension(camera.GetFilm().GetFilename()));
            // Handle MSE reference image, if provided
            Image referenceImage = null;
            StreamWriter mseOutFile = null;
            if (Options.mseReferenceImage.Length != 0)
            {
                ImageAndMetadata mse = Image.Read(Options.mseReferenceImage);
                referenceImage = mse.image;

                Bounds2i msePixelBounds =
                    mse.metadata.pixelBounds
                        ? mse.metadata.pixelBounds.value()
                        : new Bounds2i(new Point2i(0, 0), referenceImage.Resolution());
                if (!Inside(pixelBounds, msePixelBounds))
                    ErrorExit(StringPrintf("Output image pixel bounds %s aren't inside the MSE " +
                                           "image's pixel bounds %s.",
                                           pixelBounds, msePixelBounds));

                // Transform the pixelBounds of the image we're rendering to the
                // coordinate system with msePixelBounds.pMin at the origin, which
                // in turn gives us the section of the MSE image to crop. (This is
                // complicated by the fact that Image doesn't support pixel
                // bounds...)
                Bounds2i cropBounds = new Bounds2i(new Point2i(pixelBounds.pMin - msePixelBounds.pMin),
                                                   new Point2i(pixelBounds.pMax - msePixelBounds.pMin));
                referenceImage = referenceImage.Crop(cropBounds);
                CHECK_EQ(referenceImage.Resolution(), new Point2i(pixelBounds.Diagonal()));

                FileStream fs = FOpenWrite(Options.mseReferenceOutput);
                if (fs == null)
                    ErrorExit(StringPrintf("%s: %s", Options.mseReferenceOutput, "unable to open file"));
                mseOutFile = new StreamWriter(fs);
            }

            // Connect to display server if needed
            if (Options.displayServer.Length != 0)
                ErrorExit("--display-server is not supported by Magi.");

            // (not in pbrt-v4) Render image in passes of one sample a pixel, until the session says there are to be no more.
            // The sample of a pixel in a pass is the sample of that index, so a render that ends at _spp_ is the one of pbrt-v4's
            // waves. A thread takes the samples of a tile into a buffer of the film that it hands over at the end of the tile.
            Film film = camera.GetFilm();
            RenderSession session = RenderSession.Begin(film, spp);
            if (pixelOptions != null && pixelOptions.noise)
            {
                // (not in pbrt-v4) The noise aware importance of the pixels (pixelsampling.cs)
                pixelSampling = new PixelSampling(film, pixelOptions);
                session.DeclareNoiseAware(pixelOptions.luminanceScale);
            }
            int pass = 0;
            while (session.NextPass(pass))
            {
                // Render current pass's image tiles in parallel
                int passCopy = pass;
                PreparePass(passCopy);
                Action<Bounds2i> tileBody = (Bounds2i tileBounds) =>
                {
                    // Render image tile given by _tileBounds_
                    ScratchBuffer scratchBuffer = scratchBuffers.Get();
                    Sampler sampler = samplers.Get();
                    film.BeginTile(tileBounds);
                    try
                    {
                        foreach (Point2i pPixel in tileBounds)
                        {
                            StatsReportPixelStart(pPixel);
                            if (pixelSampling != null)
                            {
                                RenderPixelWithImportance(pPixel, passCopy, sampler, scratchBuffer);
                                StatsReportPixelEnd(pPixel);
                                continue;
                            }
                            threadPixel = pPixel;
                            // Render sample in pixel _pPixel_
                            threadSampleIndex = passCopy;
                            sampler.StartPixelSample(pPixel, passCopy);
                            // (a realization of the Gaussian process surfaces, new for each sample: gpisshape.cs)
                            GpisRealizations.Begin(sampler, AllowsGpisEnsemble());
                            try
                            {
                                EvaluatePixelSample(pPixel, passCopy, sampler, scratchBuffer);
                            }
                            finally
                            {
                                GpisRealizations.End();
                            }
                            scratchBuffer.Reset();

                            StatsReportPixelEnd(pPixel);
                        }
                    }
                    catch (Exception)
                    {
                        Console.Error.WriteLine(StringPrintf("Rendering failed at pixel (%d, %d) sample %d. Debug with " +
                                                             "\"--debugstart %d,%d,%d\"\n",
                                                             threadPixel.x, threadPixel.y, threadSampleIndex,
                                                             threadPixel.x, threadPixel.y, threadSampleIndex));
                        throw;
                    }
                    film.EndTile();
                    film.CountSamples(tileBounds.Area());
                    progress.Update(tileBounds.Area());
                };
                if (pixelOptions != null && pixelOptions.scatter)
                {
                    // (not in pbrt-v4) The tiles of the pass in a random order, so that the image fills in everywhere
                    List<Bounds2i> scatterTiles = ScatterTiles(pixelBounds, pixelOptions.tileSize, passCopy);
                    ParallelFor(0, scatterTiles.Count, (int tileIndex) =>
                    {
                        tileBody(scatterTiles[tileIndex]);
                    });
                }
                else
                {
                    ParallelFor2D(pixelBounds, tileBody);
                }
                ++pass;
                // (not in pbrt-v4) Progressive null-tracking media take the majorants that the lookups of the pass found
                if (TextureMedium.AnyProgressive())
                {
                    TextureMedium.EndProgressivePass();
                }
                session.PassDone(pass);
                if (pixelSampling != null)
                {
                    pixelSampling.EndPass(pass, session);
                }

                // Optionally write current image to disk, at the passes that ended pbrt-v4's waves
                if (pass == waveEnd)
                {
                    waveStart = waveEnd;
                    waveEnd = waveEnd + nextWaveSize;
                    if (referenceImage == null)
                        nextWaveSize = std.min(2 * nextWaveSize, 64);
                    if (Options.writePartialImages || referenceImage != null)
                    {
                        session.Flush();
                        LOG_VERBOSE("Writing image with spp = %d", waveStart);
                        ImageMetadata metadata = new ImageMetadata();
                        metadata.renderTimeSeconds = (float)progress.ElapsedSeconds();
                        metadata.samplesPerPixel = waveStart;
                        if (referenceImage != null)
                        {
                            ImageMetadata filmMetadata = new ImageMetadata();
                            Image filmImage =
                                camera.GetFilm().GetImage(filmMetadata, 1.0f / waveStart);
                            ImageChannelValues mse =
                                filmImage.MSE(filmImage.AllChannelsDesc(), referenceImage);
                            mseOutFile.Write(StringPrintf("%d, %.9g\n", waveStart, mse.Average()));
                            metadata.MSE = (float)mse.Average();
                            mseOutFile.Flush();
                        }
                        if (Options.writePartialImages)
                        {
                            camera.InitMetadata(metadata);
                            camera.GetFilm().WriteImage(metadata, 1.0f / waveStart);
                        }
                    }
                }
            }
            progress.Done();
            session.End();
            FinishRender();

            // Write the image
            if (pass > 0)
            {
                RecordGeometryAovs();
                LOG_VERBOSE("Writing image with spp = %d", pass);
                ImageMetadata metadata = new ImageMetadata();
                metadata.renderTimeSeconds = (float)progress.ElapsedSeconds();
                metadata.samplesPerPixel = pass;
                camera.InitMetadata(metadata);
                camera.GetFilm().WriteImage(metadata, 1.0f / pass);
            }

            if (mseOutFile != null)
                mseOutFile.Close();
            LOG_VERBOSE("Rendering finished");
        }

        // (not in pbrt-v4) The tiles of the film in a random order that the pass decides (pixelsampling.cs)
        static List<Bounds2i> ScatterTiles(Bounds2i bounds, int tileSize, int pass)
        {
            List<Bounds2i> tiles = new List<Bounds2i>();
            for (int y = bounds.pMin.y; y < bounds.pMax.y; y += tileSize)
            {
                for (int x = bounds.pMin.x; x < bounds.pMax.x; x += tileSize)
                {
                    tiles.Add(new Bounds2i(new Point2i(x, y), new Point2i(Math.Min(x + tileSize, bounds.pMax.x), Math.Min(y + tileSize, bounds.pMax.y))));
                }
            }
            Random random = new Random(pass * 7919 + 13);
            for (int i = tiles.Count - 1; i > 0; --i)
            {
                int j = random.Next(i + 1);
                Bounds2i swap = tiles[i];
                tiles[i] = tiles[j];
                tiles[j] = swap;
            }
            return tiles;
        }

        // (not in pbrt-v4) A pixel in a pass under the noise aware importance: it takes one sample or more, each weighted 1 / calls in the
        // film, so that the pass adds the mean of the samples and counts once.
        void RenderPixelWithImportance(Point2i pPixel, int pass, Sampler sampler, ScratchBuffer scratchBuffer)
        {
            int calls = pixelSampling.Calls(pPixel, pass);
            camera.GetFilm().GetAovBuffer()?.CountPixelSamples(pPixel, calls);
            threadPixel = pPixel;
            PixelSampling.Active = true;
            PixelSampling.WeightScale = 1.0f / calls;
            try
            {
                for (int call = 0; call < calls; ++call)
                {
                    threadSampleIndex = pass * PixelSampling.MaxCalls + call;
                    sampler.StartPixelSample(pPixel, threadSampleIndex);
                    GpisRealizations.Begin(sampler, AllowsGpisEnsemble());
                    try
                    {
                        EvaluatePixelSample(pPixel, threadSampleIndex, sampler, scratchBuffer);
                    }
                    finally
                    {
                        GpisRealizations.End();
                    }
                    scratchBuffer.Reset();
                }
            }
            finally
            {
                PixelSampling.Active = false;
            }
        }

        // (not in pbrt-v4) What an integrator does for a pass before its pixels are rendered (the light subpaths that proxy tracing keeps)
        protected virtual void PreparePass(int pass)
        {
        }

        // (not in pbrt-v4) What an integrator does when its passes are done (the report of proxy tracing)
        protected virtual void FinishRender()
        {
        }

        public abstract void EvaluatePixelSample(Point2i pPixel, int sampleIndex, Sampler sampler,
                                                 ScratchBuffer scratchBuffer);

        // ImageTileIntegrator Protected Members
        // (not in pbrt-v4) How the samples are spread over the film, null for pbrt-v4's passes, and the weights of the pixels of the render
        public PixelSamplingOptions pixelOptions;
        protected PixelSampling pixelSampling;
        protected Camera camera;
        protected Sampler samplerPrototype;
    }

    // RayIntegrator Definition
    public abstract unsafe class RayIntegrator : ImageTileIntegrator
    {
        // RayIntegrator Public Methods
        public RayIntegrator(Camera camera, Sampler sampler, Primitive aggregate,
                             List<Light> lights)
            : base(camera, sampler, aggregate, lights) { }

        public sealed override void EvaluatePixelSample(Point2i pPixel, int sampleIndex, Sampler sampler,
                                                        ScratchBuffer scratchBuffer)
        {
            // Sample wavelengths for the ray
            Float lu = sampler.Get1D();
            if (Options.disableWavelengthJitter)
                lu = 0.5f;
            SampledWavelengths lambda = camera.GetFilm().SampleWavelengths(lu);

            // Initialize _CameraSample_ for current sample
            Filter filter = camera.GetFilm().GetFilter();
            bool diffraction = camera.HasDiffraction();
            CameraSample cameraSample;
            if (diffraction)
            {
                // (not in pbrt-v4) The samples are splatted at their film point plus a sample of the point spread function of
                // diffraction, with the filter of the film, so the film point is uniform in the pixel
                cameraSample = new CameraSample();
                cameraSample.pFilm = Options.disablePixelJitter ? new Point2f(pPixel.x + 0.5f, pPixel.y + 0.5f)
                                                                : new Point2f(pPixel.x, pPixel.y) + (Vector2f)sampler.GetPixel2D();
                cameraSample.time = sampler.Get1D();
                cameraSample.pLens = sampler.Get2D();
                cameraSample.filterWeight = 1;
            }
            else
            {
                cameraSample = GetCameraSample(sampler, pPixel, filter);
            }

            // Generate camera ray for current sample
            pstd.optional<CameraRayDifferential> cameraRay =
                camera.GenerateRayDifferential(cameraSample, ref lambda);

            // Trace _cameraRay_ if valid
            SampledSpectrum L = new SampledSpectrum(0.0f);
            VisibleSurface visibleSurface = new VisibleSurface();
            // (not in pbrt-v4) The arbitrary output variables of the film (aov.cs)
            AovBuffer aovBuffer = camera.GetFilm().GetAovBuffer();
            if (aovBuffer != null)
            {
                visibleSurface.aov = aovBuffer.CreateSample();
            }
            if (cameraRay)
            {
                // Double check that the ray's direction is normalized.
                DCHECK_GT(Length(cameraRay.value().ray.d), (Float).999f);
                DCHECK_LT(Length(cameraRay.value().ray.d), (Float)1.001f);
                // Scale camera ray differentials based on image sampling rate
                Float rayDiffScale =
                    std.max<Float>(.125f, 1 / std.sqrt((Float)sampler.SamplesPerPixel()));
                if (!Options.disablePixelJitter)
                    cameraRay.Ref().ray.ScaleDifferentials(rayDiffScale);
                    // (not in pbrt-v4) What a width in pixels has to be divided by to be a width in these differentials
                    // (the wireframe texture, the feature lines)
                    Wireframe.differentialScale = rayDiffScale;

                ++nCameraRays;
                // Evaluate radiance along camera ray
                bool initializeVisibleSurface = camera.GetFilm().UsesVisibleSurface();
                AovSample.Current = visibleSurface.aov;
                bool aovFallback = visibleSurface.aov != null && !RecordsAovs();
                RayDifferential aovRay = aovFallback ? new RayDifferential(cameraRay.value().ray) : default;
                L = cameraRay.value().weight * Li(cameraRay.value().ray, ref lambda, sampler, scratchBuffer,
                                                  initializeVisibleSurface ? visibleSurface : null);
                L += cameraRay.value().weight * ExtraRadiance(pPixel);
                if (aovFallback)
                {
                    // An integrator that does not record the AOVs itself: the first visible surface is found here, and the Stokes
                    // vector is the radiance (S0)
                    RecordFirstSurface(visibleSurface, aovRay, lambda, scratchBuffer, pPixel, sampleIndex);
                    visibleSurface.aov.SetStokes(L, new SampledSpectrum(0.0f), new SampledSpectrum(0.0f), new SampledSpectrum(0.0f));
                }
                AovSample.Current = null;
                // (not in pbrt-v4) and what the sample has of the light layers
                LightLayers.Scale(cameraRay.value().weight);

                // Issue warning if unexpected radiance value is returned
                if (L.HasNaNs())
                {
                    LOG_ERROR("Not-a-number radiance value returned for pixel (%d, " +
                              "%d), sample %d. Setting to black.",
                              pPixel.x, pPixel.y, sampleIndex);
                    L = new SampledSpectrum(0.0f);
                    LightLayers.Clear();
                }
                else if (IsInf(L.y(lambda)))
                {
                    LOG_ERROR("Infinite radiance value returned for pixel (%d, %d), " +
                              "sample %d. Setting to black.",
                              pPixel.x, pPixel.y, sampleIndex);
                    L = new SampledSpectrum(0.0f);
                    LightLayers.Clear();
                }
            }
            else
            {
                NoCameraRay(cameraSample, ref lambda, sampler, scratchBuffer);
            }
            // (not in pbrt-v4) Under the noise aware importance of the pixels: the luminance of the sample is what the noise is measured of,
            // and the film weight of the sample is 1 / the number of samples of the pixel in the pass (pixelsampling.cs)
            Float pixelWeight = cameraSample.filterWeight;
            if (PixelSampling.Active)
            {
                pixelSampling.Record(pPixel, sampleIndex / PixelSampling.MaxCalls, L.y(lambda));
                pixelWeight *= PixelSampling.WeightScale;
            }
            // Add camera ray's contribution to image
            if (diffraction)
            {
                // (the splats of the point spread function are not split by light layer)
                LightLayers.Clear();
                AddCameraSplat(camera, cameraSample.pFilm, L, lambda, sampler);
                return;
            }

            camera.GetFilm().AddSample(pPixel, L, lambda, visibleSurface,
                                       pixelWeight);
        }

        // (not in pbrt-v4) Whether Li records the arbitrary output variables of the film (aov.cs) itself: the geometry of the first
        // visible surface, the light paths and the Stokes vector. The integrators that do not get the geometry and S0 from
        // RecordFirstSurface.
        protected virtual bool RecordsAovs() { return false; }

        // (not in pbrt-v4) Finds the first visible surface of a camera ray for the AOVs (the materials that bound a medium are
        // skipped), with a sampler of its own so that the samples of the integrator are not used
        void RecordFirstSurface(VisibleSurface visibleSurface, RayDifferential cameraRay, SampledWavelengths lambda,
                                ScratchBuffer scratchBuffer, Point2i pPixel, int sampleIndex)
        {
            IndependentSampler aovSampler = new IndependentSampler(1, 7);
            aovSampler.StartPixelSample(pPixel, sampleIndex);
            RayDifferential ray = cameraRay;
            for (int i = 0; i < 64; ++i)
            {
                pstd.optional<ShapeIntersection> si = Intersect(new Ray(ray));
                if (!si)
                {
                    return;
                }
                SurfaceInteraction isect = si.value().intr;
                BSDF bsdf = isect.GetBSDF(ray, ref lambda, camera, scratchBuffer, aovSampler);
                if (!bsdf)
                {
                    isect.SkipIntersection(ref ray, si.value().tHit);
                    continue;
                }
                AovCapture.Surface(visibleSurface, isect, bsdf, lambda, si.value().tHit);
                return;
            }
        }

        // (not in pbrt-v4) Adds the contribution L of the geometric image at the film point pFilm to the film: the contribution
        // of each wavelength of the sample goes to its own point, pFilm plus a sample of the point spread function of diffraction
        // of the camera at that wavelength (the contribution of a camera without diffraction goes to pFilm)
        protected static void AddCameraSplat(Camera camera, Point2f pFilm, SampledSpectrum L, SampledWavelengths lambda,
                                             Sampler sampler)
        {
            AddCameraSplat(camera, pFilm, L, lambda, sampler, 0);
        }

        // (the same, of light of one light layer)
        protected static void AddCameraSplat(Camera camera, Point2f pFilm, SampledSpectrum L, SampledWavelengths lambda,
                                             Sampler sampler, int layer)
        {
            if (PixelSampling.Active)
            {
                // (not in pbrt-v4) The light tracing splats of a pixel under the noise aware importance are the mean of its samples
                L = L * PixelSampling.WeightScale;
            }
            if (!camera.HasDiffraction())
            {
                camera.GetFilm().AddSplat(pFilm, L, lambda, layer);
                return;
            }

            for (int i = 0; i < pbrt.NSpectrumSamples; ++i)
            {
                // Each wavelength has random numbers of its own: with the same ones the displacements of the wavelengths would all
                // be in the same direction, a radial colour streak
                Float uSelect = sampler.Get1D();
                Float uCell = sampler.Get1D();
                Point2f uInCell = sampler.Get2D();
                if (L[i] == 0)
                {
                    continue;
                }

                SampledSpectrum component = new SampledSpectrum(0.0f);
                component[i] = L[i];
                camera.SampleDiffractionOffset(pFilm, lambda[i], uSelect, uCell, uInCell, out Vector2f offset);
                camera.GetFilm().AddSplat(pFilm + offset, component, lambda, layer);
            }
        }

        // (not in pbrt-v4) A sample for which the camera has no ray (a lens system loses part of the samples of the film): what an
        // integrator that also starts at the lights does with it. A bidirectional integrator has one light subpath per sample, and
        // a sample without a camera ray still has its light subpath and its connections to the camera.
        protected virtual void NoCameraRay(CameraSample cameraSample, ref SampledWavelengths lambda, Sampler sampler,
                                           ScratchBuffer scratchBuffer)
        {
        }

        public abstract SampledSpectrum Li(RayDifferential ray, ref SampledWavelengths lambda,
                                           Sampler sampler, ScratchBuffer scratchBuffer,
                                           VisibleSurface visibleSurface);
    }

    // VertexType Definition
    public enum VertexType { Camera, Light, Surface, Medium }

    // Types that are copied by value in C++ but are classes here (so "*target = value" copies the contents).
    public interface IAssignable<T>
    {
        T Clone();
        void Assign(T other);
    }

    // ScopedAssignment Definition
    // (a ref struct holding a reference in place of the C++ Type *target; "Type *target = nullptr" is the
    // default value and the C++ destructor is Dispose(), which is called explicitly in reverse order of
    // construction.)
    public ref struct ScopedAssignment<Type>
    {
        private static readonly bool assignable = typeof(IAssignable<Type>).IsAssignableFrom(typeof(Type));

        // ScopedAssignment Public Methods
        public ScopedAssignment(ref Type target, Type value)
        {
            this.target = ref target;
            backup = default;
            if (!System.Runtime.CompilerServices.Unsafe.IsNullRef(ref this.target))
            {
                backup = Get();
                Set(value);
            }
        }
        public void Dispose()
        {
            if (!System.Runtime.CompilerServices.Unsafe.IsNullRef(ref target))
                Set(backup);
        }

        private Type Get()
        {
            if (assignable)
                return ((IAssignable<Type>)target).Clone();
            return target;
        }
        private void Set(Type v)
        {
            if (assignable)
                ((IAssignable<Type>)target).Assign(v);
            else
                target = v;
        }

        private ref Type target;
        private Type backup;
    }

    // EndpointInteraction Definition
    public sealed unsafe class EndpointInteraction : Interaction
    {
        // (union { Camera camera; Light light; })
        public Camera camera;
        public Light light;

        // EndpointInteraction Public Methods
        public EndpointInteraction() : base() { light = null; }

        void CopyFrom(Interaction it)
        {
            pi = it.pi; time = it.time; wo = it.wo; n = it.n; uv = it.uv;
            mediumInterface = it.mediumInterface; medium = it.medium;
        }

        public EndpointInteraction(Interaction it, Camera camera) : base()
        {
            CopyFrom(it);
            this.camera = camera;
        }

        public EndpointInteraction(Camera camera, Ray ray) : base(ray.o, ray.time, (Medium)null)
        {
            this.camera = camera;
        }

        public EndpointInteraction(EndpointInteraction ei) : base()
        {
            CopyFrom(ei);
            camera = ei.camera;
            light = ei.light;
        }

        public EndpointInteraction(Light light, Interaction intr) : base()
        {
            CopyFrom(intr);
            this.light = light;
        }

        public EndpointInteraction(Light light, Ray r) : base(r.o, r.time, (Medium)null)
        {
            this.light = light;
        }

        public EndpointInteraction(Ray ray)
            : base(ray.o + ray.d, new Normal3f(-ray.d.x, -ray.d.y, -ray.d.z), ray.time, (Medium)null)
        {
            light = null;
        }
    }

    // BDPT Vertex Definition
    public sealed unsafe class Vertex : IAssignable<Vertex>
    {
        // Vertex Public Members
        public VertexType type;
        public SampledSpectrum beta;
        public EndpointInteraction ei;
        public MediumInteraction mi;
        public SurfaceInteraction si;
        public BSDF bsdf;
        public bool delta = false;
        public Float pdfFwd = 0, pdfRev = 0;
        // (not in pbrt-v4) The polarisation of the throughput on arrival at the vertex: a Mueller matrix from the camera for
        // a camera subpath, the Stokes vector of the light that has come from the light for a light subpath. Their first
        // elements are beta.
        public PAttenuation pbeta;
        public PLight plight;
        // (not in pbrt-v4) The media the path is inside of on arrival at the vertex; pbrt-v4 stores the medium in the Ray
        public BoundaryStack stack;
        // (not in pbrt-v4, prodbidir) The densities of the wavelengths along the subpath up to the vertex, relative to the hero's (the
        // r of the volumes that integrated it); whether the vertex is a point of a volume that gathers light by itself (the path is then a
        // path of the production path tracer alone, see PathWalk); where that volume gathered a share of the light that comes straight
        // from a light at the vertex, what weighs the rest
        public SampledSpectrum rProd = new SampledSpectrum(1.0f);
        public bool gathering = false;
        public VolumeDirectWeight direct;
        // (not in pbrt-v4, "integralbdpt") The running sum of the weights of the strategies that connect the vertices before this one, up to the
        // last two, whose reverse densities depend on the connection (see BDPT.ComputeMisSums)
        public Float misSum = 0;
        // (not in pbrt-v4, "integralbdpt" with "footprint") Whether the connections at this vertex of a camera subpath are skipped: the footprint of the
        // scattering at it or at an earlier vertex is too small (see BDPT.ComputeFootprint); once on, on for the later vertices
        public bool footprintOff = false;
        // (not in pbrt-v4, "integralbdpt" with "mnee") For the vertex of a light subpath that is a diffuse vertex after delta specular vertices that the manifold
        // next event estimation reaches from the other side: the density that the walk gave it over the density of the manifold (VolumePathSupport.AssignManifoldSlots);
        // 0 where the manifold has no strategy for the vertex
        public Float manifoldSlot = 0;
        // (not in pbrt-v4, "integralbdpt" with "mnee" and "sms") For the vertex that has a manifoldSlot: specular manifold sampling takes the connection of the
        // slot, the object of the vertex before it, the end of the chain and the point that the path has for it (the series of walks of the strategies that the
        // slot is a term of)
        public bool smsActive = false;
        public Float smsChooser = 1;
        // (the density with which the scattering at the vertex reaches the light through the chain, over the density of the sampler's connection
        // of that path, but for the density of the scattering itself; and the direction of the chain at the vertex. Set where the light has a surface.)
        public bool smsScatterKnown = false;
        public Float smsScatterBase = 0;
        public Vector3f smsFirstDirection;
        public ManifoldSurface smsCaster;
        public ManifoldEndpoint smsEndpoint;
        public Point3f[] smsFound;
        // (not in pbrt-v4, "integralbdpt" with "mnee") For the vertex of a camera subpath that is a vertex after delta specular vertices that the manifold next
        // event estimation reaches from the light side: the density that the walk gave it over the density of the chain (VolumePathSupport.AssignCameraSlots)
        public Float cameraSlot = 0;
        // (not in pbrt-v4, subsurface) The vertex is the exit point of a BSSRDF: the vertex before it on the camera subpath is the entry point, and the two
        // are not joined by a segment but by the profile (no strategy connects, or lets a light subpath sample, across it)
        public bool subsurfaceExit = false;
        // (not in pbrt-v4, subsurface) The vertex is on a subsurface material, whose light that leaves through the surface goes through its BSSRDF: a
        // connection scatters it by reflection alone
        public bool reflectOnly = false;

        // Vertex Public Methods
        public Vertex() { ei = new EndpointInteraction(); }

        public Vertex(VertexType type, EndpointInteraction ei, SampledSpectrum beta)
        {
            this.type = type; this.beta = beta; this.ei = ei;
            pbeta = new PAttenuation(beta); plight = new PLight(beta);
        }

        public Vertex(SurfaceInteraction si, BSDF bsdf, SampledSpectrum beta)
        {
            this.type = VertexType.Surface; this.beta = beta; this.si = si; this.bsdf = bsdf;
            pbeta = new PAttenuation(beta); plight = new PLight(beta);
        }

        public Vertex(MediumInteraction mi, SampledSpectrum beta)
        {
            this.type = VertexType.Medium; this.beta = beta; this.mi = mi; this.bsdf = mi.GetBSDF();
            pbeta = new PAttenuation(beta); plight = new PLight(beta);
        }

        // (C++ copies Vertex objects by value with memcpy)
        public void Assign(Vertex v)
        {
            type = v.type; beta = v.beta; ei = v.ei; mi = v.mi; si = v.si; bsdf = v.bsdf;
            delta = v.delta; pdfFwd = v.pdfFwd; pdfRev = v.pdfRev; stack = v.stack; pbeta = v.pbeta; plight = v.plight;
            rProd = v.rProd; gathering = v.gathering; direct = v.direct; misSum = v.misSum; footprintOff = v.footprintOff; manifoldSlot = v.manifoldSlot; smsActive = v.smsActive; smsChooser = v.smsChooser; smsCaster = v.smsCaster; smsEndpoint = v.smsEndpoint; smsFound = v.smsFound; cameraSlot = v.cameraSlot; subsurfaceExit = v.subsurfaceExit; reflectOnly = v.reflectOnly;
        }

        public Vertex Clone() { Vertex v = new Vertex(); v.Assign(this); return v; }

        public static Vertex CreateCamera(Camera camera, Ray ray, SampledSpectrum beta)
        {
            return new Vertex(VertexType.Camera, new EndpointInteraction(camera, ray), beta);
        }

        public static Vertex CreateCamera(Camera camera, Interaction it, SampledSpectrum beta)
        {
            return new Vertex(VertexType.Camera, new EndpointInteraction(it, camera), beta);
        }

        public static Vertex CreateLight(Light light, Ray ray, SampledSpectrum Le, Float pdf)
        {
            Vertex v = new Vertex(VertexType.Light, new EndpointInteraction(light, ray), Le);
            v.pdfFwd = pdf;
            return v;
        }

        public static Vertex CreateLight(Light light, Interaction intr, SampledSpectrum Le, Float pdf)
        {
            Vertex v = new Vertex(VertexType.Light, new EndpointInteraction(light, intr), Le);
            v.pdfFwd = pdf;
            return v;
        }

        public static Vertex CreateLight(EndpointInteraction ei, SampledSpectrum beta, Float pdf)
        {
            Vertex v = new Vertex(VertexType.Light, ei, beta);
            v.pdfFwd = pdf;
            return v;
        }

        public static Vertex CreateSurface(SurfaceInteraction si, BSDF bsdf, SampledSpectrum beta, Float pdf,
                                           Vertex prev)
        {
            Vertex v = new Vertex(si, bsdf, beta);
            v.pdfFwd = prev.ConvertDensity(pdf, v);
            return v;
        }

        public static Vertex CreateMedium(MediumInteraction mi, SampledSpectrum beta, Float pdf, Vertex prev)
        {
            Vertex v = new Vertex(mi, beta);
            v.pdfFwd = prev.ConvertDensity(pdf, v);
            return v;
        }

        public Interaction GetInteraction()
        {
            switch (type)
            {
            case VertexType.Medium:
                return mi;
            case VertexType.Surface:
                return si;
            default:
                return ei;
            }
        }

        public Point3f p() { return GetInteraction().p(); }

        public Float time() { return GetInteraction().time; }
        public Normal3f ng() { return GetInteraction().n; }
        public Normal3f ns()
        {
            if (type == VertexType.Surface)
                return si.shading.n;
            else
                return GetInteraction().n;
        }

        public bool IsOnSurface() { return ng() != new Normal3f(); }

        public SampledSpectrum f(Vertex next, TransportMode mode)
        {
            Vector3f wi = next.p() - p();
            if (LengthSquared(wi) == 0)
                return new SampledSpectrum(0.0f);
            wi = Normalize(wi);
            switch (type)
            {
            case VertexType.Surface:
                if (reflectOnly && Dot(si.shading.n, si.wo) * Dot(si.shading.n, wi) < 0)
                {
                    return new SampledSpectrum(0.0f);
                }
                return bsdf.f(si.wo, wi, mode);
            case VertexType.Medium:
                return bsdf.f(mi.wo, wi, mode);
            default:
                LOG_FATAL("Vertex::f(): Unimplemented");
                return new SampledSpectrum(0.0f);
            }
        }

        public bool IsConnectible()
        {
            switch (type)
            {
            case VertexType.Medium:
                return true;
            case VertexType.Light:
                return ei.light.Type() != LightType.DeltaDirection;
            case VertexType.Camera:
                return true;
            case VertexType.Surface:
                return IsNonSpecular(bsdf.Flags());
            }
            LOG_FATAL("Unhandled vertex type in IsConnectible()");
            return false;
        }

        public bool IsLight()
        {
            return type == VertexType.Light || (type == VertexType.Surface && si.areaLight != null);
        }

        public bool IsDeltaLight()
        {
            return type == VertexType.Light && ei.light != null && pbrt.IsDeltaLight(ei.light.Type());
        }

        public bool IsInfiniteLight()
        {
            return type == VertexType.Light &&
                   (ei.light == null || ei.light.Type() == LightType.Infinite ||
                    ei.light.Type() == LightType.DeltaDirection);
        }

        public SampledSpectrum Le(List<Light> infiniteLights, Vertex v, SampledWavelengths lambda)
        {
            if (!IsLight())
                return new SampledSpectrum(0.0f);
            Vector3f w = v.p() - p();
            if (LengthSquared(w) == 0)
                return new SampledSpectrum(0.0f);
            w = Normalize(w);
            if (IsInfiniteLight())
            {
                // Return emitted radiance for infinite light sources
                SampledSpectrum Le = new SampledSpectrum(0.0f);
                foreach (Light light in infiniteLights)
                    Le += light.Le(new Ray(p(), -w), lambda);
                return Le;
            }
            else if (si.areaLight != null)
                return si.areaLight.L(si.p(), si.n, si.uv, w, lambda, si.time);
            else
                return new SampledSpectrum(0.0f);
        }

        public override string ToString()
        {
            string s = "[ Vertex type: ";
            switch (type)
            {
            case VertexType.Camera: s += "camera"; break;
            case VertexType.Light: s += "light"; break;
            case VertexType.Surface: s += "surface"; break;
            case VertexType.Medium: s += "medium"; break;
            }
            s += StringPrintf(" connectible: %s p: %s ng: %s pdfFwd: %f pdfRev: %f beta: %s",
                              IsConnectible(), p(), ng(), pdfFwd, pdfRev, beta);
            switch (type)
            {
            case VertexType.Surface: s += "\n  bsdf: " + bsdf.ToString(); break;
            case VertexType.Medium: s += "\n  phase: " + mi.phase.ToString(); break;
            default: break;
            }
            s += " ]";
            return s;
        }

        public Float ConvertDensity(Float pdf, Vertex next)
        {
            // Return solid angle density if _next_ is an infinite area light
            if (next.IsInfiniteLight())
                return pdf;

            Vector3f w = next.p() - p();
            if (LengthSquared(w) == 0)
                return 0;
            Float invDist2 = 1 / LengthSquared(w);
            if (next.IsOnSurface())
                pdf *= AbsDot(next.ng(), w * std.sqrt(invDist2));
            return pdf * invDist2;
        }

        public Float PDF(Integrator integrator, Vertex prev, Vertex next)
        {
            if (type == VertexType.Light)
                return PDFLight(integrator, next);
            // Compute directions to preceding and next vertex
            Vector3f wn = next.p() - p();
            if (LengthSquared(wn) == 0)
                return 0;
            wn = Normalize(wn);
            Vector3f wp = default;
            if (prev != null)
            {
                wp = prev.p() - p();
                if (LengthSquared(wp) == 0)
                    return 0;
                wp = Normalize(wp);
            }
            else
                CHECK(type == VertexType.Camera);
            // (not in pbrt-v4, subsurface) The scattering at the exit point of a BSSRDF arrives from the profile and not from the vertex before it:
            // Sw is a function of the direction that leaves alone (si.wo is the normal)
            if (subsurfaceExit)
                wp = Normalize(si.wo);

            // Compute directional density depending on the vertex type
            Float pdf = 0, unused = 0;
            if (type == VertexType.Camera)
                ei.camera.PDF_We(new Ray(ei.SpawnRay(wn)), &unused, &pdf);
            else if (type == VertexType.Surface)
                pdf = bsdf.PDF(wp, wn);
            else if (type == VertexType.Medium)
                pdf = bsdf.PDF(wp, wn);
            else
                LOG_FATAL("Vertex::PDF(): Unimplemented");

            // Return probability per unit area at vertex _next_
            return ConvertDensity(pdf, next);
        }

        public Float PDFLight(Integrator integrator, Vertex v)
        {
            Vector3f w = v.p() - p();
            Float invDist2 = 1 / LengthSquared(w);
            w *= std.sqrt(invDist2);
            // Compute sampling density _pdf_ for light type
            Float pdf;
            if (IsInfiniteLight())
            {
                // Compute planar sampling density for infinite light sources
                Bounds3f sceneBounds = integrator.aggregate.Bounds();
                Point3f sceneCenter;
                Float sceneRadius;
                sceneBounds.BoundingSphere(&sceneCenter, &sceneRadius);
                pdf = 1 / (Pi * Sqr(sceneRadius));
            }
            else if (IsOnSurface())
            {
                // Compute sampling density at emissive surface
                if (type == VertexType.Light)
                    CHECK(ei.light is DiffuseAreaLight);
                Light light = (type == VertexType.Light) ? ei.light : si.areaLight;
                Float pdfPos, pdfDir;
                light.PDF_Le(GetInteraction(), w, &pdfPos, &pdfDir);
                pdf = pdfDir * invDist2;
            }
            else
            {
                // Compute sampling density for noninfinite light sources
                CHECK(type == VertexType.Light);
                CHECK(ei.light != null);
                Float pdfPos, pdfDir;
                ei.light.PDF_Le(new Ray(p(), w, time()), &pdfPos, &pdfDir);
                pdf = pdfDir * invDist2;
            }

            if (v.IsOnSurface())
                pdf *= AbsDot(v.ng(), w);
            return pdf;
        }

        public Float PDFLightOrigin(List<Light> infiniteLights, Vertex v, LightSampler lightSampler)
        {
            Vector3f w = v.p() - p();
            if (LengthSquared(w) == 0)
                return 0;
            w = Normalize(w);
            if (IsInfiniteLight())
            {
                // Return sampling density for infinite light sources
                return BDPT.InfiniteLightDensity(infiniteLights, lightSampler, w);
            }
            else
            {
                // Return sampling density for noninfinite light source
                Light light = (type == VertexType.Light) ? ei.light : si.areaLight;
                Float pdfPos, pdfDir, pdfChoice = lightSampler.PMF(light);
                if (IsOnSurface())
                    light.PDF_Le(GetInteraction(), w, &pdfPos, &pdfDir);
                else
                    light.PDF_Le(new Ray(p(), w, time()), &pdfPos, &pdfDir);
                return pdfPos * pdfChoice;
            }
        }
    }

    // (not in pbrt-v4) What the volumes that the camera subpaths of bdpt go through gather by themselves along the subpaths
    public sealed class BDPTVolumeSink
    {
        public BDPTVolumeSink(int maxDepth)
        {
            this.maxDepth = maxDepth;
        }

        public SampledSpectrum L = new SampledSpectrum(0.0f);
        // (the same light as polarised light, for polarised bdpt)
        public PLight Lp = PLight.Zero();
        public int maxDepth;
        // (not in pbrt-v4) What of L is the light of each layer but the default's, null with one layer
        public SampledSpectrum[] layered = LightLayers.Scene.Count > 1 ? new SampledSpectrum[LightLayers.Scene.Count] : null;

        // The layers of what the sink gathered go to the sample that is taken (LightLayers.Add), scaled by `scale`
        public void GiveToSample(SampledSpectrum scale)
        {
            if (layered == null)
            {
                return;
            }
            for (int i = 1; i < layered.Length; ++i)
            {
                if ((bool)layered[i])
                {
                    LightLayers.Add(i, layered[i] * scale);
                }
            }
        }
    }

    // BDPT Utility Functions
    public static unsafe class BDPT
    {
        public static int BufferIndex(int s, int t)
        {
            int above = s + t - 2;
            return s + above * (5 + above) / 2;
        }

        public static int GenerateCameraSubpath(Integrator integrator, RayDifferential ray,
                                                ref SampledWavelengths lambda, Sampler sampler,
                                                ScratchBuffer scratchBuffer, int maxDepth, Camera camera,
                                                Vertex[] path, bool regularize, bool polarised = false,
                                                BDPTVolumeSink volumeSink = null, int nonSpecularLimit = 0)
        {
            if (maxDepth == 0)
                return 0;
            SampledSpectrum beta = new SampledSpectrum(1.0f);
            // Generate first vertex on camera subpath and start random walk
            Float pdfPos, pdfDir;
            BoundaryStack stack = MediumTracking.StartAtCamera(camera);
            path[0] = Vertex.CreateCamera(camera, new Ray(ray), beta);
            path[0].stack = stack;
            camera.PDF_We(new Ray(ray), &pdfPos, &pdfDir);
            int cameraVertexCount = RandomWalk(integrator, ref lambda, ray, stack, sampler, camera, scratchBuffer, beta, pdfDir,
                                               maxDepth - 1, TransportMode.Radiance, path, 1, regularize, polarised,
                                               volumeSink, false, default, nonSpecularLimit) + 1;
            if (integrator.onlineMis)
                ComputeMisSums(path, cameraVertexCount, true, camera);
            if (integrator.footprint)
                ComputeFootprint(integrator, path, cameraVertexCount);
            return cameraVertexCount;
        }

        // (not in pbrt-v4, "integralbdpt" with "footprint") The footprint heuristic of Yazici, Grittmann and Slusallek: the probability that another sample from
        // the vertex before lands in the disc of radius r around the vertex y_i is about pi r^2 p(y_i | y_i-1) (p the density in area), with r = |y1 - y0|
        // tan(1 degree) S_r (y0 the camera, y1 its first hit). Where it is below one (p < 1000 / (S_r^2 |y1 - y0|^2)) the connections are skipped from there on.
        // The first hit is always on. A delta vertex has no footprint to test and a vertex of a medium has a density in volume, not in area (the paper has surfaces
        // only), so neither turns the connections off.
        public const Float FootprintDensityConstant = 1000;

        public static bool FootprintTurnsOff(Float areaDensity, Float distanceSquared, Float scale)
        {
            return areaDensity * scale * scale * distanceSquared < FootprintDensityConstant;
        }

        public static void ComputeFootprint(Integrator integrator, Vertex[] path, int count)
        {
            for (int v = 0; v < count; ++v)
            {
                path[v].footprintOff = false;
            }
            if (count < 3)
            {
                return;
            }
            Float distanceSquared = DistanceSquared(path[0].p(), path[1].p());
            bool off = false;
            for (int v = 2; v < count; ++v)
            {
                if (!off && path[v].type == VertexType.Surface && !path[v].delta && FootprintTurnsOff(path[v].pdfFwd, distanceSquared, integrator.footprintScale))
                {
                    off = true;
                }
                path[v].footprintOff = off;
            }
        }

        // (not in pbrt-v4, "integralbdpt") The running sums of the weights of the strategies of a subpath. The weight of a strategy is the
        // inverse of the sum, over all the strategies of the path, of the products of the ratios pdfRev / pdfFwd of the vertices from the vertex
        // where the strategy connects to the end of the subpath. The ratios of the last two vertices of the subpath depend on the connection;
        // those of the others do not, so what the vertices before them contribute is a sum that the walk can carry on: for the vertex k of a
        // camera subpath Z_k = allowed_(k-1) * c_(k-1) + ratio_(k-2) * Z_(k-1), for the vertex k of a light subpath Y_k = allowed_(k-1) + ratio_(k-2) *
        // Y_(k-1), where allowed_i is that the strategy that connects at the vertex i exists (neither it nor the vertex before it is specular, the
        // one before the light vertex being a delta light) and c_1 = 1 / splatScale (the splat of the camera). This is the role of the partial sums
        // dVCM and dVC of SmallUPBP's VertexCM: the weight of a connection costs a multiplication instead of a pass over the vertices.
        public static void ComputeMisSums(Vertex[] path, int count, bool fromCamera, Camera camera)
        {
            Film film = camera.GetFilm();
            Float splatScale = (Float)film.FullResolution().x * (Float)film.FullResolution().y / (Float)film.PixelBounds().Area();
            for (int v = 0; v < count; ++v)
            {
                path[v].misSum = 0;
            }
            if (fromCamera)
            {
                // (the camera vertex is vertex 0, the first vertex of the sum is 1)
                for (int k = 2; k < count; ++k)
                {
                    // (subsurface: no strategy has a light subpath that crosses the profile or connects at its entry point's other side, so the vertex
                    // at the exit point and the one after it have no strategies before them)
                    if (path[k].subsurfaceExit || path[k - 1].subsurfaceExit)
                    {
                        path[k].misSum = 0;
                        continue;
                    }
                    // (the strategy of the manifold that connects the vertex to the camera through the delta vertices before it takes the place of the one
                    // that they forbid; it splats as the strategy t = 1 does)
                    Float allowed = (!path[k - 1].delta && !path[k - 2].delta) ? (k - 1 == 1 ? 1 / splatScale : 1) : (!path[k - 1].delta ? path[k - 1].cameraSlot / splatScale : 0);
                    Float ratio = remap0(path[k - 2].pdfRev) / remap0(path[k - 2].pdfFwd);
                    path[k].misSum = allowed + ratio * path[k - 1].misSum;
                }
            }
            else
            {
                for (int k = 1; k < count; ++k)
                {
                    bool deltaBefore = k - 2 >= 0 ? path[k - 2].delta : path[0].IsDeltaLight();
                    // (the manifold's strategy takes the place of the one that the delta vertices before the vertex forbid)
                    Float allowed = (!path[k - 1].delta && !deltaBefore) ? 1 : path[k - 1].manifoldSlot;
                    Float ratio = k >= 2 ? remap0(path[k - 2].pdfRev) / remap0(path[k - 2].pdfFwd) : 0;
                    path[k].misSum = allowed + ratio * path[k - 1].misSum;
                }
            }
        }


        // (not in pbrt-v4) The Stokes vector of what the light at a vertex emits toward w, with the intensity `scalar`: lights are
        // unpolarised except the glowing surfaces (PolarisedEmission)
        public static PLight EmissionState(Vertex vertex, Vector3f w, SampledWavelengths lambda, SampledSpectrum scalar,
                                           List<Light> infiniteLights = null)
        {
            // (a ray that left the scene: the infinite lights, each with its share of the light there)
            if (infiniteLights != null && vertex.type == VertexType.Light && vertex.IsInfiniteLight() && (vertex.ei == null || vertex.ei.light == null))
            {
                SampledSpectrum total = new SampledSpectrum(0.0f);
                foreach (Light light in infiniteLights)
                    total += light.Le(new Ray(vertex.p(), -w), lambda);
                PLight state = PLight.Zero();
                foreach (Light light in infiniteLights)
                {
                    SampledSpectrum share = light.Le(new Ray(vertex.p(), -w), lambda);
                    for (int i = 0; i < NSpectrumSamples; ++i)
                        share[i] = total[i] != 0 ? scalar[i] * share[i] / total[i] : 0;
                    state += PolarisedEmission.AtInfinity(light, w, lambda, share);
                }
                return (bool)total ? state : new PLight(scalar);
            }
            // (a surface vertex gives its radiance by the point, as Vertex.Le asks for it)
            if (vertex.type == VertexType.Surface && vertex.si != null && vertex.si.areaLight != null)
                return PolarisedEmission.AtPoint(vertex.si.areaLight, vertex.si, w, lambda, scalar);
            if (vertex.type == VertexType.Light && vertex.ei != null && vertex.ei.light != null)
                return PolarisedEmission.AtPoint(vertex.ei.light, vertex.ei, w, lambda, scalar);
            return new PLight(scalar);
        }

        public static int GenerateLightSubpath(Integrator integrator, ref SampledWavelengths lambda,
                                               Sampler sampler, Camera camera, ScratchBuffer scratchBuffer,
                                               int maxDepth, Float time, LightSampler lightSampler,
                                               Vertex[] path, bool regularize, bool polarised = false)
        {
            // Generate light subpath and initialize _path_ vertices
            if (maxDepth == 0)
                return 0;
            // Sample initial ray for light subpath
            // Sample light for BDPT light subpath
            pstd.optional<SampledLight> sampledLight = lightSampler.Sample(sampler.Get1D());
            if (!sampledLight)
                return 0;
            Light light = sampledLight.value().light;
            Float lightSamplePDF = sampledLight.value().p;

            Point2f ul0 = sampler.Get2D();
            Point2f ul1 = sampler.Get2D();
            pstd.optional<LightLeSample> les = light.SampleLe(ul0, ul1, ref lambda, time);
            if (!les || les.value().pdfPos == 0 || les.value().pdfDir == 0 || !les.value().L)
                return 0;
            BoundaryStack stack = MediumTracking.StartAtLight(light, les.value().medium, les.value().ray.o);
            RayDifferential ray = new RayDifferential(les.value().ray);

            // Generate first vertex of light subpath
            Float p_l = lightSamplePDF * les.value().pdfPos;
            path[0] = les.value().intr ? Vertex.CreateLight(light, les.value().intr.value(), les.value().L, p_l)
                                       : Vertex.CreateLight(light, new Ray(ray), les.value().L, p_l);

            // Follow light subpath random walk
            SampledSpectrum beta = les.value().L * les.value().AbsCosTheta(ray.d) / (p_l * les.value().pdfDir);
            path[0].stack = stack;
            // (not in pbrt-v4) The Stokes vector of the emission along the first ray
            PLight emission = polarised ? EmissionState(path[0], ray.d, lambda, beta) : default;
            int nVertices = RandomWalk(integrator, ref lambda, ray, stack, sampler, camera, scratchBuffer, beta,
                                       les.value().pdfDir, maxDepth - 1, TransportMode.Importance, path, 1,
                                       regularize, polarised, null, polarised, emission);
            // Correct subpath sampling densities for infinite area lights
            if (path[0].IsInfiniteLight())
            {
                // Set spatial density of _path[1]_ for infinite area light
                if (nVertices > 0)
                {
                    path[1].pdfFwd = les.value().pdfPos;
                    if (path[1].IsOnSurface())
                        path[1].pdfFwd *= AbsDot(ray.d, path[1].ng());
                }

                // Set spatial density of _path[0]_ for infinite area light
                path[0].pdfFwd = InfiniteLightDensity(integrator.infiniteLights, lightSampler, ray.d);
            }

            if (integrator.volumes != null)
                integrator.volumes.AssignManifoldSlots(path, nVertices + 1, lambda, camera);
            if (integrator.onlineMis)
                ComputeMisSums(path, nVertices + 1, false, camera);
            return nVertices + 1;
        }

        // (C++ passes "path + 1": here the array plus the offset of the first vertex to fill.
        //  path[off - 1] is the predecessor, path[off + bounces] the current vertex.)
        public static int RandomWalk(Integrator integrator, ref SampledWavelengths lambdaRef, RayDifferential ray,
                                     BoundaryStack stack, Sampler sampler, Camera camera, ScratchBuffer scratchBuffer,
                                     SampledSpectrum beta, Float pdf, int maxDepth, TransportMode mode,
                                     Vertex[] path, int off, bool regularize, bool polarised = false,
                                     BDPTVolumeSink volumeSink = null, bool emissionPolarised = false,
                                     PLight emission = default, int nonSpecularLimit = 0)
        {
            if (maxDepth == 0)
                return 0;
            // (not in pbrt-v4) The polarisation of the throughput: pa for a camera subpath (Mueller matrix, applied to
            // what comes later), pl for a light subpath (Stokes vector). Each takes every factor of beta.
            bool fromCamera = mode == TransportMode.Radiance;
            WalkContext ctx = new WalkContext();
            ctx.integrator = integrator;
            ctx.lambda = lambdaRef;
            ctx.ray = ray;
            ctx.stack = stack;
            ctx.sampler = sampler;
            ctx.camera = camera;
            ctx.scratchBuffer = scratchBuffer;
            ctx.mode = mode;
            // (a light subpath starts with the Stokes vector of the emission: the light of a glowing surface is polarised)
            ctx.st = new PathState(beta, new PAttenuation(beta), emissionPolarised ? emission : new PLight(beta), fromCamera, polarised);
            if (integrator.volumes != null)
            {
                // (prodbidir) The volumes integrate the segments of the walk
                ctx.services = integrator.volumes.NewServices(sampler, stack, TrackingStream.Generator(Hash(ray.o, ray.d), Hash(sampler.Get1D())));
                ctx.volume = new VolumeContext();
                ctx.volume.lambda = lambdaRef;
                ctx.volume.time = ray.time;
                if (polarised)
                {
                    ctx.volume.polar = new PolarisedGather();
                }
            }
            BDPTWalkHook hook = new BDPTWalkHook(path, off, maxDepth, pdf, regularize, volumeSink);
            hook.nonSpecularLimit = nonSpecularLimit;
            try
            {
                // Follow random walk to initialize BDPT path vertices
                PathWalk.Run(ctx, hook);
                return hook.bounces;
            }
            finally
            {
                lambdaRef = ctx.lambda;
            }
        }

        // The vertices of a bdpt subpath, with their forward and reverse densities
        sealed class BDPTWalkHook : PathWalkHook
        {
            public BDPTWalkHook(Vertex[] path, int off, int maxDepth, Float pdfFwd, bool regularize,
                                BDPTVolumeSink volumeSink = null)
            {
                this.volumeSink = volumeSink;
                this.path = path;
                this.off = off;
                this.maxDepth = maxDepth;
                this.pdfFwd = pdfFwd;
                this.regularize = regularize;
            }

            public int bounces = 0;
            // (not in pbrt-v4) The walk ends at the vertex that is the nonSpecularLimit'th with a non-specular scattering (0: no limit); the
            // strategies of "adjoint" use no camera vertex after it (see Integrator.EyeLimit)
            public int nonSpecularLimit = 0;
            int nonSpecularCount = 0;
            Vertex[] path;
            int off, maxDepth, vIdx;
            Float pdfFwd;
            bool regularize;
            bool anyNonSpecularBounces = false;
            // (not in pbrt-v4) What the volumes gather by themselves along the camera subpath
            BDPTVolumeSink volumeSink;

            // What the volumes know about the segment that arrives at the new vertex goes to the vertex
            void StoreSegment(WalkContext ctx, int index)
            {
                if (ctx.volume != null)
                {
                    // (prodbidir) The densities of the wavelengths of the subpath up to here, and whether the volume gathers by itself
                    path[index].rProd = ctx.volume.r;
                    path[index].gathering = ctx.vertexGathering;
                    path[index].direct = ctx.vertexDirect;
                    ctx.vertexGathering = false;
                    ctx.vertexDirect = null;
                }
            }

            public override int Depth() { return bounces; }
            public override int MaxDepth() { return maxDepth; }

            // (prodbidir) What the volume gathered along the segment of a camera subpath is a path of its own: the throughput so far, the
            // volume's light (as polarised light through the Mueller matrix of the subpath so far)
            public override void OnVolumeGathered(WalkContext ctx, SampledSpectrum gathered, PLight polarised)
            {
                if (volumeSink == null)
                {
                    return;
                }
                volumeSink.L += ctx.st.beta * gathered;
                ctx.services.GiveToLayers(ctx.st.beta * gathered, volumeSink.layered);
                if (ctx.st.polarised)
                {
                    volumeSink.Lp += ctx.st.pa * polarised;
                }
            }

            public override bool BeginIteration(WalkContext ctx)
            {
                // Attempt to create the next subpath vertex in _path_
                if (!ctx.st.beta)
                    return false;
                // (not in pbrt-v4) Possibly terminate the subpath with Russian roulette. The vertices keep their densities:
                // the roulette changes the estimate and not the density that the MIS weights are made for.
                if (ctx.integrator.russianRoulette && bounces > 1 && ctx.st.beta.MaxComponentValue() < 1)
                {
                    Float q = std.max<Float>(0, 1 - ctx.st.beta.MaxComponentValue());
                    if (ctx.sampler.Get1D() < q)
                        return false;
                    ctx.st.SurviveRoulette(q);
                }
                vIdx = off + bounces;
                return true;
            }

            public override bool OnScatterVertex(WalkContext ctx, Medium medium, Point3f p, MediumProperties mp,
                                                 out MediumInteraction intr, out BSDF phaseBsdf)
            {
                // Record medium interaction in _path_ and compute forward density
                intr = new MediumInteraction(p, -ctx.ray.d, ctx.ray.time, medium, mp.phase);
                path[vIdx] = Vertex.CreateMedium(intr, ctx.st.beta, pdfFwd, path[vIdx - 1]);
                StoreSegment(ctx, vIdx);
                path[vIdx].stack = ctx.stack;
                path[vIdx].pbeta = ctx.st.pa;
                path[vIdx].plight = ctx.st.pl;
                phaseBsdf = path[vIdx].bsdf;
                return ++bounces < maxDepth;
            }

            public override void OnPhaseSampled(WalkContext ctx, MediumInteraction intr, Point3f p, BSDFSample ps)
            {
                // Update path state and previous path vertex after medium scattering
                pdfFwd = ps.pdf;
                ctx.ray = intr.SpawnRay(ps.wi);
                anyNonSpecularBounces = true;
                // (not in pbrt-v4, which takes the density of the sampled direction for both ways: that holds for a phase
                // function of the angle between the directions alone. The microflake phase functions have another density the
                // other way round, and Vertex.Pdf() asks them for it, so the weights of the strategies only sum to one if the
                // same is asked here.)
                path[vIdx - 1].pdfRev = path[vIdx].ConvertDensity(intr.phase.PDF(ps.wi, intr.wo), path[vIdx - 1]);
            }

            public override void OnEscape(WalkContext ctx)
            {
                // Capture escaped rays when tracing from the camera
                if (ctx.mode == TransportMode.Radiance)
                {
                    path[vIdx] = Vertex.CreateLight(new EndpointInteraction(new Ray(ctx.ray)), ctx.st.beta, pdfFwd);
                    StoreSegment(ctx, vIdx);
                    path[vIdx].pbeta = ctx.st.pa;
                    ++bounces;
                }
            }

            public override bool OnBSDF(WalkContext ctx, ShapeIntersection si, SurfaceInteraction isect, BSDF bsdf)
            {
                // Possibly regularize the BSDF
                if (regularize && anyNonSpecularBounces)
                {
                    bsdf.Regularize();
                }

                // Initialize _vertex_ with surface intersection information
                path[vIdx] = Vertex.CreateSurface(isect, bsdf, ctx.st.beta, pdfFwd, path[vIdx - 1]);
                path[vIdx].reflectOnly = isect.material != null && isect.material.HasSubsurfaceScattering();
                StoreSegment(ctx, vIdx);
                path[vIdx].stack = ctx.stack;
                path[vIdx].pbeta = ctx.st.pa;
                path[vIdx].plight = ctx.st.pl;
                return ++bounces < maxDepth;
            }

            // (not in pbrt-v4, subsurface) The exit point of a BSSRDF is the next vertex of the camera subpath, with the density of the point per unit
            // area as its density and the BSDF Sw
            public override bool OnSubsurfaceExit(WalkContext ctx, ShapeIntersection exit, SurfaceInteraction exitIntr, BSDF Sw, Float areaPdf)
            {
                vIdx = off + bounces;
                if (regularize)
                {
                    Sw.Regularize();
                }
                anyNonSpecularBounces = true;
                path[vIdx] = Vertex.CreateSurface(exitIntr, Sw, ctx.st.beta, areaPdf, path[vIdx - 1]);
                // (CreateSurface takes a density per solid angle: the density of the exit point is per unit area already)
                path[vIdx].pdfFwd = areaPdf;
                path[vIdx].subsurfaceExit = true;
                path[vIdx].reflectOnly = true;
                StoreSegment(ctx, vIdx);
                path[vIdx].stack = ctx.stack;
                path[vIdx].pbeta = ctx.st.pa;
                path[vIdx].plight = ctx.st.pl;
                return ++bounces < maxDepth;
            }

            public override bool NeedsReversePdf()
            {
                return true;
            }

            public override bool OnSurfaceScattered(WalkContext ctx, ShapeIntersection si, SurfaceInteraction isect, BSDF bsdf,
                                                    BSDFSample bs)
            {
                Vector3f wo = isect.wo;
                pdfFwd = bs.pdfIsProportional ? bsdf.PDF(wo, bs.wi, ctx.mode, BxDFReflTransFlags.All) : bs.pdf;
                anyNonSpecularBounces |= !bs.IsSpecular();
                // Compute path probabilities at surface vertex
                Float pdfRev = ctx.hasSampledPdfReverse ? ctx.sampledPdfReverse : bsdf.PDF(bs.wi, wo, !ctx.mode, BxDFReflTransFlags.All);
                if (bs.IsSpecular())
                {
                    path[vIdx].delta = true;
                    pdfRev = pdfFwd = 0;
                }
                path[vIdx - 1].pdfRev = path[vIdx].ConvertDensity(pdfRev, path[vIdx - 1]);
                if (nonSpecularLimit > 0 && !bs.IsSpecular() && ++nonSpecularCount >= nonSpecularLimit)
                {
                    return false;
                }
                return true;
            }
        }

        // (not in pbrt-v4) The geometry term of a connection without its transmittance
        static Float GeometryTerm(Vertex v0, Vertex v1)
        {
            Vector3f d = v0.p() - v1.p();
            Float g = 1 / LengthSquared(d);
            d *= std.sqrt(g);
            if (v0.IsOnSurface())
                g *= AbsDot(v0.ns(), d);
            if (v1.IsOnSurface())
                g *= AbsDot(v1.ns(), d);
            return g;
        }

        static Float remap0(Float f) { return f != 0 ? f : 1; }

        // (not in pbrt-v4, prodbidir) Whether a vertex of the path is a point of a volume that gathers light by itself (the vertices of the
        // camera subpath up to t and of the light subpath up to s; the vertex that a strategy samples is never one)
        public static bool PathGathers(Vertex[] lightVertices, int s, Vertex[] cameraVertices, int t)
        {
            for (int i = 0; i < t; ++i)
            {
                if (cameraVertices[i] != null && cameraVertices[i].gathering)
                {
                    return true;
                }
            }
            for (int i = 0; i < s; ++i)
            {
                if (lightVertices[i] != null && lightVertices[i].gathering)
                {
                    return true;
                }
            }
            return false;
        }

        // (not in pbrt-v4) The environment variable MAGI_CHECK_ONLINE_MIS makes every online sum be compared with the sum of the pass over the vertices
        static readonly bool MisCheck = System.Environment.GetEnvironmentVariable("MAGI_CHECK_ONLINE_MIS") != null;
        static long misChecked, misMismatched;
        static readonly bool misSummaryHook = MisCheck ? RegisterMisSummary() : false;
        static bool RegisterMisSummary()
        {
            AppDomain.CurrentDomain.ProcessExit += (object sender, EventArgs e) =>
            {
                Console.Error.WriteLine(StringPrintf("online MIS: %d sums checked, %d mismatched", misChecked, misMismatched));
            };
            return true;
        }
        [ThreadStatic] static bool forceFullMis;
        static void CheckOnlineMis(Integrator integrator, Camera camera, Vertex[] lightVertices, Vertex[] cameraVertices, Vertex sampled, int s, int t,
                                   LightSampler lightSampler, Float online)
        {
            Float full;
            forceFullMis = true;
            try
            {
                MISSum(integrator, camera, lightVertices, cameraVertices, sampled, s, t, lightSampler, out full);
            }
            finally
            {
                forceFullMis = false;
            }
            long checkedNow = System.Threading.Interlocked.Increment(ref misChecked);
            if (Math.Abs(full - online) > 1e-3f * Math.Max(Math.Abs(full), 1e-6f))
            {
                long bad = System.Threading.Interlocked.Increment(ref misMismatched);
                if (bad <= 20)
                {
                    Console.Error.WriteLine(StringPrintf("online MIS mismatch (s=%d t=%d): online %g full %g (%d of %d)", s, t, online, full, bad, checkedNow));
                }
            }
        }

        // (not in pbrt-v4, "mnee") The weight of the strategy that connects the camera vertex x0 to the light through the chain that the manifold found
        // (s = 1): the strategies that the path has besides it are those whose light subpath reaches x0 through the chain (the light, the delta
        // vertices, x0 and the vertices after it, as many as the strategy has) and connects at an edge before x0. The density of x0 in them is the density
        // of the chain (`density`), the reverse density of the vertex before x0 is that of the scattering at x0 arriving along the chain.
        // (not in pbrt-v4, "integralbdpt" with "sms") The factor of the series of walks of specular manifold sampling (VolumePathSupport.SmsSeries) for a strategy: the
        // share of the series is the weight times the term of the manifold in its sum (the manifold strategy at the vertex before the specular vertex: 1 for
        // the strategy itself, the ratio of the densities for the camera subpath that hits the light, the term of the slot for a light subpath)
        static Float SpecularManifoldSeries(Integrator integrator, SampledWavelengths lambda, Vertex[] lightVertices, Vertex[] cameraVertices, int s, int t,
                                            Float manifoldDensity, Float manifoldUnidirectional, Float misWeight)
        {
            VolumePathSupport volumes = integrator.volumes;
            if (s == 1 && manifoldDensity > 0)
            {
                return volumes.SmsEyeSeries(cameraVertices[t - 1], misWeight, lambda);
            }
            if (s == 0 && manifoldUnidirectional > 0)
            {
                return volumes.SmsHitSeries(cameraVertices[VolumePathSupport.unidirectionalIndex], manifoldUnidirectional * misWeight, lambda);
            }
            if (s >= 3 && misSlotTerm > 0)
            {
                // (the vertex of the light subpath that the connection of the sampler reaches from the camera subpath)
                for (int i = 2; i < s; ++i)
                {
                    if (lightVertices[i].smsActive && lightVertices[i].manifoldSlot > 0)
                    {
                        return volumes.SmsSlotSeries(lightVertices[i], misSlotTerm * misWeight, lambda);
                    }
                }
            }
            return 1;
        }

        public static Float MISWeightManifoldEye(Integrator integrator, Camera camera, Vertex[] cameraVertices, int t, Float density, Float scatterRatio, Light light,
                                                 SurfaceInteraction firstSurface, Float chooser, bool lightSubpaths)
        {
            Film film = camera.GetFilm();
            Float splatScale = (Float)film.FullResolution().x * (Float)film.FullResolution().y / (Float)film.PixelBounds().Area();
            int k = t - 1;
            Vertex pt = cameraVertices[k];
            Float ratioLast = density / remap0(pt.pdfFwd);
            // (the strategy of the light side manifold, that reaches the vertex through the chain after the delta vertices before it, takes the place of the one
            // that they forbid)
            Float allowedLast = k >= 1 && !pt.delta && !cameraVertices[k - 1].delta && !pt.subsurfaceExit ? (k == 1 ? 1 / splatScale : 1)
                              : (k >= 2 && !pt.delta && !pt.subsurfaceExit ? pt.cameraSlot / splatScale : 0);
            Float cameraSum = allowedLast;
            if (k >= 2)
            {
                Vertex first = Vertex.CreateLight(new EndpointInteraction(light, firstSurface), new SampledSpectrum(1.0f), 0);
                Vertex ptMinus = cameraVertices[k - 1];
                Float reverse = pt.PDF(integrator, first, ptMinus);
                cameraSum += remap0(reverse) / remap0(ptMinus.pdfFwd) * pt.misSum;
            }
            // ("sms") The connection chose its object with the probability `chooser`: the density of the strategy has it, the others are over it
            Float sum = 1 + ((lightSubpaths ? ratioLast * cameraSum : 0) + scatterRatio) / chooser;
            return sum > 0 ? 1 / sum : 0;
        }

        public static Float MISWeight(Integrator integrator, Camera camera, Vertex[] lightVertices,
                                      Vertex[] cameraVertices, Vertex sampled, int s, int t,
                                      LightSampler lightSampler)
        {
            if (!MISSum(integrator, camera, lightVertices, cameraVertices, sampled, s, t, lightSampler, out Float sum))
                return 1 / integrator.StrategyProbability(s, t);
            return sum > 0 ? 1 / sum : 0;
        }

        // (not in pbrt-v4) The sum of the probabilities of the path under all the strategies, relative to the sample's strategy
        // (the weight of MISWeight is its inverse); false if the weight is one.
        // (not in pbrt-v4, "integralbdpt" with "mnee") The connection of the light side manifold (s vertices of the light subpath, the chain, the camera) has the
        // density `qsReverse` for the last vertex of the light subpath (the density with which a camera subpath reaches it through the chain) and the
        // vertex `standIn` (the surface of the chain next to it) for the vertex before it
        // (specular manifold sampling) The terms of the sum that the manifold strategies of the slots with a series are: the weight is 1 / (A + B p_k), B the
        // sum of these and p_k the probability of the series, and the share of the series is B over the sum
        [ThreadStatic] public static Float misSlotTerm;

        public static bool MISSum(Integrator integrator, Camera camera, Vertex[] lightVertices,
                                  Vertex[] cameraVertices, Vertex sampled, int s, int t,
                                  LightSampler lightSampler, out Float sumOut, Float qsReverse = -1, Vertex standIn = null)
        {
            sumOut = default;
            misSlotTerm = 0;
            if (s + t == 2 && qsReverse < 0)
                return false;
            Float sumRi = 0;
            // (not in pbrt-v4, prodbidir) A path with a point of a volume that gathers light by itself is the production path tracer's: it has
            // the strategies s <= 1 only
            bool gathers = PathGathers(lightVertices, s, cameraVertices, t);
            // (not in pbrt-v4, "integralbdpt" with "proxytracing") Whether the path is one of the strategy of proxy tracing, and what it has for the density of
            // its vertex S: found before the connection vertices are changed for the strategy
            Float proxyDensity = 0;
            int proxySIndex = -1, proxyLightIndex = -1;
            if (integrator.proxy != null)
            {
                proxyDensity = integrator.proxy.EffectiveDensity(lightVertices, s, cameraVertices, t, sampled, out proxySIndex, out proxyLightIndex);
            }
            // (the strategy for the paths L D S is another one, with the paths of its own)
            Float proxyDiffuseDensity = 0;
            int proxyDiffuseSIndex = -1, proxyDiffuseLightIndex = -1;
            if (integrator.proxyDiffuse != null)
            {
                proxyDiffuseDensity = integrator.proxyDiffuse.EffectiveDensity(lightVertices, s, cameraVertices, t, sampled, out proxyDiffuseSIndex, out proxyDiffuseLightIndex);
            }
            Float proxyChainDensity = 0;
            int proxyChainSIndex = -1, proxyChainLightIndex = -1;
            if (integrator.proxyChain != null)
            {
                proxyChainDensity = integrator.proxyChain.EffectiveDensity(lightVertices, s, cameraVertices, t, sampled, out proxyChainSIndex, out proxyChainLightIndex);
            }

            // Temporarily update vertex properties for current strategy
            // Look up connection vertices and their predecessors
            Vertex qs = s > 0 ? lightVertices[s - 1] : null,
                   pt = t > 0 ? cameraVertices[t - 1] : null,
                   qsMinus = s > 1 ? lightVertices[s - 2] : null,
                   ptMinus = t > 1 ? cameraVertices[t - 2] : null;

            // Update sampled vertex for $s=1$ or $t=1$ strategy
            ScopedAssignment<Vertex> a1 = default;
            // Mark connection vertices as non-degenerate
            ScopedAssignment<bool> a2 = default, a3 = default;
            // Update reverse density of vertex $\pt{}_{t-1}$
            ScopedAssignment<Float> a4 = default;
            // Update reverse density of vertex $\pt{}_{t-2}$
            ScopedAssignment<Float> a5 = default;
            // Update reverse density of vertices $\pq{}_{s-1}$ and $\pq{}_{s-2}$
            ScopedAssignment<Float> a6 = default;
            ScopedAssignment<Float> a7 = default;
            try
            {
                // (not in pbrt-v4) The strategy s = 1, t = 1 samples the camera: its sampled vertex is the camera vertex
                if (t == 1)
                    a1 = new ScopedAssignment<Vertex>(ref cameraVertices[t - 1], sampled);
                else if (s == 1)
                    a1 = new ScopedAssignment<Vertex>(ref lightVertices[s - 1], sampled);

                if (pt != null)
                    a2 = new ScopedAssignment<bool>(ref pt.delta, false);
                if (qs != null)
                    a3 = new ScopedAssignment<bool>(ref qs.delta, false);

                if (pt != null)
                    a4 = new ScopedAssignment<Float>(ref pt.pdfRev,
                        s > 0 ? qs.PDF(integrator, qsMinus, pt)
                              : pt.PDFLightOrigin(integrator.infiniteLights, ptMinus, lightSampler));

                if (ptMinus != null)
                    a5 = new ScopedAssignment<Float>(ref ptMinus.pdfRev,
                        s > 0 ? pt.PDF(integrator, qs, ptMinus) : pt.PDFLight(integrator, ptMinus));

                if (qs != null)
                    a6 = new ScopedAssignment<Float>(ref qs.pdfRev, qsReverse >= 0 ? qsReverse : pt.PDF(integrator, ptMinus, qs));
                if (qsMinus != null)
                    a7 = new ScopedAssignment<Float>(ref qsMinus.pdfRev, qs.PDF(integrator, standIn != null ? standIn : pt, qsMinus));

                Film film = camera.GetFilm();
                Float splatScale = (Float)film.FullResolution().x * (Float)film.FullResolution().y /
                                   (Float)film.PixelBounds().Area();
                int eyeLimit = integrator.EyeLimit(cameraVertices, t, lightVertices, s);

                // (the spectral factors of the media are the volumes' (VolumeContext.r), and divide the connection)
                Float sum = integrator.StrategyProbability(s, t);

                if (integrator.onlineMis && !integrator.footprint && !forceFullMis && !gathers && !(integrator.volumes != null && integrator.volumes.SpecularManifoldSampling) && integrator.proxy == null && integrator.proxyDiffuse == null && integrator.proxyChain == null)
                {
                    // The strategies along the camera subpath: the one that connects at its last vertex, and those before it through the sum
                    // that the walk carried to the vertex
                    if (t >= 2)
                    {
                        int k = t - 1;
                        Float ratioLast = remap0(pt.pdfRev) / remap0(pt.pdfFwd);
                        Float allowedLast = !pt.delta && !cameraVertices[k - 1].delta && !pt.subsurfaceExit ? (k == 1 ? 1 / splatScale : 1)
                                          : (!pt.delta && !pt.subsurfaceExit ? pt.cameraSlot / splatScale : 0);
                        Float cameraSum = allowedLast;
                        if (k >= 2)
                        {
                            cameraSum += remap0(ptMinus.pdfRev) / remap0(ptMinus.pdfFwd) * pt.misSum;
                        }
                        sum += ratioLast * cameraSum;
                    }
                    // and along the light subpath
                    if (s >= 1)
                    {
                        Float ratioLast = remap0(qs.pdfRev) / remap0(qs.pdfFwd);
                        bool deltaBefore = s >= 2 ? lightVertices[s - 2].delta : lightVertices[0].IsDeltaLight();
                        Float lightSum = !qs.delta && !deltaBefore ? 1 : qs.manifoldSlot;
                        if (s >= 2)
                        {
                            lightSum += remap0(qsMinus.pdfRev) / remap0(qsMinus.pdfFwd) * qs.misSum;
                        }
                        sum += ratioLast * lightSum * (t == 1 ? splatScale : 1);
                    }
                    if (MisCheck && qsReverse < 0)
                    {
                        CheckOnlineMis(integrator, camera, lightVertices, cameraVertices, sampled, s, t, lightSampler, sum);
                    }
                    sumOut = sum;
                    return true;
                }

                // Consider hypothetical connection strategies along the camera subpath
                Float ri = 1;
                for (int i = t - 1; i > 0; --i)
                {
                    // (subsurface) The light subpath of a strategy before the exit point of a BSSRDF would have to cross the profile
                    if (cameraVertices[i].subsurfaceExit)
                    {
                        break;
                    }
                    ri *= remap0(cameraVertices[i].pdfRev) / remap0(cameraVertices[i].pdfFwd);
                    // See https://github.com/mmp/pbrt-v4/issues/347
                    if (i == 1) ri /= splatScale;
                    // (not in pbrt-v4) The strategy with i camera vertices is a term of the sum only if it is in use
                    // (the footprint heuristic: the strategy of two or more light vertices that connects at the camera vertex i - 1 is off where the footprint there is small)
                    if (!cameraVertices[i].delta && !cameraVertices[i - 1].delta && integrator.StrategyAllowed(s + t - i, i, eyeLimit) && (!gathers || s + t - i <= 1) &&
                        !(integrator.footprint && s + t - i >= 2 && cameraVertices[i - 1].footprintOff))
                    {
                        Float riTerm = t == 1 ? ri * splatScale : ri;
                        sum += integrator.StrategyProbability(s + t - i, i) * riTerm;
                    }
                    else if (cameraVertices[i].cameraSlot > 0 && !cameraVertices[i].delta && integrator.StrategyAllowed(s + t - i, 1, eyeLimit) && (!gathers || s + t - i <= 1))
                    {
                        // (the strategy of the manifold that connects to the camera through the chain before the vertex)
                        Float riTerm = t == 1 ? ri * splatScale : ri;
                        sum += integrator.StrategyProbability(s + t - i, 1) * riTerm * cameraVertices[i].cameraSlot / splatScale;
                    }
                }

                // Consider hypothetical connection strategies along the light subpath
                ri = 1;
                // (specular manifold sampling) The term of the sampler's connection through the chain that starts at the light, and its vertex
                Float chainSlotTerm = 0;
                int chainSlotIndex = -1;
                // (the footprint heuristic: the vertices of the light subpath are camera vertices of the strategies with more camera vertices; the footprint at them is
                // the one of the path, from the density that the camera direction gives them (the reverse density of a vertex of the light subpath), the same for every
                // strategy of the path)
                bool footprintOff = integrator.footprint && t >= 2 && cameraVertices[t - 1].footprintOff;
                Float footprintDistanceSquared = 0;
                if (integrator.footprint)
                {
                    Point3f firstHit = t >= 2 ? cameraVertices[1].p() : (s >= 1 ? lightVertices[s - 1].p() : cameraVertices[0].p());
                    footprintDistanceSquared = DistanceSquared(cameraVertices[0].p(), firstHit);
                }
                for (int i = s - 1; i >= 0; --i)
                {
                    ri *= remap0(lightVertices[i].pdfRev) / remap0(lightVertices[i].pdfFwd);
                    bool deltaLightvertex = i > 0 ? lightVertices[i - 1].delta : lightVertices[0].IsDeltaLight();
                    if (integrator.footprint && !footprintOff && t + s - 1 - i >= 2 && lightVertices[i].type == VertexType.Surface && !lightVertices[i].delta &&
                        FootprintTurnsOff(lightVertices[i].pdfRev, footprintDistanceSquared, integrator.footprintScale))
                    {
                        footprintOff = true;
                    }
                    if (!lightVertices[i].delta && !deltaLightvertex && integrator.StrategyAllowed(i, t + s - i, eyeLimit) && (!gathers || i <= 1) &&
                        !(footprintOff && i >= 2))
                    {
                        Float riTerm = t == 1 ? ri * splatScale : ri;
                        if (i == 0 && chainSlotIndex >= 0 && lightVertices[chainSlotIndex].smsScatterKnown)
                        {
                            // (specular manifold sampling) The camera subpath that reaches the light through the chain. The connection of the
                            // sampler and that camera subpath weigh the two of them by the densities of the chain itself (the density of the
                            // scattering at the vertex before the chain, through the chain to the point of the light, over that of the
                            // connection: MISWeightManifoldEye). The product of the ratios of the vertices of the walk is another number for the
                            // same strategy (the delta vertices count as 1 in it), and with two numbers for one strategy the shares of the path do
                            // not add up to one once the series of the walks multiplies them: the light subpath takes the number of the others.
                            Vertex x0 = lightVertices[chainSlotIndex];
                            Vertex toCamera = chainSlotIndex + 1 < s ? lightVertices[chainSlotIndex + 1] : pt;
                            Vector3f wo = toCamera.p() - x0.p();
                            Float scatterDensity = 0;
                            if (LengthSquared(wo) > 0)
                            {
                                wo = Normalize(wo);
                                scatterDensity = x0.type == VertexType.Medium ? x0.mi.phase.PDF(wo, x0.smsFirstDirection)
                                                                               : x0.bsdf.PDF(wo, x0.smsFirstDirection);
                            }
                            sum += integrator.StrategyProbability(i, t + s - i) * chainSlotTerm * scatterDensity * x0.smsScatterBase;
                            continue;
                        }
                        sum += integrator.StrategyProbability(i, t + s - i) * riTerm;
                    }
                    else if (lightVertices[i].manifoldSlot > 0 && !lightVertices[i].delta && integrator.StrategyAllowed(i, t + s - i, eyeLimit) && (!gathers || i <= 1))
                    {
                        Float riTerm = t == 1 ? ri * splatScale : ri;
                        sum += integrator.StrategyProbability(i, t + s - i) * riTerm * lightVertices[i].manifoldSlot;
                        if (lightVertices[i].smsActive)
                        {
                            misSlotTerm += integrator.StrategyProbability(i, t + s - i) * riTerm * lightVertices[i].manifoldSlot;
                            chainSlotTerm = riTerm * lightVertices[i].manifoldSlot;
                            chainSlotIndex = i;
                        }
                    }
                }

                // (not in pbrt-v4, "integralbdpt" with "proxytracing") The strategy of proxy tracing: its density of S over that of the camera subpath that
                // samples it, and the density of the strategy that samples the whole path from the camera over that of this strategy (ri here, from the vertices of the
                // light subpath)
                if (proxyDensity > 0)
                {
                    Float divisor = remap0(ProxyTracer.CameraDensity(lightVertices, s, cameraVertices, t, proxySIndex));
                    sum += ri * proxyDensity / divisor * (t == 1 ? splatScale : 1);
                }
                if (proxyDiffuseDensity > 0)
                {
                    // (the light of the path is a vertex that the strategy keeps with S, not one that it samples: its density as the camera subpath would sample it
                    // is not in the density of the strategy)
                    Float divisor = remap0(ProxyTracer.CameraDensity(lightVertices, s, cameraVertices, t, proxyDiffuseSIndex)) *
                                    remap0(ProxyTracer.CameraDensity(lightVertices, s, cameraVertices, t, proxyDiffuseLightIndex));
                    sum += ri * proxyDiffuseDensity / divisor * (t == 1 ? splatScale : 1);
                }
                if (proxyChainDensity > 0)
                {
                    Float divisor = remap0(ProxyTracer.CameraDensity(lightVertices, s, cameraVertices, t, proxyChainSIndex));
                    sum += ri * proxyChainDensity / divisor * (t == 1 ? splatScale : 1);
                }

                sumOut = sum;
                return true;
            }
            finally
            {
                // ~ScopedAssignment() in reverse order of construction
                a7.Dispose();
                a6.Dispose();
                a5.Dispose();
                a4.Dispose();
                a3.Dispose();
                a2.Dispose();
                a1.Dispose();
            }
        }

        public static Float InfiniteLightDensity(List<Light> infiniteLights, LightSampler lightSampler, Vector3f w)
        {
            Float pdf = 0;
            foreach (Light light in infiniteLights)
                pdf += light.PDF_Li(new LightSampleContext(new Interaction()), -w) * lightSampler.PMF(light);
            return pdf;
        }

        // (not in pbrt-v4) The beta of a vertex where the wavelengths without throughput do not divide by zero
        internal static SampledSpectrum SafeBeta(SampledSpectrum beta)
        {
            SampledSpectrum safe = beta;
            for (int i = 0; i < NSpectrumSamples; ++i)
            {
                if (safe[i] == 0)
                    safe[i] = 1;
            }
            return safe;
        }

        // (not in pbrt-v4) The Mueller matrix of the scattering at a connection vertex toward wi, with the scalar BSDF or phase
        // function divided out: the Rayleigh scattering in a medium and the surfaces as the path tracers have them
        // (PolarisedPathIntegrator.ConnectionAttenuation)
        static PAttenuation ConnectionMueller(Vertex v, Vector3f wi, bool fromCamera)
        {
            if (v.type == VertexType.Medium &&
                PolarisedPathIntegrator.PhaseAttenuation(v.mi.phase, v.mi.wo, wi, fromCamera, out PAttenuation M))
                return M;
            if (v.type == VertexType.Surface && v.si != null && (bool)v.bsdf)
                return PolarisedPathIntegrator.ConnectionAttenuation(v.bsdf, v.si, v.si.wo, wi,
                                                                     fromCamera ? TransportMode.Radiance : TransportMode.Importance);
            return PAttenuation.Lambert(new SampledSpectrum(1.0f));
        }

        // (not in pbrt-v4) The light layer of the light that a path ends at, at this vertex: of the light of an endpoint, of the
        // area light of a surface; of the one light at infinity, if the scene has one, for a ray that left the scene
        private static int LayerOf(Vertex v, Integrator integrator)
        {
            if (v.type == VertexType.Light)
            {
                if (v.ei != null && v.ei.light != null)
                    return v.ei.light.layer;
                // (of the lights at infinity, if they are all of one layer; see EscapedSplit for when they are not)
                int layer = integrator.infiniteLights.Count > 0 ? integrator.infiniteLights[0].layer : 0;
                foreach (Light light in integrator.infiniteLights)
                    if (light.layer != layer)
                        return 0;
                return layer;
            }
            if (v.type == VertexType.Surface && v.si != null && v.si.areaLight != null)
                return v.si.areaLight.layer;
            return 0;
        }

        // (not in pbrt-v4) The light layers of a camera path that leaves the scene, where the lights at infinity are of more
        // than one layer: the share that the lights of each layer have of the radiance the path ends at (Vertex::Le() is their
        // sum, and the path has one weight for it). Null where the lights at infinity are all of one layer.
        private static LightLayerSplit EscapedSplit(Vertex pt, Vertex previous, Integrator integrator, SampledWavelengths lambda)
        {
            if (!pt.IsInfiniteLight() || integrator.infiniteLights.Count < 2)
                return null;
            bool several = false;
            foreach (Light light in integrator.infiniteLights)
                several |= light.layer != integrator.infiniteLights[0].layer;
            if (!several)
                return null;
            Vector3f w = previous.p() - pt.p();
            if (LengthSquared(w) == 0)
                return null;
            w = Normalize(w);
            List<int> layers = new List<int>();
            List<SampledSpectrum> radiance = new List<SampledSpectrum>();
            SampledSpectrum total = new SampledSpectrum(0.0f);
            foreach (Light light in integrator.infiniteLights)
            {
                SampledSpectrum Le = light.Le(new Ray(pt.p(), -w), lambda);
                total += Le;
                int at = layers.IndexOf(light.layer);
                if (at < 0)
                {
                    layers.Add(light.layer);
                    radiance.Add(Le);
                }
                else
                    radiance[at] += Le;
            }
            LightLayerSplit split = new LightLayerSplit();
            split.layers = layers.ToArray();
            split.shares = new SampledSpectrum[layers.Count];
            for (int i = 0; i < layers.Count; ++i)
                split.shares[i] = SafeDiv(radiance[i], total);
            return split;
        }

        // (not in pbrt-v4, prodbidir) What the production volumes ask of a connection: the light that comes straight from a light at a point of a
        // volume that gathered a share of it by itself has the rest of its weight (VolumeDirectWeight), and the contribution is divided by the
        // mean over the wavelengths of the densities of the path (the r of each subpath and of the connection)
        static SampledSpectrum ProductionConnection(Integrator integrator, SampledSpectrum L, Vertex[] lightVertices, Vertex[] cameraVertices,
                                                    Vertex sampled, int s, int t, Sampler sampler, SampledWavelengths lambda)
        {
            VolumePathSupport volumes = integrator.volumes;
            SampledSpectrum r = new SampledSpectrum(1.0f);
            if (s == 0)
            {
                Vertex hit = cameraVertices[t - 1];
                Vertex before = t > 1 ? cameraVertices[t - 2] : null;
                if (before != null && before.direct != null && hit.type == VertexType.Surface && hit.si.areaLight != null)
                {
                    L *= volumes.DirectWeight(before.direct, hit.si.areaLight, sampler, lambda);
                }
                r = hit.rProd;
            }
            else
            {
                if (s == 1 && t >= 1)
                {
                    Vertex pt = cameraVertices[t - 1];
                    if (pt.direct != null && sampled.ei != null && sampled.ei.light != null)
                    {
                        L *= volumes.DirectWeight(pt.direct, sampled.ei.light, sampler, lambda);
                    }
                    r = pt.rProd;
                }
                else
                {
                    r = lightVertices[s - 1].rProd;
                    if (t >= 2)
                    {
                        r *= cameraVertices[t - 1].rProd;
                    }
                }
                r *= Integrator.connectionR;
            }
            Float average = r.Average();
            return (bool)L && average > 0 ? L / average : new SampledSpectrum(0.0f);
        }

        public static SampledSpectrum ConnectBDPT(Integrator integrator, ref SampledWavelengths lambdaRef,
                                                  Vertex[] lightVertices, Vertex[] cameraVertices, int s, int t,
                                                  LightSampler lightSampler, Camera camera, Sampler sampler,
                                                  ref pstd.optional<Point2f> pRaster, ref Float misWeightOut,
                                                  PolarisedPathIntegrator.Sensor pol = null,
                                                  Vector3f cameraDirection = default, AovSample aov = null)
        {
            SampledSpectrum total = ConnectBDPTFamily(integrator, ref lambdaRef, lightVertices, cameraVertices, s, t, lightSampler, camera, sampler, ref pRaster,
                                                      ref misWeightOut, pol, cameraDirection, aov);
            if (s == 1 && t >= 2 && integrator.volumes != null && integrator.volumes.SpecularManifoldChains)
            {
                // (specular manifold sampling) The connection of the chains of 2 or more vertices is a strategy of its own, with its own light sample
                VolumePathSupport.manifoldFamily = 1;
                try
                {
                    total += ConnectBDPTFamily(integrator, ref lambdaRef, lightVertices, cameraVertices, s, t, lightSampler, camera, sampler, ref pRaster,
                                               ref misWeightOut, pol, cameraDirection, aov);
                }
                finally
                {
                    VolumePathSupport.manifoldFamily = 0;
                }
            }
            if (s == 1 && t >= 2 && integrator.volumes != null && integrator.volumes.SpecularManifoldSampling)
            {
                // (specular manifold sampling) The connection through an object that no surface of the line to the light points at, chosen among all
                VolumePathSupport.manifoldFamily = 2;
                try
                {
                    total += ConnectBDPTFamily(integrator, ref lambdaRef, lightVertices, cameraVertices, s, t, lightSampler, camera, sampler, ref pRaster,
                                               ref misWeightOut, pol, cameraDirection, aov);
                }
                finally
                {
                    VolumePathSupport.manifoldFamily = 0;
                }
            }
            if (s == 1 && t >= 2 && integrator.volumes != null && integrator.volumes.SpecularNee)
            {
                total += ConnectSpecularNee(integrator, lambdaRef, cameraVertices, t, camera, sampler, pol, cameraDirection, aov, false, false, false);
            }
            if (s == 1 && t >= 2 && integrator.volumes != null && integrator.volumes.OneMoreVertex)
            {
                total += ConnectSpecularNee(integrator, lambdaRef, cameraVertices, t, camera, sampler, pol, cameraDirection, aov, false, true, false);
            }
            if (s == 1 && t >= 2 && integrator.volumes != null && integrator.volumes.NextNextEvent)
            {
                total += ConnectSpecularNee(integrator, lambdaRef, cameraVertices, t, camera, sampler, pol, cameraDirection, aov, false, false, true);
            }
            if (s == 1 && t >= 2 && integrator.volumes != null && integrator.volumes.SubdivisionNee)
            {
                total += ConnectSpecularNee(integrator, lambdaRef, cameraVertices, t, camera, sampler, pol, cameraDirection, aov, true, false, false);
            }
            return total;
        }

        // (not in pbrt-v4, "specularnee") The vertex of the path at `index` counted from the light: the light subpath (or the sampled light vertex),
        // then the camera subpath from its end
        static Vertex FromLight(Vertex[] lightVertices, Vertex[] cameraVertices, Vertex sampled, int s, int t, int index)
        {
            if (index < s)
            {
                return s == 1 && t > 1 ? sampled : lightVertices[index];
            }
            int fromEnd = index - s;
            return t == 1 && fromEnd == 0 ? sampled : cameraVertices[t - 1 - fromEnd];
        }

        // (not in pbrt-v4, "specularnee") The share that the strategies of the two subpaths keep of a path whose last vertices before the light are a
        // vertex and a rough surface that ConnectSpecularNee connects through: the same for every strategy of the path
        static Float SpecularNeeShare(Integrator integrator, Vertex[] lightVertices, Vertex[] cameraVertices, Vertex sampled, int s, int t, SampledWavelengths lambda)
        {
            Vertex pl = FromLight(lightVertices, cameraVertices, sampled, s, t, 0);
            Vertex ps = FromLight(lightVertices, cameraVertices, sampled, s, t, 1);
            Vertex pv = FromLight(lightVertices, cameraVertices, sampled, s, t, 2);
            Vertex before = FromLight(lightVertices, cameraVertices, sampled, s, t, 3);
            Light light = pl.type == VertexType.Light ? pl.ei.light : pl.type == VertexType.Surface ? pl.si.areaLight : null;
            return integrator.volumes.SpecularNeePathWeight(before, pv, ps, light, pl.p() - ps.p(), lambda);
        }

        // (not in pbrt-v4, "nnee") The same for the connection of next-next event estimation: the paths that end with two vertices of a medium
        static Float NneeShare(Integrator integrator, Vertex[] lightVertices, Vertex[] cameraVertices, Vertex sampled, int s, int t, SampledWavelengths lambda)
        {
            Vertex pl = FromLight(lightVertices, cameraVertices, sampled, s, t, 0);
            Vertex x = FromLight(lightVertices, cameraVertices, sampled, s, t, 1);
            Vertex p = FromLight(lightVertices, cameraVertices, sampled, s, t, 2);
            Vertex before = FromLight(lightVertices, cameraVertices, sampled, s, t, 3);
            Light light = pl.type == VertexType.Light ? pl.ei.light : pl.type == VertexType.Surface ? pl.si.areaLight : null;
            return integrator.volumes.NneePathWeight(before, p, x, light, lambda);
        }

        // (not in pbrt-v4, "omvnee") The same for the connection through a sampled point of the surfaces of the scene
        static Float OmvShare(Integrator integrator, Vertex[] lightVertices, Vertex[] cameraVertices, Vertex sampled, int s, int t, SampledWavelengths lambda)
        {
            Vertex pl = FromLight(lightVertices, cameraVertices, sampled, s, t, 0);
            Vertex pn = FromLight(lightVertices, cameraVertices, sampled, s, t, 1);
            Vertex pv = FromLight(lightVertices, cameraVertices, sampled, s, t, 2);
            Vertex before = FromLight(lightVertices, cameraVertices, sampled, s, t, 3);
            Light light = pl.type == VertexType.Light ? pl.ei.light : pl.type == VertexType.Surface ? pl.si.areaLight : null;
            return integrator.volumes.OmvPathWeight(before, pv, pn, light, pl.p() - pn.p(), lambda);
        }

        // (not in pbrt-v4, "snee") The share that the strategies of the two subpaths keep of a path whose last vertices before the light are two
        // vertices of a medium and a boundary that subdivision next event estimation connects through: the same for every strategy of the path
        static Float SubdivisionShare(Integrator integrator, Vertex[] lightVertices, Vertex[] cameraVertices, Vertex sampled, int s, int t, SampledWavelengths lambda)
        {
            Vertex pl = FromLight(lightVertices, cameraVertices, sampled, s, t, 0);
            Vertex xk = FromLight(lightVertices, cameraVertices, sampled, s, t, 1);
            Vertex xj = FromLight(lightVertices, cameraVertices, sampled, s, t, 2);
            Vertex xi = FromLight(lightVertices, cameraVertices, sampled, s, t, 3);
            Vertex before = FromLight(lightVertices, cameraVertices, sampled, s, t, 4);
            Light light = pl.type == VertexType.Light ? pl.ei.light : pl.type == VertexType.Surface ? pl.si.areaLight : null;
            return integrator.volumes.SubdivisionPathWeight(before, xi, xj, xk, light, pl.p() - xk.p(), lambda);
        }

        // (not in pbrt-v4, "specularnee") The light that the last vertex of the camera subpath takes through one rough surface, the point of the
        // surface sampled for the light (SampleLdSpecularNee): a strategy of its own for the paths of one vertex more, with its share of them in it
        // (`subdivision`: the connection of subdivision next event estimation from a vertex in a medium, "snee", which adds two vertices;
        // `oneMoreVertex`: the connection through a sampled point of the surfaces of the scene, "omvnee"; `nextNext`: the connection of next-next
        // event estimation from a vertex in a medium through one more point of the medium, "nnee")
        static SampledSpectrum ConnectSpecularNee(Integrator integrator, SampledWavelengths lambda, Vertex[] cameraVertices, int t, Camera camera, Sampler sampler,
                                           PolarisedPathIntegrator.Sensor pol, Vector3f cameraDirection, AovSample aov, bool subdivision, bool oneMoreVertex,
                                           bool nextNext)
        {
            Vertex pt = cameraVertices[t - 1];
            Float uLight = sampler.Get1D();
            // (the path has one vertex more than the connection of the vertex to a light)
            int added = subdivision ? 2 : 1;
            if (pt.type != (subdivision || nextNext ? VertexType.Medium : VertexType.Surface) || !pt.IsConnectible() || t - 1 + added > integrator.volumes.PathMaxDepth ||
                t - 1 + added < integrator.minPathDepth)
            {
                return new SampledSpectrum(0.0f);
            }
            PLight arriving;
            Light light;
            Interaction lightPoint;
            SampledSpectrum lit = subdivision
                ? integrator.volumes.SubdivisionEyeConnect(pt, uLight, lambda, pol != null, out arriving, out light, out lightPoint)
                : nextNext ? integrator.volumes.NneeEyeConnect(pt, uLight, lambda, pol != null, out arriving, out light, out lightPoint)
                : oneMoreVertex ? integrator.volumes.OmvEyeConnect(pt, uLight, lambda, pol != null, out arriving, out light, out lightPoint)
                                : integrator.volumes.SpecularNeeEyeConnect(pt, uLight, lambda, pol != null, out arriving, out light, out lightPoint);
            SampledSpectrum L = pt.beta * lit;
            if (!(bool)L)
            {
                return new SampledSpectrum(0.0f);
            }
            LightLayers.Sampled(light.layer);
            if (aov != null)
            {
                BDPTAov.AddPath(aov, L, null, cameraVertices, 1, t, Vertex.CreateLight(new EndpointInteraction(light, lightPoint), new SampledSpectrum(1.0f), 0));
            }
            if (pol != null)
            {
                // (the light that arrives at the vertex through the surface has the scattering at the vertex in it)
                PAttenuation cameraSide = pt.pbeta;
                cameraSide /= SafeBeta(pt.beta);
                PLight Lp = cameraSide * (arriving / SafeBeta(lit));
                Lp *= L;
                Ray cameraRay = new Ray(cameraVertices[0].p(), Normalize(cameraVertices[1].p() - cameraVertices[0].p()), cameraVertices[0].time());
                if (aov != null)
                {
                    StokesVector stokes = PolarisedPathIntegrator.SensorStokes(camera, cameraRay, lambda[0], Lp, cameraDirection, pol.cameraUp);
                    aov.AddStokes(stokes.s0, stokes.s1, stokes.s2, stokes.s3);
                }
                return PolarisedPathIntegrator.MeasureCameraRay(camera, cameraRay, lambda[0], Lp, pol.analyser, pol.analyserAngle, pol.measurement, cameraDirection,
                                                                pol.cameraUp);
            }
            if (aov != null)
            {
                aov.AddStokes(L, new SampledSpectrum(0.0f), new SampledSpectrum(0.0f), new SampledSpectrum(0.0f));
            }
            return L;
        }

        static SampledSpectrum ConnectBDPTFamily(Integrator integrator, ref SampledWavelengths lambdaRef,
                                                 Vertex[] lightVertices, Vertex[] cameraVertices, int s, int t,
                                                 LightSampler lightSampler, Camera camera, Sampler sampler,
                                                 ref pstd.optional<Point2f> pRaster, ref Float misWeightOut,
                                                 PolarisedPathIntegrator.Sensor pol, Vector3f cameraDirection, AovSample aov)
        {
            SampledWavelengths lambda = lambdaRef;
            bool belowMinDepth = s + t - 2 < integrator.minPathDepth;
            SampledSpectrum L = new SampledSpectrum(0.0f);
            // (not in pbrt-v4) The direction of the light at the sensor for a connection to the camera
            Vector3f toCamera = default;
            // Ignore invalid connections related to infinite area lights
            if (t > 1 && s != 0 && cameraVertices[t - 1].type == VertexType.Light)
                return new SampledSpectrum(0.0f);
            // (not in pbrt-v4, prodbidir) The production volumes' densities of the wavelengths along the connection segment: one without one
            Integrator.connectionR = new SampledSpectrum(1.0f);
            if (integrator.volumes != null && s >= 2 && PathGathers(lightVertices, s, cameraVertices, t))
                return new SampledSpectrum(0.0f);

            // (not in pbrt-v4) The light layer of the path: that of the light it starts at (LightLayers.Sampled)
            int pathLayer = s == 0 ? LayerOf(cameraVertices[t - 1], integrator) : (s > 1 ? LayerOf(lightVertices[0], integrator) : 0);
            LightLayerSplit pathSplit = s == 0 && t > 1 ? EscapedSplit(cameraVertices[t - 1], cameraVertices[t - 2], integrator, lambda) : null;

            // Perform connection and write contribution to _L_
            Vertex sampled = new Vertex();
            // (not in pbrt-v4) The direction of the light sample of s = 1, as the light was asked for its radiance: the polarised
            // emission is asked for the same direction (PolarisedEmission)
            Vector3f sampledWi = default;
            // (not in pbrt-v4, "mnee") What the manifold next event estimation found for s = 1: the density of its chain over x0, the first surface of the
            // chain and the polarised light that arrives at x0
            Float manifoldDensity = 0;
            Float manifoldScatterRatio = 0;
            Float manifoldUnidirectional = 0;
            SurfaceInteraction manifoldFirst = null;
            PLight manifoldArriving = default;
            SampledSpectrum manifoldLit = default;
            if (s == 0)
            {
                // Interpret the camera subpath as a complete path
                Vertex pt = cameraVertices[t - 1];
                // (the exit point of a BSSRDF is not seen from the vertex before it, and has no emission toward it)
                if (pt.IsLight() && !pt.subsurfaceExit)
                    L = pt.Le(integrator.infiniteLights, cameraVertices[t - 2], lambda) * pt.beta;
                DCHECK(!L.HasNaNs());
            }
            else if (t == 1)
            {
                // Sample a point on the camera and connect it to the light subpath
                Vertex qs = lightVertices[s - 1];
                if (qs.IsConnectible())
                {
                    pstd.optional<CameraWiSample> cs = camera.SampleWi(qs.GetInteraction(), sampler.Get2D(), ref lambda);
                    if (cs)
                    {
                        pRaster = new pstd.optional<Point2f>(cs.value().pRaster);
                        // Initialize dynamically sampled vertex and _L_ for $t=1$ case
                        sampled = Vertex.CreateCamera(camera, cs.value().pLens, cs.value().Wi / cs.value().pdf);
                        toCamera = Normalize(cs.value().pLens.p() - qs.p());
                        L = qs.beta * qs.f(sampled, TransportMode.Importance) * sampled.beta;
                        if (qs.IsOnSurface())
                            L *= AbsDot(cs.value().wi, qs.ns());
                        DCHECK(!L.HasNaNs());
                        if ((bool)L)
                        {
                            L *= integrator.TrSegments(cs.value().pRef, cs.value().pLens, qs.stack, lambda, out Medium _, true);

                            // See https://github.com/mmp/pbrt-v4/issues/347
                            Film film = camera.GetFilm();
                            L *= (Float)film.FullResolution().x * (Float)film.FullResolution().y /
                                 (Float)film.PixelBounds().Area();
                        }
                    }
                }
            }
            else if (s == 1)
            {
                // Sample a point on a light and connect it to the camera subpath
                Vertex pt = cameraVertices[t - 1];
                if (pt.IsConnectible())
                {
                    pstd.optional<SampledLight> sampledLight = lightSampler.Sample(sampler.Get1D());

                    if (sampledLight)
                    {
                        Light light = sampledLight.value().light;
                        Float p_l = sampledLight.value().p;
                        pathLayer = light.layer;

                        LightSampleContext ctx = Integrator.LightContextAt(pt.GetInteraction(), pt.IsOnSurface(),
                                                                           pt.IsOnSurface() ? pt.bsdf.Flags() : default);
                        // (specular manifold sampling) The connections of the sampler are the calls of their own (the families 1 and 2); the ordinary connection
                        // has no connection through a surface. For an area light they take the point of the light over its whole area (a point that the
                        // vertex does not see on the light lights it through the chain all the same)
                        bool specularOwn = integrator.volumes != null && integrator.volumes.SpecularManifoldSampling && ManifoldNee.TakesLight(light);
                        bool ownPoint = specularOwn && light.Type() == LightType.Area && VolumePathSupport.manifoldFamily != 0;
                        Point2f uLight = sampler.Get2D();
                        pstd.optional<LightLiSample> lightWeight;
                        if (ownPoint)
                        {
                            lightWeight = integrator.volumes.SampleSpecularLightPoint(light, pt.GetInteraction(), uLight, lambda, out LightLiSample ownSample)
                                ? new pstd.optional<LightLiSample>(ownSample) : default;
                        }
                        else
                        {
                            lightWeight = light.SampleLi(ctx, uLight, lambda);
                            if (!lightWeight && specularOwn && VolumePathSupport.manifoldFamily != 0 &&
                                integrator.volumes.SpecularPositionSample(light, pt.GetInteraction(), out LightLiSample positionOnly))
                            {
                                // (a light at a position that does not light the vertex straight: its position, for the connections of the sampler)
                                lightWeight = new pstd.optional<LightLiSample>(positionOnly);
                            }
                        }
                        if (lightWeight && ((bool)lightWeight.value().L || (specularOwn && VolumePathSupport.manifoldFamily != 0)) && lightWeight.value().pdf > 0)
                        {
                            EndpointInteraction ei = new EndpointInteraction(light, lightWeight.value().pLight);
                            sampledWi = lightWeight.value().wi;
                            sampled = Vertex.CreateLight(ei, lightWeight.value().L / (lightWeight.value().pdf * p_l), 0);
                            sampled.pdfFwd = sampled.PDFLightOrigin(integrator.infiniteLights, pt, lightSampler);
                            L = pt.beta * pt.f(sampled, TransportMode.Radiance) * sampled.beta;
                            if (pt.IsOnSurface())
                                L *= AbsDot(lightWeight.value().wi, pt.ns());
                            // Only check visibility if the path would carry radiance.
                            bool unblockedFamily = VolumePathSupport.manifoldFamily == 2;
                            bool chainFamily = VolumePathSupport.manifoldFamily == 1;
                            if ((bool)L || unblockedFamily || chainFamily)
                            {
                                SampledSpectrum visibility = unblockedFamily || chainFamily ? new SampledSpectrum(0.0f) : integrator.TrSegments(pt.GetInteraction(), lightWeight.value().pLight, pt.stack, lambda,
                                                                                   out Medium _, false);
                                if ((unblockedFamily || chainFamily || !(bool)visibility) && integrator.volumes != null && (pt.IsOnSurface() || pt.type == VertexType.Medium) && (unblockedFamily || chainFamily || (VolumePathSupport.lastBlocker != null && !specularOwn)))
                                {
                                    // (not in pbrt-v4, "mnee") A surface that bends the light stopped the connection: the light that reaches the vertex through
                                    // it, with the weight of the strategy that does it (the solved chain stands for the connection)
                                    SampledSpectrum chainLit = integrator.volumes.ManifoldEyeConnect(pt, unblockedFamily || chainFamily ? null : VolumePathSupport.lastBlocker,
                                                                                                    VolumePathSupport.lastBlockerRay, light, p_l * lightWeight.value().pdf,
                                                                                                    lightWeight.value(), lambda, pol != null, out manifoldDensity,
                                                                                                    out manifoldScatterRatio, out manifoldArriving, unblockedFamily, chainFamily,
                                                                                                    (Float pathDensity, Float pathScatterRatio, SurfaceInteraction pathFirst, Float pathChooser, int chainVertices) =>
                                                                                                    {
                                                                                                        if (t - 1 + chainVertices > integrator.volumes.PathMaxDepth || t - 1 + chainVertices < integrator.minPathDepth)
                                                                                                        {
                                                                                                            return 0;
                                                                                                        }
                                                                                                        return MISWeightManifoldEye(integrator, camera, cameraVertices, t, pathDensity, pathScatterRatio, light, pathFirst, pathChooser, integrator.volumes.SmsLightTracing);
                                                                                                    });
                                    if (manifoldDensity > 0 && (s + t - 2 + VolumePathSupport.manifoldChainCount > integrator.volumes.PathMaxDepth || s + t - 2 + VolumePathSupport.manifoldChainCount < integrator.minPathDepth))
                                    {
                                        // (the vertices of the chain are vertices of the path: the depth that the strategies of the camera and of the light side have)
                                        manifoldDensity = 0;
                                        ManifoldStats.Count("a-depth-gated");
                                    }
                                    if (manifoldDensity > 0)
                                    {
                                        manifoldFirst = VolumePathSupport.manifoldFirstSurface;
                                        manifoldLit = chainLit;
                                        L = pt.beta * chainLit;
                                        Integrator.connectionR = new SampledSpectrum(1.0f);
                                    }
                                    else
                                    {
                                        L = new SampledSpectrum(0.0f);
                                    }
                                }
                                else
                                {
                                    // (the second connection of a vertex with specular manifold sampling is the chains of the manifold alone)
                                    L = belowMinDepth || VolumePathSupport.manifoldFamily == 1 ? new SampledSpectrum(0.0f) : L * visibility;
                                }
                            }
                        }
                    }
                }
            }
            else
            {
                // Handle all other bidirectional connection cases
                Vertex qs = lightVertices[s - 1], pt = cameraVertices[t - 1];
                if (qs.IsConnectible() && pt.IsConnectible())
                {
                    L = qs.beta * qs.f(pt, TransportMode.Importance) * pt.f(qs, TransportMode.Radiance) * pt.beta;
                    if ((bool)L)
                    {
                        L *= GeometryTerm(qs, pt);
                        L *= integrator.TrSegments(qs.GetInteraction(), pt.GetInteraction(), qs.stack, lambda, out Medium _, true);
                    }
                }
            }

            if (integrator.volumes != null && (bool)L)
            {
                L = ProductionConnection(integrator, L, lightVertices, cameraVertices, sampled, s, t, sampler, lambda);
            }

            // Compute MIS weight for connection strategy
            if (s == 0 && t >= 3 && integrator.volumes != null && (bool)L)
            {
                manifoldUnidirectional = integrator.volumes.ManifoldUnidirectionalRatio(cameraVertices, t, lambda);
            }
            Float misWeight = !(bool)L ? 0.0f
                : manifoldUnidirectional > 0 && VolumePathSupport.unidirectionalDensity > 0
                    // (the camera subpath that the chain carries to the light shares the path with the connection from the vertex before the chain, whose weight has
                    // all the strategies of the path: the share of this one is its density over that of the connection)
                    ? MISWeightManifoldEye(integrator, camera, cameraVertices, VolumePathSupport.unidirectionalIndex + 1, VolumePathSupport.unidirectionalDensity,
                                           VolumePathSupport.smsHitChooser / manifoldUnidirectional, VolumePathSupport.unidirectionalLight, VolumePathSupport.unidirectionalFirst,
                                           VolumePathSupport.smsHitChooser, !integrator.volumes.SmsHitIsPending || integrator.volumes.SmsLightTracing) / manifoldUnidirectional
                : manifoldUnidirectional > 0 && MISSum(integrator, camera, lightVertices, cameraVertices, sampled, s, t, lightSampler, out Float sumU) ? 1 / (sumU + manifoldUnidirectional)
                : manifoldDensity > 0 ? MISWeightManifoldEye(integrator, camera, cameraVertices, t, manifoldDensity, manifoldScatterRatio, sampled.ei.light, manifoldFirst,
                                                              VolumePathSupport.eyeChooser, true)
                : MISWeight(integrator, camera, lightVertices, cameraVertices, sampled, s, t, lightSampler);
            DCHECK(!IsNaN(misWeight));
            bool eyeComplete = s == 1 && manifoldDensity > 0 && integrator.volumes != null && integrator.volumes.SmsEyeIsComplete;
            if (eyeComplete && (bool)L)
            {
                // (the batch method: the connection has its share of the paths and the factor of its series in its estimate)
                misWeight = 1;
            }
            if (integrator.volumes != null && integrator.volumes.SpecularManifoldSampling && !integrator.volumes.SmsLightTracing && (bool)L && s >= 3)
            {
                // (without "smslighttracing" the light subpath that goes through delta surfaces to a vertex that the sampler's connection reaches leaves its
                // paths to the connection and to the camera subpath that hits the light)
                for (int i = 2; i < s; ++i)
                {
                    if (lightVertices[i].smsActive)
                    {
                        misWeight = 0;
                    }
                }
            }
            if (integrator.volumes != null && integrator.volumes.SpecularManifoldSampling && (bool)L && !eyeComplete)
            {
                // (specular manifold sampling) The weight has the manifold strategy at the probability 1 of its series; the walks of the series take the rest
                L *= SpecularManifoldSeries(integrator, lambda, lightVertices, cameraVertices, s, t, manifoldDensity, manifoldUnidirectional, misWeight);
            }
            L *= misWeight;
            if (integrator.volumes != null && integrator.volumes.SpecularNee && (bool)L && manifoldDensity <= 0 && manifoldUnidirectional <= 0 && s + t >= 4)
            {
                // ("specularnee") The connection through a rough surface (ConnectSpecularNee) takes its share of the paths that end vertex, rough surface, light
                L *= SpecularNeeShare(integrator, lightVertices, cameraVertices, sampled, s, t, lambda);
            }
            if (integrator.volumes != null && integrator.volumes.NextNextEvent && (bool)L && manifoldDensity <= 0 && manifoldUnidirectional <= 0 && s + t >= 4)
            {
                // ("nnee") The connection through one more point of the medium takes its share of the paths that end with two vertices of a medium
                L *= NneeShare(integrator, lightVertices, cameraVertices, sampled, s, t, lambda);
            }
            if (integrator.volumes != null && integrator.volumes.OneMoreVertex && (bool)L && manifoldDensity <= 0 && manifoldUnidirectional <= 0 && s + t >= 4)
            {
                // ("omvnee") The connection through a sampled point of the surfaces takes its share of the paths that end vertex, surface, light
                L *= OmvShare(integrator, lightVertices, cameraVertices, sampled, s, t, lambda);
            }
            if (integrator.volumes != null && integrator.volumes.SubdivisionNee && (bool)L && manifoldDensity <= 0 && manifoldUnidirectional <= 0 && s + t >= 5)
            {
                // ("snee") The connection through a point of the medium and its boundary takes its share of the paths that end so
                L *= SubdivisionShare(integrator, lightVertices, cameraVertices, sampled, s, t, lambda);
            }
            misWeightOut = misWeight;
            if (pathSplit != null)
                LightLayers.Sampled(pathSplit);
            else
                LightLayers.Sampled(pathLayer);
            // (not in pbrt-v4) The light path of the strategy, for the AOVs of the film
            if (aov != null && (bool)L)
            {
                BDPTAov.AddPath(aov, L, lightVertices, cameraVertices, s, t, sampled);
            }

            // (not in pbrt-v4) What the sensor measures of the polarised light of the path. The scalar contribution has all the
            // factors of the strategy, so the polarisation is taken relative to the scalar throughputs of the two subpaths: the
            // Mueller matrix of the camera subpath and the Stokes vector of the light subpath, each divided by its beta,
            // with the Mueller matrices of the scattering at the two connection vertices between.
            lambdaRef = lambda;
            if (pol != null && (bool)L)
            {
                PLight lightSide = new PLight(new SampledSpectrum(1.0f));
                PAttenuation cameraSide = PAttenuation.Identity();
                if (s == 0)
                {
                    // The camera subpath ends on the light: what it emits toward the vertex before
                    Vertex pt = cameraVertices[t - 1];
                    // (a surface that emits, or a ray that left the scene to the infinite lights)
                    if (pt.type == VertexType.Surface || (pt.type == VertexType.Light && pt.IsInfiniteLight()))
                        lightSide = EmissionState(pt, Normalize(cameraVertices[t - 2].p() - pt.p()), lambda, new SampledSpectrum(1.0f),
                                                  integrator.infiniteLights);
                }
                else if (s == 1)
                {
                    // The light vertex itself: what it emits toward the vertex that it is connected to
                    Vertex qs = t > 1 ? sampled : lightVertices[0];
                    Vector3f toVertex = t == 1 ? toCamera : -sampledWi;
                    lightSide = EmissionState(qs, toVertex, lambda, new SampledSpectrum(1.0f));
                    if (manifoldDensity > 0)
                    {
                        // (the light that arrives at x0 through the chain, the scattering at x0 in it: the weight of the strategy is a scalar)
                        lightSide = manifoldArriving / SafeBeta(manifoldLit);
                    }
                }
                else
                {
                    Vertex qs = lightVertices[s - 1];
                    lightSide = qs.plight;
                    lightSide /= SafeBeta(qs.beta);
                    if (s > 1 && t > 0)
                    {
                        Vector3f toVertex = t == 1 ? toCamera : Normalize(cameraVertices[t - 1].p() - qs.p());
                        lightSide = ConnectionMueller(qs, toVertex, false) * lightSide;
                    }
                }
                if (t > 1)
                {
                    Vertex pt = cameraVertices[t - 1];
                    cameraSide = pt.pbeta;
                    cameraSide /= SafeBeta(pt.beta);
                    Vector3f toVertex = s == 0 ? default : Normalize(s == 1 ? sampled.p() - pt.p() : lightVertices[s - 1].p() - pt.p());
                    if (s > 0 && manifoldDensity <= 0)
                        lightSide = ConnectionMueller(pt, toVertex, true) * lightSide;
                }
                else if (s > 1)
                {
                    // t = 1: the sampled vertex is the camera, nothing scatters
                }

                PLight Lp = cameraSide * lightSide;
                Lp *= L;
                // The camera ray of the path: the light arrives along its reverse through the optics of the camera, if it has any
                Ray cameraRay = t == 1
                    ? new Ray(sampled.p(), -toCamera, sampled.time())
                    : new Ray(cameraVertices[0].p(), Normalize(cameraVertices[1].p() - cameraVertices[0].p()), cameraVertices[0].time());
                if (aov != null)
                {
                    StokesVector stokes = PolarisedPathIntegrator.SensorStokes(camera, cameraRay, lambdaRef[0], Lp,
                                                                              t == 1 ? toCamera : cameraDirection, pol.cameraUp);
                    aov.AddStokes(stokes.s0, stokes.s1, stokes.s2, stokes.s3);
                }
                return PolarisedPathIntegrator.MeasureCameraRay(camera, cameraRay, lambdaRef[0], Lp, pol.analyser, pol.analyserAngle, pol.measurement,
                                                                t == 1 ? toCamera : cameraDirection, pol.cameraUp);
            }

            lambdaRef = lambda;
            if (aov != null && (bool)L)
            {
                aov.AddStokes(L, new SampledSpectrum(0.0f), new SampledSpectrum(0.0f), new SampledSpectrum(0.0f));
            }
            return L;
        }
    }

    // BDPTIntegrator Definition
    public sealed unsafe class BDPTIntegrator : RayIntegrator
    {
        // BDPTIntegrator Public Methods
        public BDPTIntegrator(Camera camera, Sampler sampler, Primitive aggregate, List<Light> lights,
                              int maxDepth, bool visualizeStrategies, bool visualizeWeights,
                              ProductionPathIntegrator volumes, bool regularize = false,
                              PolarisedPathIntegrator.Sensor sensor = null, bool russianRoulette = false,
                              bool unidirectionalStrategies = false, int maxEyeVertices = int.MaxValue,
                              Float eyeTechniqueProbability = -1)
            : base(camera, sampler, aggregate, lights)
        {
            // (not in pbrt-v4) "prodbidir": the volumes integrate themselves; the emission of a medium is gathered by them along the camera subpaths
            this.volumes = volumes;
            this.maxEyeVertices = maxEyeVertices;
            this.eyeTechniqueProbability = eyeTechniqueProbability;
            this.unidirectionalStrategies = unidirectionalStrategies;
            // (not in pbrt-v4) The polarisation of the light is carried along the subpaths next to the scalar throughput
            this.sensor = sensor;
            this.russianRoulette = russianRoulette;
            if (sensor != null)
                sensor.cameraUp = camera.GetCameraTransform().RenderFromCamera(new Vector3f(0, 1, 0), 0);
            this.maxDepth = maxDepth;
            this.regularize = regularize;
            this.lightSampler = new PowerLightSampler(lights.ToArray(), new Allocator());
            this.visualizeStrategies = visualizeStrategies;
            this.visualizeWeights = visualizeWeights;
        }

        // BDPT Method Definitions
        public override void Render()
        {
            // Allocate buffers for debug visualization
            if (visualizeStrategies || visualizeWeights)
            {
                int bufferCount = (1 + maxDepth) * (6 + maxDepth) / 2;
                weightFilms = new Film[bufferCount];
                for (int depth = 0; depth <= maxDepth; ++depth)
                {
                    for (int s = 0; s <= depth + 2; ++s)
                    {
                        int t = depth + 2 - s;
                        if (t == 0 || (s == 1 && t == 1))
                            continue;

                        string filename = StringPrintf("bdpt_d%02d_s%02d_t%02d.exr", depth, s, t);

                        FilmBaseParameters p = new FilmBaseParameters(
                            camera.GetFilm().FullResolution(),
                            new Bounds2i(new Point2i(0, 0), camera.GetFilm().FullResolution()),
                            new BoxFilter(),
                            camera.GetFilm().Diagonal() * 1000, PixelSensor.CreateDefault(), filename);
                        weightFilms[BDPT.BufferIndex(s, t)] = new RGBFilm(p, RGBColorSpace.sRGB);
                    }
                }
            }

            base.Render();

            // Write buffers for debug visualization
            if (visualizeStrategies || visualizeWeights)
            {
                Float invSampleCount = 1.0f / samplerPrototype.SamplesPerPixel();
                for (int i = 0; i < weightFilms.Length; ++i)
                {
                    ImageMetadata metadata = new ImageMetadata();
                    if (weightFilms[i] != null)
                        weightFilms[i].WriteImage(metadata, invSampleCount);
                }
                weightFilms = null;
            }
        }

        protected override bool RecordsAovs()
        {
            return true;
        }

        public override SampledSpectrum Li(RayDifferential ray, ref SampledWavelengths lambda, Sampler sampler,
                                           ScratchBuffer scratchBuffer, VisibleSurface visibleSurface)
        {
            // Trace the camera and light subpaths
            // (index 0 of the arrays is the first vertex; RandomWalk is given offset 1)
            // (not in pbrt-v4) One-sample direction: an eye sample has the camera subpath and one light vertex, a light sample the light subpath
            // and the camera vertex
            bool oneSample = eyeTechniqueProbability >= 0;
            bool eyeSample = !oneSample || sampler.Get1D() < eyeTechniqueProbability;
            Vertex[] cameraVertices = new Vertex[maxDepth + 2];
            for (int i = 0; i < cameraVertices.Length; ++i) cameraVertices[i] = new Vertex();
            BDPTVolumeSink volumeSink = new BDPTVolumeSink(maxDepth);
            int nCamera = BDPT.GenerateCameraSubpath(this, ray, ref lambda, sampler, scratchBuffer, (maxEyeVertices == 1 || !eyeSample) ? 1 : maxDepth + 2,
                                                     camera, cameraVertices, regularize, sensor != null,
                                                     volumeSink, maxEyeVertices == int.MaxValue ? 0 : maxEyeVertices - 1);
            AovSample aov = visibleSurface?.aov;
            if (aov != null && nCamera > 1 && cameraVertices[1].type == VertexType.Surface && cameraVertices[1].bsdf != null)
            {
                AovCapture.Surface(visibleSurface, cameraVertices[1].si, cameraVertices[1].bsdf, lambda,
                                   Distance(cameraVertices[0].p(), cameraVertices[1].p()));
            }
            Vertex[] lightVertices = new Vertex[maxDepth + 1];
            for (int i = 0; i < lightVertices.Length; ++i) lightVertices[i] = new Vertex();
            int nLight = BDPT.GenerateLightSubpath(this, ref lambda, sampler, camera, scratchBuffer,
                                                   (unidirectionalStrategies || (oneSample && eyeSample)) ? 1 : maxDepth + 1,
                                                   cameraVertices[0].time(), lightSampler, lightVertices,
                                                   regularize, sensor != null);

            SampledSpectrum L = new SampledSpectrum(0.0f);
            // Execute all BDPT connection strategies
            for (int t = 1; t <= nCamera; ++t)
            {
                for (int s = 0; s <= nLight; ++s)
                {
                    int depth = t + s - 2;
                    if ((s == 1 && t == 1) || depth < 0 || depth > maxDepth || (depth < minPathDepth && !ManifoldMayPassMinDepth(s, t, camera)))
                        continue;
                    if (!StrategyAllowed(s, t, EyeLimit(cameraVertices, t, lightVertices, s)))
                        continue;
                    if (oneSample && (t >= 2) != eyeSample)
                        continue;
                    // Execute the $(s, t)$ connection strategy and update _L_
                    pstd.optional<Point2f> pFilmNew = default;
                    Float misWeight = 0.0f;
                    AovSample strategyAov = t == 1 && camera.GetFilm().GetAovBuffer() != null ? camera.GetFilm().GetAovBuffer().CreateSample() : aov;
                    SampledSpectrum Lpath = BDPT.ConnectBDPT(this, ref lambda, lightVertices, cameraVertices, s, t,
                                                            lightSampler, camera, sampler, ref pFilmNew,
                                                            ref misWeight, sensor, -ray.d, strategyAov);
                    if ((bool)Lpath && (visualizeStrategies || visualizeWeights))
                    {
                        SampledSpectrum value = default;
                        if (visualizeStrategies)
                            value = misWeight == 0 ? new SampledSpectrum(0.0f) : Lpath / misWeight;
                        if (visualizeWeights)
                            value = Lpath;
                        if (pFilmNew)
                            weightFilms[BDPT.BufferIndex(s, t)].AddSplat(pFilmNew.value(), value, lambda);
                        else
                        {
                            // Unfortunately we no longer have the pixel coordinates of the sample easily
                            // available, so we need to go back to the camera and ask for them.
                            pstd.optional<CameraWiSample> cs = camera.SampleWi(
                                new Interaction(ray.o + ray.d * 100.0f, (Float)0, (Medium)null), new Point2f(0.5f, 0.5f),
                                ref lambda);
                            if (cs)
                                weightFilms[BDPT.BufferIndex(s, t)].AddSplat(cs.value().pRaster, value, lambda);
                        }
                    }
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

            {
                // (what the volumes gathered by themselves is a path of its own: the camera, the medium, the light)
                if (aov != null && (bool)volumeSink.L)
                {
                    aov.AddPath(volumeSink.L, "C__SVDL__");
                    if (sensor != null)
                    {
                        StokesVector equiangularStokes = PolarisedPathIntegrator.SensorStokes(camera, new Ray(ray), lambda[0],
                                                                                              volumeSink.Lp, -ray.d,
                                                                                              sensor.cameraUp);
                        aov.AddStokes(equiangularStokes.s0, equiangularStokes.s1, equiangularStokes.s2, equiangularStokes.s3);
                    }
                    else
                    {
                        aov.AddStokes(volumeSink.L, new SampledSpectrum(0.0f), new SampledSpectrum(0.0f),
                                      new SampledSpectrum(0.0f));
                    }
                }
                // (the polarised light that the volumes gathered, as the sensor measures it)
                L += sensor != null
                    ? PolarisedPathIntegrator.MeasureCameraRay(camera, new Ray(ray), lambda[0], volumeSink.Lp, sensor.analyser,
                                                               sensor.analyserAngle, sensor.measurement, -ray.d, sensor.cameraUp)
                    : volumeSink.L;
                volumeSink.GiveToSample(new SampledSpectrum(1f));
            }

            return L;
        }

        protected override void NoCameraRay(CameraSample cameraSample, ref SampledWavelengths lambda, Sampler sampler,
                                            ScratchBuffer scratchBuffer)
        {
            // Without a camera subpath only the strategies that sample the camera (t = 1) remain; the weights of the strategies are
            // the same as for a sample with a camera ray, as they are the densities of the path
            if (eyeTechniqueProbability >= 0 && sampler.Get1D() < eyeTechniqueProbability)
            {
                return;
            }
            Vertex[] cameraVertices = new Vertex[maxDepth + 2];
            for (int i = 0; i < cameraVertices.Length; ++i) cameraVertices[i] = new Vertex();
            Vertex[] lightVertices = new Vertex[maxDepth + 1];
            for (int i = 0; i < lightVertices.Length; ++i) lightVertices[i] = new Vertex();
            int nLight = BDPT.GenerateLightSubpath(this, ref lambda, sampler, camera, scratchBuffer,
                                                   unidirectionalStrategies ? 1 : maxDepth + 1,
                                                   camera.SampleTime(cameraSample.time), lightSampler, lightVertices,
                                                   regularize, sensor != null);
            for (int s = 0; s <= nLight; ++s)
            {
                int depth = s - 1;
                if (s == 1 || depth < 0 || depth > maxDepth || (depth < minPathDepth && !ManifoldMayPassMinDepth(s, 1, camera)))
                    continue;
                if (!StrategyAllowed(s, 1))
                    continue;
                pstd.optional<Point2f> pFilmNew = default;
                Float misWeight = 0.0f;
                AovSample splatAov = camera.GetFilm().GetAovBuffer() != null ? camera.GetFilm().GetAovBuffer().CreateSample() : null;
                SampledSpectrum Lpath = BDPT.ConnectBDPT(this, ref lambda, lightVertices, cameraVertices, s, 1, lightSampler,
                                                        camera, sampler, ref pFilmNew, ref misWeight, sensor, default, splatAov);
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
            return StringPrintf("[ BDPTIntegrator maxDepth: %d visualizeStrategies: %s " +
                                "visualizeWeights: %s regularize: %s lightSampler: %s ]",
                                maxDepth, visualizeStrategies, visualizeWeights, regularize, lightSampler);
        }

        public static BDPTIntegrator Create(ParameterDictionary parameters, Camera camera, Sampler sampler,
                                            Primitive aggregate, List<Light> lights, FileLoc loc,
                                            int defaultEyeVertices, Float defaultEyeProbability,
                                            ProductionPathIntegrator volumes)
        {
            if (!(camera is PerspectiveCamera) && !(camera is RealisticCamera))
                ErrorExit("Only the \"perspective\" and \"realistic\" cameras are currently supported with the " +
                          "\"bdpt\" integrator.");
            int maxDepth = parameters.GetOneInt("maxdepth", 5);
            bool visualizeStrategies = parameters.GetOneBool("visualizestrategies", false);
            bool visualizeWeights = parameters.GetOneBool("visualizeweights", false);

            if ((visualizeStrategies || visualizeWeights) && maxDepth > 5)
            {
                Warning(loc, "visualizestrategies/visualizeweights was enabled, limiting maxdepth to 5");
                maxDepth = 5;
            }

            bool regularize = parameters.GetOneBool("regularize", false);
            bool russianRoulette = parameters.GetOneBool("russianroulette", false);
            // (not in pbrt-v4) "all" or "unidirectional" (see Integrator.StrategyAllowed)
            string strategies = parameters.GetOneString("strategies", "all");
            if (strategies != "all" && strategies != "unidirectional")
                ErrorExit(loc, StringPrintf("\"%s\": unknown \"strategies\"; expected \"all\" or \"unidirectional\".", strategies));
            PolarisedPathIntegrator.Sensor sensor = null;
            PolarisedPathIntegrator.ParseSensor(parameters, loc, out bool analyser, out Float analyserAngle,
                                                out PolarisedPathIntegrator.Measurement measurement);
            if (parameters.GetOneBool("polarised", false))
            {
                sensor = new PolarisedPathIntegrator.Sensor();
                sensor.analyser = analyser;
                sensor.analyserAngle = analyserAngle;
                sensor.measurement = measurement;
            }

            BDPTIntegrator created = new BDPTIntegrator(camera, sampler, aggregate, lights, maxDepth, visualizeStrategies,
                                      visualizeWeights, volumes, regularize, sensor, russianRoulette,
                                      strategies == "unidirectional",
                                      Math.Max(1, parameters.GetOneInt("maxeyevertices", defaultEyeVertices)),
                                      parameters.GetOneFloat("eyeprobability", defaultEyeProbability));
            return created;
        }

        // (not in pbrt-v4) "prodbidir": bdpt on the production volumes (productionvolume.cs). The volumes integrate themselves: the walks
        // ask them for the next point of the subpath, the connections for the transmittance, and what a volume gathers along a camera
        // ray by itself (single scattering, the points that its distance sampling draws about the lights, emission) is added as a path of
        // its own. The parameters of "prodvolpath" ("equiangular", "uniformdistance", "equiangularsamples", "equiangulardepth", "shadowaware")
        // are the volumes'; "polarised", "regularize" and "maxdepth" are bdpt's.
        public static BDPTIntegrator CreateProduction(ParameterDictionary parameters, Camera camera, Sampler sampler, Primitive aggregate,
                                                      List<Light> lights, FileLoc loc, int defaultEyeVertices = int.MaxValue,
                                                      Float defaultEyeProbability = -1)
        {
            ProductionPathIntegrator volumes = ProductionPathIntegrator.Create(parameters, camera, sampler, aggregate, lights, loc);
            return Create(parameters, camera, sampler, aggregate, lights, loc, defaultEyeVertices, defaultEyeProbability, volumes);
        }

        // BDPTIntegrator Private Members
        int maxDepth;
        bool regularize;
        LightSampler lightSampler;
        bool visualizeStrategies, visualizeWeights;
        Film[] weightFilms;
        PolarisedPathIntegrator.Sensor sensor;
    }

    // MLTIntegrator Definition
    public sealed unsafe class MLTIntegrator : Integrator
    {
        // STAT_PERCENT("Integrator/Acceptance rate", acceptedMutations, totalMutations);
        [ThreadStatic] static long acceptedMutations, totalMutations;
        static StatRegisterer STATS_REG = new StatRegisterer((StatsAccumulator accum) =>
        {
            accum.ReportPercentage("Integrator/Acceptance rate", acceptedMutations, totalMutations);
            acceptedMutations = totalMutations = 0;
        });

        // MLTIntegrator Public Methods
        public MLTIntegrator(Camera camera, Primitive aggregate, List<Light> lights, int maxDepth,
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

        // MLTIntegrator Method Definitions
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

        static Float c(SampledSpectrum L, SampledWavelengths lambda) { return L.y(lambda); }
        static Point2i PI2(Point2f p) { return new Point2i((int)p.x, (int)p.y); }

        public override void Render()
        {
            // Handle statistics and debugstart for MLTIntegrator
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

            // Generate bootstrap samples in parallel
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
                        MLTSampler sampler = new MLTSampler(mutationsPerPixel, rngIndex, sigma,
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

            // (not in pbrt-v4) The bootstrap samples in the order of a Hilbert curve of their film positions
            int[] hilbertOrder = null;
            if (chainStarts == MLTChainStarts.Hilbert)
            {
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
            }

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
            int stageCount = noiseImportance ? Math.Max(1, Math.Min(schedule != null ? schedule.Length : stages, mutationsPerPixel)) : 1;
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
                MLTNoiseEstimate noise = stage < stageCount - 1 ? new MLTNoiseEstimate(importance, noiseGroups) : null;

                // (not in pbrt-v4) A render of one stage is rendered in passes
                if (stageCount == 1)
                {
                    // (the geometry AOVs do not depend on the chains: recorded before the passes, so that an image that is shown while
                    // the render goes already has them)
                    RecordGeometryAovs();
                    geometryRecorded = true;
                    passes = RenderPasses(film, bootstrapTable, bootstrapCdf, hilbertOrder, b, importanceOf, stageLargeStepProbability, threadScratchBuffers);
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
                    MLTSampler sampler = new MLTSampler(mutationsPerPixel, bootstrapIndex, sigma, stageLargeStepProbability,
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
                         Float stageLargeStepProbability, ThreadLocal<ScratchBuffer> threadScratchBuffers)
        {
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

            RenderSession session = RenderSession.Begin(film, mutationsPerPixel);
            ProgressReporter progressRender = new ProgressReporter(Options.haltSpp > 0 ? Options.haltSpp : mutationsPerPixel, "Rendering",
                                                                   Options.quiet || (Options.haltSpp == 0 && Options.haltTime > 0));
            int pass = 0;
            while (session.NextPass(pass))
            {
                // Run _nChains_ Markov chains in parallel
                bool first = pass == 0;
                int64_t passCopy = pass;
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
                        rngs[i] = new RNG((uint64_t)i);
                        double startUniform = rngs[i].Uniform<double>();
                        int bootstrapIndex = bootstrapCdf != null ? hilbertOrder[SampleCumulative(bootstrapCdf, (i + startUniform) / nChains)]
                                                                  : bootstrapTable.Sample(startUniform);
                        depths[i] = bootstrapIndex % nDepths;

                        // Initialize the state of the chain
                        samplers[i] = new MLTSampler(mutationsPerPixel, bootstrapIndex, sigma, stageLargeStepProbability,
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
                        }
                        AddLayeredSplat(film, pCurrent, SplatValue(LCurrent, (1 - accept) * b, iCurrent), lambdaCurrent, layerCurrent, splitCurrent);
                        SplatAov(aovCurrent, pCurrent, SplatFactor((1 - accept) * b, iCurrent), lambdaCurrent);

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
                // (not in pbrt-v4) Progressive null-tracking media take the majorants that the lookups of the pass found
                if (TextureMedium.AnyProgressive())
                {
                    TextureMedium.EndProgressivePass();
                }
                session.PassDone(pass);
                progressRender.Update(1);
            }
            progressRender.Done();
            session.End();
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
            return StringPrintf("[ MLTIntegrator camera: %s maxDepth: %d nBootstrap: %d " +
                                "nChains: %d mutationsPerPixel: %d sigma: %f " +
                                "largeStepProbability: %f lightSampler: %s regularize: %s ]",
                                camera, maxDepth, nBootstrap, nChains, mutationsPerPixel, sigma,
                                largeStepProbability, lightSampler, regularize);
        }

        public static MLTIntegrator Create(ParameterDictionary parameters, Camera camera, Primitive aggregate,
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
            int stageTotal = parameters.GetOneInt("stages", 4);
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
            MLTIntegrator chains = new MLTIntegrator(camera, aggregate, lights, maxDepth, nBootstrap, (int)nChains,
                                     mutationsPerPixel, sigma, largeStepProbability, regularize, volpath, sensor,
                                     importanceName != "luminance", schedule.Length,
                                     parameters.GetOneFloat("noiseexponent", 1), parameters.GetOneFloat("noiseepsilon", 0.05f),
                                     parameters.GetOneInt("noiseblur", 3), parameters.GetOneFloat("importancerange", 16),
                                     parameters.GetOneBool("writeimportance", false), parameters.GetOneInt("noisegroups", 8),
                                     parameters.GetOneBool("noiserobust", true), parameters.GetOneFloat("stagegrowth", 2), schedule,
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
            chains.luminanceScale = Math.Clamp(parameters.GetOneFloat("luminancescale", 1), 0, 1);
            // (not in pbrt-v4) "integralbdpt": the weights of the strategies are the running sums of the subpaths, from "minpathlength" on
            if (pathEstimator == "integralbdpt")
            {
                chains.onlineMis = true;
                chains.minPathDepth = Math.Max(0, parameters.GetOneInt("minpathlength", 0));
            }
            return chains;
        }

        // MLTIntegrator Private Members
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
        bool noiseImportance, writeImportance, noiseRobust;
        Float luminanceScale = 1;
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
