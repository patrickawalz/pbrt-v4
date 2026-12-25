// Copyright 2018 Intel Corporation
// SPDX-License-Identifier: Apache-2.0
// C# port of Open Image Denoise (core/tza.h, tza.cpp, core/data.h)

using System;
using System.Collections.Generic;
using System.Text;

namespace Oidn
{
    // Opaque read-only data
    public unsafe struct Data
    {
        public void* ptr;
        public ulong size;

        public Data(void* ptr, ulong size)
        {
            this.ptr = ptr;
            this.size = size;

            if (ptr == null && size > 0)
            {
                throw new OidnException(Error.InvalidArgument, "data pointer is null");
            }
        }

        public static implicit operator bool(Data data)
        {
            return data.ptr != null;
        }
    }

    public static unsafe class Tza
    {
        // Checks whether the range [ptr, ptr + size) is inside the buffer [begin, end). Both ends of the
        // buffer must be checked because an offset large enough to wrap the pointer around lands *below*
        // the buffer, where checking only the end would find plenty of space remaining.
        private static void checkBounds(byte* ptr, ulong size, byte* begin, byte* end)
        {
            // Comparing sizes rather than casting to a signed type, which would make sizes above the
            // maximum signed value negative and thus silently pass the check
            if (ptr < begin || ptr > end || size > (ulong)(end - ptr))
            {
                throw new OidnException(Error.InvalidOperation, "invalid or corrupted weights blob");
            }
        }

        private static byte readUInt8(ref byte* ptr, byte* begin, byte* end)
        {
            checkBounds(ptr, 1, begin, end);
            byte value = *ptr;
            ptr += 1;
            return value;
        }

        private static ushort readUInt16(ref byte* ptr, byte* begin, byte* end)
        {
            checkBounds(ptr, 2, begin, end);
            ushort value = System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(new ReadOnlySpan<byte>(ptr, 2));
            ptr += 2;
            return value;
        }

        private static uint readUInt32(ref byte* ptr, byte* begin, byte* end)
        {
            checkBounds(ptr, 4, begin, end);
            uint value = System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(new ReadOnlySpan<byte>(ptr, 4));
            ptr += 4;
            return value;
        }

        private static ulong readUInt64(ref byte* ptr, byte* begin, byte* end)
        {
            checkBounds(ptr, 8, begin, end);
            ulong value = System.Buffers.Binary.BinaryPrimitives.ReadUInt64LittleEndian(new ReadOnlySpan<byte>(ptr, 8));
            ptr += 8;
            return value;
        }

        // Parses tensors from a Tensor Archive (TZA)
        public static Dictionary<string, Tensor> parseTZA(void* buffer, ulong size)
        {
            byte* bufferBegin = (byte*)buffer;
            byte* bufferEnd = bufferBegin + size;
            byte* input = bufferBegin;

            // Parse the magic value
            int magic = readUInt16(ref input, bufferBegin, bufferEnd);
            if (magic != 0x41D7)
            {
                throw new OidnException(Error.InvalidOperation, "invalid or corrupted weights blob");
            }

            // Parse the version
            int majorVersion = readUInt8(ref input, bufferBegin, bufferEnd);
            int minorVersion = readUInt8(ref input, bufferBegin, bufferEnd);
            if (majorVersion != 2)
            {
                throw new OidnException(Error.InvalidOperation, "unsupported weights blob version");
            }

            // Parse the table offset and jump to the table. The offset must be validated against the size
            // of the blob *before* it is added to the base pointer, because a large enough offset would
            // wrap the pointer around to below the blob, and merely forming such a pointer is already
            // undefined behavior, regardless of the bounds check performed on it afterwards.
            ulong tableOffset = readUInt64(ref input, bufferBegin, bufferEnd);
            if (!Platform.isRangeValid(tableOffset, sizeof(uint), size))
            {
                throw new OidnException(Error.InvalidOperation, "invalid or corrupted weights blob");
            }
            input = bufferBegin + tableOffset;

            // Parse the number of tensors
            ulong numTensors = readUInt32(ref input, bufferBegin, bufferEnd);

            // Parse the tensors
            Dictionary<string, Tensor> tensorMap = new Dictionary<string, Tensor>();
            for (ulong i = 0; i < numTensors; ++i)
            {
                TensorDesc tensorDesc = new TensorDesc();

                // Parse the name
                ulong nameLen = readUInt16(ref input, bufferBegin, bufferEnd);
                checkBounds(input, nameLen, bufferBegin, bufferEnd);
                string name = Encoding.ASCII.GetString(input, (int)nameLen);
                input += nameLen;

                // Parse the number of dimensions
                int ndims = readUInt8(ref input, bufferBegin, bufferEnd);

                // Parse the shape of the tensor. The dimensions are limited to the largest power of two
                // which can be represented as a signed int. Using int.MaxValue instead would result in an
                // overflow when rounding up to the nearest multiple of the block size.
                const uint maxTensorDim = 1u << 30;
                tensorDesc.dims = new int[ndims];
                for (int j = 0; j < ndims; ++j)
                {
                    uint dim = readUInt32(ref input, bufferBegin, bufferEnd);
                    if (dim == 0 || dim > maxTensorDim)
                    {
                        throw new OidnException(Error.InvalidOperation, "invalid tensor dimension");
                    }
                    tensorDesc.dims[j] = (int)dim;
                }
                tensorDesc.paddedDims = (int[])tensorDesc.dims.Clone();

                // Parse the layout of the tensor
                checkBounds(input, (ulong)ndims, bufferBegin, bufferEnd);
                string layout = Encoding.ASCII.GetString(input, ndims);
                if (layout == "x")
                {
                    tensorDesc.layout = TensorLayout.x;
                }
                else if (layout == "oihw")
                {
                    tensorDesc.layout = TensorLayout.oihw;
                }
                else
                {
                    throw new OidnException(Error.InvalidOperation, "invalid tensor layout");
                }
                input += ndims;

                // Parse the data type of the tensor
                char dataType = (char)readUInt8(ref input, bufferBegin, bufferEnd);
                if (dataType == 'f')
                {
                    tensorDesc.dataType = DataType.Float32;
                }
                else if (dataType == 'h')
                {
                    tensorDesc.dataType = DataType.Float16;
                }
                else
                {
                    throw new OidnException(Error.InvalidOperation, "invalid tensor data type");
                }

                // Make sure that getByteSize() below cannot overflow, which would wrap the size of the
                // tensor to a small value and let the bounds check pass for a tensor larger than the blob
                ulong numElements = 1;
                foreach (int dim in tensorDesc.paddedDims)
                {
                    if (!Platform.isMulSafe(numElements, (ulong)dim))
                    {
                        throw new OidnException(Error.InvalidOperation, "invalid or corrupted weights blob");
                    }
                    numElements *= (ulong)dim;
                }
                if (!Platform.isMulSafe(numElements, Common.getDataTypeSize(tensorDesc.dataType)))
                {
                    throw new OidnException(Error.InvalidOperation, "invalid or corrupted weights blob");
                }

                // Parse the offset to the tensor data, validating it against the size of the blob before
                // adding it to the base pointer (see the table offset above)
                ulong tensorOffset = readUInt64(ref input, bufferBegin, bufferEnd);
                if (!Platform.isRangeValid(tensorOffset, tensorDesc.getByteSize(), size))
                {
                    throw new OidnException(Error.InvalidOperation, "invalid or corrupted weights blob");
                }
                byte* tensorData = bufferBegin + tensorOffset;

                // Add the tensor to the map
                HostTensor tensor = new HostTensor(tensorDesc, tensorData);
                tensorMap[name] = tensor;
            }

            return tensorMap;
        }
    }
}
