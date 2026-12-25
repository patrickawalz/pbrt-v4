// Copyright 2018 Intel Corporation
// SPDX-License-Identifier: Apache-2.0
// C# port of Open Image Denoise (core/input_process.*, output_process.*, autoexposure.h, image_copy.h)

using System;

namespace Oidn
{
    public struct InputProcessDesc
    {
        public int[] srcDims;
        public TransferFunction transferFunc;
        public bool hdr;
        public bool snorm;
    }

    public abstract class InputProcess : BaseOp
    {
        protected int[] srcDims;
        protected TransferFunction transferFunc;
        protected bool hdr;
        protected bool snorm;

        protected TensorDesc dstDesc;
        protected Image color;
        protected Image albedo;
        protected Image normal;
        protected Tensor dst;
        protected Tile tile;

        protected InputProcess(Engine engine, InputProcessDesc desc)
        {
            srcDims = desc.srcDims;
            transferFunc = desc.transferFunc;
            hdr = desc.hdr;
            snorm = desc.snorm;

            if (srcDims.Length != 3)
            {
                throw new ArgumentException("invalid input processing source shape");
            }

            int[] dstDims = (int[])srcDims.Clone();
            int[] dstPaddedDims = new int[]
            {
                Platform.round_up(srcDims[0], engine.getDevice().getTensorBlockC()), // round up C
                dstDims[1],
                dstDims[2]
            };

            dstDesc = new TensorDesc(dstDims, dstPaddedDims, engine.getDevice().getTensorLayout(), engine.getDevice().getTensorDataType());

            setTile(0, 0, 0, 0, 0, 0);
        }

        public TensorDesc getDstDesc()
        {
            return dstDesc;
        }

        public Tensor getDst()
        {
            return dst;
        }

        public void setSrc(Image color, Image albedo, Image normal)
        {
            int C = 0;
            if (color != null)
            {
                C += 3; // always broadcast to 3 channels
            }
            if (albedo != null)
            {
                C += 3;
            }
            if (normal != null)
            {
                C += 3;
            }

            if (C != srcDims[0])
            {
                throw new ArgumentException("invalid input processing source");
            }

            this.color = color;
            this.albedo = albedo;
            this.normal = normal;
            updateSrc();
        }

        public void setDst(Tensor dst)
        {
            if (dst == null || dst.getDesc() != dstDesc)
            {
                throw new ArgumentException("invalid input processing destination");
            }
            this.dst = dst;
        }

        public void setTile(int hSrc, int wSrc, int hDst, int wDst, int H, int W)
        {
            tile.hSrcBegin = hSrc;
            tile.wSrcBegin = wSrc;
            tile.hDstBegin = hDst;
            tile.wDstBegin = wDst;
            tile.H = H;
            tile.W = W;
        }

        protected virtual void updateSrc()
        {
        }

        protected void check()
        {
            if (getMainSrc() == null || dst == null)
            {
                throw new InvalidOperationException("input processing source/destination not set");
            }

            if (tile.hSrcBegin + tile.H > getMainSrc().getH() ||
                tile.wSrcBegin + tile.W > getMainSrc().getW() ||
                tile.hDstBegin + tile.H > dst.getH() ||
                tile.wDstBegin + tile.W > dst.getW())
            {
                throw new ArgumentOutOfRangeException("input processing source/destination out of bounds");
            }
        }

        protected Image getMainSrc()
        {
            return (color != null) ? color : ((albedo != null) ? albedo : normal);
        }
    }

    public struct OutputProcessDesc
    {
        public TensorDesc srcDesc;
        public TransferFunction transferFunc;
        public bool hdr;
        public bool snorm;
    }

    public abstract class OutputProcess : BaseOp
    {
        protected TensorDesc srcDesc;
        protected TransferFunction transferFunc;
        protected bool hdr;
        protected bool snorm;

        protected Tensor src;
        protected Image dst;
        protected Tile tile;

        protected OutputProcess(OutputProcessDesc desc)
        {
            srcDesc = desc.srcDesc;
            transferFunc = desc.transferFunc;
            hdr = desc.hdr;
            snorm = desc.snorm;

            if (srcDesc.getRank() != 3)
            {
                throw new ArgumentException("invalid output processing source shape");
            }

            setTile(0, 0, 0, 0, 0, 0);
        }

        public TensorDesc getSrcDesc()
        {
            return srcDesc;
        }

        public Tensor getSrc()
        {
            return src;
        }

        public void setSrc(Tensor src)
        {
            if (src == null || src.getDesc() != srcDesc)
            {
                throw new ArgumentException("invalid output processing source");
            }
            this.src = src;
        }

        public void setDst(Image dst)
        {
            if (dst == null || dst.getC() > srcDesc.getC())
            {
                throw new ArgumentException("invalid output processing destination");
            }
            this.dst = dst;
        }

        public void setTile(int hSrc, int wSrc, int hDst, int wDst, int H, int W)
        {
            tile.hSrcBegin = hSrc;
            tile.wSrcBegin = wSrc;
            tile.hDstBegin = hDst;
            tile.wDstBegin = wDst;
            tile.H = H;
            tile.W = W;
        }

        protected void check()
        {
            if (src == null || dst == null)
            {
                throw new InvalidOperationException("output processing source/destination not set");
            }

            if (tile.hSrcBegin + tile.H > src.getH() ||
                tile.wSrcBegin + tile.W > src.getW() ||
                tile.hDstBegin + tile.H > dst.getH() ||
                tile.wDstBegin + tile.W > dst.getW())
            {
                throw new ArgumentOutOfRangeException("output processing source/destination out of bounds");
            }
        }
    }

    public abstract unsafe class Autoexposure : BaseOp
    {
        public const int maxBinSize = 16;
        public const float key = 0.18f;
        public const float eps = 1e-8f;

        protected ImageDesc srcDesc;
        protected Image src;
        protected Record<float> dst;
        protected int numBinsH;
        protected int numBinsW;
        protected int numBins;

        protected Autoexposure(ImageDesc srcDesc)
        {
            this.srcDesc = srcDesc;

            numBinsH = Platform.ceil_div(srcDesc.getH(), maxBinSize);
            numBinsW = Platform.ceil_div(srcDesc.getW(), maxBinSize);
            numBins = numBinsH * numBinsW;
        }

        public void setSrc(Image src)
        {
            if (src == null || src.getW() != srcDesc.getW() || src.getH() != srcDesc.getH())
            {
                throw new ArgumentException("invalid autoexposure source");
            }
            this.src = src;
        }

        public void setDst(Record<float> dst)
        {
            this.dst = dst;
        }

        public float* getDstPtr()
        {
            return dst.getPtr();
        }
    }

    public abstract class ImageCopy : BaseOp
    {
        protected Image src;
        protected Image dst;

        public void setSrc(Image src)
        {
            this.src = src;
        }

        public void setDst(Image dst)
        {
            this.dst = dst;
        }

        protected void check()
        {
            if (src == null || dst == null)
            {
                throw new InvalidOperationException("image copy source/destination not set");
            }

            if (dst.getH() != src.getH() || dst.getW() != src.getW())
            {
                throw new InvalidOperationException("image copy source and destination sizes do not match");
            }
        }
    }
}
