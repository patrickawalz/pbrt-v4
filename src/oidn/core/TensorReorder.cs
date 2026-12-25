// Copyright 2018 Intel Corporation
// SPDX-License-Identifier: Apache-2.0
// C# port of Open Image Denoise (core/tensor_reorder.h, tensor_reorder.cpp)

using System;

namespace Oidn
{
    public static unsafe class TensorReorder
    {
        // Reads an element of the source weight tensor (half) as float
        private static float readElement(byte* ptr, DataType dataType)
        {
            if (dataType == DataType.Float16)
            {
                return (float)(*(Half*)ptr);
            }
            else
            {
                return *(float*)ptr;
            }
        }

        private static void writeElement(byte* ptr, DataType dataType, float value)
        {
            if (dataType == DataType.Float16)
            {
                *(Half*)ptr = (Half)value;
            }
            else
            {
                *(float*)ptr = value;
            }
        }

        // The TensorAccessor4D<T, layout> templates are replaced by byte offset structs of the layouts
        private static bool tryReorderWeight<TSrcOffset, TDstOffset>(
            Tensor src, int srcBeginI, int srcI, Tensor dst, int dstBeginI, int dstI,
            TensorLayout srcLayout, TensorLayout dstLayout, DataType dstDataType)
            where TSrcOffset : struct, ITensorByteOffset4D<TSrcOffset>
            where TDstOffset : struct, ITensorByteOffset4D<TDstOffset>
        {
            if (src.getDataType() != DataType.Float16 || src.getLayout() != srcLayout ||
                dst.getDataType() != dstDataType || dst.getLayout() != dstLayout)
            {
                return false;
            }

            TSrcOffset srcOffset = TSrcOffset.Create((int)Common.getDataTypeSize(src.getDataType()),
                                                     src.getPaddedO(), src.getPaddedI(), src.getH(), src.getW());
            TDstOffset dstOffset = TDstOffset.Create((int)Common.getDataTypeSize(dst.getDataType()),
                                                     dst.getPaddedO(), dst.getPaddedI(), dst.getH(), dst.getW());

            byte* srcPtr = (byte*)src.getPtr();
            byte* dstPtr = (byte*)dst.getPtr();

            int srcO = src.getPaddedO();
            int dstO = dst.getPaddedO();
            int dstH = dst.getH();
            int dstW = dst.getW();

            for (int o = 0; o < dstO; ++o)
            {
                for (int i = 0; i < dstI; ++i)
                {
                    for (int h = 0; h < dstH; ++h)
                    {
                        for (int w = 0; w < dstW; ++w)
                        {
                            float value;
                            if (o < srcO && i < srcI)
                            {
                                value = readElement(srcPtr + srcOffset.getByteOffset(o, srcBeginI + i, h, w), DataType.Float16);
                            }
                            else
                            {
                                value = 0; // padding
                            }

                            writeElement(dstPtr + dstOffset.getByteOffset(o, dstBeginI + i, h, w), dstDataType, value);
                        }
                    }
                }
            }

            return true;
        }

        public static void reorderWeight(Tensor src, int srcBeginI, int srcI, Tensor dst, int dstBeginI, int dstI)
        {
            if (!(srcBeginI + srcI <= src.getPaddedI()) || !(dstBeginI + dstI <= dst.getPaddedI()))
            {
                throw new ArgumentException("weight reorder range is out of bounds");
            }

            bool ok =
                tryReorderWeight<TensorByteOffsetOihw, TensorByteOffsetOihw>(src, srcBeginI, srcI, dst, dstBeginI, dstI, TensorLayout.oihw, TensorLayout.oihw, DataType.Float16) ||
                tryReorderWeight<TensorByteOffsetOihw, TensorByteOffsetOihw>(src, srcBeginI, srcI, dst, dstBeginI, dstI, TensorLayout.oihw, TensorLayout.oihw, DataType.Float32) ||
                tryReorderWeight<TensorByteOffsetOihw, TensorByteOffsetOIhwBiBo<Block8>>(src, srcBeginI, srcI, dst, dstBeginI, dstI, TensorLayout.oihw, TensorLayout.OIhw8i8o, DataType.Float16) ||
                tryReorderWeight<TensorByteOffsetOihw, TensorByteOffsetOIhwBiBo<Block8>>(src, srcBeginI, srcI, dst, dstBeginI, dstI, TensorLayout.oihw, TensorLayout.OIhw8i8o, DataType.Float32) ||
                tryReorderWeight<TensorByteOffsetOihw, TensorByteOffsetOIhwBiBo<Block16>>(src, srcBeginI, srcI, dst, dstBeginI, dstI, TensorLayout.oihw, TensorLayout.OIhw16i16o, DataType.Float16) ||
                tryReorderWeight<TensorByteOffsetOihw, TensorByteOffsetOIhwBiBo<Block16>>(src, srcBeginI, srcI, dst, dstBeginI, dstI, TensorLayout.oihw, TensorLayout.OIhw16i16o, DataType.Float32) ||
                tryReorderWeight<TensorByteOffsetOihw, TensorByteOffsetIOhwBiBo<Block8>>(src, srcBeginI, srcI, dst, dstBeginI, dstI, TensorLayout.oihw, TensorLayout.IOhw8i8o, DataType.Float32) ||
                tryReorderWeight<TensorByteOffsetOihw, TensorByteOffsetIOhwBiBo<Block16>>(src, srcBeginI, srcI, dst, dstBeginI, dstI, TensorLayout.oihw, TensorLayout.IOhw16i16o, DataType.Float32) ||
                tryReorderWeight<TensorByteOffsetOihw, TensorByteOffsetOhwi>(src, srcBeginI, srcI, dst, dstBeginI, dstI, TensorLayout.oihw, TensorLayout.ohwi, DataType.Float16) ||
                tryReorderWeight<TensorByteOffsetOihw, TensorByteOffsetOhwi>(src, srcBeginI, srcI, dst, dstBeginI, dstI, TensorLayout.oihw, TensorLayout.ohwi, DataType.Float32);

            if (!ok)
            {
                throw new InvalidOperationException("unsupported weight layout or data type");
            }
        }

        public static void reorderWeight(Tensor src, Tensor dst)
        {
            reorderWeight(src, 0, src.getI(), dst, 0, dst.getPaddedI());
        }

        public static void reorderBias(Tensor src, Tensor dst)
        {
            bool ok = src.getLayout() == TensorLayout.x && dst.getLayout() == TensorLayout.x &&
                      src.getDataType() == DataType.Float16 &&
                      (dst.getDataType() == DataType.Float16 || dst.getDataType() == DataType.Float32);
            if (!ok)
            {
                throw new InvalidOperationException("unsupported bias layout or data type");
            }

            byte* srcPtr = (byte*)src.getPtr();
            byte* dstPtr = (byte*)dst.getPtr();
            int dstElementSize = (int)Common.getDataTypeSize(dst.getDataType());

            int srcX = src.getX();
            int dstX = dst.getPaddedX();

            for (int x = 0; x < srcX; ++x)
            {
                writeElement(dstPtr + x * dstElementSize, dst.getDataType(), readElement(srcPtr + x * sizeof(short), DataType.Float16));
            }

            for (int x = srcX; x < dstX; ++x)
            {
                writeElement(dstPtr + x * dstElementSize, dst.getDataType(), 0); // padding
            }
        }
    }
}
