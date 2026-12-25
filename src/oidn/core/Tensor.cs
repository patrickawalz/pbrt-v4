// Copyright 2018 Intel Corporation
// SPDX-License-Identifier: Apache-2.0
// C# port of Open Image Denoise (core/tensor.h, tensor.cpp, tensor_accessor.h and the ISPC
// accessors in devices/cpu/tensor_accessor.isph / cpu_common.cpp)

using System;
using System.Collections.Generic;

namespace Oidn
{
    // Accessor of a 1D tensor (ispc::TensorAccessor1D)
    public unsafe struct TensorAccessor1D
    {
        public byte* ptr;
        public int X; // padded dimensions
    }

    // Accessor of a 3D tensor in blocked CHW layout (ispc::TensorAccessor3D_ChwBc)
    public unsafe struct TensorAccessor3D_ChwBc
    {
        public byte* ptr;
        public uint hByteStride;
        public uint CByteStride;
        public int C, H, W; // padded dimensions

        // Tensor_getPtr<float>: pointer to the element (c, h, w) for a given block size B (in elements)
        public byte* getPtr(int elementSize, int B, int c, int h, int w)
        {
            uint cByteStride = (uint)elementSize;
            uint wByteStride = (uint)B * cByteStride;

            uint offset = ((uint)c / (uint)B) * CByteStride +
                          ((uint)c % (uint)B) * cByteStride +
                          (uint)h * hByteStride +
                          (uint)w * wByteStride;

            return ptr + offset;
        }
    }

    // Accessor of a 4D tensor in blocked IOhw(B)i(B)o layout (ispc::TensorAccessor4D_IOhwBiBo)
    public unsafe struct TensorAccessor4D_IOhwBiBo
    {
        public byte* ptr;
        public uint hByteStride;
        public uint OByteStride;
        public uint IByteStride;
        public int O, I, H, W; // padded dimensions

        public byte* getPtr(int elementSize, int B, int o, int i, int h, int w)
        {
            uint BoByteStride = (uint)elementSize;
            uint BiByteStride = (uint)B * BoByteStride;
            uint wByteStride = (uint)B * BiByteStride;

            uint offset = ((uint)i / (uint)B) * IByteStride +
                          ((uint)o / (uint)B) * OByteStride +
                          (uint)h * hByteStride +
                          (uint)w * wByteStride +
                          ((uint)i % (uint)B) * BiByteStride +
                          ((uint)o % (uint)B) * BoByteStride;

            return ptr + offset;
        }
    }

    public abstract unsafe class Tensor : Memory
    {
        protected TensorDesc desc;

        protected Tensor(TensorDesc desc)
        {
            this.desc = desc;
            if (!desc.isValid())
            {
                throw new ArgumentException("invalid tensor descriptor");
            }
        }

        protected Tensor(Buffer buffer, TensorDesc desc, ulong byteOffset = 0)
            : base(buffer, byteOffset)
        {
            this.desc = desc;
            if (!desc.isValid())
            {
                throw new ArgumentException("invalid tensor descriptor");
            }
        }

        public abstract void* getPtr();

        public TensorDesc getDesc()
        {
            return desc;
        }

        public int[] getDims()
        {
            return desc.dims;
        }

        public TensorLayout getLayout()
        {
            return desc.layout;
        }

        public DataType getDataType()
        {
            return desc.dataType;
        }

        public int getRank()
        {
            return desc.getRank();
        }

        public int getX()
        {
            return desc.getX();
        }

        public int getPaddedX()
        {
            return desc.getPaddedX();
        }

        public int getO()
        {
            return desc.getO();
        }

        public int getPaddedO()
        {
            return desc.getPaddedO();
        }

        public int getI()
        {
            return desc.getI();
        }

        public int getPaddedI()
        {
            return desc.getPaddedI();
        }

        public int getC()
        {
            return desc.getC();
        }

        public int getPaddedC()
        {
            return desc.getPaddedC();
        }

        public int getH()
        {
            return desc.getH();
        }

        public int getW()
        {
            return desc.getW();
        }

        public ulong getNumElements()
        {
            return desc.getNumElements();
        }

        public ulong getByteSize()
        {
            return desc.getByteSize();
        }

        // Conversion to ispc::TensorAccessor1D
        public TensorAccessor1D toTensorAccessor1D()
        {
            if (desc.layout != TensorLayout.x)
            {
                throw new InvalidOperationException("incompatible tensor accessor");
            }

            TensorAccessor1D acc;
            acc.ptr = (byte*)getPtr();
            acc.X = getPaddedX();
            return acc;
        }

        // Conversion to ispc::TensorAccessor3D_ChwBc
        public TensorAccessor3D_ChwBc toTensorAccessor3D_ChwBc()
        {
            if (getRank() != 3 || (desc.layout != TensorLayout.Chw8c &&
                                   desc.layout != TensorLayout.Chw16c &&
                                   desc.layout != TensorLayout.Chw32c))
            {
                throw new InvalidOperationException("incompatible tensor accessor");
            }

            TensorAccessor3D_ChwBc acc;
            acc.ptr = (byte*)getPtr();
            acc.C = getPaddedC();
            acc.H = getH();
            acc.W = getW();

            int B = TensorLayoutFunctions.getTensorLayoutInfo(desc.layout).BlockC;
            uint cByteStride = (uint)Common.getDataTypeSize(desc.dataType);
            uint wByteStride = (uint)B * cByteStride;
            acc.hByteStride = (uint)getW() * wByteStride;
            acc.CByteStride = Platform.round_up((uint)getH() * acc.hByteStride, TensorLayoutTraitsChwBc.CByteAlignment);
            return acc;
        }

        // Conversion to ispc::TensorAccessor4D_IOhwBiBo
        public TensorAccessor4D_IOhwBiBo toTensorAccessor4D_IOhwBiBo()
        {
            if (getRank() != 4 || (desc.layout != TensorLayout.IOhw8i8o && desc.layout != TensorLayout.IOhw16i16o))
            {
                throw new InvalidOperationException("incompatible tensor accessor");
            }

            TensorAccessor4D_IOhwBiBo acc;
            acc.ptr = (byte*)getPtr();
            acc.O = getPaddedO();
            acc.I = getPaddedI();
            acc.H = getH();
            acc.W = getW();

            int B = TensorLayoutFunctions.getTensorLayoutInfo(desc.layout).BlockC;
            uint BoByteStride = (uint)Common.getDataTypeSize(desc.dataType);
            uint BiByteStride = (uint)B * BoByteStride;
            uint wByteStride = (uint)B * BiByteStride;
            acc.hByteStride = (uint)getW() * wByteStride;
            acc.OByteStride = (uint)getH() * acc.hByteStride;
            acc.IByteStride = (uint)(getPaddedO() / B) * acc.OByteStride;
            return acc;
        }

        public virtual Tensor toDevice(Engine engine, Storage storage = Storage.Device)
        {
            return this;
        }
    }

    public sealed unsafe class HostTensor : Tensor, IDisposable
    {
        private void* ptr;   // pointer to the tensor data
        private bool shared; // data owned and shared by the user
        private bool disposed;

        public HostTensor(TensorDesc desc)
            : base(desc)
        {
            ptr = Platform.alignedMalloc(desc.getByteSize());
            shared = false;
        }

        public HostTensor(TensorDesc desc, void* data)
            : base(desc)
        {
            ptr = data;
            shared = true;
        }

        ~HostTensor()
        {
            Dispose(false);
        }

        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        private void Dispose(bool disposing)
        {
            if (disposed)
            {
                return;
            }
            disposed = true;

            if (!shared)
            {
                Platform.alignedFree(ptr);
            }
            ptr = null;
        }

        public override void* getPtr()
        {
            return ptr;
        }

        public override Tensor toDevice(Engine engine, Storage storage = Storage.Device)
        {
            ulong byteSize = getByteSize();
            Buffer bufferCopy = engine.newBuffer(byteSize, storage);
            bufferCopy.write(0, byteSize, getPtr());
            return engine.newTensor(bufferCopy, getDesc());
        }
    }

    public sealed unsafe class DeviceTensor : Tensor
    {
        private void* ptr; // pointer to the tensor data

        public DeviceTensor(Engine engine, TensorDesc desc, Storage storage)
            : base(desc)
        {
            buffer = engine.newBuffer(getByteSize(), storage);
            ptr = buffer.getPtr();
        }

        public DeviceTensor(Buffer buffer, TensorDesc desc, ulong byteOffset = 0)
            : base(buffer, desc, byteOffset)
        {
            if (!Platform.isRangeValid(byteOffset, getByteSize(), buffer.getByteSize()))
            {
                throw new OidnException(Error.InvalidArgument, "buffer range is out of bounds");
            }

            ptr = (byte*)buffer.getPtr() + byteOffset;
        }

        public override void* getPtr()
        {
            return ptr;
        }

        internal override void postRealloc()
        {
            if (buffer != null)
            {
                // The buffer is null if reallocating its heap has failed, in which case the tensor must
                // become null as well instead of pointing to a bogus address
                byte* bufferPtr = (byte*)buffer.getPtr();
                ptr = (bufferPtr != null) ? bufferPtr + byteOffset : null;
            }
        }
    }
}
