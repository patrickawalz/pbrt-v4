// Copyright 2018 Intel Corporation
// SPDX-License-Identifier: Apache-2.0
// C# port of Open Image Denoise (devices/cpu/cpu_device.h, cpu_device.cpp)
//
// Not ported: AMX-FP16 (CPUConvAMX), the BNNS engine, thread affinity (tbb pinning), and the
// physical device enumeration of the C API.

using System;
using System.Runtime.Intrinsics.X86;

namespace Oidn
{
    // CPU instruction set
    public enum CPUArch
    {
        Unknown,
        SSE2,
        SSE4,
        AVX2,
        AVX512,
        AVX512_AMXFP16,
        NEON
    }

    public unsafe class CPUDevice : Device, IDisposable
    {
        private CPUArch arch = CPUArch.Unknown;

        private int numThreads = 0; // autodetect by default
        private bool setAffinity = true;
        private bool disposed = false;

        public static string getName()
        {
            return "CPU"; // fallback
        }

        // Returns the native CPU architecture
        public static CPUArch getNativeArch()
        {
            if (Avx512F.IsSupported && Avx512BW.IsSupported && Avx512DQ.IsSupported &&
                Avx512CD.IsSupported && Avx512F.VL.IsSupported)
            {
                return CPUArch.AVX512;
            }
            else if (Avx2.IsSupported && Fma.IsSupported)
            {
                return CPUArch.AVX2;
            }
            else if (Sse41.IsSupported)
            {
                return CPUArch.SSE4;
            }
            else if (Sse2.IsSupported)
            {
                return CPUArch.SSE2;
            }
            else if (System.Runtime.Intrinsics.Arm.AdvSimd.IsSupported)
            {
                return CPUArch.NEON;
            }
            return CPUArch.Unknown;
        }

        public CPUDevice()
        {
            systemMemorySupported = true;
            managedMemorySupported = true;

            // Get default values from environment variables
            getEnvVar("OIDN_NUM_THREADS", ref numThreads);
            getEnvVar("OIDN_SET_AFFINITY", ref setAffinityInt);
            setAffinity = setAffinityInt != 0;
        }

        private int setAffinityInt = 1;

        public override DeviceType getType()
        {
            return DeviceType.CPU;
        }

        public override bool needWeightAndBiasOnDevice()
        {
            return false; // no need to copy
        }

        public override Storage getPtrStorage(void* ptr)
        {
            return Storage.Host;
        }

        public override int getInt(string name)
        {
            if (name == "numThreads")
            {
                return numThreads;
            }
            else if (name == "setAffinity")
            {
                return setAffinity ? 1 : 0;
            }
            else
            {
                return base.getInt(name);
            }
        }

        public override void setInt(string name, int value)
        {
            if (name == "numThreads")
            {
                if (!isEnvVar("OIDN_NUM_THREADS"))
                {
                    numThreads = value;
                }
                else if (numThreads != value)
                {
                    printWarning("OIDN_NUM_THREADS environment variable overrides device parameter");
                }
            }
            else if (name == "setAffinity")
            {
                if (!isEnvVar("OIDN_SET_AFFINITY"))
                {
                    setAffinity = value != 0;
                }
                else if (setAffinity != (value != 0))
                {
                    printWarning("OIDN_SET_AFFINITY environment variable overrides device parameter");
                }
            }
            else
            {
                base.setInt(name, value);
            }

            dirty = true;
        }

        public override void wait()
        {
            foreach (Subdevice subdevice in subdevices)
            {
                subdevice.getEngine().wait();
            }
        }

        public CPUArch getArch()
        {
            return arch;
        }

        protected override void init()
        {
            arch = getNativeArch();

            if (arch == CPUArch.Unknown)
            {
                throw new OidnException(Error.UnsupportedHardware, "unsupported CPU architecture");
            }

            // Set the tensor data types and layouts based on the architecture
            tensorDataType = DataType.Float32;
            weightDataType = DataType.Float32;

            if (arch == CPUArch.AVX512)
            {
                tensorLayout = TensorLayout.Chw16c;
                weightLayout = TensorLayout.IOhw16i16o;
                tensorBlockC = 16;
            }
            else
            {
                // (AVX2 and, in this port, the other instruction sets too: the 8-wide kernels run
                // on any hardware through the portable Vector256 type)
                tensorLayout = TensorLayout.Chw8c;
                weightLayout = TensorLayout.IOhw8i8o;
                tensorBlockC = 8;
            }

            CPUEngine engine = new CPUEngine(this, numThreads);

            numThreads = engine.getNumThreads();
            setAffinity = false;

            subdevices.Add(new Subdevice(engine));

            if (isVerbose())
            {
                Console.WriteLine("  Device    : " + getName());
                Console.WriteLine("    Type    : CPU");
                Console.Write("    ISA     : ");
                switch (arch)
                {
                case CPUArch.SSE2:
                    Console.WriteLine("SSE2");
                    break;
                case CPUArch.SSE4:
                    Console.WriteLine("SSE4.1");
                    break;
                case CPUArch.AVX2:
                    Console.WriteLine("AVX2");
                    break;
                case CPUArch.AVX512:
                    Console.WriteLine("AVX-512");
                    break;
                case CPUArch.AVX512_AMXFP16:
                    Console.WriteLine("AVX-512 AMX-FP16");
                    break;
                case CPUArch.NEON:
                    Console.WriteLine("NEON");
                    break;
                default:
                    Console.WriteLine("Unknown");
                    break;
                }

                Console.WriteLine("  Tasking   : .NET Parallel.For");
                Console.WriteLine("    Threads : " + numThreads + " (" + (setAffinity ? "affinitized" : "non-affinitized") + ")");
            }
        }

        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        protected virtual void Dispose(bool disposing)
        {
            if (!disposed)
            {
                if (disposing)
                {
                    foreach (Subdevice subdevice in subdevices)
                    {
                        CPUEngine engine = subdevice.getEngine() as CPUEngine;
                        if (engine != null)
                        {
                            engine.Dispose();
                        }
                    }
                }
                disposed = true;
            }
        }

        ~CPUDevice()
        {
            Dispose(false);
        }
    }
}
