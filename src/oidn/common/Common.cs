// Copyright 2018 Intel Corporation
// SPDX-License-Identifier: Apache-2.0
// C# port of Open Image Denoise (common/common.h, platform.h, oidn_utils.h)

using System;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Oidn
{
    // Device types
    public enum DeviceType
    {
        Default = 0,
        CPU = 1,
        SYCL = 2,
        CUDA = 3,
        HIP = 4,
        Metal = 5
    }

    // Error codes
    public enum Error
    {
        None = 0,
        Unknown = 1,
        InvalidArgument = 2,
        InvalidOperation = 3,
        OutOfMemory = 4,
        UnsupportedHardware = 5,
        Cancelled = 6
    }

    // Image and buffer formats
    public enum Format
    {
        Undefined = 0,
        Float = 1,
        Float2 = 2,
        Float3 = 3,
        Float4 = 4,
        Half = 257,
        Half2 = 258,
        Half3 = 259,
        Half4 = 260
    }

    // Memory storage modes
    public enum Storage
    {
        Undefined = 0,
        Host = 1,
        Device = 2,
        Managed = 3
    }

    // Filter quality modes
    public enum Quality
    {
        Default = 0,
        Fast = 4,
        Balanced = 5,
        High = 6
    }

    // Data type
    public enum DataType
    {
        Undefined,
        UInt8,
        Float16,
        Float32
    }

    // Synchronization mode for operations
    public enum SyncMode
    {
        Blocking,
        Async
    }

    public struct SizeAndAlignment
    {
        public ulong Size;
        public ulong Alignment;

        public SizeAndAlignment(ulong size, ulong alignment)
        {
            Size = size;
            Alignment = alignment;
        }
    }

    public class OidnException : Exception
    {
        private readonly Error error;

        public OidnException(Error error, string message)
            : base(message)
        {
            this.error = error;
        }

        public Error Code
        {
            get { return error; }
        }
    }

    public static unsafe class Platform
    {
        public const ulong memoryAlignment = 256;

        public static void* alignedMalloc(ulong size, ulong alignment = memoryAlignment)
        {
            if (size == 0)
            {
                return null;
            }
            void* ptr = NativeMemory.AlignedAlloc((nuint)size, (nuint)alignment);
            if (ptr == null)
            {
                throw new OidnException(Error.OutOfMemory, "could not allocate memory");
            }
            return ptr;
        }

        public static void alignedFree(void* ptr)
        {
            if (ptr != null)
            {
                NativeMemory.AlignedFree(ptr);
            }
        }

        // Returns whether a + b can be represented as size_t
        public static bool isAddSafe(ulong a, ulong b)
        {
            return b <= ulong.MaxValue - a;
        }

        // Returns whether a * b can be represented as size_t
        public static bool isMulSafe(ulong a, ulong b)
        {
            return a == 0 || b <= ulong.MaxValue / a;
        }

        // Returns whether the range [offset, offset + size) is within [0, totalSize)
        public static bool isRangeValid(ulong offset, ulong size, ulong totalSize)
        {
            return offset <= totalSize && size <= totalSize - offset;
        }

        public static int ceil_div(int a, int b)
        {
            return (a + b - 1) / b;
        }

        public static ulong ceil_div(ulong a, ulong b)
        {
            return (a + b - 1) / b;
        }

        public static int round_up(int a, int b)
        {
            return ceil_div(a, b) * b;
        }

        public static uint round_up(uint a, uint b)
        {
            return (a + b - 1) / b * b;
        }

        public static ulong round_up(ulong a, ulong b)
        {
            return ceil_div(a, b) * b;
        }

        // Returns the smallest integer larger than or equal to a which has remainder c when divided by b
        public static int round_up(int a, int b, int c)
        {
            return (a + b - c - 1) / b * b + c;
        }

        public static bool sequenceEqual(int[] a, int[] b)
        {
            if (a.Length != b.Length)
            {
                return false;
            }
            for (int i = 0; i < a.Length; ++i)
            {
                if (a[i] != b[i])
                {
                    return false;
                }
            }
            return true;
        }

        public static int gcd(int a, int b)
        {
            while (b != 0)
            {
                int t = b;
                b = a % b;
                a = t;
            }
            return a;
        }

        public static int lcm(int a, int b)
        {
            return (a * b) / gcd(a, b);
        }

        public static ulong gcd(ulong a, ulong b)
        {
            while (b != 0)
            {
                ulong t = b;
                b = a % b;
                a = t;
            }
            return a;
        }

        public static ulong lcm(ulong a, ulong b)
        {
            return (a * b) / gcd(a, b);
        }

        public static int clamp(int x, int minVal, int maxVal)
        {
            return Math.Min(Math.Max(x, minVal), maxVal);
        }
    }

    public static class Common
    {
        // Returns the size of a data type in bytes
        public static ulong getDataTypeSize(DataType dataType)
        {
            switch (dataType)
            {
            case DataType.UInt8:
                return 1;
            case DataType.Float16:
                return sizeof(short);
            case DataType.Float32:
                return sizeof(float);
            default:
                throw new ArgumentException("invalid data type");
            }
        }

        // Returns the data type of a format
        public static DataType getFormatDataType(Format format)
        {
            switch (format)
            {
            case Format.Undefined:
                return DataType.Undefined;
            case Format.Float:
            case Format.Float2:
            case Format.Float3:
            case Format.Float4:
                return DataType.Float32;
            case Format.Half:
            case Format.Half2:
            case Format.Half3:
            case Format.Half4:
                return DataType.Float16;
            default:
                throw new ArgumentException("invalid format");
            }
        }

        // Makes a format from a data type and number of channels
        public static Format makeFormat(DataType dataType, int numChannels)
        {
            if (dataType == DataType.Undefined)
            {
                return Format.Undefined;
            }
            Format baseFormat;
            switch (dataType)
            {
            case DataType.Float16:
                baseFormat = Format.Half;
                break;
            case DataType.Float32:
                baseFormat = Format.Float;
                break;
            default:
                throw new ArgumentException("unsupported format data type");
            }
            if (numChannels < 1 || numChannels > 4)
            {
                throw new ArgumentException("invalid number of channels");
            }
            return (Format)((int)baseFormat + numChannels - 1);
        }

        public static ulong getFormatSize(Format format)
        {
            switch (format)
            {
            case Format.Undefined:
                return 0;
            case Format.Float:
                return sizeof(float);
            case Format.Float2:
                return sizeof(float) * 2;
            case Format.Float3:
                return sizeof(float) * 3;
            case Format.Float4:
                return sizeof(float) * 4;
            case Format.Half:
                return sizeof(short);
            case Format.Half2:
                return sizeof(short) * 2;
            case Format.Half3:
                return sizeof(short) * 3;
            case Format.Half4:
                return sizeof(short) * 4;
            default:
                throw new ArgumentException("invalid format");
            }
        }

        public static string formatToString(Format format)
        {
            switch (format)
            {
            case Format.Float:
                return "f";
            case Format.Float2:
                return "f2";
            case Format.Float3:
                return "f3";
            case Format.Float4:
                return "f4";
            case Format.Half:
                return "h";
            case Format.Half2:
                return "h2";
            case Format.Half3:
                return "h3";
            case Format.Half4:
                return "h4";
            default:
                return "?";
            }
        }

        public static string qualityToString(Quality quality)
        {
            switch (quality)
            {
            case Quality.Default:
                return "default";
            case Quality.High:
                return "high";
            case Quality.Balanced:
                return "balanced";
            case Quality.Fast:
                return "fast";
            default:
                throw new ArgumentException("invalid quality mode");
            }
        }
    }
}
