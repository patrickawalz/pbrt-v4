// (not in pbrt-v4) noiseaware.cs
//
// What the integrators with an importance share (mlt, jrlt, emlt, ejrlt, and the pixel samplers volpath, bdpt, integralvolpath and integralbdpt): an
// ImportanceModel, which the integrator asks for the distribution that picks the pixels (the target of the chains, the weight of a pixel that is
// visited by itself) and for the stages that it goes through. Three models plug in:
//   GeneralImportance      "general":   every pixel with light is as important as any other (the user's mask aside)
//   LuminanceImportance    "luminance": a pixel is as important as it is bright (the importance of mlt)
//   NoiseAwareImportance   "noise":     the importance learns from the noise of the stages (the map of mltimportance.cs: pilot, noise and tail stages,
//                                       the mask and the fireflies of the viewer) and follows the luminance as far as the luminance scale says
// The integrator does not know which it has: what a model does not do (learn, listen to the viewer, declare to the session) is nothing in it.

using System;
using System.Threading;

namespace pbrt
{
    using static pbrt;

    public abstract class ImportanceModel
    {
        // NoiseAwareControl Public Members
        // What the chains follow beside the weight of the pixel: c^(exponent s), where s is the luminance scale (1: as the importance of mlt)
        public Float LuminanceScale { get; protected set; }
        // The shares of the pilot, the noise and the tail stages in the mixture (they do not have to add up to one)
        public Float MixturePilot { get; private set; }
        public Float MixtureNoise { get; private set; }
        public Float MixtureTail { get; private set; }

        // The tail exponent of the importance of the tail stages
        public Float TailExponent = 0.75f;
        // Whether the model learns from the noise of the stages (and so has stages of its own, and listens to the viewer)
        public virtual bool LearnsNoise { get { return false; } }
        // Whether the passes are the noise stages of a progressive render (no stage loop)
        public virtual bool Progressive { get { return false; } }

        // NoiseAwareControl Public Methods
        protected ImportanceModel(Float luminanceScale, Float mixturePilot, Float mixtureNoise, Float mixtureTail, Float fireflyBoost, int fireflyGrow,
                                  string importanceMaskFilename, Float importanceMaskBlend)
        {
            LuminanceScale = luminanceScale;
            MixturePilot = mixturePilot;
            MixtureNoise = mixtureNoise;
            MixtureTail = mixtureTail;
            this.fireflyBoost = fireflyBoost;
            this.fireflyGrow = fireflyGrow;
            this.importanceMaskFilename = importanceMaskFilename;
            this.importanceMaskBlend = importanceMaskBlend;
            pendingFireflyBoost = fireflyBoost;
            pendingFireflyGrow = fireflyGrow;
            appliedFireflyBoost = fireflyBoost;
        }

        // The luminance scale, from the scene ("luminancescale" is in [0, 1])
        // (only the noise aware model has one that the scene sets: general is 0 and luminance is 1)
        public virtual void SetLuminanceScale(Float luminanceScale)
        {
        }

        // The map of the importance of the film, with the boost of the fireflies and the mask that the scene names
        public virtual MLTImportanceMap CreateMap(Film film, Float importanceRange)
        {
            MLTImportanceMap importance = new MLTImportanceMap(film.PixelBounds(), importanceRange);
            importance.SetFireflyBoost(FirefliesAlone ? 0 : fireflyBoost, fireflyGrow);
            if (importanceMaskFilename != "")
            {
                // The image that the user painted: black where no extra samples are wanted, white where most are
                importance.SetUserMask(ReadImportanceMask(film.PixelBounds()), importanceMaskBlend);
            }
            return importance;
        }

        // The detector of the outlier paths (Bitterli and Jarosz 2019, per-pixel cascaded luminance counts), which marks the pixel of an outlier
        // path on the firefly map, besides the groups of the noise estimate; null when the model has none. The classification reads the counts
        // of the stages before, so it is fixed during a stage and the importance that follows from it does not depend on the stage itself.
        public virtual MLTOutlierDetector PathDetector { get { return null; } }

        // Whether the model marks the pixels of the outlier paths (it has the detector once the map is made)
        public virtual bool FlagsPathOutliers { get { return false; } }

        // A path that is an independent sample of the path space (a candidate, a large step, a sample of a pixel) at the raster position p with
        // the luminance c: marked on the noise estimate if it is an outlier, and counted by the detector (FlagPath marks only, for the integrators
        // that record the paths in the detector themselves)
        public virtual void NotePath(Point2f p, Float cValue, MLTNoiseEstimate noise, Point2i origin)
        {
        }

        public virtual void FlagPath(Point2f p, Float cValue, MLTNoiseEstimate noise, Point2i origin)
        {
        }

        // The render tells the viewer that it is noise aware, so that the windows of the viewer for it open
        public virtual void Declare(RenderSession session)
        {
        }

        // The part of the importance that is the contribution of the state: c^(exponent s), where s is the luminance scale (1: as the importance
        // of mlt, 0: one where the state carries light and zero where it does not, so that the chains visit the pixels in proportion to the weight
        // alone). The image is unbiased for any s, since the importance is positive wherever the contribution is.
        public Float Target(Float cValue, Float exponent)
        {
            if (LuminanceScale >= 1)
            {
                return exponent == 1 ? cValue : MathF.Pow(cValue, exponent);
            }
            if (!(cValue > 0))
            {
                return 0;
            }
            return LuminanceScale <= 0 ? 1 : MathF.Pow(cValue, exponent * LuminanceScale);
        }

        // The shares of the pilot, the noise and the tail stages of the mixture, which add up to one
        public void GetShares(out Float pilot, out Float noise, out Float tail)
        {
            Float sum = MixturePilot + MixtureNoise + MixtureTail;
            pilot = MixturePilot / sum;
            noise = MixtureNoise / sum;
            tail = MixtureTail / sum;
        }

        // The importance of a state with luminance c at a raster position for a kind of chain: 0 pilot c, 1 noise c w, 2 tail c^beta w
        public virtual Float KindImportance(MLTImportanceMap importance, int kind, Float cValue, Point2f pRaster)
        {
            if (kind == 0)
            {
                return Target(cValue, 1) * importance.UserWeight(pRaster);
            }
            importance.PixelWeights(pRaster, out Float noiseWeight, out Float tailWeight);
            return kind == 1 ? Target(cValue, 1) * noiseWeight : Target(cValue, TailExponent) * tailWeight;
        }

        // What the viewer has painted or set waits for the end of the stage: this takes it from the session (after every pass)
        public virtual void Poll(RenderSession session)
        {
        }

        protected void TakeFromViewer(RenderSession session)
        {
            if (session.UserMask != null && session.UserMask(out Float[] painted, out Float paintedBlend))
            {
                pendingMask = painted;
                pendingBlend = paintedBlend;
            }
            if (session.NoiseSettings != null && session.NoiseSettings(out float setBoost, out int setGrow, out float setPilot, out float setNoise, out float setTail))
            {
                pendingSettings = true;
                pendingFireflyBoost = setBoost;
                pendingFireflyGrow = setGrow;
                pendingShares = setPilot + setNoise + setTail > 0;
                pendingPilot = setPilot;
                pendingNoise = setNoise;
                pendingTail = setTail;
            }
        }

        // Whether the shares of the mixture that are all zero mean the fireflies alone (the pixel samplers: the weight of a pixel is then that of the
        // firefly boost, flat where there are no fireflies); the chains have no such mixture and keep the shares they have
        // "reseedchains" true: every pass of a noise aware progressive epoch starts its chains again from seeds drawn from the bootstrap samples in proportion to
        // the importance map (the noise aware map picks the chains that explore in the pass), in place of carrying the chains over from the pass before
        public static bool ReseedChains;

        public bool FirefliesAlone;

        // (the pixel samplers) The share of the samples that goes to the pixels with fireflies, before the others are mixed in: the boost of the viewer's
        // slider (0 to 10) over ten. 1 is the fireflies alone, whatever the shares of the mixture say
        public Float FireflyMixShare
        {
            get { return FirefliesAlone ? Math.Clamp(appliedFireflyBoost / 10, 0, 1) : 0; }
        }

        Float appliedFireflyBoost;

        protected virtual void SetPathOutliers(bool on)
        {
        }

        // Whether the viewer has painted or set something that has not been applied yet (the stage ends early when it has)
        public virtual bool HasPending
        {
            get { return false; }
        }

        protected bool ViewerHasPending
        {
            get { return pendingMask != null || pendingSettings; }
        }

        // The end of a stage: the mask that was painted, the boost of the fireflies, the shares of the mixture and what the chains follow take effect
        public virtual void ApplyPending(RenderSession session, MLTImportanceMap importance)
        {
        }

        protected void ApplyFromViewer(RenderSession session, MLTImportanceMap importance)
        {
            if (pendingMask != null)
            {
                importance.ReplaceUserMask(pendingMask, pendingBlend);
                pendingMask = null;
            }
            if (pendingSettings)
            {
                importance.SetFireflyBoost(FirefliesAlone ? 0 : pendingFireflyBoost, pendingFireflyGrow);
                if (session.PathOutliersWanted != 0)
                {
                    SetPathOutliers(session.PathOutliersWanted == 2);
                }
                appliedFireflyBoost = pendingFireflyBoost;
                LuminanceScale = session.ResolveLuminanceScale(LuminanceScale);
                if (pendingShares)
                {
                    MixturePilot = pendingPilot;
                    MixtureNoise = pendingNoise;
                    MixtureTail = pendingTail;
                    pendingShares = false;
                }
                pendingSettings = false;
            }
        }

        // What the viewer has set while a stage was rendered, applied at once (between the epochs of emlt)
        public void PollAndApply(RenderSession session, MLTImportanceMap importance)
        {
            Poll(session);
            ApplyPending(session, importance);
        }

        // The map of the importance from the noise of a stage
        public virtual void UpdateFromStage(MLTImportanceMap importance, MLTNoiseEstimate noise, int passes, MLTNoiseEstimate clean = null)
        {
        }

        // The number of stages of the render (a model that does not learn has one) and what stage a stage is
        public virtual int StageCount(int mutationsPerPixel)
        {
            return 1;
        }

        public virtual MLTStageKind StageKind(int stage)
        {
            return MLTStageKind.Pilot;
        }

        // What measures the noise of a stage (nothing, for a model that does not learn from it)
        public virtual MLTNoiseEstimate NewNoiseEstimate(MLTImportanceMap importance, int groups)
        {
            return null;
        }

        // The weight of the pixel (x, y) that is visited by itself (the pixel samplers), in a distribution of the pixels, where meanLuminance is the mean
        // luminance of its samples so far: the luminance to the power of the scale, and what the map says about the noise
        public virtual Float PixelWeight(MLTImportanceMap map, int x, int y, Float meanLuminance)
        {
            Float luminanceWeight = LuminanceScale > 0 && meanLuminance > 0 ? MathF.Pow(meanLuminance, LuminanceScale) : 1;
            return luminanceWeight * map.UserWeight(x, y);
        }

        // The maps of the importance as layers of the film (the AOVs "variance", "firefly", "noise_importance", "tail_importance", "user_mask",
        // "painted_mask", "importance" and "target_importance"), for the layers that the viewer lists; the ones that the film does not ask for
        // are skipped
        public virtual void PublishLayers(Film film, MLTImportanceMap importance)
        {
            AovBuffer buffer = film.GetAovBuffer();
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
                buffer.SetLayer("importance", importance.MixedCopy(MixturePilot, MixtureNoise, MixtureTail));
            }
            if (buffer.HasLayer("target_importance"))
            {
                buffer.SetLayer("target_importance", importance.TargetCopy(MixturePilot, MixtureNoise, MixtureTail, LuminanceScale));
            }
        }

        // NoiseAwareControl Private Methods
        // The mask is resampled to the pixels of the film by the position in the image (the nearest pixel), and read as a linear grey (no sRGB
        // curve), so that a mid grey is half as important as white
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

        // NoiseAwareControl Private Members
        readonly string importanceMaskFilename;
        readonly Float importanceMaskBlend;
        readonly Float fireflyBoost;
        readonly int fireflyGrow;
        Float[] pendingMask;
        Float pendingBlend = 0.5f;
        bool pendingSettings;
        Float pendingFireflyBoost;
        int pendingFireflyGrow;
        bool pendingShares;
        Float pendingPilot, pendingNoise, pendingTail;
    }

    // "general": every pixel that carries light is as important as any other, and the chains of mlt visit the pixels evenly (the mask of the user aside)
    public sealed class GeneralImportance : ImportanceModel
    {
        public GeneralImportance(Float fireflyBoost, int fireflyGrow, string importanceMaskFilename, Float importanceMaskBlend)
            : base(0, 1, 0, 0, fireflyBoost, fireflyGrow, importanceMaskFilename, importanceMaskBlend)
        {
        }
    }

    // "luminance": a pixel is as important as it is bright, which is the importance of mlt
    public sealed class LuminanceImportance : ImportanceModel
    {
        public LuminanceImportance(Float fireflyBoost, int fireflyGrow, string importanceMaskFilename, Float importanceMaskBlend)
            : base(1, 1, 0, 0, fireflyBoost, fireflyGrow, importanceMaskFilename, importanceMaskBlend)
        {
        }
    }

    // "noise": the importance learns from the noise of the stages, and follows the luminance as far as the luminance scale says
    public sealed class NoiseAwareImportance : ImportanceModel
    {
        // The parameters of the noise map (the update of the map from the noise of a stage)
        public Float NoiseExponent = 1, NoiseEpsilon = 0.05f, FireflyShare = 0.5f, NoiseSigma = 1;
        public int NoiseBlurRadius = 3;
        public bool NoiseRobust = true;
        public MLTNoiseVariant NoiseVariant;
        // The stages (the schedule, or the number of stages when there is none), and whether the passes are the stages of a progressive render
        public MLTStageKind[] Schedule;
        public int Stages = 4;
        public bool ProgressiveStages;
        // Whether the outlier paths mark their pixels on the firefly map (the detector of the paths, besides the one of the groups)
        public bool PathOutliers = true;
        // (the copies of the integrators) Print, every stage, how the variance of the group estimates of a pixel splits into that of the visits and that of the values
        public bool GroupDiagnostic;

        public NoiseAwareImportance(Float luminanceScale, Float mixturePilot, Float mixtureNoise, Float mixtureTail, Float fireflyBoost, int fireflyGrow,
                                    string importanceMaskFilename, Float importanceMaskBlend)
            : base(luminanceScale, mixturePilot, mixtureNoise, mixtureTail, fireflyBoost, fireflyGrow, importanceMaskFilename, importanceMaskBlend)
        {
        }

        public override void SetLuminanceScale(Float luminanceScale)
        {
            LuminanceScale = luminanceScale;
        }

        public override MLTImportanceMap CreateMap(Film film, Float importanceRange)
        {
            MLTImportanceMap importance = base.CreateMap(film, importanceRange);
            pathOutliersAtStart = PathOutliers;
            if (pathOutliersAtStart)
            {
                pathDetector = new MLTOutlierDetector(film.PixelBounds(), 2);
            }
            return importance;
        }

        public override MLTOutlierDetector PathDetector { get { return pathDetector; } }

        public override bool FlagsPathOutliers { get { return pathOutliersAtStart; } }

        // (the viewer) Whether the outlier paths mark their pixels on the firefly map; a render that started without the detector has none to switch on
        protected override void SetPathOutliers(bool on)
        {
            PathOutliers = on;
        }

        public override void FlagPath(Point2f p, Float cValue, MLTNoiseEstimate noise, Point2i origin)
        {
            if (PathOutliers && pathDetector != null && noise != null && cValue > 0 && pathDetector.IsBrightOutlier(p, cValue))
            {
                noise.AddOutlier((int)p.x - origin.x, (int)p.y - origin.y);
            }
        }

        public override void NotePath(Point2f p, Float cValue, MLTNoiseEstimate noise, Point2i origin)
        {
            if (pathDetector == null || noise == null || !(cValue > 0))
            {
                return;
            }
            FlagPath(p, cValue, noise, origin);
            pathDetector.Record(p, cValue);
            Interlocked.Increment(ref recordedPaths);
        }

        public override bool LearnsNoise { get { return true; } }
        public override bool Progressive { get { return ProgressiveStages; } }

        public override void Declare(RenderSession session)
        {
            session.DeclareNoiseAware(LuminanceScale);
        }

        public override void Poll(RenderSession session)
        {
            TakeFromViewer(session);
        }

        public override bool HasPending { get { return ViewerHasPending; } }

        public override void ApplyPending(RenderSession session, MLTImportanceMap importance)
        {
            ApplyFromViewer(session, importance);
        }

        public override void UpdateFromStage(MLTImportanceMap importance, MLTNoiseEstimate noise, int passes, MLTNoiseEstimate clean = null)
        {
            if (GroupDiagnostic)
            {
                PrintGroupDiagnostic(noise, passes);
            }
            importance.UpdateFromStage(noise, passes, NoiseExponent, NoiseEpsilon, NoiseBlurRadius, NoiseRobust, TailExponent, clean, NoiseVariant,
                                       FireflyShare, NoiseSigma);
            // The paths of the stage join the counts of the detector when it ends (the integrators that record the paths themselves commit them themselves)
            if (pathDetector != null && recordedPaths > 0)
            {
                pathDetector.Commit((double)recordedPaths / pathDetector.PixelCount);
                recordedPaths = 0;
            }
        }

        public override int StageCount(int mutationsPerPixel)
        {
            return Math.Max(1, Math.Min(Schedule != null ? Schedule.Length : Stages, mutationsPerPixel));
        }

        public override MLTStageKind StageKind(int stage)
        {
            return stage == 0 ? MLTStageKind.Pilot : (Schedule != null ? Schedule[Math.Min(stage, Schedule.Length - 1)] : MLTStageKind.Noise);
        }

        public override MLTNoiseEstimate NewNoiseEstimate(MLTImportanceMap importance, int groups)
        {
            return new MLTNoiseEstimate(importance, groups, GroupDiagnostic);
        }

        // The estimate of a group g of a pixel is the sum s_g of the values of its visits n_g, so s_g = n_g m_g with m_g the mean value of a visit. The squared
        // coefficient of variation across the groups of s_g is about that of n_g plus that of m_g: the first is the randomness of how often the chains of a
        // group came to the pixel, the second that of what they found there. Pixels with fewer than 2 visits a group are left out.
        void PrintGroupDiagnostic(MLTNoiseEstimate noise, int passes)
        {
            if (!noise.TracksGroupVisits)
            {
                return;
            }
            int groups = noise.Groups;
            System.Collections.Generic.List<double> countCv = new System.Collections.Generic.List<double>();
            System.Collections.Generic.List<double> valueCv = new System.Collections.Generic.List<double>();
            System.Collections.Generic.List<double> sumCv = new System.Collections.Generic.List<double>();
            int pixelCount = 0;
            int countDominated = 0;
            double visitSum = 0;
            for (int pixel = 0; pixel < noise.PixelCount; ++pixel)
            {
                double total = noise.Visits(pixel);
                if (total / groups < 2)
                {
                    continue;
                }
                double meanCount = 0, meanSum = 0, meanValue = 0;
                bool allGroupsVisited = true;
                for (int k = 0; k < groups; ++k)
                {
                    meanCount += noise.GroupVisits(k, pixel) / groups;
                    meanSum += noise.Sum(k, pixel) / groups;
                    if (noise.GroupVisits(k, pixel) > 0)
                    {
                        meanValue += noise.Sum(k, pixel) / noise.GroupVisits(k, pixel) / groups;
                    }
                    else
                    {
                        allGroupsVisited = false;
                    }
                }
                if (!allGroupsVisited || !(meanSum > 0))
                {
                    continue;
                }
                double countSquares = 0, sumSquares = 0, valueSquares = 0;
                for (int k = 0; k < groups; ++k)
                {
                    double count = noise.GroupVisits(k, pixel);
                    double value = noise.Sum(k, pixel) / count;
                    countSquares += (count - meanCount) * (count - meanCount);
                    sumSquares += (noise.Sum(k, pixel) - meanSum) * (noise.Sum(k, pixel) - meanSum);
                    valueSquares += (value - meanValue) * (value - meanValue);
                }
                double countVariation = countSquares / (groups - 1) / (meanCount * meanCount);
                double valueVariation = valueSquares / (groups - 1) / (meanValue * meanValue);
                countCv.Add(countVariation);
                valueCv.Add(valueVariation);
                sumCv.Add(sumSquares / (groups - 1) / (meanSum * meanSum));
                if (countVariation > valueVariation)
                {
                    ++countDominated;
                }
                ++pixelCount;
                visitSum += total;
            }
            if (pixelCount == 0)
            {
                Console.Error.WriteLine("DIAG no pixel has two visits a group yet");
                return;
            }
            countCv.Sort();
            valueCv.Sort();
            sumCv.Sort();
            Console.Error.WriteLine(StringPrintf("DIAG stage of %d passes: %d pixels, %f visits a pixel; median squared variation across the groups: " +
                                                 "visits %f, values per visit %f, sums %f; visits dominate in %f%% of the pixels",
                                                 passes, pixelCount, visitSum / pixelCount, countCv[pixelCount / 2], valueCv[pixelCount / 2],
                                                 sumCv[pixelCount / 2], 100.0 * countDominated / pixelCount));
        }

        public override Float PixelWeight(MLTImportanceMap map, int x, int y, Float meanLuminance)
        {
            Float luminanceWeight = LuminanceScale > 0 && meanLuminance > 0 ? MathF.Pow(meanLuminance, LuminanceScale) : 1;
            return luminanceWeight * map.MixedVisitWeight(x, y, MixturePilot, MixtureNoise, MixtureTail);
        }

        MLTOutlierDetector pathDetector;
        bool pathOutliersAtStart;
        long recordedPaths;
    }
}  // namespace pbrt
