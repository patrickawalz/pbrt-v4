// Copyright 2018 Intel Corporation
// SPDX-License-Identifier: Apache-2.0
// C# port of Open Image Denoise (devices/cpu/cpu_conv.*, cpu_pool.*, cpu_upsample.*,
// cpu_input_process.*, cpu_output_process.*, cpu_autoexposure.*, cpu_image_copy.*)
//
// The ISPC kernels run one program instance per SIMD lane; here the same loops are written with
// Vector256 (blocked layouts: one block of channels is one vector or two) or as scalar code.

using System;
using System.Runtime.Intrinsics;

namespace Oidn
{
    // -----------------------------------------------------------------------------------------------
    // CPUConv
    // -----------------------------------------------------------------------------------------------

    public sealed unsafe class CPUConv : Conv
    {
        private CPUEngine engine;
        private int blockOCB; // block of output channel blocks
        private int blockOW;  // output block width
        private int OCBB;     // number of output channel block blocks
        private int OWC;      // number of output width chunks

        public CPUConv(CPUEngine engine, ConvDesc desc)
            : base(desc)
        {
            this.engine = engine;

            if ((srcDesc.layout != TensorLayout.Chw8c &&
                 srcDesc.layout != TensorLayout.Chw16c) || srcDesc.dataType != DataType.Float32)
            {
                throw new ArgumentException("unsupported convolution source layout/data type");
            }
            if (weightDesc.getW() != 3 || weightDesc.getH() != 3)
            {
                throw new ArgumentException("unsupported convolution kernel size");
            }
            if ((weightDesc.layout != TensorLayout.IOhw8i8o &&
                 weightDesc.layout != TensorLayout.IOhw16i16o) || weightDesc.dataType != DataType.Float32)
            {
                throw new ArgumentException("unsupported convolution weight layout/data type");
            }
            if (biasDesc.layout != TensorLayout.x || biasDesc.dataType != DataType.Float32)
            {
                throw new ArgumentException("unsupported convolution bias layout/data type");
            }

            int blockC = TensorLayoutFunctions.getTensorLayoutInfo(dstDesc.layout).BlockC;
            int IC = srcDesc.getPaddedC(); // input channels
            int OC = dstDesc.getPaddedC(); // output channels
            int OH = dstDesc.getH();       // output height
            int OW = dstDesc.getW();       // output width

            int OCB = OC / blockC; // number of output channel blocks
            blockOCB = Math.Min(OCB, CPUConvKernelFunctions.getMaxBlockOCB(blockC));
            while (OCB % blockOCB != 0)
            {
                blockOCB--;
            }

            OCBB = OCB / blockOCB; // number of output channel block blocks
            blockOW = CPUConvKernelFunctions.getBlockOW(blockC, blockOCB);

            // Split the output width into chunks to fit into the L2 cache
            ulong cacheSize = 512 * 1024; // FIXME: query actual size but this also works well

            int chunkOW = Math.Max(
                (int)((cacheSize - weightDesc.getByteSize() - biasDesc.getByteSize()) /
                      (ulong)(IC * (int)Common.getDataTypeSize(srcDesc.dataType) * weightDesc.getH() +
                              OC * (int)Common.getDataTypeSize(dstDesc.dataType))) - weightDesc.getW() + 1,
                1);

            int maxOWC = Math.Max(OW / (2 * blockOW), 1); // max number of output width chunks
            OWC = Math.Min(Platform.ceil_div(OW, chunkOW), maxOWC); // number of output width chunks

            // Tweak the number of output width chunks to maximize threading efficiency
            int numThreads = engine.getNumThreads();
            double bestThreadEff = 0;
            for (int curOWC = OWC; curOWC < maxOWC; ++curOWC)
            {
                ulong N = (ulong)OCBB * (ulong)OH * (ulong)curOWC; // work amount
                double threadEff = 1.0 - (double)(N % (ulong)numThreads) / N;
                if (threadEff > bestThreadEff)
                {
                    OWC = curOWC;
                    bestThreadEff = threadEff;
                    if (threadEff >= 0.99)
                    {
                        break;
                    }
                }
            }
        }

        public override Engine getEngine()
        {
            return engine;
        }

        public override void submitKernels(CancellationToken ct = null)
        {
            if (src == null || dst == null || weight == null || bias == null)
            {
                throw new InvalidOperationException("convolution argument not set");
            }

            CPUConvKernel kernel = new CPUConvKernel();
            kernel.src = src.toTensorAccessor3D_ChwBc();
            kernel.weight = weight.toTensorAccessor4D_IOhwBiBo();
            kernel.bias = bias.toTensorAccessor1D();
            kernel.dst = dst.toTensorAccessor3D_ChwBc();
            kernel.relu = activation == Activation.ReLU;

            int blockC = TensorLayoutFunctions.getTensorLayoutInfo(dstDesc.layout).BlockC;
            int blockOCB = this.blockOCB;
            int blockOW = this.blockOW;
            int OCBB = this.OCBB;
            int OWC = this.OWC;

            engine.submitFunc(delegate ()
            {
                int OH = kernel.dst.H; // output height
                int OW = kernel.dst.W; // output width
                long N = (long)OCBB * OH * OWC; // total number of work items

                engine.parallel_for(N, delegate (long i)
                {
                    long j = i / OCBB;
                    int ocbb = (int)(i % OCBB); // output channel block block index
                    int oh = (int)(j % OH);     // output height index
                    int owc = (int)(j / OH);    // output width chunk index

                    const int PW = 1; // KW = 3
                    int owr = OWC * (blockOW - PW - 1);
                    int owBegin = owc > 0 ? (owc * OW + owr) / (OWC * blockOW) * blockOW + PW : 0;
                    int owEnd = owc + 1 < OWC ? ((owc + 1) * OW + owr) / (OWC * blockOW) * blockOW + PW : OW;

                    CPUConvKernel local = kernel;
                    CPUConvKernelFunctions.run_f32(ref local, blockC, blockOCB, ocbb * blockOCB, oh, owBegin, owEnd);
                });
            }, ct);
        }
    }

    // -----------------------------------------------------------------------------------------------
    // CPUPool
    // -----------------------------------------------------------------------------------------------

    public sealed unsafe class CPUPool : Pool
    {
        private CPUEngine engine;

        public CPUPool(CPUEngine engine, PoolDesc desc)
            : base(desc)
        {
            this.engine = engine;

            if (srcDesc.layout != TensorLayout.Chw8c &&
                srcDesc.layout != TensorLayout.Chw16c &&
                srcDesc.layout != TensorLayout.Chw32c)
            {
                throw new ArgumentException("unsupported pooling source layout");
            }
            if (srcDesc.dataType != DataType.Float32)
            {
                throw new ArgumentException("unsupported pooling source data type");
            }
        }

        public override Engine getEngine()
        {
            return engine;
        }

        // CPUPoolKernel_run<float>
        private static void kernelRun(TensorAccessor3D_ChwBc srcAcc, TensorAccessor3D_ChwBc dstAcc, int B, int cb, int h)
        {
            int W = dstAcc.W;
            float* dstPtr_line = (float*)dstAcc.getPtr(sizeof(float), B, cb * B, h, 0);
            float* srcPtr_line0 = (float*)srcAcc.getPtr(sizeof(float), B, cb * B, h * 2, 0);
            float* srcPtr_line1 = (float*)srcAcc.getPtr(sizeof(float), B, cb * B, h * 2 + 1, 0);

            for (int w = 0; w < W; ++w)
            {
                for (int c = 0; c < B; c += 8)
                {
                    Vector256<float> value0 = Vector256.Load(&srcPtr_line0[w * 2 * B + c]);
                    Vector256<float> value1 = Vector256.Load(&srcPtr_line0[w * 2 * B + B + c]);
                    Vector256<float> value2 = Vector256.Load(&srcPtr_line1[w * 2 * B + c]);
                    Vector256<float> value3 = Vector256.Load(&srcPtr_line1[w * 2 * B + B + c]);
                    Vector256<float> value = Vector256.Max(Vector256.Max(value0, value1), Vector256.Max(value2, value3));
                    Vector256.Store(value, &dstPtr_line[w * B + c]);
                }
            }
        }

        public override void submitKernels(CancellationToken ct = null)
        {
            if (src == null || dst == null)
            {
                throw new InvalidOperationException("pooling source/destination not set");
            }

            int blockC = TensorLayoutFunctions.getTensorLayoutInfo(dstDesc.layout).BlockC;
            TensorAccessor3D_ChwBc srcAcc = src.toTensorAccessor3D_ChwBc();
            TensorAccessor3D_ChwBc dstAcc = dst.toTensorAccessor3D_ChwBc();

            engine.submitFunc(delegate ()
            {
                engine.parallel_for(dstAcc.C / blockC, dstAcc.H, delegate (int cb, int h)
                {
                    kernelRun(srcAcc, dstAcc, blockC, cb, h);
                });
            }, ct);
        }
    }

    // -----------------------------------------------------------------------------------------------
    // CPUUpsample
    // -----------------------------------------------------------------------------------------------

    public sealed unsafe class CPUUpsample : Upsample
    {
        private CPUEngine engine;

        public CPUUpsample(CPUEngine engine, UpsampleDesc desc)
            : base(desc)
        {
            this.engine = engine;

            if (srcDesc.layout != TensorLayout.chw &&
                srcDesc.layout != TensorLayout.Chw8c &&
                srcDesc.layout != TensorLayout.Chw16c &&
                srcDesc.layout != TensorLayout.Chw32c)
            {
                throw new ArgumentException("unsupported upsampling source layout");
            }
            if (srcDesc.dataType != DataType.Float32)
            {
                throw new ArgumentException("unsupported upsampling source data type");
            }
        }

        public override Engine getEngine()
        {
            return engine;
        }

        // CPUUpsampleKernel_run<float>
        private static void kernelRun(TensorAccessor3D_ChwBc srcAcc, TensorAccessor3D_ChwBc dstAcc, int B, int cb, int h)
        {
            int W = srcAcc.W;
            float* srcPtr_line = (float*)srcAcc.getPtr(sizeof(float), B, cb * B, h, 0);
            float* dstPtr_line0 = (float*)dstAcc.getPtr(sizeof(float), B, cb * B, h * 2, 0);
            float* dstPtr_line1 = (float*)dstAcc.getPtr(sizeof(float), B, cb * B, h * 2 + 1, 0);

            for (int w = 0; w < W; ++w)
            {
                for (int c = 0; c < B; c += 8)
                {
                    Vector256<float> value = Vector256.Load(&srcPtr_line[w * B + c]);
                    Vector256.Store(value, &dstPtr_line0[w * 2 * B + c]);
                    Vector256.Store(value, &dstPtr_line0[w * 2 * B + B + c]);
                    Vector256.Store(value, &dstPtr_line1[w * 2 * B + c]);
                    Vector256.Store(value, &dstPtr_line1[w * 2 * B + B + c]);
                }
            }
        }

        public override void submitKernels(CancellationToken ct = null)
        {
            if (src == null || dst == null)
            {
                throw new InvalidOperationException("upsampling source/destination not set");
            }

            if (srcDesc.layout != TensorLayout.chw)
            {
                int blockC = TensorLayoutFunctions.getTensorLayoutInfo(srcDesc.layout).BlockC;
                TensorAccessor3D_ChwBc srcAcc = src.toTensorAccessor3D_ChwBc();
                TensorAccessor3D_ChwBc dstAcc = dst.toTensorAccessor3D_ChwBc();

                engine.submitFunc(delegate ()
                {
                    engine.parallel_for(srcAcc.C / blockC, srcAcc.H, delegate (int cb, int h)
                    {
                        kernelRun(srcAcc, dstAcc, blockC, cb, h);
                    });
                }, ct);
            }
            else
            {
                int C = src.getPaddedC();
                long H = src.getH();
                long W = src.getW();
                float* srcPtr = (float*)src.getPtr();
                float* dstPtr = (float*)dst.getPtr();
                IntPtr srcBase = (IntPtr)srcPtr;
                IntPtr dstBase = (IntPtr)dstPtr;

                engine.submitFunc(delegate ()
                {
                    engine.parallel_for(C, (int)H, delegate (int c, int h)
                    {
                        long offset = (c * H + h) * W;
                        float* srcPtr_line = (float*)srcBase + offset;
                        float* dstPtr_line0 = (float*)dstBase + offset * 4;
                        float* dstPtr_line1 = dstPtr_line0 + W * 2; // next line

                        for (long w = 0; w < W; ++w)
                        {
                            // Load value
                            float value = srcPtr_line[w];

                            // Store value 2x2
                            dstPtr_line0[w * 2] = value;
                            dstPtr_line0[w * 2 + 1] = value;
                            dstPtr_line1[w * 2] = value;
                            dstPtr_line1[w * 2 + 1] = value;
                        }
                    });
                }, ct);
            }
        }
    }

    // -----------------------------------------------------------------------------------------------
    // CPUInputProcess
    // -----------------------------------------------------------------------------------------------

    public sealed unsafe class CPUInputProcess : InputProcess
    {
        private CPUEngine engine;

        public CPUInputProcess(CPUEngine engine, InputProcessDesc desc)
            : base(engine, desc)
        {
            this.engine = engine;

            if (dstDesc.dataType != DataType.Float32)
            {
                throw new ArgumentException("unsupported input process destination data type");
            }
        }

        public override Engine getEngine()
        {
            return engine;
        }

        // Tensor_set<float> / Tensor_set3<float> on a blocked tensor
        private static void tensorSet(TensorAccessor3D_ChwBc dst, int B, int c, int h, int w, float value)
        {
            *(float*)dst.getPtr(sizeof(float), B, c, h, w) = value;
        }

        private static void tensorSet3(TensorAccessor3D_ChwBc dst, int B, int c, int h, int w, vec3f value)
        {
            tensorSet(dst, B, c, h, w, value.x);
            tensorSet(dst, B, c + 1, h, w, value.y);
            tensorSet(dst, B, c + 2, h, w, value.z);
        }

        // getInput
        private static vec3f getInput(ImageAccessor input, TransferFunction transferFunc, bool hdr, bool snorm, int h, int w)
        {
            vec3f value = input.get3(h, w);

            // Scale
            value = value * transferFunc.getInputScale();

            // Sanitize
            value = MathFunctions.clamp(MathFunctions.nan_to_zero(value), snorm ? -1.0f : 0.0f, hdr ? MathFunctions.pos_max : 1.0f);

            if (snorm)
            {
                // Transform to [0..1]
                value = value * 0.5f + 0.5f;
            }

            // Apply the transfer function
            value = transferFunc.forward(value);
            return value;
        }

        // getAlbedo
        private static vec3f getAlbedo(ImageAccessor albedo, int h, int w)
        {
            vec3f value = albedo.get3(h, w);

            // Sanitize
            value = MathFunctions.clamp(MathFunctions.nan_to_zero(value), 0.0f, 1.0f);
            return value;
        }

        // getNormal
        private static vec3f getNormal(ImageAccessor normal, int h, int w)
        {
            vec3f value = normal.get3(h, w);

            // Sanitize
            value = MathFunctions.clamp(MathFunctions.nan_to_zero(value), -1.0f, 1.0f);

            // Transform to [0..1]
            value = value * 0.5f + 0.5f;
            return value;
        }

        public override void submitKernels(CancellationToken ct = null)
        {
            check();

            ImageAccessor nullImage = default(ImageAccessor);
            ImageAccessor input = (color != null) ? color.toImageAccessor() : ((albedo != null) ? albedo.toImageAccessor() : normal.toImageAccessor());
            ImageAccessor albedoAcc = (color != null && albedo != null) ? albedo.toImageAccessor() : nullImage;
            ImageAccessor normalAcc = (color != null && normal != null) ? normal.toImageAccessor() : nullImage;
            TensorAccessor3D_ChwBc dstAcc = dst.toTensorAccessor3D_ChwBc();
            Tile tile = this.tile; // copied now: the tile changes between submissions
            TransferFunction transferFunc = this.transferFunc;
            bool hdr = this.hdr;
            bool snorm = this.snorm;
            int B = engine.getDevice().getTensorBlockC();

            engine.submitFunc(delegate ()
            {
                engine.parallel_for(dstAcc.H, delegate (int hDst)
                {
                    // CPUInputProcessKernel_run<float>
                    int h = hDst - tile.hDstBegin;
                    if (h >= 0 && h < tile.H)
                    {
                        int hSrc = h + tile.hSrcBegin;

                        // Zero pad
                        for (int wDst = 0; wDst < tile.wDstBegin; ++wDst)
                        {
                            for (int c = 0; c < dstAcc.C; ++c)
                            {
                                tensorSet(dstAcc, B, c, hDst, wDst, 0.0f);
                            }
                        }

                        // Reorder
                        for (int w = 0; w < tile.W; ++w)
                        {
                            int wSrc = w + tile.wSrcBegin;
                            int wDst = w + tile.wDstBegin;

                            tensorSet3(dstAcc, B, 0, hDst, wDst, getInput(input, transferFunc, hdr, snorm, hSrc, wSrc));

                            int c = 3;
                            if (albedoAcc.ptr != null)
                            {
                                tensorSet3(dstAcc, B, 3, hDst, wDst, getAlbedo(albedoAcc, hSrc, wSrc));
                                c += 3;

                                if (normalAcc.ptr != null)
                                {
                                    tensorSet3(dstAcc, B, 6, hDst, wDst, getNormal(normalAcc, hSrc, wSrc));
                                    c += 3;
                                }
                            }

                            for (; c < dstAcc.C; ++c)
                            {
                                tensorSet(dstAcc, B, c, hDst, wDst, 0.0f);
                            }
                        }

                        // Zero pad
                        for (int wDst = tile.W + tile.wDstBegin; wDst < dstAcc.W; ++wDst)
                        {
                            for (int c = 0; c < dstAcc.C; ++c)
                            {
                                tensorSet(dstAcc, B, c, hDst, wDst, 0.0f);
                            }
                        }
                    }
                    else
                    {
                        // Zero pad
                        for (int wDst = 0; wDst < dstAcc.W; ++wDst)
                        {
                            for (int c = 0; c < dstAcc.C; ++c)
                            {
                                tensorSet(dstAcc, B, c, hDst, wDst, 0.0f);
                            }
                        }
                    }
                });
            }, ct);
        }
    }

    // -----------------------------------------------------------------------------------------------
    // CPUOutputProcess
    // -----------------------------------------------------------------------------------------------

    public sealed unsafe class CPUOutputProcess : OutputProcess
    {
        private CPUEngine engine;

        public CPUOutputProcess(CPUEngine engine, OutputProcessDesc desc)
            : base(desc)
        {
            this.engine = engine;

            if (srcDesc.dataType != DataType.Float32)
            {
                throw new ArgumentException("unsupported output process source data type");
            }
        }

        public override Engine getEngine()
        {
            return engine;
        }

        public override void submitKernels(CancellationToken ct = null)
        {
            check();

            TensorAccessor3D_ChwBc srcAcc = src.toTensorAccessor3D_ChwBc();
            ImageAccessor dstAcc = dst.toImageAccessor();
            Tile tile = this.tile; // copied now: the tile changes between submissions
            TransferFunction transferFunc = this.transferFunc;
            bool hdr = this.hdr;
            bool snorm = this.snorm;
            int B = engine.getDevice().getTensorBlockC();

            engine.submitFunc(delegate ()
            {
                engine.parallel_for(tile.H, delegate (int h)
                {
                    // CPUOutputProcessKernel_run<float>
                    int hSrc = h + tile.hSrcBegin;
                    int hDst = h + tile.hDstBegin;

                    float outputScale = transferFunc.getOutputScale();

                    for (int w = 0; w < tile.W; ++w)
                    {
                        int wSrc = w + tile.wSrcBegin;
                        int wDst = w + tile.wDstBegin;

                        // Load
                        vec3f value = new vec3f(*(float*)srcAcc.getPtr(sizeof(float), B, 0, hSrc, wSrc),
                                                *(float*)srcAcc.getPtr(sizeof(float), B, 1, hSrc, wSrc),
                                                *(float*)srcAcc.getPtr(sizeof(float), B, 2, hSrc, wSrc));

                        // The CNN output may contain negative values or even NaNs, so it must be sanitized
                        value = MathFunctions.clamp(MathFunctions.nan_to_zero(value), 0.0f, MathFunctions.pos_max);

                        // Apply the inverse transfer function
                        value = transferFunc.inverse(value);

                        // Average the channels if there is only one output channel
                        if (dstAcc.C == 1)
                        {
                            value = new vec3f((value.x + value.y + value.z) * (1.0f / 3.0f));
                        }

                        // Sanitize
                        if (snorm)
                        {
                            // Transform to [-1..1]
                            value = value * 2.0f - 1.0f;
                            value = MathFunctions.max(value, -1.0f);
                        }

                        if (!hdr)
                        {
                            value = MathFunctions.min(value, 1.0f);
                        }

                        // Scale
                        value = value * outputScale;

                        // Store
                        dstAcc.set3(hDst, wDst, value);
                    }
                });
            }, ct);
        }
    }

    // -----------------------------------------------------------------------------------------------
    // CPUAutoexposure
    // -----------------------------------------------------------------------------------------------

    public sealed unsafe class CPUAutoexposure : Autoexposure
    {
        private CPUEngine engine;

        public CPUAutoexposure(CPUEngine engine, ImageDesc srcDesc)
            : base(srcDesc)
        {
            this.engine = engine;
        }

        public override Engine getEngine()
        {
            return engine;
        }

        // autoexposureDownsample
        private static float autoexposureDownsample(ImageAccessor color, int beginH, int endH, int beginW, int endW)
        {
            float L = 0.0f;

            for (int h = beginH; h < endH; ++h)
            {
                for (int w = beginW; w < endW; ++w)
                {
                    vec3f c = color.get3(h, w);
                    c = MathFunctions.clamp(MathFunctions.nan_to_zero(c), 0.0f, MathFunctions.pos_max); // sanitize
                    L += TransferFunction.luminance(c);
                }
            }

            return L / ((endH - beginH) * (endW - beginW));
        }

        public override void submitKernels(CancellationToken ct = null)
        {
            if (src == null)
            {
                throw new InvalidOperationException("autoexposure source not set");
            }
            if (dst == null)
            {
                throw new InvalidOperationException("autoexposure destination not set");
            }

            // Downsample the image to minimize sensitivity to noise
            ImageAccessor srcAcc = src.toImageAccessor();
            float* dstPtr = getDstPtr();
            int numBinsH = this.numBinsH;
            int numBinsW = this.numBinsW;
            int numBins = this.numBins;

            engine.submitFunc(delegate ()
            {
                // Compute the average luminance of each bin in parallel, then accumulate the log
                // luminance in a fixed order (the C++ code uses a deterministic parallel reduction)
                float[] binL = new float[numBins];

                engine.parallel_for(numBinsH, numBinsW, delegate (int i, int j)
                {
                    // Compute the average luminance in the current bin
                    int beginH = (int)((long)i * srcAcc.H / numBinsH);
                    int beginW = (int)((long)j * srcAcc.W / numBinsW);
                    int endH = (int)((long)(i + 1) * srcAcc.H / numBinsH);
                    int endW = (int)((long)(j + 1) * srcAcc.W / numBinsW);

                    binL[i * numBinsW + j] = autoexposureDownsample(srcAcc, beginH, endH, beginW, endW);
                });

                float sumFirst = 0.0f;
                int sumSecond = 0;
                for (int k = 0; k < numBins; ++k)
                {
                    float L = binL[k];

                    // Accumulate the log luminance
                    if (L > eps)
                    {
                        sumFirst += MathF.Log2(L);
                        sumSecond++;
                    }
                }

                *dstPtr = (sumSecond > 0) ? (key / MathF.Pow(2.0f, sumFirst / (float)sumSecond)) : 1.0f;
            }, ct);
        }
    }

    // -----------------------------------------------------------------------------------------------
    // CPUImageCopy
    // -----------------------------------------------------------------------------------------------

    public sealed unsafe class CPUImageCopy : ImageCopy
    {
        private CPUEngine engine;

        public CPUImageCopy(CPUEngine engine)
        {
            this.engine = engine;
        }

        public override Engine getEngine()
        {
            return engine;
        }

        public override void submitKernels(CancellationToken ct = null)
        {
            check();

            ImageAccessor srcAcc = src.toImageAccessor();
            ImageAccessor dstAcc = dst.toImageAccessor();

            engine.submitFunc(delegate ()
            {
                engine.parallel_for(dstAcc.H, delegate (int h)
                {
                    // CPUImageCopyKernel_run
                    for (int w = 0; w < dstAcc.W; ++w)
                    {
                        vec3f value = srcAcc.get3(h, w);
                        dstAcc.set3(h, w, value);
                    }
                });
            }, ct);
        }
    }
}
