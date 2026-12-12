// (not in pbrt-v4) cpu/manifoldseedcache.cs
//
// The seed cache of the manifold next event estimation (manifoldnee.cs): ported from the C++ header include/slg/engines/mneeseedcache.h of
// SuperLuxCore (LuxCoreRender, Copyright 1998-2026 by the authors of LuxCoreRender; Apache License, Version 2.0, http://www.apache.org/licenses/LICENSE-2.0).
//
// Every solve that converged stores its vertex in a hash grid of the world, keyed by the endpoint, the occluder and the cell of the point where
// the connection was blocked. A later connection that is blocked by the same part of the occluder starts the Newton iteration from the vertex
// that was stored, instead of the straight line. The seed selects the basin of the iteration only: the solver still checks the constraint on
// vertices that it projects on the surface, so a stale entry costs iterations and never bias.
//
// The entries carry the failures of their cell, too (failCount): the outcome of a solve is nearly the same for the same (cell, endpoint,
// occluder), so a cell that failed twice gets a probe with a small budget of iterations instead of the whole budget.
//
// (Not ported: the records that the photon tracer of LuxCore deposits in the table, MneeSeedRecord: this renderer has no photon GI.)

using System;
using System.Threading;

namespace pbrt
{
    using static pbrt;

    public sealed class ManifoldSeedCache
    {
        public const int CacheSize = 1 << 14;
        public const Float CellFraction = 64f;

        // The table is shared by all the threads that render. The seeds are hints of which the last writer wins: a stale or torn entry costs iterations
        // only, so every field is read and written on its own (as the relaxed atomics of the original)
        sealed class Entry
        {
            public int vx, vy, vz, nx, ny, nz;
            public uint lightIndex, meshIndex, mirrorMode, valid;
            public int fluxWeight;
            public uint failCount;
        }

        readonly Entry[] entries = new Entry[CacheSize];

        public ManifoldSeedCache()
        {
            for (int i = 0; i < entries.Length; ++i)
            {
                entries[i] = new Entry();
            }
        }

        static int FloatToBits(float value)
        {
            return BitConverter.SingleToInt32Bits(value);
        }

        static float BitsToFloat(int bits)
        {
            return BitConverter.Int32BitsToSingle(bits);
        }

        static uint ReadUint(ref uint field)
        {
            return Volatile.Read(ref field);
        }

        static float ReadFloat(ref int field)
        {
            return BitsToFloat(Volatile.Read(ref field));
        }

        // The cell of a point of the world with the endpoint (an identifier) and the occluder (a mesh and the side of it that the connection
        // arrived at)
        public static uint Key(uint lightIndex, uint meshIndex, Point3f p, Float cellSize)
        {
            int cx = (int)Math.Floor(p.x / cellSize);
            int cy = (int)Math.Floor(p.y / cellSize);
            int cz = (int)Math.Floor(p.z / cellSize);
            uint h = (uint)cx * 73856093u ^ (uint)cy * 19349663u ^ (uint)cz * 83492791u;
            h ^= lightIndex * 2654435761u;
            h ^= meshIndex * 40503u;
            h ^= h >> 16;
            h *= 2246822519u;
            h ^= h >> 13;
            return h & (uint)(CacheSize - 1);
        }

        // Two-way linear probing: the slots of a key are {key, key + 1}
        static uint SecondSlot(uint key)
        {
            return (key + 1u) & (uint)(CacheSize - 1);
        }

        static bool Matches(Entry e, uint lightIndex, uint meshIndex, bool mirrorMode)
        {
            return ReadUint(ref e.lightIndex) == lightIndex && ReadUint(ref e.meshIndex) == meshIndex &&
                   ReadUint(ref e.mirrorMode) == (mirrorMode ? 1u : 0u);
        }

        static void StoreEntry(Entry e, Point3f p, Normal3f n, uint lightIndex, uint meshIndex, bool mirrorMode, Float fluxWeight)
        {
            Volatile.Write(ref e.vx, FloatToBits((float)p.x));
            Volatile.Write(ref e.vy, FloatToBits((float)p.y));
            Volatile.Write(ref e.vz, FloatToBits((float)p.z));
            Volatile.Write(ref e.nx, FloatToBits((float)n.x));
            Volatile.Write(ref e.ny, FloatToBits((float)n.y));
            Volatile.Write(ref e.nz, FloatToBits((float)n.z));
            Volatile.Write(ref e.lightIndex, lightIndex);
            Volatile.Write(ref e.meshIndex, meshIndex);
            Volatile.Write(ref e.mirrorMode, mirrorMode ? 1u : 0u);
            Volatile.Write(ref e.fluxWeight, FloatToBits((float)fluxWeight));
            Volatile.Write(ref e.failCount, 0u);
            Volatile.Write(ref e.valid, 1u);
        }

        // The entry of the context: false without a usable seed. `failEvidence` is the count of failures of the cell, a seed or not (an entry that
        // failed has no vertex: it only marks the cell)
        public bool Lookup(uint key, uint lightIndex, uint meshIndex, bool mirrorMode, out Point3f p, out Normal3f n, out uint failEvidence)
        {
            p = default;
            n = default;
            failEvidence = 0u;
            uint slot = key;
            for (int i = 0; i < 2; ++i, slot = SecondSlot(slot))
            {
                Entry e = entries[slot];
                if (!Matches(e, lightIndex, meshIndex, mirrorMode))
                {
                    continue;
                }
                failEvidence = ReadUint(ref e.failCount);
                if (ReadUint(ref e.valid) == 0u)
                {
                    return false;
                }
                float px = ReadFloat(ref e.vx), py = ReadFloat(ref e.vy), pz = ReadFloat(ref e.vz);
                float nx = ReadFloat(ref e.nx), ny = ReadFloat(ref e.ny), nz = ReadFloat(ref e.nz);
                if (!float.IsFinite(px) || !float.IsFinite(py) || !float.IsFinite(pz) || !float.IsFinite(nx) || !float.IsFinite(ny) ||
                    !float.IsFinite(nz) || nx * nx + ny * ny + nz * nz < 1e-12f)
                {
                    return false;
                }
                p = new Point3f(px, py, pz);
                n = new Normal3f(nx, ny, nz);
                return true;
            }
            return false;
        }

        // A solve that converged: the brighter basin of a context keeps its slot (the manifold path guiding of Fan et al. 2023; the seeds select a basin
        // of the iteration only, so the retention cannot bias the estimate)
        public void Store(uint key, Point3f p, Normal3f n, uint lightIndex, uint meshIndex, bool mirrorMode, Float fluxWeight)
        {
            uint slot = key;
            for (int i = 0; i < 2; ++i, slot = SecondSlot(slot))
            {
                Entry e = entries[slot];
                bool match = Matches(e, lightIndex, meshIndex, mirrorMode);
                bool valid = ReadUint(ref e.valid) != 0u;
                if (valid && ReadFloat(ref e.fluxWeight) > (float)fluxWeight)
                {
                    if (match)
                    {
                        return;
                    }
                    continue;
                }
                StoreEntry(e, p, n, lightIndex, meshIndex, mirrorMode, fluxWeight);
                return;
            }
        }

        // A solve that failed, against the cell: a free slot is claimed as evidence (valid stays 0), a slot with a seed of another context stays,
        // a seed of the same context counts the failures of its basin
        public void RecordFail(uint key, uint lightIndex, uint meshIndex, bool mirrorMode)
        {
            uint slot = key;
            for (int i = 0; i < 2; ++i, slot = SecondSlot(slot))
            {
                Entry e = entries[slot];
                bool match = Matches(e, lightIndex, meshIndex, mirrorMode);
                if (ReadUint(ref e.valid) != 0u)
                {
                    if (match && ReadUint(ref e.failCount) < 255u)
                    {
                        Interlocked.Increment(ref e.failCount);
                    }
                    if (match)
                    {
                        return;
                    }
                    continue;
                }
                if (match)
                {
                    if (ReadUint(ref e.failCount) < 255u)
                    {
                        Interlocked.Increment(ref e.failCount);
                    }
                }
                else
                {
                    Volatile.Write(ref e.lightIndex, lightIndex);
                    Volatile.Write(ref e.meshIndex, meshIndex);
                    Volatile.Write(ref e.mirrorMode, mirrorMode ? 1u : 0u);
                    Volatile.Write(ref e.failCount, 1u);
                }
                return;
            }
        }
    }
}
