// (not in pbrt-v4) mltimportance.cs
//
// Importance functions of Markov chain rendering that are not the luminance of the path (Hoberock and Hart, "Arbitrary Importance
// Functions for Metropolis Light Transport", Computer Graphics Forum 29(6), 2010). The chain of mlt follows the importance I(x) = c(x) w(x)
// instead of c(x) = luminance of the contribution, where the weight w(x) is a positive function of the pixel that a path reaches.
// The image is still unbiased: every sample adds f(x) / I(x), times the integral b of I (estimated from the bootstrap samples).
// What the weight is can change between the stages of a render (multi-stage MLT): the noise that the stages before measured makes the
// next stage visit the noisy pixels more. The noise of a pixel is measured from K groups of independent chains, in the way of the
// adaptive samplers of Monte Carlo rendering (Overbeck et al. 2009, Rousselle et al. 2011, 2012; the STAR of Zwicker et al. 2015):
// the sample variance of the groups, which is robust to the one group that a firefly falls in, is divided by the number of visits
// of the pixel (so that it does not depend on the weights of the stage), pooled over the stages, and denoised in the logarithmic
// domain by a bilateral filter that the luminance of the image guides (variance denoising, as StatER of Hachisuka et al. 2025).
// A pixel is then visited in proportion to the standard deviation of its relative error per visit (Neyman allocation).

using System;
using System.IO;
using System.Threading;

namespace pbrt
{

    // MLTStageKind Definition: what a stage of the multi-stage render tackles. The pilot follows the luminance and measures the first noise;
    // a noise stage follows c w with w from the robust variance of the stages before (the noise that is left once the fireflies are
    // set aside); a tail stage follows c^beta w with w from the plain variance, which the rare bright paths dominate, and with the
    // large steps of the chain more probable, so that it looks for the paths that the others miss.
    public enum MLTStageKind
    {
        Pilot,
        Noise,
        Tail,
        Mixture
    }

    // (not in pbrt-v4) MLTNoiseVariant Definition: how the variance of a pixel that the noise and the tail weights follow is made.
    // Baseline leaves out the group that is farthest from the median in every pixel (with four groups or more). Mask leaves it out only in
    // the pixels that a firefly mask flags (the group that is far above the median holds more than "fireflyshare" of the pixel's
    // luminance), the others keep every group. MaskMax is Mask, and the variance of a pixel is the larger of its own pooled variance and the
    // denoised one (Sakai et al., "Statistical Error Reduction for Monte Carlo Rendering", SIGGRAPH Asia 2025): the filter cannot
    // lower the variance of a pixel that measured a high one. Perceptual is Mask, and the pooled variance is filtered by a Gaussian of
    // standard deviation "noisesigma" pixels in the linear domain (the point spread of the eye in the perceptual error of Chizhov et al.,
    // "Perceptual error optimization for Monte Carlo rendering", ACM Transactions on Graphics 41(3), 2022) instead of the bilateral filter:
    // the weight of a pixel follows the noise that is visible around it. PerceptualLog is the same filter on the logarithm of the variance
    // (the geometric mean of the neighbours, so that the very high variance of a bright pixel does not spill into the dark ones around it).
    // (not in pbrt-v4) How the start states of the chains are chosen from the bootstrap samples. Random picks each with the alias table.
    // Hilbert orders the samples along a Hilbert curve of their film positions and picks the start of chain i of n at the cumulative
    // importance (i + a random number) / n, so that the chains start spread evenly over the film; every start still has the
    // distribution of the importance, so the estimate stays unbiased.
    public enum MLTChainStarts { Random, Hilbert }

    public enum MLTNoiseVariant
    {
        Baseline,
        Mask,
        MaskMax,
        Perceptual,
        PerceptualLog
    }

    // MLTImportanceMap Definition: the weight w of every pixel of the film, never zero (a path that carries light always has
    // a positive importance, or the image would be biased)
    public sealed class MLTImportanceMap
    {
        // MLTImportanceMap Public Methods
        public MLTImportanceMap(Bounds2i bounds, Float range)
        {
            originX = bounds.pMin.x;
            originY = bounds.pMin.y;
            width = bounds.pMax.x - bounds.pMin.x;
            height = bounds.pMax.y - bounds.pMin.y;
            this.range = range;
            weights = new Float[width * height];
            noiseWeights = new Float[width * height];
            tailWeights = new Float[width * height];
            visitWeights = new Float[width * height];
            tailVisitWeights = new Float[width * height];
            pooledVariance = new double[width * height];
            pooledPlainVariance = new double[width * height];
            pooledVisits = new double[width * height];
            pooledLuminance = new double[width * height];
            pooledRobustLuminance = new double[width * height];
            fireflyMap = new Float[width * height];
            varianceMap = new Float[width * height];
            for (int i = 0; i < weights.Length; ++i)
            {
                weights[i] = 1;
                noiseWeights[i] = 1;
                tailWeights[i] = 1;
                visitWeights[i] = 1;
                tailVisitWeights[i] = 1;
            }
        }

        // (not in pbrt-v4) A weight for every pixel that the user paints (a mask: black is not wanted, white is wanted most). The mask is
        // scaled to the mean of one over the image and mixed with a constant: w = (1 - blend) + blend m / mean(m), so that the whole
        // image keeps an importance (blend 0: no mask, 1: the mask alone, which still has the floor of 1 / range). Every weight that
        // the map hands out is multiplied by it: the pilot, which would be one, the noise and the tail weights.
        public void SetUserMask(Float[] mask, Float blend, bool reset = true)
        {
            if (mask.Length != weights.Length)
            {
                return;
            }
            blend = Math.Clamp(blend, 0, 1);
            double sum = 0;
            for (int i = 0; i < mask.Length; ++i)
            {
                sum += Math.Max(0, mask[i]);
            }
            double mean = sum / mask.Length;
            userWeights = new Float[mask.Length];
            rawMask = new Float[mask.Length];
            Array.Copy(mask, rawMask, mask.Length);
            for (int i = 0; i < mask.Length; ++i)
            {
                double normalized = mean > 0 ? Math.Max(0, mask[i]) / mean : 1;
                userWeights[i] = (Float)Math.Clamp((1 - blend) + blend * normalized, 1.0 / range, (double)range);
            }
            if (!reset)
            {
                return;
            }
            for (int i = 0; i < weights.Length; ++i)
            {
                weights[i] = userWeights[i];
                noiseWeights[i] = userWeights[i];
                tailWeights[i] = userWeights[i];
                visitWeights[i] = userWeights[i];
                tailVisitWeights[i] = userWeights[i];
            }
        }

        public bool HasUserMask { get { return userWeights != null; } }

        // (not in pbrt-v4) A new mask while the weights are in use (the viewer has painted): the weights that were measured keep their
        // measure and trade the old mask for the new one
        public void ReplaceUserMask(Float[] mask, Float blend)
        {
            if (mask.Length != weights.Length)
            {
                return;
            }
            Float[] old = userWeights;
            SetUserMask(mask, blend, false);
            for (int i = 0; i < weights.Length; ++i)
            {
                Float ratio = old == null ? userWeights[i] : userWeights[i] / old[i];
                weights[i] *= ratio;
                noiseWeights[i] *= ratio;
                tailWeights[i] *= ratio;
                visitWeights[i] *= ratio;
                tailVisitWeights[i] *= ratio;
            }
            // (the pilot weights take the new mask into the mix)
            ApplyFireflyFactors(false);
        }

        // Copies of the maps, row after row, for the layers of the film: the variance that the noise weights follow (denoised, relative),
        // the pixels that the firefly mask flagged in the last update (1), the weights of the noise and of the tail stages, with the user's
        // mask mixed in, and the user's weights alone
        // The importance of the whole mix in a pixel, for the layer that shows it in grey: the maps of the pilot (the mask of the user), of the
        // noise stage and of the tail stage, each already normalised to 0 to 1 as the layers show them, added in the shares of the mixture
        public float[] MixedCopy(Float pilotShare, Float noiseShare, Float tailShare)
        {
            double sum = Math.Max(1e-9, (double)pilotShare + noiseShare + tailShare);
            float[] pilot = LayerCopy("pilot_mix");
            float[] noise = LayerCopy("noise_importance");
            float[] tail = LayerCopy("tail_importance");
            float[] copy = new float[weights.Length];
            for (int i = 0; i < copy.Length; ++i)
            {
                copy[i] = (float)Math.Clamp((pilotShare * pilot[i] + noiseShare * noise[i] + tailShare * tail[i]) / sum, 0, 1);
            }
            return copy;
        }

        // The importance that the chains follow, for a layer: the mix of the weights of the stages times the luminance of the pixel to the power "luminanceScale"
        // (the weight alone for 0), on a logarithmic scale around its mean like the other weights
        public float[] TargetCopy(Float pilotShare, Float noiseShare, Float tailShare, Float luminanceScale)
        {
            double sum = Math.Max(1e-9, (double)pilotShare + noiseShare + tailShare);
            double[] target = new double[weights.Length];
            double total = 0;
            for (int i = 0; i < target.Length; ++i)
            {
                double mixed = (pilotShare * (pilotWeights != null ? pilotWeights[i] : (userWeights == null ? 1 : userWeights[i])) + noiseShare * (noiseWeights == null ? 1 : noiseWeights[i]) +
                                tailShare * (tailWeights == null ? 1 : tailWeights[i])) / sum;
                double luminance = relativeLuminance != null && luminanceScale > 0 ? Math.Pow(Math.Max(1e-9, relativeLuminance[i]), luminanceScale) : 1;
                target[i] = mixed * luminance;
                total += target[i];
            }
            double mean = total / target.Length;
            float[] copy = new float[target.Length];
            double logRange = Math.Log(Math.Max(1.0001, range));
            for (int i = 0; i < copy.Length; ++i)
            {
                copy[i] = mean > 0 ? (float)Math.Clamp(0.5 + 0.5 * Math.Log(Math.Max(1e-9, target[i] / mean)) / logRange, 0, 1) : 0.5f;
            }
            return copy;
        }

        public float[] LayerCopy(string name)
        {
            Float[] source = name == "variance" ? varianceMap : name == "firefly" ? fireflyMap :
                             name == "noise_importance" ? noiseWeights : name == "tail_importance" ? tailWeights : name == "painted_mask" ? rawMask : name == "pilot_mix" ? (pilotWeights != null ? pilotWeights : userWeights) : userWeights;
            float[] copy = new float[weights.Length];
            for (int i = 0; i < copy.Length; ++i)
            {
                copy[i] = source == null ? 0 : (float)source[i];
            }
            // The layers are made to be looked at, from 0 to 1: the weights on a logarithmic scale with one in the middle (a weight of 1 / range
            // is black, of range white), the variance on a logarithmic scale of four decades around its mean (the mean in the middle), the
            // firefly flags and the mask as they are. A linear scale would leave all of it black but a few pixels.
            if (name == "noise_importance" || name == "tail_importance" || name == "user_mask" || name == "pilot_mix")
            {
                double logRange = Math.Log(Math.Max(1.0001, range));
                for (int i = 0; i < copy.Length; ++i)
                {
                    copy[i] = source == null ? 0.5f : (float)Math.Clamp(0.5 + 0.5 * Math.Log(Math.Max(1e-9, source[i])) / logRange, 0, 1);
                }
            }
            else if (name == "variance")
            {
                double sum = 0;
                int counted = 0;
                for (int i = 0; i < copy.Length; ++i)
                {
                    if (copy[i] > 0)
                    {
                        sum += copy[i];
                        ++counted;
                    }
                }
                double mean = counted > 0 ? sum / counted : 1;
                for (int i = 0; i < copy.Length; ++i)
                {
                    copy[i] = copy[i] > 0 ? (float)Math.Clamp(0.5 + Math.Log10(copy[i] / mean) / 4, 0, 1) : 0;
                }
            }
            return copy;
        }

        // The weight that the user painted at a raster position (one without a mask)
        public Float UserWeight(int x, int y)
        {
            Float[] pilot = pilotWeights != null ? pilotWeights : userWeights;
            return pilot == null ? 1 : pilot[y * width + x];
        }

        public Float UserWeight(Point2f pRaster)
        {
            Float[] pilot = pilotWeights != null ? pilotWeights : userWeights;
            if (pilot == null)
            {
                return 1;
            }
            int x = Math.Clamp((int)MathF.Floor(pRaster.x) - originX, 0, width - 1);
            int y = Math.Clamp((int)MathF.Floor(pRaster.y) - originY, 0, height - 1);
            return pilot[y * width + x];
        }

        // The weights that Weight returns from now on: the weights of the user for the pilot, the weights of the noise or of the tail
        public void Select(MLTStageKind kind)
        {
            Float[] source = kind == MLTStageKind.Noise ? noiseWeights : (kind == MLTStageKind.Tail ? tailWeights : userWeights);
            for (int i = 0; i < weights.Length; ++i)
            {
                weights[i] = source == null ? 1 : source[i];
            }
        }

        // The number of pixels that the firefly mask flagged in the stage that the last update measured (counted with every group, in all variants)
        public int LastFlaggedPixels { get; private set; }

        public int Width { get { return width; } }

        public int Height { get { return height; } }

        public Float Weight(Point2f pRaster)
        {
            int x = Math.Clamp((int)MathF.Floor(pRaster.x) - originX, 0, width - 1);
            int y = Math.Clamp((int)MathF.Floor(pRaster.y) - originY, 0, height - 1);
            return weights[y * width + x];
        }

        // The weights of the next stage from the stage that just ran, which had mutationsPerPixel mutations per pixel.
        // epsilon is the fraction of the mean luminance of the image that is added to the luminance of a pixel in the relative error,
        // so that dark pixels do not take all the samples; exponent is the power of the standard deviation by which the visits grow
        // (1 minimizes the sum of the relative variances, 2 equalizes the relative errors); blurRadius is the radius of the filter
        // of the variance (0: none); robust leaves out the group of a pixel that is farthest from the median (with four groups or more), unless clean
        // is given (the estimate without the paths that the outlier detector found), which then is the robust one.
        // The noise weights come from that robust variance, the tail weights from the plain variance of all the groups, divided by
        // the luminance to the power tailExponent (below one, the dim paths are visited more than under the luminance).
        public void UpdateFromStage(MLTNoiseEstimate noise, int mutationsPerPixel, Float exponent, Float epsilon, int blurRadius,
                                    bool robust, Float tailExponent, MLTNoiseEstimate clean = null,
                                    MLTNoiseVariant variant = MLTNoiseVariant.Baseline, Float fireflyShare = 0.5f, Float perceptualSigma = 1)
        {
            int flaggedPixels = 0;
            int groups = noise.Groups;
            double[] estimates = new double[groups];
            double[] sorted = new double[groups];
            double meanLuminance = 0;
            double[] stageLuminance = new double[weights.Length];
            for (int i = 0; i < weights.Length; ++i)
            {
                double sum = 0;
                for (int k = 0; k < groups; ++k)
                {
                    estimates[k] = groups * noise.Sum(k, i) / mutationsPerPixel;
                    sum += estimates[k];
                }
                stageLuminance[i] = sum / groups;
                meanLuminance += stageLuminance[i];
            }
            meanLuminance /= weights.Length;
            if (!(meanLuminance > 0))
            {
                return;
            }
            // (the luminance of the pixels of this stage, as a multiple of the mean: the layer of the importance that the chains follow has it)
            if (relativeLuminance == null)
            {
                relativeLuminance = new Float[weights.Length];
            }
            for (int i = 0; i < weights.Length; ++i)
            {
                relativeLuminance[i] = (Float)(stageLuminance[i] / meanLuminance);
            }

            // The variance per visit of the relative error of every pixel, pooled over the stages by the visits
            Array.Clear(fireflyMap, 0, fireflyMap.Length);
            // The pixels where the path space detector found outlier paths are fireflies too, besides those that the groups show below
            for (int i = 0; i < weights.Length; ++i)
            {
                if (noise.Outlier(i))
                {
                    fireflyMap[i] = 1;
                    ++flaggedPixels;
                }
            }
            for (int i = 0; i < weights.Length; ++i)
            {
                double visits = noise.Visits(i);
                if (!(visits > 0))
                {
                    continue;
                }
                for (int k = 0; k < groups; ++k)
                {
                    estimates[k] = groups * noise.Sum(k, i) / mutationsPerPixel;
                }
                double plainSquares = 0;
                for (int k = 0; k < groups; ++k)
                {
                    plainSquares += (estimates[k] - stageLuminance[i]) * (estimates[k] - stageLuminance[i]);
                }
                double plainRelative = plainSquares / (groups - 1) * visits / groups /
                                       Math.Pow(stageLuminance[i] + epsilon * meanLuminance, 2);
                pooledPlainVariance[i] += visits * plainRelative;
                int used = groups;
                double center = stageLuminance[i];
                if (clean != null)
                {
                    // The detector has kept the outliers out of the clean estimate: no group is left out, the variance is that of the others
                    center = 0;
                    for (int k = 0; k < groups; ++k)
                    {
                        estimates[k] = groups * clean.Sum(k, i) / mutationsPerPixel;
                        center += estimates[k] / groups;
                    }
                }
                else if (robust && groups >= 4)
                {
                    Array.Copy(estimates, sorted, groups);
                    Array.Sort(sorted);
                    double median = 0.5 * (sorted[(groups - 1) / 2] + sorted[groups / 2]);
                    // The firefly mask: the group above the median holds more of the pixel than "fireflyshare" of its luminance (the
                    // luminance of all the groups, with the floor of the relative error); in the variants the groups are left out only there
                    bool fireflies = (sorted[groups - 1] - median) > fireflyShare * (groups * stageLuminance[i] + groups * epsilon * meanLuminance);
                    if (fireflies)
                    {
                        if (fireflyMap[i] == 0)
                        {
                            ++flaggedPixels;
                        }
                        fireflyMap[i] = 1;
                    }
                    if (variant == MLTNoiseVariant.Baseline || fireflies)
                    {
                        int farthest = 0;
                        for (int k = 1; k < groups; ++k)
                        {
                            if (Math.Abs(estimates[k] - median) > Math.Abs(estimates[farthest] - median))
                            {
                                farthest = k;
                            }
                        }
                        estimates[farthest] = estimates[groups - 1];
                        used = groups - 1;
                        center = 0;
                        for (int k = 0; k < used; ++k)
                        {
                            center += estimates[k];
                        }
                        center /= used;
                    }
                }
                double squares = 0;
                for (int k = 0; k < used; ++k)
                {
                    squares += (estimates[k] - center) * (estimates[k] - center);
                }
                double groupVariance = squares / (used - 1);
                // A group has visits / groups visits: the variance of its estimate is the variance per visit over that number
                double perVisit = groupVariance * visits / groups;
                double relative = perVisit / Math.Pow(center + epsilon * meanLuminance, 2);
                pooledVariance[i] += visits * relative;
                pooledVisits[i] += visits;
                pooledLuminance[i] += visits * stageLuminance[i];
                pooledRobustLuminance[i] += visits * center;
            }

            // Variance denoising: the pooled variances of every pixel, filtered in the logarithmic domain with the weights of the
            // distance and of the difference of the logarithms of the luminances
            double[] variance = new double[weights.Length];
            double[] plainVariance = new double[weights.Length];
            double[] luminance = new double[weights.Length];
            double[] robustLuminance = new double[weights.Length];
            double meanVariance = 0;
            double meanPlainVariance = 0;
            int counted = 0;
            for (int i = 0; i < weights.Length; ++i)
            {
                luminance[i] = pooledVisits[i] > 0 ? pooledLuminance[i] / pooledVisits[i] : 0;
                robustLuminance[i] = pooledVisits[i] > 0 ? pooledRobustLuminance[i] / pooledVisits[i] : 0;
                variance[i] = pooledVisits[i] > 0 ? pooledVariance[i] / pooledVisits[i] : 0;
                plainVariance[i] = pooledVisits[i] > 0 ? pooledPlainVariance[i] / pooledVisits[i] : 0;
                if (pooledVisits[i] > 0)
                {
                    meanVariance += variance[i];
                    meanPlainVariance += plainVariance[i];
                    ++counted;
                }
            }
            if (counted == 0 || (!(meanVariance > 0) && !(meanPlainVariance > 0)))
            {
                return;
            }
            meanVariance /= counted;
            meanPlainVariance /= counted;
            // The robust variance can be zero everywhere (one group with a firefly in every pixel): the floor then comes from the plain one
            double[] smooth = DenoiseVariance(variance, robustLuminance, meanVariance > 0 ? meanVariance : meanPlainVariance, meanLuminance, blurRadius);
            double[] smoothPlain = DenoiseVariance(plainVariance, luminance, meanPlainVariance > 0 ? meanPlainVariance : meanVariance, meanLuminance, blurRadius);

            if (variant == MLTNoiseVariant.Perceptual || variant == MLTNoiseVariant.PerceptualLog)
            {
                double floorMean = meanVariance > 0 ? meanVariance : meanPlainVariance;
                bool logarithmic = variant == MLTNoiseVariant.PerceptualLog;
                smooth = BlurVariance(variance, perceptualSigma, floorMean, logarithmic);
                smoothPlain = BlurVariance(plainVariance, perceptualSigma, floorMean, logarithmic);
            }
            if (variant == MLTNoiseVariant.MaskMax)
            {
                for (int i = 0; i < weights.Length; ++i)
                {
                    smooth[i] = Math.Max(smooth[i], variance[i]);
                    smoothPlain[i] = Math.Max(smoothPlain[i], plainVariance[i]);
                }
            }
            LastFlaggedPixels = flaggedPixels;
            for (int i = 0; i < weights.Length; ++i)
            {
                varianceMap[i] = (Float)smooth[i];
            }

            // The visits of a pixel are proportional to variance^(exponent / 2), and they are the weight times the luminance
            // (to the power of the stage) that the pixel has under the importance of the stage
            double[] noiseTarget = new double[weights.Length];
            double[] tailTarget = new double[weights.Length];
            double sumNoise = 0;
            double sumTail = 0;
            for (int i = 0; i < weights.Length; ++i)
            {
                noiseTarget[i] = Math.Pow(smooth[i], 0.5 * exponent) / (robustLuminance[i] + 0.01 * meanLuminance);
                tailTarget[i] = Math.Pow(smoothPlain[i], 0.5 * exponent) / Math.Pow(luminance[i] + 0.01 * meanLuminance, tailExponent);
                sumNoise += noiseTarget[i];
                sumTail += tailTarget[i];
            }
            double meanNoise = sumNoise / weights.Length;
            double meanTail = sumTail / weights.Length;
            // (not in pbrt-v4) The weight of a pixel that is visited by itself (pixel samples, not chains that follow the luminance too): the
            // visits are the standard deviation of the relative error, without the division by the luminance that the noise weights have
            double sumVisit = 0;
            for (int i = 0; i < weights.Length; ++i)
            {
                sumVisit += Math.Pow(smooth[i], 0.5 * exponent);
            }
            double meanVisit = sumVisit / weights.Length;
            // (and the same of the plain variance, which the pixels of the tail stage follow: the fireflies count in it)
            double sumTailVisit = 0;
            for (int i = 0; i < weights.Length; ++i)
            {
                sumTailVisit += TailVisit(smoothPlain[i], exponent);
            }
            double meanTailVisit = sumTailVisit / weights.Length;
            for (int i = 0; i < weights.Length; ++i)
            {
                visitWeights[i] = (Float)Math.Clamp(Math.Pow(smooth[i], 0.5 * exponent) / meanVisit, 1.0 / range, (double)range);
                if (userWeights != null)
                {
                    visitWeights[i] *= userWeights[i];
                }
                tailVisitWeights[i] = (Float)Math.Clamp(meanTailVisit > 0 ? TailVisit(smoothPlain[i], exponent) / meanTailVisit : 1, 1.0 / range, (double)range);
                if (userWeights != null)
                {
                    tailVisitWeights[i] *= userWeights[i];
                }
                noiseWeights[i] = (Float)Math.Clamp(noiseTarget[i] / meanNoise, 1.0 / range, (double)range);
                tailWeights[i] = (Float)Math.Clamp(tailTarget[i] / meanTail, 1.0 / range, (double)range);
                if (userWeights != null)
                {
                    noiseWeights[i] *= userWeights[i];
                    tailWeights[i] *= userWeights[i];
                }
            }
            ApplyFireflyFactors(true);
        }

        // (not in pbrt-v4) The share of the weight that goes to the pixels with fireflies (and the ones around them, fireflyGrow pixels out), as the
        // slider of the viewer says it: every weight of the map (the pilot, the noise and the tail stage, and the weights of the pixels that are visited
        // by themselves) becomes (1 - s) times what it is plus s times the weight of the fireflies alone (their area, with the mean of the weight), so
        // that 1 is the fireflies alone and 0 leaves the map as it is. With fresh the weights have just been made (without a mix); otherwise the mix
        // that is in them is traded for the new one. A weight does not fall below the one of the range, so that every pixel that has light is still visited.
        void ApplyFireflyFactors(bool fresh)
        {
            Float[][] mixed = new Float[][] { noiseWeights, tailWeights, visitWeights, tailVisitWeights };
            if (fresh || fireflyRatios == null)
            {
                fireflyRatios = new Float[4][];
            }
            Float[] area = fireflyShare > 0 ? GrowFlags(fireflyMap, fireflyGrow) : null;
            double sumArea = 0;
            if (area != null)
            {
                for (int i = 0; i < area.Length; ++i)
                {
                    sumArea += area[i];
                }
            }
            bool mixing = area != null && sumArea > 0;
            double meanArea = mixing ? sumArea / area.Length : 1;
            for (int k = 0; k < mixed.Length; ++k)
            {
                Float[] array = mixed[k];
                Float[] ratio = fireflyRatios[k];
                if (!mixing && ratio == null)
                {
                    continue;
                }
                if (ratio == null)
                {
                    ratio = new Float[array.Length];
                    Array.Fill(ratio, (Float)1);
                    fireflyRatios[k] = ratio;
                }
                double sumBase = 0;
                for (int i = 0; i < array.Length; ++i)
                {
                    sumBase += array[i] / ratio[i];
                }
                double meanBase = sumBase / array.Length;
                for (int i = 0; i < array.Length; ++i)
                {
                    double baseWeight = array[i] / ratio[i];
                    double next = mixing ? Math.Max(1.0 / range, (1 - fireflyShare) * baseWeight + fireflyShare * meanBase * area[i] / meanArea) : baseWeight;
                    Float nextRatio = (Float)(next / baseWeight);
                    array[i] = (Float)next;
                    ratio[i] = nextRatio;
                }
            }
            // The pilot (the flat weight with the user's mask) takes the same mix
            if (mixing)
            {
                if (pilotWeights == null)
                {
                    pilotWeights = new Float[weights.Length];
                }
                double sumUser = 0;
                for (int i = 0; i < pilotWeights.Length; ++i)
                {
                    sumUser += userWeights == null ? 1 : userWeights[i];
                }
                double meanUser = sumUser / pilotWeights.Length;
                for (int i = 0; i < pilotWeights.Length; ++i)
                {
                    Float user = userWeights == null ? 1 : userWeights[i];
                    pilotWeights[i] = (Float)Math.Max(1.0 / range, (1 - fireflyShare) * user + fireflyShare * meanUser * area[i] / meanArea);
                }
            }
            else
            {
                pilotWeights = null;
            }
        }

        // The share of the weight that goes to the pixels with fireflies: boost 0 leaves the map as it is, 10 (the slider at 100) gives the fireflies all of
        // it, and the pixels within grow pixels of them (a square around each) take part
        public void SetFireflyBoost(Float boost, int grow)
        {
            Float share = Math.Clamp(boost / 10, 0, 1);
            fireflyGrow = Math.Max(0, grow);
            if (fireflyRatios != null || share > 0 || fireflyShare > 0)
            {
                fireflyShare = share;
                // (while the render goes: the weights that there are take the new mix)
                ApplyFireflyFactors(false);
            }
            fireflyShare = share;
        }

        // (the pixel samplers) The pixels with fireflies as one where there are some (and in the pixels around them, fireflyGrow out) and zero elsewhere, from the
        // firefly map of the last update
        public Float[] FireflyArea()
        {
            return GrowFlags(fireflyMap, fireflyGrow);
        }

        // The flags with every flagged pixel grown to the square of the radius around it (two passes of a running maximum, along the rows and the columns)
        Float[] GrowFlags(Float[] flags, int radius)
        {
            if (radius <= 0)
            {
                return flags;
            }
            Float[] along = new Float[flags.Length];
            for (int y = 0; y < height; ++y)
            {
                for (int x = 0; x < width; ++x)
                {
                    Float value = 0;
                    for (int k = Math.Max(0, x - radius); k <= Math.Min(width - 1, x + radius) && value == 0; ++k)
                    {
                        value = flags[y * width + k];
                    }
                    along[y * width + x] = value;
                }
            }
            Float[] grown = new Float[flags.Length];
            for (int y = 0; y < height; ++y)
            {
                for (int x = 0; x < width; ++x)
                {
                    Float value = 0;
                    for (int k = Math.Max(0, y - radius); k <= Math.Min(height - 1, y + radius) && value == 0; ++k)
                    {
                        value = along[k * width + x];
                    }
                    grown[y * width + x] = value;
                }
            }
            return grown;
        }

        // The noise and the tail weights of the pixel that a raster position is in (the mixture stage uses all of them at once)
        public void PixelWeights(Point2f pRaster, out Float noiseWeight, out Float tailWeight)
        {
            int x = Math.Clamp((int)MathF.Floor(pRaster.x) - originX, 0, width - 1);
            int y = Math.Clamp((int)MathF.Floor(pRaster.y) - originY, 0, height - 1);
            noiseWeight = noiseWeights[y * width + x];
            tailWeight = tailWeights[y * width + x];
        }


        // The weight of the noise and the tail maps of a pixel (for the tests and the maps that are written)
        public Float NoiseWeight(int x, int y) { return noiseWeights[y * width + x]; }

        public Float TailWeight(int x, int y) { return tailWeights[y * width + x]; }

        // (not in pbrt-v4) The weight of a pixel that is visited by itself: the standard deviation of its relative error per visit (one on average)
        public Float VisitWeight(int x, int y) { return visitWeights[y * width + x]; }

        // (not in pbrt-v4) The same for the pixels of the tail stage: the standard deviation of the plain variance, which has the fireflies in it
        // The standard deviation to the power of the exponent of a smoothed plain variance, which is not a number where a pixel has no luminance
        static double TailVisit(double smoothedVariance, double exponent)
        {
            double value = Math.Pow(smoothedVariance, 0.5 * exponent);
            return double.IsFinite(value) ? value : 0;
        }

        public Float TailVisitWeight(int x, int y) { return tailVisitWeights[y * width + x]; }

        // The weight of a pixel that is visited by itself under the mixture of the stages: the pilot (the flat importance with the user's mask), the noise
        // stage and the tail stage, in the shares that they have (they do not have to add up to one)
        public Float MixedVisitWeight(int x, int y, Float pilotShare, Float noiseShare, Float tailShare)
        {
            int index = y * width + x;
            double sum = (double)pilotShare + noiseShare + tailShare;
            if (!(sum > 0))
            {
                // (not in pbrt-v4: every share off, the weight is that of the fireflies alone: 1 plus the boost where they are, times the user's mask)
                return userWeights == null ? 1 : userWeights[index];
            }
            return (Float)((pilotShare * (pilotWeights != null ? pilotWeights[index] : (userWeights == null ? 1 : userWeights[index])) + noiseShare * visitWeights[index] + tailShare * tailVisitWeights[index]) / sum);
        }

        // The weights as a portable float map (the first row at the bottom)
        public void WritePFM(string filename)
        {
            WritePFM(filename, weights);
        }

        public void WritePFM(string filename, MLTStageKind kind)
        {
            WritePFM(filename, kind == MLTStageKind.Noise ? noiseWeights : (kind == MLTStageKind.Tail ? tailWeights : weights));
        }

        void WritePFM(string filename, Float[] map)
        {
            using (BinaryWriter writer = new BinaryWriter(File.Open(filename, FileMode.Create)))
            {
                writer.Write(System.Text.Encoding.ASCII.GetBytes("Pf\n" + width + " " + height + "\n-1\n"));
                for (int y = height - 1; y >= 0; --y)
                {
                    for (int x = 0; x < width; ++x)
                    {
                        writer.Write(map[y * width + x]);
                    }
                }
            }
        }

        // MLTImportanceMap Private Methods
        // The variance filtered by a Gaussian of standard deviation sigma pixels (separable, the edges repeat), and a floor of
        // 1e-4 times the mean so that no pixel has zero variance
        double[] BlurVariance(double[] variance, double sigma, double meanVariance, bool logarithmic)
        {
            int radius = Math.Max(1, (int)Math.Ceiling(3 * sigma));
            double[] kernel = new double[2 * radius + 1];
            double kernelSum = 0;
            for (int k = -radius; k <= radius; ++k)
            {
                kernel[k + radius] = Math.Exp(-0.5 * k * k / (sigma * sigma));
                kernelSum += kernel[k + radius];
            }
            double[] source = variance;
            if (logarithmic)
            {
                source = new double[variance.Length];
                for (int i = 0; i < variance.Length; ++i)
                {
                    source[i] = Math.Log(variance[i] + 1e-4 * meanVariance);
                }
            }
            double[] horizontal = new double[variance.Length];
            double[] result = new double[variance.Length];
            for (int y = 0; y < height; ++y)
            {
                for (int x = 0; x < width; ++x)
                {
                    double sum = 0;
                    for (int k = -radius; k <= radius; ++k)
                    {
                        sum += kernel[k + radius] * source[y * width + Math.Clamp(x + k, 0, width - 1)];
                    }
                    horizontal[y * width + x] = sum / kernelSum;
                }
            }
            for (int y = 0; y < height; ++y)
            {
                for (int x = 0; x < width; ++x)
                {
                    double sum = 0;
                    for (int k = -radius; k <= radius; ++k)
                    {
                        sum += kernel[k + radius] * horizontal[Math.Clamp(y + k, 0, height - 1) * width + x];
                    }
                    result[y * width + x] = logarithmic ? Math.Exp(sum / kernelSum) : sum / kernelSum + 1e-4 * meanVariance;
                }
            }
            return result;
        }

        double[] DenoiseVariance(double[] variance, double[] luminance, double meanVariance, double meanLuminance, int radius)
        {
            double floorVariance = 1e-4 * meanVariance;
            double[] logVariance = new double[variance.Length];
            double[] guide = new double[variance.Length];
            for (int i = 0; i < variance.Length; ++i)
            {
                // (a variance that is not a number, or infinite, would spread over the whole window of the blur as a square: it is NaN as nothing, infinite as a very large one)
                double finiteVariance = double.IsNaN(variance[i]) ? 0 : Math.Min(variance[i], 1e6 * Math.Max(meanVariance, 1e-30));
                logVariance[i] = Math.Log(Math.Max(finiteVariance, 0) + floorVariance);
                guide[i] = Math.Log(Math.Max(luminance[i], 0) + 0.05 * meanLuminance);
            }
            if (radius <= 0)
            {
                double[] same = new double[variance.Length];
                for (int i = 0; i < variance.Length; ++i)
                {
                    same[i] = Math.Exp(logVariance[i]);
                }
                return same;
            }
            double sigmaSpace = 0.5 * radius + 0.5;
            const double sigmaGuide = 0.35;
            double[] result = new double[variance.Length];
            for (int y = 0; y < height; ++y)
            {
                for (int x = 0; x < width; ++x)
                {
                    int center = y * width + x;
                    double sum = 0, total = 0;
                    for (int dy = -radius; dy <= radius; ++dy)
                    {
                        int yy = Math.Clamp(y + dy, 0, height - 1);
                        for (int dx = -radius; dx <= radius; ++dx)
                        {
                            int xx = Math.Clamp(x + dx, 0, width - 1);
                            int index = yy * width + xx;
                            double difference = guide[index] - guide[center];
                            double w = Math.Exp(-(dx * dx + dy * dy) / (2 * sigmaSpace * sigmaSpace) -
                                                difference * difference / (2 * sigmaGuide * sigmaGuide));
                            sum += w * logVariance[index];
                            total += w;
                        }
                    }
                    result[center] = Math.Exp(sum / total);
                }
            }
            return result;
        }

        // MLTImportanceMap Private Members
        readonly int originX, originY, width, height;
        readonly Float range;
        readonly Float[] weights, noiseWeights, tailWeights, visitWeights, tailVisitWeights;
        Float[] relativeLuminance;
        Float[] userWeights, rawMask;
        readonly Float[] fireflyMap, varianceMap;
        Float fireflyShare;
        int fireflyGrow;
        Float[][] fireflyRatios;
        Float[] pilotWeights;
        readonly double[] pooledVariance, pooledPlainVariance, pooledVisits, pooledLuminance, pooledRobustLuminance;
    }

    // MLTNoiseEstimate Definition: the luminance that K groups of the chains of a stage (chain i is in group i mod K) splat to every
    // pixel, and the visits (the mass of the splats) of the pixel. The groups are independent estimates of the same image.
    public sealed class MLTNoiseEstimate
    {
        // MLTNoiseEstimate Public Methods
        public MLTNoiseEstimate(MLTImportanceMap map, int groups, bool trackGroupVisits = false)
        {
            width = map.Width;
            height = map.Height;
            this.groups = groups;
            sums = new double[groups][];
            for (int k = 0; k < groups; ++k)
            {
                sums[k] = new double[width * height];
            }
            visits = new double[width * height];
            outliers = new int[width * height];
            if (trackGroupVisits)
            {
                groupVisits = new double[groups][];
                for (int k = 0; k < groups; ++k)
                {
                    groupVisits[k] = new double[width * height];
                }
            }
        }

        // The visits of a group to a pixel (only when the estimate was made to track them)
        public bool TracksGroupVisits { get { return groupVisits != null; } }

        public double GroupVisits(int group, int pixel) { return groupVisits[group][pixel]; }

        public int Groups { get { return groups; } }

        // Whether a path that the path space detector found to be an outlier landed in the pixel during the stage
        public bool Outlier(int pixel) { return outliers[pixel] != 0; }

        public void AddOutlier(int pixelX, int pixelY)
        {
            outliers[Math.Clamp(pixelY, 0, height - 1) * width + Math.Clamp(pixelX, 0, width - 1)] = 1;
        }

        public double Sum(int group, int pixel) { return sums[group][pixel]; }

        public double Visits(int pixel) { return visits[pixel]; }

        public int PixelCount { get { return width * height; } }

        // mass is the probability that the splat stands for (accept or one minus it); value is the luminance that it adds to the pixel
        public void Add(int pixelX, int pixelY, int group, double mass, double value)
        {
            int index = Math.Clamp(pixelY, 0, height - 1) * width + Math.Clamp(pixelX, 0, width - 1);
            AtomicAdd(ref sums[group][index], value);
            AtomicAdd(ref visits[index], mass);
            if (groupVisits != null)
            {
                AtomicAdd(ref groupVisits[group][index], mass);
            }
        }

        // MLTNoiseEstimate Private Methods
        static void AtomicAdd(ref double target, double value)
        {
            double initial, computed;
            do
            {
                initial = Volatile.Read(ref target);
                computed = initial + value;
            }
            while (Interlocked.CompareExchange(ref target, computed, initial) != initial);
        }

        // MLTNoiseEstimate Private Members
        readonly int width, height, groups;
        readonly double[][] sums;
        readonly double[] visits;
        readonly int[] outliers;
        readonly double[][] groupVisits;
    }


    // MLTOutlierDetector Definition: the outlier detector of Selectively Metropolised Monte Carlo (Bitterli and Jarosz, "Selectively Metropolised
    // Monte Carlo light transport simulation", ACM Transactions on Graphics 38(6), 2019). Every pixel has cascaded buffers B_0 ... B_m
    // that count the samples of the pixel in exponentially spaced luminance ranges (centered on alpha beta^j, alpha 1/2 and beta 2); a sample
    // splats to the two buffers around its luminance, in proportion to the distance. A sample is an outlier if the counts of the buffers,
    // interpolated at its luminance, are below tau = max(3, spp / m), or if its luminance is beyond the range (1000). The classification
    // reads the counts of the stages before, and the samples of a stage are recorded apart and added when the stage ends (the paper's double buffer),
    // so the classification does not change during a stage.
    public sealed class MLTOutlierDetector
    {
        // MLTOutlierDetector Public Methods
        // poolRadius: the counts that IsBrightOutlier reads are the sums over the window of (2 poolRadius + 1)^2 pixels around the pixel of the path
        // (0: the pixel alone), so that a path is an outlier of its neighbourhood and the outliers follow the regions of the image where the
        // fireflies are, not single pixels
        public MLTOutlierDetector(Bounds2i bounds, int poolRadius = 0)
        {
            this.poolRadius = poolRadius;
            originX = bounds.pMin.x;
            originY = bounds.pMin.y;
            width = bounds.pMax.x - bounds.pMin.x;
            height = bounds.pMax.y - bounds.pMin.y;
            counts = new float[width * height * bufferCount];
            pending = new double[width * height * bufferCount];
            if (poolRadius > 0)
            {
                pooled = new float[width * height * bufferCount];
            }
        }

        // Whether any samples have been counted: before that nothing is an outlier
        public bool Ready { get { return samplesPerPixel > 0; } }

        public int BufferCount { get { return bufferCount; } }

        public int PixelCount { get { return width * height; } }

        public void Record(Point2f pRaster, Float luminance)
        {
            int index = PixelIndex(pRaster);
            Position(luminance, out int lower, out Float fraction);
            AtomicAdd(ref pending[index * bufferCount + lower], 1 - fraction);
            if (fraction > 0)
            {
                AtomicAdd(ref pending[index * bufferCount + lower + 1], fraction);
            }
        }

        // The recorded samples join the counts; samplesPerStage is the number of samples per pixel that were recorded
        public void Commit(double samplesPerStage)
        {
            for (int i = 0; i < counts.Length; ++i)
            {
                counts[i] += (float)pending[i];
                pending[i] = 0;
            }
            samplesPerPixel += samplesPerStage;
            if (pooled != null)
            {
                Pool();
            }
        }

        // rangeLimited: the paths beyond the range limit are outliers whatever their pixel (as in the paper); the firefly map leaves that out, since
        // the pixels of a bright light carry such luminance in all their paths
        public bool IsOutlier(Point2f pRaster, Float luminance, bool rangeLimited = true)
        {
            if (!Ready || !(luminance > 0))
            {
                return false;
            }
            if (rangeLimited && luminance > rangeLimit)
            {
                return true;
            }
            int index = PixelIndex(pRaster);
            Position(luminance, out int lower, out Float fraction);
            double count = (1 - fraction) * counts[index * bufferCount + lower];
            if (fraction > 0)
            {
                count += fraction * counts[index * bufferCount + lower + 1];
            }
            double threshold = Math.Max(3.0, samplesPerPixel / bufferCount);
            return count < threshold;
        }

        // A firefly of the path space: a path that is rare among the paths of its neighbourhood (the counts pooled over the window, the test of
        // IsOutlier without the range limit) and bright: at least two buffers (a factor of 4) above the median of those paths. The rare dark
        // paths are not fireflies, and a window with few paths so far has no median to judge by (minimumPaths).
        public bool IsBrightOutlier(Point2f pRaster, Float luminance)
        {
            if (!Ready || !(luminance > 0))
            {
                return false;
            }
            float[] source = pooled != null ? pooled : counts;
            int index = PixelIndex(pRaster);
            double total = 0;
            for (int k = 0; k < bufferCount; ++k)
            {
                total += source[index * bufferCount + k];
            }
            if (total < minimumPaths)
            {
                return false;
            }
            Position(luminance, out int lower, out Float fraction);
            double count = (1 - fraction) * source[index * bufferCount + lower];
            if (fraction > 0)
            {
                count += fraction * source[index * bufferCount + lower + 1];
            }
            if (!(count < Math.Max(3.0, total / bufferCount)))
            {
                return false;
            }
            double cumulative = 0;
            int median = 0;
            for (int k = 0; k < bufferCount; ++k)
            {
                cumulative += source[index * bufferCount + k];
                if (cumulative >= 0.5 * total)
                {
                    median = k;
                    break;
                }
            }
            return lower >= median + 2;
        }

        // The counts summed over the window of every pixel (a box filter in two passes, the window cut at the border of the film)
        void Pool()
        {
            float[] rows = new float[counts.Length];
            for (int y = 0; y < height; ++y)
            {
                for (int x = 0; x < width; ++x)
                {
                    int x0 = Math.Max(0, x - poolRadius);
                    int x1 = Math.Min(width - 1, x + poolRadius);
                    for (int k = 0; k < bufferCount; ++k)
                    {
                        float sum = 0;
                        for (int xx = x0; xx <= x1; ++xx)
                        {
                            sum += counts[(y * width + xx) * bufferCount + k];
                        }
                        rows[(y * width + x) * bufferCount + k] = sum;
                    }
                }
            }
            for (int y = 0; y < height; ++y)
            {
                int y0 = Math.Max(0, y - poolRadius);
                int y1 = Math.Min(height - 1, y + poolRadius);
                for (int x = 0; x < width; ++x)
                {
                    for (int k = 0; k < bufferCount; ++k)
                    {
                        float sum = 0;
                        for (int yy = y0; yy <= y1; ++yy)
                        {
                            sum += rows[(yy * width + x) * bufferCount + k];
                        }
                        pooled[(y * width + x) * bufferCount + k] = sum;
                    }
                }
            }
        }

        // MLTOutlierDetector Private Methods
        int PixelIndex(Point2f pRaster)
        {
            int x = Math.Clamp((int)MathF.Floor(pRaster.x) - originX, 0, width - 1);
            int y = Math.Clamp((int)MathF.Floor(pRaster.y) - originY, 0, height - 1);
            return y * width + x;
        }

        // The lower buffer of a luminance and the share of the upper one
        static void Position(Float luminance, out int lower, out Float fraction)
        {
            Float position = MathF.Log2(MathF.Max(luminance, 1e-8f) / alpha);
            if (position <= 0)
            {
                lower = 0;
                fraction = 0;
                return;
            }
            int j = (int)MathF.Floor(position);
            if (j >= bufferCount - 1)
            {
                lower = bufferCount - 1;
                fraction = 0;
                return;
            }
            lower = j;
            fraction = position - j;
        }

        static void AtomicAdd(ref double target, double value)
        {
            double initial, computed;
            do
            {
                initial = Volatile.Read(ref target);
                computed = initial + value;
            }
            while (Interlocked.CompareExchange(ref target, computed, initial) != initial);
        }

        // MLTOutlierDetector Private Members
        const Float alpha = 0.5f;
        const Float rangeLimit = 1000;
        const double minimumPaths = 32;
        // alpha beta^(bufferCount - 1) is the range limit: 0.5 * 2^11 = 1024
        const int bufferCount = 12;
        readonly int originX, originY, width, height;
        readonly float[] counts;
        readonly double[] pending;
        readonly float[] pooled;
        readonly int poolRadius;
        double samplesPerPixel;
    }

}  // namespace pbrt
