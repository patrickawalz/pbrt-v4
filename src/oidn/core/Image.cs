// Copyright 2018 Intel Corporation
// SPDX-License-Identifier: Apache-2.0
// C# port of Open Image Denoise (core/image.h, image.cpp, image_accessor.h, devices/cpu/image_accessor.isph)

using System;

namespace Oidn
{
    public sealed class ImageDesc
    {
        public const ulong maxDim = 65536;

        public ulong width = 0;                   // width in number of pixels
        public ulong height = 0;                  // height in number of pixels
        public ulong wByteStride = 0;             // pixel stride in number of bytes
        public ulong hByteStride = 0;             // row stride in number of bytes
        public Format format = Format.Undefined;  // pixel format
        public ulong byteSize = 0;                // total size in bytes

        public ImageDesc()
        {
        }

        public ImageDesc(Format format, ulong width, ulong height, ulong pixelByteStride = 0, ulong rowByteStride = 0)
        {
            this.width = width;
            this.height = height;
            this.format = format;
            this.byteSize = 0;

            ulong C = (ulong)getC();

            if (width > maxDim || height > maxDim || !Platform.isMulSafe(width, height))
            {
                throw new OidnException(Error.InvalidArgument, "image size is too large");
            }

            ulong numPixels = width * height;
            if (!Platform.isMulSafe(numPixels, C) || numPixels * C > int.MaxValue)
            {
                throw new OidnException(Error.InvalidArgument, "image size is too large");
            }

            ulong pixelByteSize = Common.getFormatSize(format);

            if (pixelByteStride != 0)
            {
                if (pixelByteStride < pixelByteSize)
                {
                    throw new OidnException(Error.InvalidArgument, "pixel stride is smaller than pixel size");
                }

                wByteStride = pixelByteStride;
            }
            else
            {
                wByteStride = pixelByteSize;
            }

            if (!Platform.isMulSafe(width, wByteStride))
            {
                throw new OidnException(Error.InvalidArgument, "image strides are too large");
            }

            ulong minRowByteStride = width * wByteStride;

            if (rowByteStride != 0)
            {
                if (rowByteStride < minRowByteStride)
                {
                    throw new OidnException(Error.InvalidArgument, "row stride is smaller than width * pixel stride");
                }

                hByteStride = rowByteStride;
            }
            else
            {
                hByteStride = minRowByteStride;
            }

            if (width == 0 || height == 0)
            {
                return;
            }

            if (!Platform.isMulSafe(height - 1, hByteStride) ||
                !Platform.isMulSafe(width - 1, wByteStride))
            {
                throw new OidnException(Error.InvalidArgument, "image strides are too large");
            }

            ulong lastRowByteOffset = (height - 1) * hByteStride;
            ulong lastPixelByteOffset = (width - 1) * wByteStride;

            if (!Platform.isAddSafe(lastRowByteOffset, lastPixelByteOffset))
            {
                throw new OidnException(Error.InvalidArgument, "image strides are too large");
            }

            ulong lastByteOffset = lastRowByteOffset + lastPixelByteOffset;

            if (!Platform.isAddSafe(lastByteOffset, pixelByteSize))
            {
                throw new OidnException(Error.InvalidArgument, "image strides are too large");
            }

            byteSize = lastByteOffset + pixelByteSize;
        }

        // Returns the number of channels
        public int getC()
        {
            switch (format)
            {
            case Format.Undefined:
                return 0;
            case Format.Float:
            case Format.Half:
                return 1;
            case Format.Float2:
            case Format.Half2:
                return 2;
            case Format.Float3:
            case Format.Half3:
                return 3;
            case Format.Float4:
            case Format.Half4:
                return 4;
            default:
                throw new OidnException(Error.InvalidArgument, "invalid image format");
            }
        }

        // Returns the height of the image
        public int getH()
        {
            return (int)height;
        }

        // Returns the width of the image
        public int getW()
        {
            return (int)width;
        }

        // Returns the number of pixels in the image
        public ulong getNumElements()
        {
            return width * height;
        }

        // Returns the size in bytes of the image
        public ulong getByteSize()
        {
            return byteSize;
        }

        public DataType getDataType()
        {
            return Common.getFormatDataType(format);
        }
    }

    // Image accessor (ispc::ImageAccessor)
    public unsafe struct ImageAccessor
    {
        public byte* ptr;
        public ulong hByteStride; // row stride in number of bytes
        public ulong wByteStride; // pixel stride in number of bytes
        public DataType dataType; // data type
        public int C, H, W;       // channels (1-3), height, width

        public ulong getByteOffset(int h, int w)
        {
            return (ulong)h * hByteStride + (ulong)w * wByteStride;
        }

        // Image_get3
        public vec3f get3(int h, int w)
        {
            byte* pixelPtr = ptr + getByteOffset(h, w);

            if (dataType == DataType.Float32)
            {
                float* pixel = (float*)pixelPtr;

                if (C == 3)
                {
                    return new vec3f(pixel[0], pixel[1], pixel[2]);
                }
                else if (C == 2)
                {
                    return new vec3f(pixel[0], pixel[1], pixel[1]);
                }
                else // if (C == 1)
                {
                    return new vec3f(pixel[0], pixel[0], pixel[0]);
                }
            }
            else // if (dataType == DataType.Float16)
            {
                Half* pixel = (Half*)pixelPtr;

                if (C == 3)
                {
                    return new vec3f((float)pixel[0], (float)pixel[1], (float)pixel[2]);
                }
                else if (C == 2)
                {
                    return new vec3f((float)pixel[0], (float)pixel[1], (float)pixel[1]);
                }
                else // if (C == 1)
                {
                    return new vec3f((float)pixel[0], (float)pixel[0], (float)pixel[0]);
                }
            }
        }

        // Image_set3
        public void set3(int h, int w, vec3f value)
        {
            byte* pixelPtr = ptr + getByteOffset(h, w);

            if (dataType == DataType.Float32)
            {
                float* pixel = (float*)pixelPtr;

                if (C == 3)
                {
                    pixel[0] = value.x;
                    pixel[1] = value.y;
                    pixel[2] = value.z;
                }
                else if (C == 2)
                {
                    pixel[0] = value.x;
                    pixel[1] = value.y;
                }
                else // if (C == 1)
                {
                    pixel[0] = value.x;
                }
            }
            else // if (dataType == DataType.Float16)
            {
                Half* pixel = (Half*)pixelPtr;

                if (C == 3)
                {
                    pixel[0] = (Half)value.x;
                    pixel[1] = (Half)value.y;
                    pixel[2] = (Half)value.z;
                }
                else if (C == 2)
                {
                    pixel[0] = (Half)value.x;
                    pixel[1] = (Half)value.y;
                }
                else // if (C == 1)
                {
                    pixel[0] = (Half)value.x;
                }
            }
        }
    }

    public sealed unsafe class Image : Memory
    {
        private ImageDesc desc;
        private byte* ptr; // pointer to the first pixel

        public Image()
        {
            desc = new ImageDesc(Format.Undefined, 0, 0);
            ptr = null;
        }

        public Image(void* ptr, Format format, ulong width, ulong height, ulong byteOffset, ulong pixelByteStride, ulong rowByteStride)
        {
            desc = new ImageDesc(format, width, height, pixelByteStride, rowByteStride);

            if (ptr == null && (byteOffset > 0 || getByteSize() > 0))
            {
                throw new OidnException(Error.InvalidArgument, "image pointer is null");
            }

            // The size of the memory region is unknown, so the image cannot be bounds checked against it,
            // but the address of the last byte of the image must be still representable, otherwise the
            // pointer arithmetic below would overflow
            ulong address = (ulong)ptr;
            if (!Platform.isAddSafe(address, byteOffset) ||
                !Platform.isAddSafe(address + byteOffset, getByteSize()))
            {
                throw new OidnException(Error.InvalidArgument, "image region is out of range");
            }

            this.ptr = (byte*)ptr + byteOffset;
        }

        public Image(Buffer buffer, ImageDesc desc, ulong byteOffset)
            : base(buffer, byteOffset)
        {
            this.desc = desc;

            if (!Platform.isRangeValid(byteOffset, getByteSize(), buffer.getByteSize()))
            {
                throw new OidnException(Error.InvalidArgument, "buffer range is out of bounds");
            }

            this.ptr = (byte*)buffer.getPtr() + byteOffset;
        }

        public Image(Buffer buffer, Format format, ulong width, ulong height, ulong byteOffset, ulong pixelByteStride, ulong rowByteStride)
            : base(buffer, byteOffset)
        {
            desc = new ImageDesc(format, width, height, pixelByteStride, rowByteStride);

            if (!Platform.isRangeValid(byteOffset, getByteSize(), buffer.getByteSize()))
            {
                throw new OidnException(Error.InvalidArgument, "buffer range is out of bounds");
            }

            this.ptr = (byte*)buffer.getPtr() + byteOffset;
        }

        public Image(Engine engine, Format format, ulong width, ulong height)
            : base(engine.newBuffer(width * height * Common.getFormatSize(format), Storage.Device))
        {
            desc = new ImageDesc(format, width, height);
            this.ptr = (byte*)buffer.getPtr();
        }

        internal override void postRealloc()
        {
            if (buffer != null)
            {
                // The buffer is null if reallocating its heap has failed, in which case the image must
                // become null as well instead of pointing to a bogus address
                byte* bufferPtr = (byte*)buffer.getPtr();
                ptr = (bufferPtr != null) ? bufferPtr + byteOffset : null;
            }
        }

        public ImageDesc getDesc()
        {
            return desc;
        }

        public Format getFormat()
        {
            return desc.format;
        }

        public int getC()
        {
            return desc.getC();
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

        public DataType getDataType()
        {
            return desc.getDataType();
        }

        public void* getPtr()
        {
            return ptr;
        }

        // operator bool
        public bool isSet()
        {
            return ptr != null || buffer != null;
        }

        // Conversion to ispc::ImageAccessor
        public ImageAccessor toImageAccessor()
        {
            ImageAccessor acc;
            acc.ptr = ptr;
            acc.hByteStride = desc.hByteStride;
            acc.wByteStride = desc.wByteStride;

            switch (getDataType())
            {
            case DataType.Undefined:
                acc.dataType = DataType.Undefined;
                break;
            case DataType.Float16:
                acc.dataType = DataType.Float16;
                break;
            case DataType.Float32:
                acc.dataType = DataType.Float32;
                break;
            default:
                throw new InvalidOperationException("unsupported data type");
            }

            acc.C = getC();
            if (acc.C > 3)
            {
                throw new InvalidOperationException("unsupported number of channels for image accessor");
            }
            acc.H = getH();
            acc.W = getW();
            return acc;
        }

        // Determines whether two images overlap in memory
        public bool overlaps(Image other)
        {
            if (!isSet() || !other.isSet())
            {
                return false;
            }

            // If any of the images are not backed by non-shared buffers, we cannot determine whether they
            // overlap due to potential virtual address aliasing, so we conservatively assume they do
            if (buffer == null || buffer.isShared() || other.buffer == null || other.buffer.isShared())
            {
                return true;
            }

            // If the images are backed by different non-shared buffers, they cannot overlap
            if (buffer != other.buffer)
            {
                return false;
            }

            // Check whether the memory ranges inside the same buffer overlap
            byte* begin1 = ptr;
            byte* end1 = ptr + getByteSize();
            byte* begin2 = other.ptr;
            byte* end2 = other.ptr + other.getByteSize();

            return begin1 < end2 && begin2 < end1;
        }
    }
}
