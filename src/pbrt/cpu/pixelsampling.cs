// (not in pbrt-v4) pixelsampling.cs
//
// How the integrators that render pixel by pixel (volpath, bdpt, integralvolpath, integralbdpt) spread their samples over the film.
//
// passorder "scatter": a pass visits the tiles of the film in a random order, not row after row, so the image fills in everywhere at once.
//
// pixelimportance "noise": noise aware importance for pixel samples, as mlt has it (mltimportance.cs). Every pixel takes at least one sample in a
// pass, and the noisy pixels take more: a pixel has a number q of samples a pass (one or more, "extrasamples" more than one on average), and
// takes floor(q) samples and one more with the probability of the rest. The pass adds the mean of the samples that the pixel took, and counts
// as one sample (the weight of the film is divided among them), so the image is the mean over the passes of unbiased estimates: the number of
// samples of a pass does not depend on the samples of that pass (q comes from the passes before it, and the extra sample is a coin toss), and
// the mean of n samples has the same expectation whatever n is. The noise map is the one of mlt: the variance of K groups of passes, robust
// against fireflies, in every pixel, denoised, and a pixel is visited in proportion to the standard deviation of its relative error
// (Neyman allocation). A first stage of "importancepilot" passes takes one sample in every pixel; the stages grow by "stagegrowth". The mask
// that the viewer paints and the firefly boost of the viewer work as they do for mlt.

using System;
using System.Collections.Generic;

namespace pbrt
{
    using static pbrt;

    // PixelSamplingOptions Definition
    public sealed class PixelSamplingOptions
    {
        public bool scatter;
        public int tileSize;
        // What picks the pixels (importance.cs): general (every pixel as the next), luminance (as bright as it is) or noise (learns from the noise)
        public ImportanceModel model;
        // Whether the pixels are weighted at all (a model other than the general one)
        public bool weighted;
        public int pilotPasses;
        public Float stageGrowth;
        // The passes between two updates of the maps of the noise (0: a pilot of importancepilot passes, then stages that grow by stagegrowth)
        public int updateInterval;
        public Float noiseExponent, noiseEpsilon, importanceRange, fireflyShare, noiseSigma, fireflyBoost;
        public int noiseBlurRadius, noiseGroups, fireflyGrow;
        public Float extraSamples;
        public bool noiseRobust;

        // The options of an integrator that renders pixel by pixel, null for the plain passes of pbrt-v4
        public static PixelSamplingOptions Parse(ParameterDictionary parameters, Camera camera, Sampler sampler, FileLoc loc)
        {
            string order = parameters.GetOneString("passorder", "tiles");
            string importance = parameters.GetOneString("pixelimportance", "uniform");
            if (order != "tiles" && order != "scatter")
            {
                ErrorExit(loc, StringPrintf("%s: unknown \"passorder\"; use \"tiles\" or \"scatter\".", order));
            }
            if (importance != "uniform" && importance != "general" && importance != "luminance" && importance != "noise")
            {
                ErrorExit(loc, StringPrintf("%s: unknown \"pixelimportance\"; use \"uniform\", \"general\", \"luminance\" or \"noise\".", importance));
            }
            PixelSamplingOptions options = new PixelSamplingOptions();
            options.scatter = order == "scatter";
            options.tileSize = Math.Clamp(parameters.GetOneInt("scattertile", 1), 1, 64);
            options.weighted = importance == "luminance" || importance == "noise";
            options.pilotPasses = Math.Max(1, parameters.GetOneInt("importancepilot", 16));
            options.extraSamples = Math.Max(0, parameters.GetOneFloat("extrasamples", 1));
            options.stageGrowth = Math.Max(1.05f, parameters.GetOneFloat("stagegrowth", 2));
            options.noiseExponent = parameters.GetOneFloat("noiseexponent", 1);
            options.noiseEpsilon = parameters.GetOneFloat("noiseepsilon", 0.05f);
            options.noiseBlurRadius = parameters.GetOneInt("noiseblur", 3);
            options.importanceRange = Math.Min(parameters.GetOneFloat("importancerange", 16), PixelSampling.MaxCalls);
            options.noiseGroups = Math.Max(2, parameters.GetOneInt("noisegroups", 8));
            options.updateInterval = Math.Max(0, parameters.GetOneInt("updateinterval", 0));
            if (options.updateInterval > 0)
            {
                options.updateInterval = Math.Max(2, options.updateInterval);
                options.noiseGroups = Math.Min(options.noiseGroups, options.updateInterval);
                options.pilotPasses = options.updateInterval;
                options.stageGrowth = 1;
            }
            options.noiseRobust = parameters.GetOneBool("noiserobust", true);
            options.fireflyShare = parameters.GetOneFloat("fireflyshare", 0.5f);
            options.noiseSigma = parameters.GetOneFloat("noisesigma", 1);
            options.fireflyBoost = parameters.GetOneFloat("fireflyboost", 0);
            options.fireflyGrow = parameters.GetOneInt("fireflygrow", 2);
            string variant = parameters.GetOneString("noisevariant", "mask");
            MLTNoiseVariant noiseVariant = variant == "mask" ? MLTNoiseVariant.Mask :
                                           (variant == "maskmax" ? MLTNoiseVariant.MaskMax :
                                           (variant == "perceptual" ? MLTNoiseVariant.Perceptual :
                                           (variant == "perceptuallog" ? MLTNoiseVariant.PerceptualLog : MLTNoiseVariant.Baseline)));
            if (variant != "baseline" && variant != "mask" && variant != "maskmax" && variant != "perceptual" && variant != "perceptuallog")
            {
                ErrorExit(loc, StringPrintf("%s: unknown \"noisevariant\"; use \"baseline\", \"mask\", \"maskmax\", \"perceptual\" or \"perceptuallog\".", variant));
            }
            if (importance == "noise")
            {
                // (the pixels follow the weight alone by default, "luminancescale" 1 also follows the luminance as mlt does; the shares of the stages by
                // default are the noise stage alone)
                Float mixturePilot = Math.Max(0, parameters.GetOneFloat("mixturepilot", 0));
                Float mixtureNoise = Math.Max(0, parameters.GetOneFloat("mixturenoise", 1));
                Float mixtureTail = Math.Max(0, parameters.GetOneFloat("mixturetail", 0));
                // (all three zero: the fireflies alone, 1 plus "fireflyboost" on the pixels that the firefly map flags and the pixels near them)
                NoiseAwareImportance noiseModel = new NoiseAwareImportance(Math.Clamp(parameters.GetOneFloat("luminancescale", 0), 0, 1), mixturePilot, mixtureNoise,
                                                                           mixtureTail, options.fireflyBoost, options.fireflyGrow, "", 0.5f);
                noiseModel.NoiseExponent = options.noiseExponent;
                noiseModel.NoiseEpsilon = options.noiseEpsilon;
                noiseModel.NoiseBlurRadius = options.noiseBlurRadius;
                noiseModel.NoiseRobust = options.noiseRobust;
                noiseModel.NoiseVariant = noiseVariant;
                noiseModel.FireflyShare = options.fireflyShare;
                noiseModel.NoiseSigma = options.noiseSigma;
                noiseModel.PathOutliers = parameters.GetOneBool("pathoutliers", true);
                noiseModel.GroupDiagnostic = parameters.GetOneBool("groupdiagnostic", false);
                noiseModel.FirefliesAlone = true;
                options.model = noiseModel;
            }
            else if (importance == "luminance")
            {
                options.model = new LuminanceImportance(options.fireflyBoost, options.fireflyGrow, "", 0.5f);
            }
            else
            {
                options.model = new GeneralImportance(options.fireflyBoost, options.fireflyGrow, "", 0.5f);
            }
            if (options.weighted)
            {
                if (!(sampler is IndependentSampler))
                {
                    ErrorExit(loc, "\"pixelimportance\" \"luminance\" and \"noise\" take the samples of a pixel from the independent sampler; use Sampler \"independent\".");
                }
            }
            if (!options.scatter && !options.weighted)
            {
                return null;
            }
            return options;
        }
    }

    // PixelSampling Definition: the weights of the pixels of a render, and what a pixel does in a pass
    public sealed class PixelSampling
    {
        // The most samples that a pixel takes in a pass
        public const int MaxCalls = 64;

        // What each sample of the pixel that a thread renders is weighted by: 1 / calls (the pass adds the mean of its samples, and a weight of one)
        [ThreadStatic] public static bool Active;
        [ThreadStatic] public static Float WeightScale;

        // PixelSampling Public Methods
        public PixelSampling(Film film, PixelSamplingOptions options)
        {
            Bounds2i bounds = film.PixelBounds();
            this.film = film;
            this.options = options;
            originX = bounds.pMin.x;
            originY = bounds.pMin.y;
            width = bounds.pMax.x - bounds.pMin.x;
            height = bounds.pMax.y - bounds.pMin.y;
            model = options.model;
            map = model.CreateMap(film, options.importanceRange);
            estimate = model.NewNoiseEstimate(map, options.noiseGroups);
            probabilities = new Float[width * height];
            luminanceSums = new double[width * height];
            luminanceCounts = new int[width * height];
            Array.Fill(probabilities, (Float)1);
            stageLength = Math.Max(options.pilotPasses, options.noiseGroups);
            PublishLayers();
        }

        // The number of samples that the pixel takes in the pass: floor(q), and one more with the probability of the rest of q
        public int Calls(Point2i pPixel, int pass)
        {
            Float q = probabilities[(pPixel.y - originY) * width + (pPixel.x - originX)];
            int whole = (int)MathF.Floor(q);
            Float rest = q - whole;
            ulong h = (ulong)(uint)pPixel.x * 0x9E3779B97F4A7C15ul ^ (ulong)(uint)pPixel.y * 0xC2B2AE3D27D4EB4Ful ^
                      (ulong)(uint)pass * 0x165667B19E3779F9ul;
            h ^= h >> 33;
            h *= 0xff51afd7ed558ccdul;
            h ^= h >> 33;
            h *= 0xc4ceb9fe1a85ec53ul;
            h ^= h >> 33;
            Float u = (Float)((h >> 40) / 16777216.0);
            return Math.Max(1, Math.Min(MaxCalls, whole + (u < rest ? 1 : 0)));
        }

        // A sample of the pixel in the pass, with luminance y (before the scaling by 1 / q)
        public void Record(Point2i pPixel, int pass, Float y)
        {
            estimate?.Add(pPixel.x - originX, pPixel.y - originY, pass % options.noiseGroups, 1, WeightScale * y);
            model.NotePath(new Point2f(pPixel.x + 0.5f, pPixel.y + 0.5f), y, estimate, new Point2i(originX, originY));
            int index = (pPixel.y - originY) * width + (pPixel.x - originX);
            luminanceSums[index] += y;
            ++luminanceCounts[index];
        }

        // A pass has been rendered: when the stage is over (or the viewer has painted something), the weights of the next one
        public void EndPass(int passesDone, RenderSession session)
        {
            ++stagePasses;
            if (session != null)
            {
                model.Poll(session);
            }
            bool painting = model.HasPending;
            if (stagePasses < stageLength && !(painting && stagePasses >= options.noiseGroups))
            {
                return;
            }
            model.UpdateFromStage(map, estimate, stagePasses);
            model.ApplyPending(session, map);
            SetProbabilities();
            PublishLayers();
            estimate = model.NewNoiseEstimate(map, options.noiseGroups);
            stagePasses = 0;
            stageLength = Math.Max(options.noiseGroups, (int)MathF.Ceiling(stageLength * options.stageGrowth));
        }

        // PixelSampling Private Methods
        // The maps as layers of the film, for the layers that the viewer lists (as mlt does, "variance", "firefly", "user_mask",
        // "painted_mask" from the map of the noise, and the importance of the pixels, which is the number of samples a pass of each, on a
        // logarithmic scale around its mean; "noise_importance" is the visit weight of the noise map on its
        // own logarithmic scale). The ones that the film does not ask for are skipped.
        void PublishLayers()
        {
            AovBuffer buffer = film.GetAovBuffer();
            if (buffer == null)
            {
                return;
            }
            foreach (string name in new string[] { "variance", "firefly", "user_mask", "painted_mask" })
            {
                if (buffer.HasLayer(name))
                {
                    buffer.SetLayer(name, map.LayerCopy(name));
                }
            }
            if (buffer.HasLayer("importance"))
            {
                // The number of samples a pass on a logarithmic scale around its mean, which is in the middle (grey)
                double meanSamples = 0;
                for (int i = 0; i < probabilities.Length; ++i)
                {
                    meanSamples += probabilities[i];
                }
                meanSamples /= probabilities.Length;
                float[] shown = new float[probabilities.Length];
                for (int i = 0; i < shown.Length; ++i)
                {
                    shown[i] = Math.Clamp(0.5f + 0.5f * MathF.Log((float)(Math.Max(wantedSamples != null ? wantedSamples[i] : probabilities[i], 1e-6f) / meanSamples)) / MathF.Log(options.importanceRange), 0f, 1f);
                }
                buffer.SetLayer("importance", shown);
            }
            if (buffer.HasLayer("target_importance"))
            {
                // (the samples that a pixel takes in a pass: its visit weight times its luminance to the power of the luminance scale)
                float[] shown = new float[probabilities.Length];
                double meanSamples = 0;
                for (int i = 0; i < probabilities.Length; ++i)
                {
                    meanSamples += probabilities[i];
                }
                meanSamples /= probabilities.Length;
                for (int i = 0; i < shown.Length; ++i)
                {
                    shown[i] = Math.Clamp(0.5f + 0.5f * MathF.Log((float)(Math.Max(wantedSamples != null ? wantedSamples[i] : probabilities[i], 1e-6f) / meanSamples)) / MathF.Log(options.importanceRange), 0f, 1f);
                }
                buffer.SetLayer("target_importance", shown);
            }
            if (buffer.HasLayer("noise_importance"))
            {
                float[] shown = new float[probabilities.Length];
                for (int y = 0; y < height; ++y)
                {
                    for (int x = 0; x < width; ++x)
                    {
                        shown[y * width + x] = Math.Clamp(0.5f + 0.5f * MathF.Log(map.VisitWeight(x, y)) / MathF.Log(options.importanceRange), 0f, 1f);
                    }
                }
                buffer.SetLayer("noise_importance", shown);
            }
            if (buffer.HasLayer("tail_importance"))
            {
                float[] shown = new float[probabilities.Length];
                for (int y = 0; y < height; ++y)
                {
                    for (int x = 0; x < width; ++x)
                    {
                        shown[y * width + x] = Math.Clamp(0.5f + 0.5f * MathF.Log(map.TailVisitWeight(x, y)) / MathF.Log(options.importanceRange), 0f, 1f);
                    }
                }
                buffer.SetLayer("tail_importance", shown);
            }
        }

        // The samples a pass of every pixel: one or more, a multiple c of the visit weight of the noise map for the pixels that want more than
        // one, and c such that the mean is one plus the extra samples
        void SetProbabilities()
        {
            Float[] target = new Float[probabilities.Length];
            for (int y = 0; y < height; ++y)
            {
                for (int x = 0; x < width; ++x)
                {
                    int index = y * width + x;
                    Float mean = luminanceCounts[index] > 0 ? (Float)(luminanceSums[index] / luminanceCounts[index]) : 1;
                    target[index] = model.PixelWeight(map, x, y, mean);
                }
            }
            Float fireflyMix = model.FireflyMixShare;
            if (fireflyMix > 0)
            {
                // The share of the samples that goes to the pixels with fireflies (and the ones around them): their weights are spread over those pixels alone, the
                // others take the rest as they were
                Float[] area = map.FireflyArea();
                double sumArea = 0;
                double sumTarget = 0;
                for (int i = 0; i < target.Length; ++i)
                {
                    sumArea += area[i];
                    sumTarget += target[i];
                }
                if (sumArea > 0 && sumTarget > 0)
                {
                    for (int i = 0; i < target.Length; ++i)
                    {
                        target[i] = (Float)((1 - fireflyMix) * target[i] / sumTarget + fireflyMix * area[i] / sumArea) * target.Length;
                    }
                }
            }
            double wanted = 1 + options.extraSamples;
            double low = 0, high = MaxCalls;
            Float[] q = new Float[probabilities.Length];
            for (int iteration = 0; iteration < 40; ++iteration)
            {
                double c = 0.5 * (low + high);
                double mean = 0;
                for (int i = 0; i < q.Length; ++i)
                {
                    q[i] = (Float)Math.Clamp(c * target[i], 1, MaxCalls);
                    mean += q[i];
                }
                mean /= q.Length;
                if (mean < wanted)
                {
                    low = c;
                }
                else
                {
                    high = c;
                }
            }
            probabilities = q;
            // (the importance of the pixels as it is wanted, before a pixel is given the one sample that a pass takes at least: the layers show it)
            double scale = 0.5 * (low + high);
            wantedSamples = new Float[q.Length];
            for (int i = 0; i < q.Length; ++i)
            {
                wantedSamples[i] = (Float)Math.Min(MaxCalls, scale * target[i]);
            }
        }

        // PixelSampling Private Members
        readonly Film film;
        readonly PixelSamplingOptions options;
        readonly ImportanceModel model;
        readonly int originX, originY, width, height;
        readonly MLTImportanceMap map;
        MLTNoiseEstimate estimate;
        Float[] probabilities;
        Float[] wantedSamples;
        double[] luminanceSums;
        int[] luminanceCounts;
        int stagePasses;
        int stageLength;
    }
}  // namespace pbrt
