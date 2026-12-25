// (not in Open Image Denoise) src/oidn/ProgressiveDenoiser.cs
//
// Progressive Denoising of Monte Carlo Rendered Images (Firmino, Frisvad and Jensen, Computer Graphics Forum 41(2), 2022), on top of the port of
// Open Image Denoise. It is made of new code only: Open Image Denoise is called through OidnDenoiser as it is, and the weights of the mixing
// network are a file of their own (weights/pd_oidn_alb_nrm.tza, the checkpoint of the authors in the Tensor Archive format of the denoiser's weights).
//
// The method (the authors' patch of Open Image Denoise, oidn_patch/pd.patch, is the reference of every step):
//   1. The image x is denoised: y = F(x), with the albedo and the normal.
//   2. The error of y is estimated per pixel with the Monte Carlo SURE (Stein's unbiased risk estimate), which is
//         SURE = (y - x)^2 - sigma^2 + 2 / (eps K) * sum over K of b * (F(x + eps b) - F(x))      with b ~ N(0, sigma^2), eps = 1e-4
//      where sigma^2 is the variance of the mean of a pixel (the denoiser is run K more times).
//   3. A small residual network (conv 5x5, two residual blocks, conv 3x3; 48 channels) takes x, y, sigma^2, SURE and gives, per pixel and
//      channel, alpha = (x1 - x2) / max(x3, 1e-6) in [0, 1]: the mix z = x + alpha (y - x) between the render and the denoised image.
//   4. alpha is scaled down where a t-test on a Gaussian weighted neighbourhood says that the difference between z and x is not explained by
//      the noise of x: alpha' = alpha (1 - Phi(2 (|t| - 4.2))). With more samples the variance falls, |t| grows for any bias of y, alpha' goes
//      to 0 and the result is x, which is unbiased: the image is consistent.
//
//     float[] result = ProgressiveDenoiser.Denoise(color, albedo, normal, varianceOfTheMean, width, height, true, Quality.High, false, 4, progress);
//
// Where this differs from the authors' Python (so that nobody has to look for it):
//   - the albedo goes to the filter as it is (the authors' SURE program read the albedo as R, B, G, which only touched how their training images
//     were made);
//   - the variance and the SURE that go into the t-test are the values themselves, not tan(atan(value)) as in their model (the same numbers, but
//     for the values above 1e6, where a float atan rounds past pi / 2);
//   - the filter is the version 2.5.1 of Open Image Denoise (the network was trained on images of version 1.4); the t-test does not depend on it.
// What is the same, including what looks like an accident: the index that the max pool of the t-test finds is read from the first channel of the
// image of the weighted averages (the gather of the Python indexes the flattened tensor), as in the code that made the results of the paper.

using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;

namespace Oidn
{
    // ProgressiveDenoiser Definition
    public static unsafe class ProgressiveDenoiser
    {
        // The weights of the mixing network (the model of the authors that goes with Open Image Denoise with the albedo and the normal)
        public const string WeightsName = "pd_oidn_alb_nrm";

        // Denoises the colour image and mixes the result with it. albedo and normal are needed (the network was trained for a filter that has them);
        // variance is the variance of the mean of the pixel for each of the channels (the variance of the samples of the pixel over their number),
        // all the images are width * height * 3 floats, row by row from the top. sureIterations is K of the estimate of the error (the paper uses
        // 1 or 4); progress (may be null) is called with the fraction done and returns false to cancel.
        public static float[] Denoise(float[] color, float[] albedo, float[] normal, float[] variance, int width, int height, bool hdr,
                                      Quality quality, bool cleanAux, int sureIterations, Func<double, bool> progress)
        {
            if (color == null || width <= 0 || height <= 0 || color.Length != width * height * 3)
            {
                throw new ArgumentException("invalid colour image");
            }
            if (albedo == null || normal == null)
            {
                throw new ArgumentException("progressive denoising needs the albedo and the normal");
            }
            if (variance == null || variance.Length != color.Length)
            {
                throw new ArgumentException("progressive denoising needs the variance of the image, the size of the colour image");
            }
            if (sureIterations < 1)
            {
                throw new ArgumentException("the estimate of the error needs at least one iteration");
            }
            int count = color.Length;
            int runs = sureIterations + 1;
            double networkShare = 0.1;
            double denoiseShare = (1.0 - networkShare) / runs;
            int run = 0;
            Func<double, bool> inRun = delegate (double fraction)
            {
                return progress == null ? true : progress((run + fraction) * denoiseShare);
            };

            // 1. The denoised image
            float[] denoised = OidnDenoiser.Denoise(color, albedo, normal, width, height, hdr, quality, cleanAux, inRun);

            // 2. The estimate of the error of the denoised image
            // (the variance of the SURE program: a number that is not normal is no variance)
            float[] sigma2 = new float[count];
            for (int i = 0; i < count; ++i)
            {
                float v = variance[i];
                sigma2[i] = (float.IsNormal(v) && !float.IsNaN(v)) ? v : 0f;
            }
            float[] sure = new float[count];
            float[] perturbed = new float[count];
            float[] b = new float[count];
            const float eps = 1e-4f;
            GaussianSource gaussian = new GaussianSource(0x5DEECE66DUL);
            for (int iteration = 0; iteration < sureIterations; ++iteration)
            {
                for (int i = 0; i < count; ++i)
                {
                    b[i] = gaussian.Next() * MathF.Sqrt(sigma2[i]);
                    perturbed[i] = color[i] + eps * b[i];
                }
                run = iteration + 1;
                float[] filtered = OidnDenoiser.Denoise(perturbed, albedo, normal, width, height, hdr, quality, cleanAux, inRun);
                for (int i = 0; i < count; ++i)
                {
                    sure[i] += b[i] * (filtered[i] - denoised[i]);
                }
            }
            float scale = 2f / (eps * sureIterations);
            for (int i = 0; i < count; ++i)
            {
                float difference = denoised[i] - color[i];
                sure[i] = sure[i] * scale + difference * difference - sigma2[i];
            }

            // 3. and 4. The mix, and the t-test
            if (progress != null && !progress(1.0 - networkShare))
            {
                throw new OperationCanceledException();
            }
            float[] result = PdNetwork.Mix(color, denoised, variance, sure, width, height);
            if (progress != null)
            {
                progress(1.0);
            }
            return result;
        }

        // N(0, 1) numbers from a fixed seed (the estimate of the error of a render is the same each time it is made)
        private sealed class GaussianSource
        {
            public GaussianSource(ulong seed)
            {
                state = seed;
            }

            public float Next()
            {
                if (haveSpare)
                {
                    haveSpare = false;
                    return spare;
                }
                double u1 = Uniform();
                double u2 = Uniform();
                double radius = Math.Sqrt(-2.0 * Math.Log(u1));
                spare = (float)(radius * Math.Sin(2.0 * Math.PI * u2));
                haveSpare = true;
                return (float)(radius * Math.Cos(2.0 * Math.PI * u2));
            }

            // (0, 1]
            private double Uniform()
            {
                state ^= state << 13;
                state ^= state >> 7;
                state ^= state << 17;
                return ((state >> 11) + 1) * (1.0 / 9007199254740993.0);
            }

            private ulong state;
            private float spare;
            private bool haveSpare;
        }
    }

    // The mixing network and the t-test of the paper
    public static unsafe class PdNetwork
    {
        // The mix of the image x and its denoised image y: images of width * height * 3 floats, row by row from the top. sigma2 is the variance of
        // the mean of x and sure the estimate of the squared error of y (both per channel).
        public static float[] Mix(float[] x, float[] y, float[] sigma2, float[] sure, int width, int height)
        {
            Network network = Load();
            // (the network takes a size that is a multiple of 4, the image is padded with zeros to the right and below, as the Python does)
            int padded_w = (width + 3) / 4 * 4;
            int padded_h = (height + 3) / 4 * 4;
            int plane = padded_w * padded_h;

            // The planes: the render, the denoised image, the variance and the SURE (the last two as the network sees them, as arctan)
            float[] hdr = new float[3 * plane];
            float[] den = new float[3 * plane];
            float[] variance = new float[3 * plane];
            float[] sureValue = new float[3 * plane];
            float[] input = new float[18 * plane];
            Parallel.For(0, height, delegate (int row)
            {
                for (int col = 0; col < width; ++col)
                {
                    int source = (row * width + col) * 3;
                    int at = row * padded_w + col;
                    for (int c = 0; c < 3; ++c)
                    {
                        float h = Math.Max(x[source + c], 0f);
                        float d = Math.Max(y[source + c], 0f);
                        float v = sigma2[source + c];
                        v = (float.IsNaN(v) || float.IsInfinity(v)) ? 0f : Math.Max(v, 0f);
                        float s = sure[source + c];
                        s = (float.IsNaN(s) || float.IsInfinity(s)) ? 0f : s;
                        hdr[c * plane + at] = h;
                        den[c * plane + at] = d;
                        variance[c * plane + at] = v;
                        sureValue[c * plane + at] = s;
                        float squared = (h - d) * (h - d);
                        input[(0 + c) * plane + at] = h;
                        input[(3 + c) * plane + at] = d;
                        input[(6 + c) * plane + at] = MathF.Atan(v);
                        input[(9 + c) * plane + at] = MathF.Atan(s);
                        input[(12 + c) * plane + at] = MathF.Atan(squared);
                        input[(15 + c) * plane + at] = MathF.Atan(s + v - squared);
                    }
                }
            });

            float[] alpha = network.Alpha(input, padded_w, padded_h);
            input = null;

            // The t-test scales alpha
            float[] scaled = TTest(alpha, hdr, den, variance, padded_w, padded_h);

            float[] result = new float[width * height * 3];
            Parallel.For(0, height, delegate (int row)
            {
                for (int col = 0; col < width; ++col)
                {
                    int target = (row * width + col) * 3;
                    int at = row * padded_w + col;
                    for (int c = 0; c < 3; ++c)
                    {
                        result[target + c] = hdr[c * plane + at] + scaled[c * plane + at] * (den[c * plane + at] - hdr[c * plane + at]);
                    }
                }
            });
            return result;
        }

        // The weights, from weights/pd_oidn_alb_nrm.tza next to the program
        private static Network Load()
        {
            lock (loadLock)
            {
                if (loaded == null)
                {
                    Data data = WeightsStore.get(ProgressiveDenoiser.WeightsName);
                    Dictionary<string, Tensor> tensors = Tza.parseTZA(data.ptr, data.size);
                    loaded = new Network(tensors);
                }
                return loaded;
            }
        }

        // The t-test of section 4.2: alpha scaled by 1 - Phi(a (|t| - c)), with t from the Gaussian weighted averages of the render and of the mix
        // over 11 by 11 pixels. a = 2, c = 4.2. alpha is 3 planes (one for each channel), the result is the same.
        private static float[] TTest(float[] alpha, float[] hdr, float[] den, float[] variance, int w, int h)
        {
            const int blurSize = 11;
            const int half = 5;
            const float a = 2.0f;
            const float c = 4.2f;
            int plane = w * h;

            // The width of the Gaussian: 100 sqrt(mean variance), the mean over the whole (padded) tensor, clamped
            double sum = 0;
            for (int i = 0; i < 3 * plane; ++i)
            {
                sum += variance[i];
            }
            float meanVariance = (float)(sum / (3.0 * plane));
            float sigma = 100f * MathF.Sqrt(Math.Min(Math.Max(meanVariance, 0f), 1f));
            sigma = Math.Max(sigma, 1e-3f);
            float[] weight = new float[blurSize * blurSize];
            float[] weightSquared = new float[blurSize * blurSize];
            for (int i = 0; i < blurSize; ++i)
            {
                for (int j = 0; j < blurSize; ++j)
                {
                    float dx = i - half;
                    float dy = j - half;
                    float value = MathF.Exp(-0.5f * (dx * dx + dy * dy) / (sigma * sigma)) / (sigma * MathF.Sqrt(2f * MathF.PI));
                    weight[i * blurSize + j] = value;
                    weightSquared[i * blurSize + j] = value * value;
                }
            }

            // The mix with alpha, per channel
            float[] mixed = new float[3 * plane];
            for (int c3 = 0; c3 < 3; ++c3)
            {
                for (int i = 0; i < plane; ++i)
                {
                    mixed[c3 * plane + i] = hdr[c3 * plane + i] + alpha[c3 * plane + i] * (den[c3 * plane + i] - hdr[c3 * plane + i]);
                }
            }

            float[] result = new float[3 * plane];
            Parallel.For(0, h, delegate (int row)
            {
                int[] maxAt = new int[3];
                float[] maxVariance = new float[3];
                for (int col = 0; col < w; ++col)
                {
                    float hdrBlur = 0;
                    float mixBlur = 0;
                    float varianceBlur = 0;
                    for (int c3 = 0; c3 < 3; ++c3)
                    {
                        float best = float.NegativeInfinity;
                        int bestAt = 0;
                        bool first = true;
                        for (int i = 0; i < blurSize; ++i)
                        {
                            int yy = row + i - half;
                            if (yy < 0 || yy >= h)
                            {
                                continue;
                            }
                            for (int j = 0; j < blurSize; ++j)
                            {
                                int xx = col + j - half;
                                if (xx < 0 || xx >= w)
                                {
                                    continue;
                                }
                                int at = yy * w + xx;
                                float wgt = weight[i * blurSize + j];
                                hdrBlur += wgt * hdr[c3 * plane + at];
                                mixBlur += wgt * mixed[c3 * plane + at];
                                float v = variance[c3 * plane + at];
                                varianceBlur += weightSquared[i * blurSize + j] * v;
                                // (the max pool: the first of the largest, in the order of rows)
                                if (first || v > best)
                                {
                                    best = v;
                                    bestAt = at;
                                    first = false;
                                }
                            }
                        }
                        maxVariance[c3] = best;
                        maxAt[c3] = bestAt;
                    }
                    varianceBlur += (maxVariance[0] + maxVariance[1] + maxVariance[2]) / 9f;
                    varianceBlur = Math.Max(varianceBlur, 0f);

                    // (the gather of the Python reads the first channel at the index of each channel)
                    float hdrExtra = (hdr[maxAt[0]] + hdr[maxAt[1]] + hdr[maxAt[2]]) / 3f;
                    float mixExtra = (mixed[maxAt[0]] + mixed[maxAt[1]] + mixed[maxAt[2]]) / 3f;
                    hdrBlur += hdrExtra;
                    mixBlur += mixExtra;

                    float t = MathF.Abs(mixBlur - hdrBlur) / (MathF.Sqrt(varianceBlur) + 1e-6f);
                    float significance = 0.5f * (1f - Erf(a * (t - c) / MathF.Sqrt(2f)));
                    int target = row * w + col;
                    for (int c3 = 0; c3 < 3; ++c3)
                    {
                        result[c3 * plane + target] = alpha[c3 * plane + target] * significance;
                    }
                }
            });
            return result;
        }

        // The error function (Abramowitz and Stegun 7.1.26 is too coarse for a test of significance: this is the series and the continued
        // fraction of the complement, to float precision)
        private static float Erf(float value)
        {
            double x = value;
            double sign = x < 0 ? -1.0 : 1.0;
            x = Math.Abs(x);
            double result;
            if (x < 2.5)
            {
                // erf(x) = 2 / sqrt(pi) * exp(-x^2) * sum over n of 2^n x^(2n+1) / (1 * 3 * ... * (2n + 1))
                double term = x;
                double total = x;
                for (int n = 1; n < 200; ++n)
                {
                    term *= 2.0 * x * x / (2 * n + 1);
                    total += term;
                    if (term < 1e-17 * total)
                    {
                        break;
                    }
                }
                result = 2.0 / Math.Sqrt(Math.PI) * Math.Exp(-x * x) * total;
            }
            else
            {
                // erfc(x) = exp(-x^2) / (x sqrt(pi)) * 1 / (1 + 1/(2 x^2) / (1 + 2/(2 x^2) / (1 + 3/(2 x^2) / ...)))
                double f = 0;
                for (int n = 60; n >= 1; --n)
                {
                    f = n / 2.0 / (x + f);
                }
                result = 1.0 - Math.Exp(-x * x) / Math.Sqrt(Math.PI) / (x + f);
            }
            return (float)(sign * result);
        }

        // The residual network: conv 5x5 (18 to 48), two blocks of two conv 3x3 (48) with the skip, conv 3x3 (48 to 9); ReLU after all but the last
        private sealed class Network
        {
            public Network(Dictionary<string, Tensor> tensors)
            {
                inputWeights = Take(tensors, "conv_i.weight", 48, 18, 5);
                inputBias = Take(tensors, "conv_i.bias", 48);
                res1Weights1 = Take(tensors, "res_1_conv_1.weight", 48, 48, 3);
                res1Bias1 = Take(tensors, "res_1_conv_1.bias", 48);
                res1Weights2 = Take(tensors, "res_1_conv_2.weight", 48, 48, 3);
                res1Bias2 = Take(tensors, "res_1_conv_2.bias", 48);
                res2Weights1 = Take(tensors, "res_2_conv_1.weight", 48, 48, 3);
                res2Bias1 = Take(tensors, "res_2_conv_1.bias", 48);
                res2Weights2 = Take(tensors, "res_2_conv_2.weight", 48, 48, 3);
                res2Bias2 = Take(tensors, "res_2_conv_2.bias", 48);
                outputWeights = Take(tensors, "conv_o.weight", 9, 48, 3);
                outputBias = Take(tensors, "conv_o.bias", 9);
            }

            // alpha of the 18 input planes: three planes of w * h, clipped to [0, 1]
            public float[] Alpha(float[] input, int w, int h)
            {
                int plane = w * h;
                float[] x = Conv(input, 18, inputWeights, inputBias, 48, 5, w, h, true);
                float[] skip = x;
                float[] block = Conv(x, 48, res1Weights1, res1Bias1, 48, 3, w, h, false);
                Relu(block);
                float[] second = Conv(block, 48, res1Weights2, res1Bias2, 48, 3, w, h, false);
                Add(second, skip);
                Relu(second);
                skip = second;
                block = Conv(second, 48, res2Weights1, res2Bias1, 48, 3, w, h, false);
                Relu(block);
                second = Conv(block, 48, res2Weights2, res2Bias2, 48, 3, w, h, false);
                Add(second, skip);
                Relu(second);
                float[] output = Conv(second, 48, outputWeights, outputBias, 9, 3, w, h, false);
                float[] alpha = new float[3 * plane];
                Parallel.For(0, 3 * plane, delegate (int i)
                {
                    int c = i / plane;
                    int at = i - c * plane;
                    float x1 = output[c * plane + at];
                    float x2 = output[(3 + c) * plane + at];
                    float x3 = output[(6 + c) * plane + at];
                    float value = (x1 - x2) / Math.Max(x3, 1e-6f);
                    alpha[i] = Math.Min(Math.Max(value, 0f), 1f);
                });
                return alpha;
            }

            private static void Relu(float[] values)
            {
                Parallel.For(0, (values.Length + 65535) / 65536, delegate (int block)
                {
                    int end = Math.Min(values.Length, (block + 1) * 65536);
                    for (int i = block * 65536; i < end; ++i)
                    {
                        if (values[i] < 0f)
                        {
                            values[i] = 0f;
                        }
                    }
                });
            }

            private static void Add(float[] target, float[] other)
            {
                Parallel.For(0, (target.Length + 65535) / 65536, delegate (int block)
                {
                    int end = Math.Min(target.Length, (block + 1) * 65536);
                    for (int i = block * 65536; i < end; ++i)
                    {
                        target[i] += other[i];
                    }
                });
            }

            // A convolution with zeros around the image ("same"), planes of w * h; the weights are [out][in][k][k]
            private static float[] Conv(float[] input, int inChannels, float[] weights, float[] bias, int outChannels, int k, int w, int h, bool relu)
            {
                int p = k / 2;
                int paddedW = w + 2 * p;
                int paddedH = h + 2 * p;
                float[] padded = new float[inChannels * paddedH * paddedW];
                Parallel.For(0, inChannels * h, delegate (int index)
                {
                    int c = index / h;
                    int row = index - c * h;
                    Array.Copy(input, (c * h + row) * w, padded, (c * paddedH + row + p) * paddedW + p, w);
                });
                float[] output = new float[outChannels * h * w];
                int lanes = Vector<float>.Count;
                fixed (float* paddedPtr = padded)
                fixed (float* weightsPtr = weights)
                fixed (float* outputPtr = output)
                {
                    float* pPadded = paddedPtr;
                    float* pWeights = weightsPtr;
                    float* pOutput = outputPtr;
                    Parallel.For(0, h, delegate (int row)
                    {
                        for (int o = 0; o < outChannels; ++o)
                        {
                            float* destination = pOutput + ((long)o * h + row) * w;
                            float b = bias[o];
                            for (int x = 0; x < w; ++x)
                            {
                                destination[x] = b;
                            }
                            for (int i = 0; i < inChannels; ++i)
                            {
                                for (int ky = 0; ky < k; ++ky)
                                {
                                    float* source = pPadded + ((long)i * paddedH + row + ky) * paddedW;
                                    float* kernelRow = pWeights + (((long)o * inChannels + i) * k + ky) * k;
                                    for (int kx = 0; kx < k; ++kx)
                                    {
                                        float wv = kernelRow[kx];
                                        float* s = source + kx;
                                        int x = 0;
                                        Vector<float> wvec = new Vector<float>(wv);
                                        for (; x + lanes <= w; x += lanes)
                                        {
                                            Vector<float> acc = Unsafe.ReadUnaligned<Vector<float>>(destination + x);
                                            acc += wvec * Unsafe.ReadUnaligned<Vector<float>>(s + x);
                                            Unsafe.WriteUnaligned(destination + x, acc);
                                        }
                                        for (; x < w; ++x)
                                        {
                                            destination[x] += wv * s[x];
                                        }
                                    }
                                }
                            }
                            if (relu)
                            {
                                for (int x = 0; x < w; ++x)
                                {
                                    if (destination[x] < 0f)
                                    {
                                        destination[x] = 0f;
                                    }
                                }
                            }
                        }
                    });
                }
                return output;
            }

            // The floats of a tensor of the archive, the shape checked
            private static float[] Take(Dictionary<string, Tensor> tensors, string name, params int[] shape)
            {
                Tensor tensor;
                if (!tensors.TryGetValue(name, out tensor))
                {
                    throw new OidnException(Error.InvalidOperation, "the weights of the progressive denoiser have no tensor '" + name + "'");
                }
                int[] dims = tensor.getDims();
                int expected = 1;
                bool same = true;
                int[] want = shape.Length == 3 ? new int[] { shape[0], shape[1], shape[2], shape[2] } : shape;
                if (dims.Length != want.Length)
                {
                    same = false;
                }
                for (int i = 0; same && i < dims.Length; ++i)
                {
                    same = dims[i] == want[i];
                }
                if (!same || tensor.getDataType() != DataType.Float32)
                {
                    throw new OidnException(Error.InvalidOperation, "the tensor '" + name + "' of the progressive denoiser has the wrong shape");
                }
                for (int i = 0; i < dims.Length; ++i)
                {
                    expected *= dims[i];
                }
                float[] values = new float[expected];
                System.Runtime.InteropServices.Marshal.Copy((IntPtr)tensor.getPtr(), values, 0, expected);
                return values;
            }

            private readonly float[] inputWeights, inputBias;
            private readonly float[] res1Weights1, res1Bias1, res1Weights2, res1Bias2;
            private readonly float[] res2Weights1, res2Bias1, res2Weights2, res2Bias2;
            private readonly float[] outputWeights, outputBias;
        }

        private static Network loaded;
        private static readonly object loadLock = new object();
    }
}
