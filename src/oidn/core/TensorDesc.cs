// Copyright 2018 Intel Corporation
// SPDX-License-Identifier: Apache-2.0
// C# port of Open Image Denoise (core/tensor_desc.h)

using System;
using System.Collections.Generic;
using System.Text;

namespace Oidn
{
    // Tensor descriptor
    // Dimensions use the canonical order: CHW / OIHW
    public sealed class TensorDesc : IEquatable<TensorDesc>
    {
        public int[] dims;                                        // logical dimensions
        public int[] paddedDims;                                  // storage dimensions with zero-padding
        public TensorLayout layout = TensorLayout.Undefined;      // storage layout
        public DataType dataType = DataType.Undefined;            // element data type

        public TensorDesc()
        {
            dims = new int[0];
            paddedDims = new int[0];
        }

        public TensorDesc(int[] dims, int[] paddedDims, TensorLayout layout, DataType dataType)
        {
            this.dims = (int[])dims.Clone();
            this.paddedDims = (int[])paddedDims.Clone();
            this.layout = layout;
            this.dataType = dataType;
        }

        public TensorDesc(int[] dims, TensorLayout layout, DataType dataType)
        {
            this.dims = (int[])dims.Clone();
            this.paddedDims = (int[])dims.Clone();
            this.layout = layout;
            this.dataType = dataType;
        }

        public bool isValid()
        {
            TensorLayoutInfo info = TensorLayoutFunctions.getTensorLayoutInfo(layout);

            if (getRank() != info.Rank || dims.Length != paddedDims.Length)
            {
                return false;
            }

            for (int i = 0; i < dims.Length; ++i)
            {
                if (dims[i] < 0 || dims[i] > paddedDims[i])
                {
                    return false;
                }
            }

            return info.BlockC == 1 ||
                   (getRank() == 3 && getPaddedC() % info.BlockC == 0) ||
                   (getRank() == 4 && getPaddedO() % info.BlockC == 0 && getPaddedI() % info.BlockC == 0);
        }

        // Returns the number of dimensions
        public int getRank()
        {
            return dims.Length;
        }

        // Returns the number of elements in a 1D tensor
        public int getX()
        {
            return dims[0];
        }

        public int getPaddedX()
        {
            return paddedDims[0];
        }

        // Returns the number of output channels in the tensor
        public int getO()
        {
            return dims[dims.Length - 4];
        }

        public int getPaddedO()
        {
            return paddedDims[paddedDims.Length - 4];
        }

        // Returns the number of input channels in the tensor
        public int getI()
        {
            return dims[dims.Length - 3];
        }

        public int getPaddedI()
        {
            return paddedDims[paddedDims.Length - 3];
        }

        // Returns the number of channels in the tensor
        public int getC()
        {
            return dims[dims.Length - 3];
        }

        public int getPaddedC()
        {
            return paddedDims[paddedDims.Length - 3];
        }

        // Returns the height of the tensor
        public int getH()
        {
            return dims[dims.Length - 2];
        }

        // Returns the width of the tensor
        public int getW()
        {
            return dims[dims.Length - 1];
        }

        // Helper function for safely multiplying two sizes
        public static ulong mulSize(ulong a, ulong b)
        {
            if (!Platform.isMulSafe(a, b))
            {
                throw new OidnException(Error.InvalidArgument, "tensor size is too large");
            }
            return a * b;
        }

        // Returns the number of elements in the tensor
        public ulong getNumElements()
        {
            if (dims.Length == 0)
            {
                return 0;
            }
            ulong num = 1;
            for (int i = 0; i < dims.Length; ++i)
            {
                num = mulSize(num, (ulong)dims[i]);
            }
            return num;
        }

        // Returns the size in bytes of the tensor
        public ulong getByteSize()
        {
            if (paddedDims.Length == 0)
            {
                return 0;
            }

            ulong elementSize = Common.getDataTypeSize(dataType);

            if (layout == TensorLayout.Chw8c ||
                layout == TensorLayout.Chw16c ||
                layout == TensorLayout.Chw32c)
            {
                // For blocked CHW layouts, the C planes need to be aligned
                ulong B = (ulong)TensorLayoutFunctions.getTensorLayoutInfo(layout).BlockC;
                ulong cByteStride = elementSize;
                ulong wByteStride = mulSize(B, cByteStride);
                ulong hByteStride = mulSize((ulong)getW(), wByteStride);
                ulong CByteSize = mulSize((ulong)getH(), hByteStride);
                if (!Platform.isAddSafe(CByteSize, TensorLayoutTraitsChwBc.CByteAlignment - 1))
                {
                    throw new OidnException(Error.InvalidArgument, "tensor size is too large");
                }
                ulong CByteStride = Platform.round_up(CByteSize, (ulong)TensorLayoutTraitsChwBc.CByteAlignment);
                return mulSize((ulong)(getPaddedC() / (int)B), CByteStride);
            }
            else
            {
                ulong num = 1;
                for (int i = 0; i < paddedDims.Length; ++i)
                {
                    num = mulSize(num, (ulong)paddedDims[i]);
                }
                return mulSize(num, elementSize);
            }
        }

        public bool Equals(TensorDesc other)
        {
            if ((object)other == null)
            {
                return false;
            }
            return Platform.sequenceEqual(dims, other.dims) &&
                   Platform.sequenceEqual(paddedDims, other.paddedDims) &&
                   layout == other.layout &&
                   dataType == other.dataType;
        }

        public override bool Equals(object obj)
        {
            return Equals(obj as TensorDesc);
        }

        public override int GetHashCode()
        {
            return HashCode.Combine(dims.Length, layout, dataType);
        }

        public static bool operator ==(TensorDesc a, TensorDesc b)
        {
            if ((object)a == null)
            {
                return (object)b == null;
            }
            return a.Equals(b);
        }

        public static bool operator !=(TensorDesc a, TensorDesc b)
        {
            return !(a == b);
        }
    }
}
