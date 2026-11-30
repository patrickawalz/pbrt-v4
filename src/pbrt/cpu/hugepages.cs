// (not in pbrt-v4) hugepages.cs
//
// Memory that a ray walks through at random (the nodes of a hierarchy, the packets of triangles) from pages of 2 MB, where the system allows
// it (Linux, with transparent huge pages enabled for madvise): the walk of one ray touches many places that are far from each other, and with
// pages of 4 KB most of the touches miss the table of the pages as well as the caches.

using System;
using System.Runtime.InteropServices;

namespace pbrt
{
    public static unsafe partial class HugePages
    {
        private const nuint HugePageBytes = 2 * 1024 * 1024;
        private const int AdviseHugePage = 14;
        private const nuint PoolLimitBytes = 1024 * 1024;
        private const nuint PoolBlockBytes = 32 * 1024 * 1024;
        private static readonly object poolLock = new object();
        private static byte* poolNext, poolEnd;

        [LibraryImport("libc", EntryPoint = "madvise")]
        private static partial int MemoryAdvise(void* address, nuint length, int advice);

        // The memory is freed with NativeMemory.AlignedFree, unless `pooled`: the small blocks (the hierarchies of the instances, a few of KB each)
        // are cut from big blocks of pages of 2 MB that are kept to the end of the process
        public static void* Allocate(nuint bytes, out bool pooled)
        {
            pooled = false;
            if (!OperatingSystem.IsLinux())
            {
                return NativeMemory.AlignedAlloc(bytes, 64);
            }
            if (bytes < PoolLimitBytes)
            {
                nuint size = (bytes + 63) / 64 * 64;
                lock (poolLock)
                {
                    if (poolNext == null || poolNext + size > poolEnd)
                    {
                        poolNext = (byte*)Allocate(PoolBlockBytes, out bool blockPooled);
                        poolEnd = poolNext + PoolBlockBytes;
                    }
                    byte* block = poolNext;
                    poolNext += size;
                    pooled = true;
                    return block;
                }
            }
            if (bytes < HugePageBytes)
            {
                return NativeMemory.AlignedAlloc(bytes, 64);
            }
            nuint rounded = (bytes + HugePageBytes - 1) / HugePageBytes * HugePageBytes;
            void* memory = NativeMemory.AlignedAlloc(rounded, HugePageBytes);
            try
            {
                MemoryAdvise(memory, rounded, AdviseHugePage);
            }
            catch (Exception)
            {
                // (no libc to ask: the pages stay as they are)
            }
            return memory;
        }
    }
}
