// Copyright 2018 Intel Corporation
// SPDX-License-Identifier: Apache-2.0
// C# port of Open Image Denoise (core/conv.h, conv.cpp, concat_conv.h, concat_conv.cpp, pool.*, upsample.*)

using System;

namespace Oidn
{
    // Activation function
    public enum Activation
    {
        None, // identity
        ReLU
    }

    public enum Fusion
    {
        None,
        UpsampleSrc0, // upsample first source
        PoolDst       // pool destination
    }

    // Convolution descriptor
    public struct ConvDesc
    {
        public TensorDesc srcDesc;
        public TensorDesc weightDesc;
        public TensorDesc biasDesc;
        public Activation activation;
        public Fusion fusion;
        public bool fastMath; // prefer performance over accuracy
    }

    // Convolution
    public abstract class Conv : BaseOp
    {
        protected ConvDesc desc;
        protected TensorDesc srcDesc;
        protected TensorDesc weightDesc;
        protected TensorDesc biasDesc;
        protected Activation activation;
        protected Fusion fusion;
        protected bool fastMath;

        protected TensorDesc dstDesc;
        protected Tensor src;
        protected Tensor weight;
        protected Tensor bias;
        protected Tensor dst;

        protected Conv(ConvDesc desc)
        {
            this.desc = desc;
            srcDesc = desc.srcDesc;
            weightDesc = desc.weightDesc;
            biasDesc = desc.biasDesc;
            activation = desc.activation;
            fusion = desc.fusion;
            fastMath = desc.fastMath;

            if (srcDesc.getRank() != 3)
            {
                throw new ArgumentException("invalid convolution source shape");
            }
            if (weightDesc.getRank() != 4 ||
                weightDesc.getI() != srcDesc.getC() ||
                weightDesc.getPaddedI() != srcDesc.getPaddedC())
            {
                throw new ArgumentException("invalid convolution weight shape");
            }

            int[] dstDims;
            switch (fusion)
            {
            case Fusion.None:
                dstDims = new int[] { weightDesc.getO(), srcDesc.getH(), srcDesc.getW() };
                break;
            case Fusion.UpsampleSrc0:
                dstDims = new int[] { weightDesc.getO(), srcDesc.getH() * 2, srcDesc.getW() * 2 };
                break;
            case Fusion.PoolDst:
                if (srcDesc.getH() % 2 != 0 || srcDesc.getW() % 2 != 0)
                {
                    throw new ArgumentException("invalid pooling source shape");
                }
                dstDims = new int[] { weightDesc.getO(), srcDesc.getH() / 2, srcDesc.getW() / 2 };
                break;
            default:
                throw new ArgumentException("unsupported convolution fusion");
            }

            int[] dstPaddedDims = (int[])dstDims.Clone();
            dstPaddedDims[0] = weightDesc.getPaddedO();
            dstDesc = new TensorDesc(dstDims, dstPaddedDims, srcDesc.layout, srcDesc.dataType);

            if (!((biasDesc.getRank() == 1 && biasDesc.getX() == weightDesc.getO()
                                           && biasDesc.getPaddedX() == weightDesc.getPaddedO()) ||
                  (biasDesc.getRank() == 3 && Platform.sequenceEqual(biasDesc.dims, dstDesc.dims)
                                           && Platform.sequenceEqual(biasDesc.paddedDims, dstDesc.paddedDims))))
            {
                throw new ArgumentException("invalid convolution bias shape");
            }
        }

        public TensorDesc getDstDesc()
        {
            return dstDesc;
        }

        public Tensor getDst()
        {
            return dst;
        }

        public void setSrc(Tensor src)
        {
            if (src == null || src.getDesc() != srcDesc)
            {
                throw new ArgumentException("invalid convolution source");
            }
            this.src = src;
            updateSrc();
        }

        public void setWeight(Tensor weight)
        {
            if (weight == null || weight.getDesc() != weightDesc)
            {
                throw new ArgumentException("invalid convolution weight");
            }
            this.weight = weight;
            updateWeight();
        }

        public void setBias(Tensor bias)
        {
            if (bias == null || bias.getDesc() != biasDesc)
            {
                throw new ArgumentException("invalid convolution bias");
            }
            this.bias = bias;
            updateBias();
        }

        public void setDst(Tensor dst)
        {
            if (dst == null || dst.getDesc() != dstDesc)
            {
                throw new ArgumentException("invalid convolution destination");
            }
            this.dst = dst;
            updateDst();
        }

        protected virtual void updateSrc()
        {
        }

        protected virtual void updateWeight()
        {
        }

        protected virtual void updateBias()
        {
        }

        protected virtual void updateDst()
        {
        }
    }

    // Concatenation + convolution descriptor
    public struct ConcatConvDesc
    {
        public TensorDesc src0Desc;
        public TensorDesc src1Desc;
        public TensorDesc weightDesc;
        public TensorDesc biasDesc;
        public Activation activation;
        public Fusion fusion;
        public bool fastMath; // prefer performance over accuracy
    }

    public abstract class ConcatConvBase : BaseOp
    {
        protected ConcatConvDesc desc;
        protected TensorDesc src0Desc;
        protected TensorDesc src1Desc;
        protected TensorDesc weightDesc;
        protected TensorDesc biasDesc;
        protected Activation activation;
        protected Fusion fusion;
        protected bool fastMath;

        protected TensorDesc dstDesc;
        protected Tensor src0;
        protected Tensor src1;
        protected Tensor bias;
        protected Tensor dst;

        protected ConcatConvBase(ConcatConvDesc desc)
        {
            this.desc = desc;
            src0Desc = desc.src0Desc;
            src1Desc = desc.src1Desc;
            weightDesc = desc.weightDesc;
            biasDesc = desc.biasDesc;
            activation = desc.activation;
            fusion = desc.fusion;
            fastMath = desc.fastMath;

            if (src0Desc.getRank() != 3 ||
                src1Desc.getRank() != 3 ||
                src0Desc.layout != src1Desc.layout ||
                src0Desc.dataType != src1Desc.dataType)
            {
                throw new ArgumentException("invalid concat+conv source descriptor");
            }

            switch (fusion)
            {
            case Fusion.None:
                if (src0Desc.getH() != src1Desc.getH() ||
                    src0Desc.getW() != src1Desc.getW())
                {
                    throw new ArgumentException("invalid concat+conv source descriptor");
                }
                break;
            case Fusion.UpsampleSrc0: // src0 is upsampled by 2x
                if (src0Desc.getH() * 2 != src1Desc.getH() ||
                    src0Desc.getW() * 2 != src1Desc.getW())
                {
                    throw new ArgumentException("invalid concat+conv source descriptor");
                }
                break;
            default:
                throw new ArgumentException("unsupported concat+conv fusion");
            }

            if (weightDesc.getRank() != 4 || weightDesc.getI() != (src0Desc.getC() + src1Desc.getC()) ||
                weightDesc.getPaddedI() != (src0Desc.getPaddedC() + src1Desc.getPaddedC()))
            {
                throw new ArgumentException("invalid concat+conv weight shape");
            }

            int[] dstDims = new int[] { weightDesc.getO(), src1Desc.getH(), src1Desc.getW() };
            int[] dstPaddedDims = new int[] { weightDesc.getPaddedO(), src1Desc.getH(), src1Desc.getW() };
            dstDesc = new TensorDesc(dstDims, dstPaddedDims, src1Desc.layout, src1Desc.dataType);
        }

        public TensorDesc getDstDesc()
        {
            return dstDesc;
        }

        public Tensor getDst()
        {
            return dst;
        }

        public void setSrc(Tensor src0, Tensor src1)
        {
            if (src0 == null || src0.getDesc() != src0Desc || src1 == null || src1.getDesc() != src1Desc)
            {
                throw new ArgumentException("invalid concat+conv source");
            }
            this.src0 = src0;
            this.src1 = src1;
            updateSrc();
        }

        public void setBias(Tensor bias)
        {
            if (bias == null || bias.getDesc() != biasDesc)
            {
                throw new ArgumentException("invalid concat+conv bias");
            }
            this.bias = bias;
            updateBias();
        }

        public void setDst(Tensor dst)
        {
            if (dst == null || dst.getDesc() != dstDesc)
            {
                throw new ArgumentException("invalid concat+conv destination");
            }
            this.dst = dst;
            updateDst();
        }

        protected virtual void updateSrc()
        {
        }

        protected virtual void updateBias()
        {
        }

        protected virtual void updateDst()
        {
        }
    }

    public abstract class ConcatConv : ConcatConvBase
    {
        protected Tensor weight;

        protected ConcatConv(ConcatConvDesc desc)
            : base(desc)
        {
        }

        // Is pre-concatenation of the source tensors required?
        public virtual bool isPreConcatConv()
        {
            return false;
        }

        public void setWeight(Tensor weight)
        {
            if (weight == null || weight.getDesc() != weightDesc)
            {
                throw new ArgumentException("invalid concat+conv weight");
            }
            this.weight = weight;
            updateWeight();
        }

        protected virtual void updateWeight()
        {
        }
    }

    // Concatenation + convolution for pre-concatenated CHW tensors (stored consecutively in memory)
    public sealed unsafe class PreConcatConvCHW : ConcatConv
    {
        private TensorDesc srcDesc; // pre-concatenated source
        private Conv conv;

        public PreConcatConvCHW(Engine engine, ConcatConvDesc desc)
            : base(desc)
        {
            if (src0Desc.layout == TensorLayout.hwc)
            {
                throw new ArgumentException("unsupported concat+conv source layout");
            }
            if (fusion != Fusion.None && fusion != Fusion.PoolDst) // only post-ops supported
            {
                throw new ArgumentException("unsupported concat+conv fusion");
            }

            int[] srcDims = new int[] { src0Desc.getC() + src1Desc.getC(), src0Desc.getH(), src0Desc.getW() };
            int[] srcPaddedDims = new int[] { src0Desc.getPaddedC() + src1Desc.getPaddedC(), src0Desc.getH(), src0Desc.getW() };
            srcDesc = new TensorDesc(srcDims, srcPaddedDims, src0Desc.layout, src0Desc.dataType);

            ConvDesc convDesc = new ConvDesc();
            convDesc.srcDesc = srcDesc;
            convDesc.weightDesc = weightDesc;
            convDesc.biasDesc = biasDesc;
            convDesc.activation = activation;
            convDesc.fusion = fusion;
            convDesc.fastMath = fastMath;
            conv = engine.newConv(convDesc);
        }

        public override Engine getEngine()
        {
            return conv.getEngine();
        }

        public override bool isPreConcatConv()
        {
            return true;
        }

        public override ulong getScratchByteSize()
        {
            return conv.getScratchByteSize();
        }

        public override void setScratch(Buffer scratch)
        {
            conv.setScratch(scratch);
        }

        public override void finalize()
        {
            conv.finalize();
        }

        public override void submitKernels(CancellationToken ct = null)
        {
            conv.submitKernels(ct);
        }

        protected override void updateSrc()
        {
            if (src0.getBuffer() == null || src1.getBuffer() == null)
            {
                throw new ArgumentException("concat+conv sources must be backed by buffers");
            }
            if (src0.getBuffer() != src1.getBuffer() ||
                ((byte*)src0.getPtr() + src0.getByteSize()) != (byte*)src1.getPtr())
            {
                throw new ArgumentException("concat+conv sources are not pre-concatenated in memory");
            }

            Tensor src = src0.getBuffer().newTensor(srcDesc, src0.getByteOffset());
            conv.setSrc(src);
        }

        protected override void updateWeight()
        {
            conv.setWeight(weight);
        }

        protected override void updateBias()
        {
            conv.setBias(bias);
        }

        protected override void updateDst()
        {
            conv.setDst(dst);
        }
    }

    // 2x2 max pooling descriptor
    public struct PoolDesc
    {
        public TensorDesc srcDesc;
    }

    // 2x2 max pooling
    public abstract class Pool : BaseOp
    {
        protected TensorDesc srcDesc;
        protected TensorDesc dstDesc;
        protected Tensor src;
        protected Tensor dst;

        protected Pool(PoolDesc desc)
        {
            srcDesc = desc.srcDesc;

            if (srcDesc.getRank() != 3 || srcDesc.getH() % 2 != 0 || srcDesc.getW() % 2 != 0)
            {
                throw new ArgumentException("invalid pooling source shape");
            }

            int[] dstDims = new int[] { srcDesc.getC(), srcDesc.getH() / 2, srcDesc.getW() / 2 };
            int[] dstPaddedDims = new int[] { srcDesc.getPaddedC(), dstDims[1], dstDims[2] };
            dstDesc = new TensorDesc(dstDims, dstPaddedDims, srcDesc.layout, srcDesc.dataType);
        }

        public TensorDesc getDstDesc()
        {
            return dstDesc;
        }

        public Tensor getDst()
        {
            return dst;
        }

        public void setSrc(Tensor src)
        {
            if (src == null || src.getDesc() != srcDesc)
            {
                throw new ArgumentException("invalid pooling source");
            }
            this.src = src;
            updateSrc();
        }

        public void setDst(Tensor dst)
        {
            if (dst == null || dst.getDesc() != dstDesc)
            {
                throw new ArgumentException("invalid pooling destination");
            }
            this.dst = dst;
            updateDst();
        }

        protected virtual void updateSrc()
        {
        }

        protected virtual void updateDst()
        {
        }
    }

    public struct UpsampleDesc
    {
        public TensorDesc srcDesc;
    }

    // 2x2 nearest-neighbor upsampling
    public abstract class Upsample : BaseOp
    {
        protected TensorDesc srcDesc;
        protected TensorDesc dstDesc;
        protected Tensor src;
        protected Tensor dst;

        protected Upsample(UpsampleDesc desc)
        {
            srcDesc = desc.srcDesc;

            if (srcDesc.getRank() != 3)
            {
                throw new ArgumentException("invalid upsampling source shape");
            }

            int[] dstDims = new int[] { srcDesc.getC(), srcDesc.getH() * 2, srcDesc.getW() * 2 };
            int[] dstPaddedDims = new int[] { srcDesc.getPaddedC(), dstDims[1], dstDims[2] };
            dstDesc = new TensorDesc(dstDims, dstPaddedDims, srcDesc.layout, srcDesc.dataType);
        }

        public TensorDesc getDstDesc()
        {
            return dstDesc;
        }

        public Tensor getDst()
        {
            return dst;
        }

        public void setSrc(Tensor src)
        {
            if (src == null || src.getDesc() != srcDesc)
            {
                throw new ArgumentException("invalid upsampling source");
            }
            this.src = src;
            updateSrc();
        }

        public void setDst(Tensor dst)
        {
            if (dst == null || dst.getDesc() != dstDesc)
            {
                throw new ArgumentException("invalid upsampling destination");
            }
            this.dst = dst;
            updateDst();
        }

        protected virtual void updateSrc()
        {
        }

        protected virtual void updateDst()
        {
        }
    }
}
