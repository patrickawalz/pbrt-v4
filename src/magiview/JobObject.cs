// (not in pbrt-v4) magiview/JobObject.cs
//
// A job object of the system that the render processes are put in: they end when the viewer does, whatever way it ends (the
// processes also look for the viewer themselves, but a viewer that is killed cannot wait for them).

using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace magiview
{
    // JobObject Definition
    internal static class JobObject
    {
        // JobObject Public Methods
        public static void Add(Process process)
        {
            try
            {
                Make();
                if (job != IntPtr.Zero)
                {
                    AssignProcessToJobObject(job, process.Handle);
                }
            }
            catch (Exception)
            {
                // (the render still stops when the viewer is gone: its own look for the viewer does that)
            }
        }

        // JobObject Private Methods
        private static void Make()
        {
            if (made)
            {
                return;
            }
            made = true;
            job = CreateJobObject(IntPtr.Zero, null);
            if (job == IntPtr.Zero)
            {
                return;
            }
            ExtendedLimitInformation information = new ExtendedLimitInformation();
            information.BasicLimitInformation.LimitFlags = KillOnJobClose;
            int length = Marshal.SizeOf(typeof(ExtendedLimitInformation));
            IntPtr pointer = Marshal.AllocHGlobal(length);
            try
            {
                Marshal.StructureToPtr(information, pointer, false);
                SetInformationJobObject(job, ExtendedLimitInformationClass, pointer, (uint)length);
            }
            finally
            {
                Marshal.FreeHGlobal(pointer);
            }
        }

        // JobObject Private Types
        [StructLayout(LayoutKind.Sequential)]
        private struct BasicLimitInformationStruct
        {
            public long PerProcessUserTimeLimit;
            public long PerJobUserTimeLimit;
            public uint LimitFlags;
            public UIntPtr MinimumWorkingSetSize;
            public UIntPtr MaximumWorkingSetSize;
            public uint ActiveProcessLimit;
            public UIntPtr Affinity;
            public uint PriorityClass;
            public uint SchedulingClass;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct IoCounters
        {
            public ulong ReadOperationCount;
            public ulong WriteOperationCount;
            public ulong OtherOperationCount;
            public ulong ReadTransferCount;
            public ulong WriteTransferCount;
            public ulong OtherTransferCount;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct ExtendedLimitInformation
        {
            public BasicLimitInformationStruct BasicLimitInformation;
            public IoCounters IoInfo;
            public UIntPtr ProcessMemoryLimit;
            public UIntPtr JobMemoryLimit;
            public UIntPtr PeakProcessMemoryUsed;
            public UIntPtr PeakJobMemoryUsed;
        }

        // JobObject Private Members
        private const uint KillOnJobClose = 0x2000;
        private const int ExtendedLimitInformationClass = 9;
        private static IntPtr job;
        private static bool made;

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr CreateJobObject(IntPtr attributes, string name);

        [DllImport("kernel32.dll")]
        private static extern bool SetInformationJobObject(IntPtr job, int informationClass, IntPtr information, uint length);

        [DllImport("kernel32.dll")]
        private static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
    }
}
