// C# replacement of the weights blobs which the C++ library compiles into the binary
// (weights/rt_hdr.h etc.): the .tza files are loaded from a directory on demand instead.

using System;
using System.Collections.Generic;
using System.IO;

namespace Oidn
{
    public static unsafe class WeightsStore
    {
        // Directory containing the .tza weights files (default: "weights" next to the application)
        public static string directory = Path.Combine(AppContext.BaseDirectory, "weights");

        private static Dictionary<string, Data> cache = new Dictionary<string, Data>();
        private static object mutex = new object();

        // Returns the weights blob of the given name (e.g. "rt_hdr"), loading it on first use.
        // The memory is owned by the store and lives until the process exits.
        public static Data get(string name)
        {
            lock (mutex)
            {
                Data data;
                if (cache.TryGetValue(name, out data))
                {
                    return data;
                }

                string path = Path.Combine(directory, name + ".tza");
                if (!File.Exists(path))
                {
                    throw new OidnException(Error.InvalidOperation, "weights file not found: '" + path + "'");
                }

                byte[] bytes = File.ReadAllBytes(path);
                void* ptr = Platform.alignedMalloc((ulong)bytes.Length);
                fixed (byte* src = bytes)
                {
                    System.Buffer.MemoryCopy(src, ptr, bytes.Length, bytes.Length);
                }

                data = new Data(ptr, (ulong)bytes.Length);
                cache[name] = data;
                return data;
            }
        }
    }
}
