// Copyright 2018 Intel Corporation
// SPDX-License-Identifier: Apache-2.0
// C# port of Open Image Denoise (core/tensor_layout.h)

using System;

namespace Oidn
{
    // Tensor memory layout
    public enum TensorLayout
    {
        Undefined,
        x,
        chw,
        Chw8c,  // blocked
        Chw16c, // blocked
        Chw32c, // blocked
        oihw,
        OIhw8i8o,       // blocked
        OIhw16i16o,     // blocked
        OIhw2o8i8o2i,   // blocked (Xe-HPG DPAS)
        OIhw8i16o2i,    // blocked (Xe-HPC DPAS)
        OIhw2o16i16o2i, // blocked (AMX-FP16)
        IOhw8i8o,       // blocked
        IOhw16i16o,     // blocked
        hwc,
        ohwi
    }

    public struct TensorLayoutInfo
    {
        public int Rank;
        public int BlockC;

        public TensorLayoutInfo(int rank, int blockC)
        {
            Rank = rank;
            BlockC = blockC;
        }
    }

    public static class TensorLayoutTraitsChwBc
    {
        // Xe 2D block load/store requires C planes to be aligned
        public const uint CByteAlignment = 64;
    }

    // Byte offset functors of the tensor layouts (the TensorLayoutTraits<layout>::ByteOffset<T> templates of the C++ code).
    // The element size in bytes is a constructor parameter instead of a template argument.

    public interface ITensorByteOffset3D<TSelf> where TSelf : struct, ITensorByteOffset3D<TSelf>
    {
        static abstract TSelf Create(int elementSize, int C, int H, int W);
        uint getByteOffset(int c, int h, int w);
    }

    public interface ITensorByteOffset4D<TSelf> where TSelf : struct, ITensorByteOffset4D<TSelf>
    {
        static abstract TSelf Create(int elementSize, int O, int I, int H, int W);
        uint getByteOffset(int o, int i, int h, int w);
    }

    // Layout x (1D)
    public struct TensorByteOffsetX
    {
        public uint xByteStride;

        public TensorByteOffsetX(int elementSize)
        {
            xByteStride = (uint)elementSize;
        }

        public uint getByteOffset(int x)
        {
            return (uint)x * xByteStride;
        }
    }

    // Layout chw
    public struct TensorByteOffsetChw : ITensorByteOffset3D<TensorByteOffsetChw>
    {
        public uint wByteStride;
        public uint hByteStride;
        public uint cByteStride;

        public static TensorByteOffsetChw Create(int elementSize, int C, int H, int W)
        {
            TensorByteOffsetChw result = new TensorByteOffsetChw();
            result.wByteStride = (uint)elementSize;
            result.hByteStride = (uint)W * result.wByteStride;
            result.cByteStride = (uint)H * result.hByteStride;
            return result;
        }

        public uint getByteOffset(int c, int h, int w)
        {
            return (uint)c * cByteStride +
                   (uint)h * hByteStride +
                   (uint)w * wByteStride;
        }
    }

    // Layout hwc
    public struct TensorByteOffsetHwc : ITensorByteOffset3D<TensorByteOffsetHwc>
    {
        public uint cByteStride;
        public uint wByteStride;
        public uint hByteStride;

        public static TensorByteOffsetHwc Create(int elementSize, int C, int H, int W)
        {
            TensorByteOffsetHwc result = new TensorByteOffsetHwc();
            result.cByteStride = (uint)elementSize;
            result.wByteStride = (uint)C * result.cByteStride;
            result.hByteStride = (uint)W * result.wByteStride;
            return result;
        }

        public uint getByteOffset(int c, int h, int w)
        {
            return (uint)c * cByteStride +
                   (uint)h * hByteStride +
                   (uint)w * wByteStride;
        }
    }

    // Layout Chw(B)c, blocked channels
    public struct TensorByteOffsetChwBc<TBlock> : ITensorByteOffset3D<TensorByteOffsetChwBc<TBlock>> where TBlock : struct, IBlockSize
    {
        public uint cByteStride;
        public uint wByteStride;
        public uint hByteStride;
        public uint CByteStride;

        public static TensorByteOffsetChwBc<TBlock> Create(int elementSize, int C, int H, int W)
        {
            TensorByteOffsetChwBc<TBlock> result = new TensorByteOffsetChwBc<TBlock>();
            result.cByteStride = (uint)elementSize;
            result.wByteStride = (uint)TBlock.B * result.cByteStride;
            result.hByteStride = (uint)W * result.wByteStride;
            result.CByteStride = Platform.round_up((uint)H * result.hByteStride, TensorLayoutTraitsChwBc.CByteAlignment);
            return result;
        }

        public uint getByteOffset(int c, int h, int w)
        {
            return (uint)(c / TBlock.B) * CByteStride +
                   (uint)h * hByteStride +
                   (uint)w * wByteStride +
                   (uint)(c % TBlock.B) * cByteStride;
        }
    }

    public interface IBlockSize
    {
        static abstract int B { get; }
    }

    public struct Block8 : IBlockSize
    {
        public static int B { get { return 8; } }
    }

    public struct Block16 : IBlockSize
    {
        public static int B { get { return 16; } }
    }

    public struct Block32 : IBlockSize
    {
        public static int B { get { return 32; } }
    }

    // Layout oihw
    public struct TensorByteOffsetOihw : ITensorByteOffset4D<TensorByteOffsetOihw>
    {
        public uint wByteStride;
        public uint hByteStride;
        public uint iByteStride;
        public uint oByteStride;

        public static TensorByteOffsetOihw Create(int elementSize, int O, int I, int H, int W)
        {
            TensorByteOffsetOihw result = new TensorByteOffsetOihw();
            result.wByteStride = (uint)elementSize;
            result.hByteStride = (uint)W * result.wByteStride;
            result.iByteStride = (uint)H * result.hByteStride;
            result.oByteStride = (uint)I * result.iByteStride;
            return result;
        }

        public uint getByteOffset(int o, int i, int h, int w)
        {
            return (uint)o * oByteStride +
                   (uint)i * iByteStride +
                   (uint)h * hByteStride +
                   (uint)w * wByteStride;
        }
    }

    // Layout OIhw(B)i(B)o
    public struct TensorByteOffsetOIhwBiBo<TBlock> : ITensorByteOffset4D<TensorByteOffsetOIhwBiBo<TBlock>> where TBlock : struct, IBlockSize
    {
        public uint BoByteStride;
        public uint BiByteStride;
        public uint wByteStride;
        public uint hByteStride;
        public uint IByteStride;
        public uint OByteStride;

        public static TensorByteOffsetOIhwBiBo<TBlock> Create(int elementSize, int O, int I, int H, int W)
        {
            TensorByteOffsetOIhwBiBo<TBlock> result = new TensorByteOffsetOIhwBiBo<TBlock>();
            result.BoByteStride = (uint)elementSize;
            result.BiByteStride = (uint)TBlock.B * result.BoByteStride;
            result.wByteStride = (uint)TBlock.B * result.BiByteStride;
            result.hByteStride = (uint)W * result.wByteStride;
            result.IByteStride = (uint)H * result.hByteStride;
            result.OByteStride = (uint)(I / TBlock.B) * result.IByteStride;
            return result;
        }

        public uint getByteOffset(int o, int i, int h, int w)
        {
            return (uint)(o / TBlock.B) * OByteStride +
                   (uint)(i / TBlock.B) * IByteStride +
                   (uint)h * hByteStride +
                   (uint)w * wByteStride +
                   (uint)(i % TBlock.B) * BiByteStride +
                   (uint)(o % TBlock.B) * BoByteStride;
        }
    }

    // Layout IOhw(B)i(B)o
    public struct TensorByteOffsetIOhwBiBo<TBlock> : ITensorByteOffset4D<TensorByteOffsetIOhwBiBo<TBlock>> where TBlock : struct, IBlockSize
    {
        public uint BoByteStride;
        public uint BiByteStride;
        public uint wByteStride;
        public uint hByteStride;
        public uint OByteStride;
        public uint IByteStride;

        public static TensorByteOffsetIOhwBiBo<TBlock> Create(int elementSize, int O, int I, int H, int W)
        {
            TensorByteOffsetIOhwBiBo<TBlock> result = new TensorByteOffsetIOhwBiBo<TBlock>();
            result.BoByteStride = (uint)elementSize;
            result.BiByteStride = (uint)TBlock.B * result.BoByteStride;
            result.wByteStride = (uint)TBlock.B * result.BiByteStride;
            result.hByteStride = (uint)W * result.wByteStride;
            result.OByteStride = (uint)H * result.hByteStride;
            result.IByteStride = (uint)(O / TBlock.B) * result.OByteStride;
            return result;
        }

        public uint getByteOffset(int o, int i, int h, int w)
        {
            return (uint)(i / TBlock.B) * IByteStride +
                   (uint)(o / TBlock.B) * OByteStride +
                   (uint)h * hByteStride +
                   (uint)w * wByteStride +
                   (uint)(i % TBlock.B) * BiByteStride +
                   (uint)(o % TBlock.B) * BoByteStride;
        }
    }

    // Layout ohwi
    public struct TensorByteOffsetOhwi : ITensorByteOffset4D<TensorByteOffsetOhwi>
    {
        public uint iByteStride;
        public uint wByteStride;
        public uint hByteStride;
        public uint oByteStride;

        public static TensorByteOffsetOhwi Create(int elementSize, int O, int I, int H, int W)
        {
            TensorByteOffsetOhwi result = new TensorByteOffsetOhwi();
            result.iByteStride = (uint)elementSize;
            result.wByteStride = (uint)I * result.iByteStride;
            result.hByteStride = (uint)W * result.wByteStride;
            result.oByteStride = (uint)H * result.hByteStride;
            return result;
        }

        public uint getByteOffset(int o, int i, int h, int w)
        {
            return (uint)o * oByteStride +
                   (uint)i * iByteStride +
                   (uint)h * hByteStride +
                   (uint)w * wByteStride;
        }
    }

    public static class TensorLayoutFunctions
    {
        // Returns information about the tensor layout
        public static TensorLayoutInfo getTensorLayoutInfo(TensorLayout layout)
        {
            switch (layout)
            {
            case TensorLayout.x:
                return new TensorLayoutInfo(1, 1);
            case TensorLayout.chw:
            case TensorLayout.hwc:
                return new TensorLayoutInfo(3, 1);
            case TensorLayout.Chw8c:
                return new TensorLayoutInfo(3, 8);
            case TensorLayout.Chw16c:
                return new TensorLayoutInfo(3, 16);
            case TensorLayout.Chw32c:
                return new TensorLayoutInfo(3, 32);
            case TensorLayout.oihw:
            case TensorLayout.ohwi:
                return new TensorLayoutInfo(4, 1);
            case TensorLayout.IOhw8i8o:
            case TensorLayout.OIhw8i8o:
                return new TensorLayoutInfo(4, 8);
            case TensorLayout.IOhw16i16o:
            case TensorLayout.OIhw16i16o:
            case TensorLayout.OIhw2o8i8o2i:
            case TensorLayout.OIhw8i16o2i:
                return new TensorLayoutInfo(4, 16);
            case TensorLayout.OIhw2o16i16o2i:
                return new TensorLayoutInfo(4, 32);
            default:
                throw new ArgumentException("invalid tensor layout");
            }
        }
    }
}
