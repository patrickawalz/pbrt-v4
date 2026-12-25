// Copyright 2018 Intel Corporation
// SPDX-License-Identifier: Apache-2.0
// C# port of Open Image Denoise (core/arena_planner.h, arena_planner.cpp)

using System;
using System.Collections.Generic;

namespace Oidn
{
    // Plans allocations in an arena for a sequence of operations, determining the offsets of the
    // allocations and the total required amount of memory
    public sealed class ArenaPlanner
    {
        // Allocation record
        private sealed class Alloc
        {
            public ulong byteSize;      // size of the allocation in bytes
            public ulong byteAlignment; // required alignment of the allocation in bytes
            public ulong byteOffset;    // offset of the allocation in bytes (set later when committing)
            public int firstOpID;       // index of the first operation that uses this allocation
            public int lastOpID;        // index of the last operation that uses this allocation
            public Alloc next;          // allocation stored consecutively after this one
            public Alloc prev;          // allocation stored consecutively before this one

            public Alloc(int opID, ulong byteSize, ulong byteAlignment)
            {
                this.byteSize = byteSize;
                this.byteAlignment = byteAlignment;
                this.byteOffset = 0;
                this.firstOpID = opID;
                this.lastOpID = opID;
                this.next = null;
                this.prev = null;
            }
        }

        private List<Alloc> allocs = new List<Alloc>();
        private ulong totalByteSize = 0;
        private ulong totalByteAlignment = 1;
        private bool dirty = false;

        // Adds an allocation as part of the specified operation, and returns the allocation ID
        public int newAlloc(int opID, ulong byteSize, ulong byteAlignment = Platform.memoryAlignment)
        {
            checkOpID(opID);

            int allocID = allocs.Count;
            allocs.Add(new Alloc(opID, byteSize, byteAlignment));
            dirty = true;
            return allocID;
        }

        public int newAlloc(int opID, SizeAndAlignment byteSizeAndAlignment)
        {
            return newAlloc(opID, byteSizeAndAlignment.Size, byteSizeAndAlignment.Alignment);
        }

        // Adds allocation dependencies for the specified operation, optionally requiring these
        // allocations to be stored consecutively in memory
        public void addDepAllocs(int opID, List<int> allocIDs, bool concatAllocs = false)
        {
            checkOpID(opID);
            foreach (int allocID in allocIDs)
            {
                checkAllocID(allocID);
            }

            Alloc prev = null;
            foreach (int allocID in allocIDs)
            {
                Alloc cur = allocs[allocID];

                if (opID < cur.firstOpID)
                {
                    throw new InvalidOperationException("arena allocation cannot be used before it is created");
                }

                cur.lastOpID = Math.Max(cur.lastOpID, opID);

                if (concatAllocs && prev != null)
                {
                    if (cur.prev != null || prev.next != null)
                    {
                        throw new InvalidOperationException("invalid arena allocation planning constraints");
                    }

                    cur.prev = prev;
                    prev.next = cur;
                }

                prev = cur;
            }

            dirty = true;
        }

        private struct Chunk
        {
            public Alloc firstAlloc;
            public int firstOpID;
            public int lastOpID;
            public ulong byteSize;
            public ulong byteAlignment;
        }

        // Commits changes to the plan, after which it's possible to query the offsets of the allocations
        public void commit()
        {
            if (!dirty)
            {
                return;
            }

            // Determine the chunks to allocate. Each chunk contains one or more allocations consecutively
            List<Chunk> chunks = new List<Chunk>();

            // Iterate over all allocations and find the first allocation in each chunk
            foreach (Alloc alloc in allocs)
            {
                // If the allocation is not the first in a chunk, skip it
                if (alloc.prev != null)
                {
                    continue;
                }

                // Initialize the chunk
                Chunk chunk = new Chunk();
                chunk.firstAlloc = alloc;
                chunk.byteSize = 0;
                chunk.byteAlignment = alloc.byteAlignment;
                chunk.firstOpID = alloc.firstOpID;
                chunk.lastOpID = alloc.lastOpID;

                // Iterate over all allocations in the chunk
                for (Alloc curAlloc = chunk.firstAlloc; curAlloc != null; curAlloc = curAlloc.next)
                {
                    chunk.byteSize += curAlloc.byteSize;
                    chunk.firstOpID = Math.Min(chunk.firstOpID, curAlloc.firstOpID);
                    chunk.lastOpID = Math.Max(chunk.lastOpID, curAlloc.lastOpID);
                }

                chunks.Add(chunk);
            }

            // Sort the chunks by size in descending order (std::sort is not stable, so ties are
            // broken by the original order here to keep the plan deterministic)
            List<KeyValuePair<int, Chunk>> indexedChunks = new List<KeyValuePair<int, Chunk>>();
            for (int i = 0; i < chunks.Count; ++i)
            {
                indexedChunks.Add(new KeyValuePair<int, Chunk>(i, chunks[i]));
            }
            indexedChunks.Sort(delegate (KeyValuePair<int, Chunk> a, KeyValuePair<int, Chunk> b)
            {
                int c = b.Value.byteSize.CompareTo(a.Value.byteSize);
                return (c != 0) ? c : a.Key.CompareTo(b.Key);
            });

            // Track the active allocations sorted by offset in ascending order
            List<Alloc> activeAllocs = new List<Alloc>();

            totalByteSize = 0;

            // Iterate over the sorted chunks to allocate
            foreach (KeyValuePair<int, Chunk> indexedChunk in indexedChunks)
            {
                Chunk chunk = indexedChunk.Value;

                ulong curByteOffset = 0;
                ulong bestByteOffset = ulong.MaxValue;
                ulong bestGapByteSize = ulong.MaxValue;

                // Iterate over the active allocations sorted by offset in ascending order
                // Find the smallest gap between them that is large enough to fit the chunk
                foreach (Alloc alloc in activeAllocs)
                {
                    // If the allocation does not overlap with the chunk in time, skip it
                    if (alloc.lastOpID < chunk.firstOpID || alloc.firstOpID > chunk.lastOpID)
                    {
                        continue;
                    }

                    ulong curAlignedByteOffset = Platform.round_up(curByteOffset, chunk.byteAlignment);

                    // Check whether the current gap is large enough to fit the chunk and
                    // is smaller than the previous best fit
                    if (curAlignedByteOffset + chunk.byteSize <= alloc.byteOffset &&
                        alloc.byteOffset - curByteOffset < bestGapByteSize)
                    {
                        bestByteOffset = curAlignedByteOffset;
                        bestGapByteSize = alloc.byteOffset - curByteOffset;
                    }

                    curByteOffset = Math.Max(curByteOffset, alloc.byteOffset + alloc.byteSize);
                }

                if (bestByteOffset == ulong.MaxValue)
                {
                    bestByteOffset = Platform.round_up(curByteOffset, chunk.byteAlignment);
                }

                // Assign offsets to the allocations in the chunk, and add them to the sorted active allocations
                for (Alloc alloc = chunk.firstAlloc; alloc != null; alloc = alloc.next)
                {
                    alloc.byteOffset = bestByteOffset;

                    // std::upper_bound: first position whose offset is greater than the new one
                    int pos = 0;
                    while (pos < activeAllocs.Count && !(alloc.byteOffset < activeAllocs[pos].byteOffset))
                    {
                        ++pos;
                    }
                    activeAllocs.Insert(pos, alloc);

                    bestByteOffset += alloc.byteSize;
                }

                totalByteSize = Math.Max(totalByteSize, bestByteOffset);
                totalByteAlignment = Platform.lcm(totalByteAlignment, chunk.byteAlignment);
            }

            dirty = false;
        }

        // Clears the plan
        public void clear()
        {
            allocs.Clear();
            totalByteSize = 0;
            totalByteAlignment = 1;
            dirty = false;
        }

        // Returns the total required memory size (must be called after committing)
        public ulong getByteSize()
        {
            checkCommitted();
            return totalByteSize;
        }

        // Returns the total required memory alignment (must be called after committing)
        public ulong getByteAlignment()
        {
            checkCommitted();
            return totalByteAlignment;
        }

        // Returns the offset of the specified allocation (must be called after committing)
        public ulong getAllocByteOffset(int allocID)
        {
            checkCommitted();
            checkAllocID(allocID);
            return allocs[allocID].byteOffset;
        }

        private void checkCommitted()
        {
            if (dirty)
            {
                throw new InvalidOperationException("arena allocation plan is not committed");
            }
        }

        private void checkOpID(int opID)
        {
            if (opID < 0)
            {
                throw new ArgumentOutOfRangeException("invalid operation ID");
            }
        }

        private void checkAllocID(int allocID)
        {
            if (allocID < 0 || allocID >= allocs.Count)
            {
                throw new ArgumentOutOfRangeException("invalid arena allocation ID");
            }
        }
    }
}
