// pbrt is Copyright(c) 1998-2020 Matt Pharr, Wenzel Jakob, and Greg Humphreys.
// The pbrt source code is licensed under the Apache License, Version 2.0.
// SPDX: Apache-2.0
// cpu/aggregates.h / cpu/aggregates.cpp

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using System.Threading;

namespace pbrt
{
    public static unsafe partial class pbrt
    {
        public static Primitive CreateAccelerator(string name, List<Primitive> prims,
                                                  ParameterDictionary parameters)
        {
            Primitive accel = null;
            if (name == "bvh")
                accel = BVHAggregate.Create(prims, parameters);
            else if (name == "kdtree")
                accel = KdTreeAggregate.Create(prims, parameters);
            else if (name == "ubvh")
                accel = UnifiedBVHAggregate.Create(prims, parameters);
            else if (name == "ubvhmesh")
                accel = UnifiedBVHAggregate.CreatePerMesh(prims, parameters);
            else
                ErrorExit(StringPrintf("%s: accelerator type unknown.", name));

            if (accel == null)
                ErrorExit(StringPrintf("%s: unable to create accelerator.", name));

            parameters.ReportUnused();
            return accel;
        }
    }


    // BVHAggregate Definition
    public sealed unsafe class BVHAggregate : Primitive, IDisposable
    {
        // STAT_MEMORY_COUNTER("Memory/BVH", treeBytes);
        // STAT_RATIO("BVH/Primitives per leaf node", totalPrimitives, totalLeafNodes);
        // STAT_COUNTER("BVH/Interior nodes", interiorNodes);
        // STAT_COUNTER("BVH/Leaf nodes", leafNodes);
        // STAT_PIXEL_COUNTER("BVH/Nodes visited", bvhNodesVisited);
        [ThreadStatic] static long treeBytes, totalPrimitives, totalLeafNodes, interiorNodes, leafNodes;
        [ThreadStatic] static long bvhNodesVisited, bvhNodesVisitedSum;
        static StatRegisterer BVH_PIXEL_REG = new StatRegisterer(
            (StatsAccumulator accum) =>
            {
                // report sum, since if disabled, it all just goes into var...
                accum.ReportCounter("BVH/Nodes visited", bvhNodesVisited + bvhNodesVisitedSum);
                bvhNodesVisitedSum = 0;
                bvhNodesVisited = 0;
            },
            (Point2i p, int counterIndex, PixelStatsAccumulator accum) =>
            {
                accum.ReportCounter(p, counterIndex, "BVH/Nodes visited", bvhNodesVisited);
                bvhNodesVisitedSum += bvhNodesVisited;
                bvhNodesVisited = 0;
            });
        static StatRegisterer STATS_REG = new StatRegisterer((StatsAccumulator accum) =>
        {
            accum.ReportMemoryCounter("Memory/BVH", treeBytes);
            treeBytes = 0;
            accum.ReportRatio("BVH/Primitives per leaf node", totalPrimitives, totalLeafNodes);
            totalPrimitives = totalLeafNodes = 0;
            accum.ReportCounter("BVH/Interior nodes", interiorNodes);
            interiorNodes = 0;
            accum.ReportCounter("BVH/Leaf nodes", leafNodes);
            leafNodes = 0;
        });

        // MortonPrimitive Definition
        struct MortonPrimitive
        {
            public int primitiveIndex;
            public uint32_t mortonCode;
        }

        // LBVHTreelet Definition
        sealed class LBVHTreelet
        {
            public size_t startIndex, nPrimitives;
            public BVHBuildNode[] buildNodesArray;  // storage for the treelet's nodes
            public BVHBuildNode buildNodes;         // root of the emitted treelet
        }

        // BVHSplitBucket Definition
        struct BVHSplitBucket
        {
            public int count;
            public Bounds3f bounds;
        }

        // BVHPrimitive Definition
        struct BVHPrimitive
        {
            public BVHPrimitive(size_t primitiveIndex, Bounds3f bounds)
            {
                this.primitiveIndex = primitiveIndex;
                this.bounds = bounds;
            }
            public size_t primitiveIndex;
            public Bounds3f bounds;
            // BVHPrimitive Public Methods
            public Point3f Centroid() { return .5f * bounds.pMin + .5f * bounds.pMax; }
        }

        // BVHBuildNode Definition
        sealed class BVHBuildNode
        {
            // BVHBuildNode Public Methods
            public void InitLeaf(int first, int n, Bounds3f b)
            {
                firstPrimOffset = first;
                nPrimitives = n;
                bounds = b;
                children[0] = children[1] = null;
                ++leafNodes;
                ++totalLeafNodes;
                totalPrimitives += n;
            }

            public void InitInterior(int axis, BVHBuildNode c0, BVHBuildNode c1)
            {
                children[0] = c0;
                children[1] = c1;
                bounds = Union(c0.bounds, c1.bounds);
                splitAxis = axis;
                nPrimitives = 0;
                ++interiorNodes;
            }

            public Bounds3f bounds = new Bounds3f();
            public BVHBuildNode[] children = new BVHBuildNode[2];
            public int splitAxis, firstPrimOffset, nPrimitives;
        }

        // LinearBVHNode Definition (alignas(32) in C++)
        // (not in pbrt-v4 as written here) The union of pbrt is one: the two offsets share their four bytes, so that a node is the 32 bytes of the alignas(32)
        // of pbrt (it was 36 bytes with two fields, and a node of 36 bytes crosses the line of the cache more often)
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Explicit, Size = 32)]
        struct LinearBVHNode
        {
            [System.Runtime.InteropServices.FieldOffset(0)] public Bounds3f bounds;
            // union { int primitivesOffset; int secondChildOffset; }
            [System.Runtime.InteropServices.FieldOffset(24)] public int primitivesOffset;   // leaf
            [System.Runtime.InteropServices.FieldOffset(24)] public int secondChildOffset;  // interior
            [System.Runtime.InteropServices.FieldOffset(28)] public uint16_t nPrimitives;  // 0 -> interior node
            [System.Runtime.InteropServices.FieldOffset(30)] public uint8_t axis;          // interior node: xyz
        }

        // std::atomic<int> replacement
        sealed class AtomicInt
        {
            public int v;
            public int fetch_add(int n) { return Interlocked.Add(ref v, n) - n; }
            public int load() { return Volatile.Read(ref v); }
        }

        // BVHAggregate Public Types
        public enum SplitMethod { SAH, HLBVH, Middle, EqualCounts }

        // BVHAggregate Utility Functions
        static void RadixSort(ref MortonPrimitive[] v)
        {
            MortonPrimitive[] tempVector = new MortonPrimitive[v.Length];
            const int bitsPerPass = 6;
            const int nBits = 30;
            // static_assert((nBits % bitsPerPass) == 0, "Radix sort bitsPerPass must evenly divide nBits");
            const int nPasses = nBits / bitsPerPass;
            for (int pass = 0; pass < nPasses; ++pass)
            {
                // Perform one pass of radix sort, sorting _bitsPerPass_ bits
                int lowBit = pass * bitsPerPass;
                // Set in and out vector references for radix sort pass
                MortonPrimitive[] @in = ((pass & 1) != 0) ? tempVector : v;
                MortonPrimitive[] @out = ((pass & 1) != 0) ? v : tempVector;

                // Count number of zero bits in array for current radix sort bit
                const int nBuckets = 1 << bitsPerPass;
                int* bucketCount = stackalloc int[nBuckets];
                for (int i = 0; i < nBuckets; ++i)
                    bucketCount[i] = 0;
                const int bitMask = (1 << bitsPerPass) - 1;
                foreach (MortonPrimitive mp in @in)
                {
                    int bucket = (int)((mp.mortonCode >> lowBit) & bitMask);
                    CHECK_GE(bucket, 0);
                    CHECK_LT(bucket, nBuckets);
                    ++bucketCount[bucket];
                }

                // Compute starting index in output array for each bucket
                int* outIndex = stackalloc int[nBuckets];
                outIndex[0] = 0;
                for (int i = 1; i < nBuckets; ++i)
                    outIndex[i] = outIndex[i - 1] + bucketCount[i - 1];

                // Store sorted values in output array
                foreach (MortonPrimitive mp in @in)
                {
                    int bucket = (int)((mp.mortonCode >> lowBit) & bitMask);
                    @out[outIndex[bucket]++] = mp;
                }
            }
            // Copy final result from _tempVector_, if needed
            if ((nPasses & 1) != 0)
            {
                MortonPrimitive[] t = v;
                v = tempVector;
                tempVector = t;
            }
        }

        // BVHAggregate Method Definitions
        public BVHAggregate(List<Primitive> prims, int maxPrimsInNode = 1,
                            SplitMethod splitMethod = SplitMethod.SAH, int sahBuckets = 12, bool sahAllAxes = false, float sahTraversalCost = 0.5f)
        {
            this.maxPrimsInNode = std.min(255, maxPrimsInNode);
            this.sahBuckets = std.max(2, std.min(256, sahBuckets));
            this.sahAllAxes = sahAllAxes;
            this.sahTraversalCost = sahTraversalCost;
            this.primitives = prims.ToArray();
            this.splitMethod = splitMethod;
            CHECK(primitives.Length != 0);
            // Build BVH from _primitives_
            // Initialize _bvhPrimitives_ array for primitives
            // Pinned so that the (ref struct) spans used by buildRecursive can be re-created on worker threads.
            BVHPrimitive[] bvhPrimitives = GC.AllocateArray<BVHPrimitive>(primitives.Length, pinned: true);
            for (int i = 0; i < primitives.Length; ++i)
                bvhPrimitives[i] = new BVHPrimitive((size_t)i, primitives[i].Bounds());

            // Build BVH for primitives using _bvhPrimitives_
            // (Allocators are GC placeholders.)
            Allocator alloc = null;

            Primitive[] orderedPrims = new Primitive[primitives.Length];
            BVHBuildNode root;
            // Build BVH according to selected _splitMethod_
            AtomicInt totalNodes = new AtomicInt();
            if (splitMethod == SplitMethod.HLBVH)
            {
                root = buildHLBVH(alloc, bvhPrimitives, totalNodes, orderedPrims);
            }
            else
            {
                AtomicInt orderedPrimsOffset = new AtomicInt();
                root = buildRecursive(new pstd.span<BVHPrimitive>(bvhPrimitives),
                                      totalNodes, orderedPrimsOffset, orderedPrims);
                CHECK_EQ(orderedPrimsOffset.load(), orderedPrims.Length);
            }
            primitives = orderedPrims;

            // Convert BVH into compact representation in _nodes_ array
            bvhPrimitives = null;
            LOG_VERBOSE("BVH created with %d nodes for %d primitives (%.2f MB)",
                        totalNodes.load(), (int)primitives.Length,
                        (float)(totalNodes.load() * LinearBVHNodeBytes) / (1024.0f * 1024.0f));
            treeBytes += totalNodes.load() * LinearBVHNodeBytes + primitives.Length * 8;
            nodes = new LinearBVHNode[totalNodes.load()];
            int offset = 0;
            flattenBVH(root, ref offset);
            CHECK_EQ(totalNodes.load(), offset);
            rootBounds = nodes[0].bounds;
#if !PBRT_FLOAT_AS_DOUBLE
            BuildWideNodes();
#endif
        }

        const int LinearBVHNodeBytes = 32;

        BVHBuildNode buildRecursive(pstd.span<BVHPrimitive> bvhPrimitives,
                                    AtomicInt totalNodes, AtomicInt orderedPrimsOffset,
                                    Primitive[] orderedPrims)
        {
            DCHECK_NE((int)bvhPrimitives.size(), 0);
            BVHBuildNode node = new BVHBuildNode();
            // Initialize _BVHBuildNode_ for primitive range
            Interlocked.Increment(ref totalNodes.v);
            // Compute bounds of all primitives in BVH node
            Bounds3f bounds = new Bounds3f();
            for (int i = 0; i < (int)bvhPrimitives.size(); ++i)
                bounds = Union(bounds, bvhPrimitives[i].bounds);

            if (bounds.SurfaceArea() == 0 || bvhPrimitives.size() == 1)
            {
                // Create leaf _BVHBuildNode_
                int firstPrimOffset = orderedPrimsOffset.fetch_add((int)bvhPrimitives.size());
                for (int i = 0; i < (int)bvhPrimitives.size(); ++i)
                {
                    int index = (int)bvhPrimitives[i].primitiveIndex;
                    orderedPrims[firstPrimOffset + i] = primitives[index];
                }
                node.InitLeaf(firstPrimOffset, (int)bvhPrimitives.size(), bounds);
                return node;
            }
            else
            {
                // Compute bound of primitive centroids and choose split dimension _dim_
                Bounds3f centroidBounds = new Bounds3f();
                for (int i = 0; i < (int)bvhPrimitives.size(); ++i)
                    centroidBounds = Union(centroidBounds, bvhPrimitives[i].Centroid());
                int dim = centroidBounds.MaxDimension();

                // Partition primitives into two sets and build children
                if (centroidBounds.pMax[dim] == centroidBounds.pMin[dim])
                {
                    // Create leaf _BVHBuildNode_
                    int firstPrimOffset = orderedPrimsOffset.fetch_add((int)bvhPrimitives.size());
                    for (int i = 0; i < (int)bvhPrimitives.size(); ++i)
                    {
                        int index = (int)bvhPrimitives[i].primitiveIndex;
                        orderedPrims[firstPrimOffset + i] = primitives[index];
                    }
                    node.InitLeaf(firstPrimOffset, (int)bvhPrimitives.size(), bounds);
                    return node;
                }
                else
                {
                    int mid = (int)bvhPrimitives.size() / 2;
                    // Partition primitives based on _splitMethod_
                    switch (splitMethod)
                    {
                        case SplitMethod.Middle:
                            {
                                // Partition primitives through node's midpoint
                                Float pmid = (centroidBounds.pMin[dim] + centroidBounds.pMax[dim]) / 2;
                                int midIter = std.partition(bvhPrimitives, (BVHPrimitive pi) => pi.Centroid()[dim] < pmid);
                                mid = midIter;
                                // For lots of prims with large overlapping bounding boxes, this
                                // may fail to partition; in that case do not break and fall through
                                // to EqualCounts.
                                if (midIter != 0 && midIter != (int)bvhPrimitives.size())
                                    break;
                                goto case SplitMethod.EqualCounts;
                            }
                        case SplitMethod.EqualCounts:
                            {
                                // Partition primitives into equally sized subsets
                                mid = (int)bvhPrimitives.size() / 2;
                                std.nth_element(bvhPrimitives, mid,
                                            (BVHPrimitive a, BVHPrimitive b) => a.Centroid()[dim] < b.Centroid()[dim]);

                                break;
                            }
                        case SplitMethod.SAH:
                        default:
                            {
                                // Partition primitives using approximate SAH
                                if (bvhPrimitives.size() <= 2)
                                {
                                    // Partition primitives into equally sized subsets
                                    mid = (int)bvhPrimitives.size() / 2;
                                    std.nth_element(bvhPrimitives, mid,
                                                (BVHPrimitive a, BVHPrimitive b) => a.Centroid()[dim] < b.Centroid()[dim]);
                                }
                                else
                                {
                                    // (not in pbrt-v4) With "sahallaxes" the buckets of every axis whose centroids have an extent are costed, and the split
                                    // of the least cost is taken, in place of the axis with the largest extent alone; the number of buckets is "sahbuckets"
                                    int nBuckets = sahBuckets;
                                    int firstAxis = sahAllAxes ? 0 : dim, lastAxis = sahAllAxes ? 2 : dim;
                                    int minCostSplitBucket = -1;
                                    Float minCost = Infinity;
                                    int bestDim = dim;
                                    BVHSplitBucket[] buckets = new BVHSplitBucket[nBuckets];
                                    Float[] costs = new Float[nBuckets - 1];
                                    for (int axis = firstAxis; axis <= lastAxis; ++axis)
                                    {
                                        if (!(centroidBounds.pMax[axis] > centroidBounds.pMin[axis]))
                                        {
                                            continue;
                                        }
                                        for (int i = 0; i < nBuckets; ++i)
                                        {
                                            buckets[i].count = 0;
                                            buckets[i].bounds = new Bounds3f();
                                        }

                                        // Initialize _BVHSplitBucket_ for SAH partition buckets
                                        for (int pi = 0; pi < (int)bvhPrimitives.size(); ++pi)
                                        {
                                            BVHPrimitive prim = bvhPrimitives[pi];
                                            int b = (int)(nBuckets * centroidBounds.Offset(prim.Centroid())[axis]);
                                            if (b == nBuckets)
                                                b = nBuckets - 1;
                                            DCHECK_GE(b, 0);
                                            DCHECK_LT(b, nBuckets);
                                            buckets[b].count++;
                                            buckets[b].bounds = Union(buckets[b].bounds, prim.bounds);
                                        }

                                        // Compute costs for splitting after each bucket
                                        int nSplits = nBuckets - 1;
                                        for (int i = 0; i < nSplits; ++i)
                                        {
                                            costs[i] = 0;
                                        }
                                        // Partially initialize _costs_ using a forward scan over splits
                                        int countBelow = 0;
                                        Bounds3f boundBelow = new Bounds3f();
                                        for (int i = 0; i < nSplits; ++i)
                                        {
                                            boundBelow = Union(boundBelow, buckets[i].bounds);
                                            countBelow += buckets[i].count;
                                            costs[i] += countBelow * boundBelow.SurfaceArea();
                                        }

                                        // Finish initializing _costs_ using a backward scan over splits
                                        int countAbove = 0;
                                        Bounds3f boundAbove = new Bounds3f();
                                        for (int i = nSplits; i >= 1; --i)
                                        {
                                            boundAbove = Union(boundAbove, buckets[i].bounds);
                                            countAbove += buckets[i].count;
                                            costs[i - 1] += countAbove * boundAbove.SurfaceArea();
                                        }

                                        // Find bucket to split at that minimizes SAH metric
                                        for (int i = 0; i < nSplits; ++i)
                                        {
                                            // Compute cost for candidate split and update minimum if
                                            // necessary
                                            if (costs[i] < minCost)
                                            {
                                                minCost = costs[i];
                                                minCostSplitBucket = i;
                                                bestDim = axis;
                                            }
                                        }
                                    }
                                    dim = bestDim;
                                    // Compute leaf cost and SAH split cost for chosen split
                                    Float leafCost = bvhPrimitives.size();
                                    minCost = sahTraversalCost + minCost / bounds.SurfaceArea();

                                    // Either create leaf or split primitives at selected SAH bucket
                                    if (bvhPrimitives.size() > (ulong)maxPrimsInNode || minCost < leafCost)
                                    {
                                        int splitBucket = minCostSplitBucket;
                                        Bounds3f cb = centroidBounds;
                                        int midIter = std.partition(bvhPrimitives, (BVHPrimitive bp) =>
                                        {
                                            int b = (int)(nBuckets * cb.Offset(bp.Centroid())[dim]);
                                            if (b == nBuckets)
                                                b = nBuckets - 1;
                                            return b <= splitBucket;
                                        });
                                        mid = midIter;
                                    }
                                    else
                                    {
                                        // Create leaf _BVHBuildNode_
                                        int firstPrimOffset =
                                            orderedPrimsOffset.fetch_add((int)bvhPrimitives.size());
                                        for (int i = 0; i < (int)bvhPrimitives.size(); ++i)
                                        {
                                            int index = (int)bvhPrimitives[i].primitiveIndex;
                                            orderedPrims[firstPrimOffset + i] = primitives[index];
                                        }
                                        node.InitLeaf(firstPrimOffset, (int)bvhPrimitives.size(), bounds);
                                        return node;
                                    }
                                }

                                break;
                            }
                    }

                    BVHBuildNode[] children = new BVHBuildNode[2];
                    // Recursively build BVHs for _children_
                    if (bvhPrimitives.size() > 128 * 1024)
                    {
                        // Recursively build child BVHs in parallel
                        int midCopy = mid;
                        IntPtr bvhPtr = (IntPtr)Unsafe.AsPointer(ref bvhPrimitives.front());
                        int bvhCount = (int)bvhPrimitives.size();
                        ParallelFor(0, 2, (int i) =>
                        {
                            pstd.span<BVHPrimitive> bvhCopy = new pstd.span<BVHPrimitive>((void*)bvhPtr, bvhCount);
                            if (i == 0)
                                children[0] = buildRecursive(
                                    bvhCopy.subspan(0, (ulong)midCopy), totalNodes,
                                    orderedPrimsOffset, orderedPrims);
                            else
                                children[1] =
                                    buildRecursive(bvhCopy.subspan((ulong)midCopy),
                                                   totalNodes, orderedPrimsOffset, orderedPrims);
                        });
                    }
                    else
                    {
                        // Recursively build child BVHs sequentially
                        children[0] =
                            buildRecursive(bvhPrimitives.subspan(0, (ulong)mid),
                                           totalNodes, orderedPrimsOffset, orderedPrims);
                        children[1] =
                            buildRecursive(bvhPrimitives.subspan((ulong)mid),
                                           totalNodes, orderedPrimsOffset, orderedPrims);
                    }

                    node.InitInterior(dim, children[0], children[1]);
                }
            }

            return node;
        }

        BVHBuildNode buildHLBVH(Allocator alloc, BVHPrimitive[] bvhPrimitives,
                                AtomicInt totalNodes, Primitive[] orderedPrims)
        {
            // Compute bounding box of all primitive centroids
            Bounds3f bounds = new Bounds3f();
            foreach (BVHPrimitive prim in bvhPrimitives)
                bounds = Union(bounds, prim.Centroid());

            // Compute Morton indices of primitives
            MortonPrimitive[] mortonPrims = new MortonPrimitive[bvhPrimitives.Length];
            Bounds3f centroidBoundsAll = bounds;
            ParallelFor(0, bvhPrimitives.Length, (long i) =>
            {
                // Initialize _mortonPrims[i]_ for _i_th primitive
                const int mortonBits = 10;
                const int mortonScale = 1 << mortonBits;
                mortonPrims[i].primitiveIndex = (int)bvhPrimitives[i].primitiveIndex;
                Vector3f centroidOffset = centroidBoundsAll.Offset(bvhPrimitives[i].Centroid());
                Vector3f offset = centroidOffset * mortonScale;
                mortonPrims[i].mortonCode = EncodeMorton3(offset.x, offset.y, offset.z);
            });

            // Radix sort primitive Morton indices
            RadixSort(ref mortonPrims);

            // Create LBVH treelets at bottom of BVH
            // Find intervals of primitives for each treelet
            List<LBVHTreelet> treeletsToBuild = new List<LBVHTreelet>();
            for (size_t start = 0, end = 1; end <= (size_t)mortonPrims.Length; ++end)
            {
                uint32_t mask = 0b00111111111111000000000000000000;
                if (end == (size_t)mortonPrims.Length || ((mortonPrims[start].mortonCode & mask) !=
                                                          (mortonPrims[end].mortonCode & mask)))
                {
                    // Add entry to _treeletsToBuild_ for this treelet
                    size_t nPrimitives = end - start;
                    int maxBVHNodes = (int)(2 * nPrimitives - 1);
                    BVHBuildNode[] nodesArr = new BVHBuildNode[maxBVHNodes];
                    for (int k = 0; k < maxBVHNodes; ++k)
                        nodesArr[k] = new BVHBuildNode();
                    treeletsToBuild.Add(new LBVHTreelet { startIndex = start, nPrimitives = nPrimitives, buildNodesArray = nodesArr });

                    start = end;
                }
            }

            // Create LBVHs for treelets in parallel
            AtomicInt orderedPrimsOffset = new AtomicInt();
            ParallelFor(0, treeletsToBuild.Count, (int i) =>
            {
                // Generate _i_th LBVH treelet
                int nodesCreated = 0;
                const int firstBitIndex = 29 - 12;
                LBVHTreelet tr = treeletsToBuild[i];
                int nextNode = 0;
                tr.buildNodes = emitLBVH(tr.buildNodesArray, ref nextNode, bvhPrimitives, mortonPrims,
                                         (int)tr.startIndex, (int)tr.nPrimitives,
                                         ref nodesCreated, orderedPrims, orderedPrimsOffset, firstBitIndex);
                Interlocked.Add(ref totalNodes.v, nodesCreated);
            });

            // Create and return SAH BVH from LBVH treelets
            List<BVHBuildNode> finishedTreelets = new List<BVHBuildNode>(treeletsToBuild.Count);
            foreach (LBVHTreelet treelet in treeletsToBuild)
                finishedTreelets.Add(treelet.buildNodes);
            return buildUpperSAH(alloc, finishedTreelets.ToArray(), 0, finishedTreelets.Count, totalNodes);
        }

        BVHBuildNode emitLBVH(BVHBuildNode[] buildNodes, ref int nextNode,
                              BVHPrimitive[] bvhPrimitives,
                              MortonPrimitive[] mortonPrims, int mpOffset, int nPrimitives,
                              ref int totalNodes,
                              Primitive[] orderedPrims,
                              AtomicInt orderedPrimsOffset, int bitIndex)
        {
            CHECK_GT(nPrimitives, 0);
            if (bitIndex == -1 || nPrimitives < maxPrimsInNode)
            {
                // Create and return leaf node of LBVH treelet
                ++totalNodes;
                BVHBuildNode node = buildNodes[nextNode++];
                Bounds3f bounds = new Bounds3f();
                int firstPrimOffset = orderedPrimsOffset.fetch_add(nPrimitives);
                for (int i = 0; i < nPrimitives; ++i)
                {
                    int primitiveIndex = mortonPrims[mpOffset + i].primitiveIndex;
                    orderedPrims[firstPrimOffset + i] = primitives[primitiveIndex];
                    bounds = Union(bounds, bvhPrimitives[primitiveIndex].bounds);
                }
                node.InitLeaf(firstPrimOffset, nPrimitives, bounds);
                return node;
            }
            else
            {
                int mask = 1 << bitIndex;
                // Advance to next subtree level if there is no LBVH split for this bit
                if ((mortonPrims[mpOffset + 0].mortonCode & mask) ==
                    (mortonPrims[mpOffset + nPrimitives - 1].mortonCode & mask))
                    return emitLBVH(buildNodes, ref nextNode, bvhPrimitives, mortonPrims, mpOffset, nPrimitives,
                                    ref totalNodes, orderedPrims, orderedPrimsOffset, bitIndex - 1);

                // Find LBVH split point for this dimension
                uint32_t first0 = mortonPrims[mpOffset].mortonCode;
                int splitOffset = (int)FindInterval((size_t)nPrimitives, (int index) =>
                {
                    return ((first0 & mask) ==
                            (mortonPrims[mpOffset + index].mortonCode & mask));
                });
                ++splitOffset;
                CHECK_LE(splitOffset, nPrimitives - 1);
                CHECK_NE(mortonPrims[mpOffset + splitOffset - 1].mortonCode & mask,
                         mortonPrims[mpOffset + splitOffset].mortonCode & mask);

                // Create and return interior LBVH node
                totalNodes++;
                BVHBuildNode node = buildNodes[nextNode++];
                BVHBuildNode lbvh0 =
                    emitLBVH(buildNodes, ref nextNode, bvhPrimitives, mortonPrims, mpOffset, splitOffset, ref totalNodes,
                             orderedPrims, orderedPrimsOffset, bitIndex - 1);
                BVHBuildNode lbvh1 =
                    emitLBVH(buildNodes, ref nextNode, bvhPrimitives, mortonPrims, mpOffset + splitOffset,
                             nPrimitives - splitOffset, ref totalNodes, orderedPrims,
                             orderedPrimsOffset, bitIndex - 1);
                int axis = bitIndex % 3;
                node.InitInterior(axis, lbvh0, lbvh1);
                return node;
            }
        }

        int flattenBVH(BVHBuildNode node, ref int offset)
        {
            int nodeOffset = offset++;
            nodes[nodeOffset].bounds = node.bounds;
            if (node.nPrimitives > 0)
            {
                CHECK(node.children[0] == null && node.children[1] == null);
                CHECK_LT(node.nPrimitives, 65536);
                nodes[nodeOffset].primitivesOffset = node.firstPrimOffset;
                nodes[nodeOffset].nPrimitives = (uint16_t)node.nPrimitives;
            }
            else
            {
                // Create interior flattened BVH node
                nodes[nodeOffset].axis = (uint8_t)node.splitAxis;
                nodes[nodeOffset].nPrimitives = 0;
                flattenBVH(node.children[0], ref offset);
                nodes[nodeOffset].secondChildOffset = flattenBVH(node.children[1], ref offset);
            }
            return nodeOffset;
        }

#if !PBRT_FLOAT_AS_DOUBLE
        // (not in pbrt-v4) The 4-wide BVH, in the manner of Embree: the binary tree is collapsed so that a node holds the bounds of up to four children (the
        // two children of a binary node, and, as long as there are fewer than four, the two children of the child with the largest surface), in the structure of
        // arrays that one SIMD test of the ray against four boxes reads. A node is 128 bytes (two lines of the cache), in floats:
        //   0..3 minimum x, 4..7 minimum y, 8..11 minimum z, 12..15 maximum x, 16..19 maximum y, 20..23 maximum z,
        //   24..27 the child as an int (an interior child: the index of its node; a leaf: the offset of its first primitive; an empty lane: -1),
        //   28..31 the number of primitives of a leaf child as an int (0 for an interior child or an empty lane)
        // The box test is the one of the binary tree (the same arithmetic, in the same order, for each of the four lanes), so a ray hits the same boxes. The
        // order of the visit is by the distance at which the ray enters the boxes, and the hit that the traversal returns is the nearest one either way.
        private const int WideNodeFloats = 32;
        private const int WideNodeBytes = 128;

        private int GatherWideChildren(int binaryIndex, int* children)
        {
            int count = 0;
            children[count++] = binaryIndex + 1;
            children[count++] = nodes[binaryIndex].secondChildOffset;
            while (count < 4)
            {
                int best = -1;
                Float bestArea = -1;
                for (int i = 0; i < count; ++i)
                {
                    if (nodes[children[i]].nPrimitives == 0)
                    {
                        Float area = nodes[children[i]].bounds.SurfaceArea();
                        if (area > bestArea)
                        {
                            bestArea = area;
                            best = i;
                        }
                    }
                }
                if (best < 0)
                {
                    break;
                }
                int expanded = children[best];
                children[best] = expanded + 1;
                children[count++] = nodes[expanded].secondChildOffset;
            }
            return count;
        }

        private int CountWideNodes(int binaryIndex)
        {
            int* children = stackalloc int[4];
            int count = GatherWideChildren(binaryIndex, children);
            int total = 1;
            for (int i = 0; i < count; ++i)
            {
                if (nodes[children[i]].nPrimitives == 0)
                {
                    total += CountWideNodes(children[i]);
                }
            }
            return total;
        }

        private static void SetWideBounds(float* node, int lane, Bounds3f bounds)
        {
            node[lane] = bounds.pMin.x;
            node[4 + lane] = bounds.pMin.y;
            node[8 + lane] = bounds.pMin.z;
            node[12 + lane] = bounds.pMax.x;
            node[16 + lane] = bounds.pMax.y;
            node[20 + lane] = bounds.pMax.z;
        }

        private static void SetEmptyWideLane(float* node, int lane)
        {
            node[lane] = float.PositiveInfinity;
            node[4 + lane] = float.PositiveInfinity;
            node[8 + lane] = float.PositiveInfinity;
            node[12 + lane] = float.NegativeInfinity;
            node[16 + lane] = float.NegativeInfinity;
            node[20 + lane] = float.NegativeInfinity;
            ((int*)node)[24 + lane] = -1;
            ((int*)node)[28 + lane] = 0;
        }

        private int FillWideNode(int binaryIndex, ref int next)
        {
            int index = next++;
            int* children = stackalloc int[4];
            int count = GatherWideChildren(binaryIndex, children);
            float* node = wideNodes + (long)index * WideNodeFloats;
            for (int lane = 0; lane < 4; ++lane)
            {
                if (lane >= count)
                {
                    SetEmptyWideLane(node, lane);
                    continue;
                }
                SetWideBounds(node, lane, nodes[children[lane]].bounds);
                if (nodes[children[lane]].nPrimitives == 0)
                {
                    ((int*)node)[28 + lane] = 0;
                    ((int*)node)[24 + lane] = FillWideNode(children[lane], ref next);
                }
                else
                {
                    ((int*)node)[24 + lane] = nodes[children[lane]].primitivesOffset;
                    ((int*)node)[28 + lane] = nodes[children[lane]].nPrimitives;
                }
            }
            return index;
        }

        private void BuildWideNodes()
        {
            int wideCount = nodes[0].nPrimitives == 0 ? CountWideNodes(0) : 1;
            wideNodes = (float*)System.Runtime.InteropServices.NativeMemory.AlignedAlloc((nuint)((long)wideCount * WideNodeBytes), NativeAlignment);
            if (nodes[0].nPrimitives == 0)
            {
                int next = 0;
                FillWideNode(0, ref next);
                CHECK_EQ(next, wideCount);
            }
            else
            {
                // A tree that is one leaf
                SetWideBounds(wideNodes, 0, nodes[0].bounds);
                ((int*)wideNodes)[24] = nodes[0].primitivesOffset;
                ((int*)wideNodes)[28] = nodes[0].nPrimitives;
                for (int lane = 1; lane < 4; ++lane)
                {
                    SetEmptyWideLane(wideNodes, lane);
                }
            }
            if (!verifyWide)
            {
                nodes = null;
            }
            BuildLeafTriangles();
        }

        // (not in pbrt-v4) The vertices of the triangles of the leaves, in the order of the array of primitives (a leaf holds the primitives from
        // primitivesOffset on): nine floats for each primitive, so that a ray tests a leaf by reading one run of memory, without the primitive, the shape,
        // the mesh and its index array. A primitive that is not a triangle that stays where it is (an alpha texture, a mesh that deforms or moves, a shape that
        // the camera does not see, any other shape, an instance) has NaN in the first float, and the ray asks the primitive.
        private const int LeafTriangleFloats = 9;

        private void BuildLeafTriangles()
        {
            long count = primitives.Length;
            leafTriangles = (float*)System.Runtime.InteropServices.NativeMemory.AlignedAlloc((nuint)(count * LeafTriangleFloats * sizeof(float)), NativeAlignment);
            for (long i = 0; i < count; ++i)
            {
                float* record = leafTriangles + i * LeafTriangleFloats;
                Primitive primitive = primitives[i];
                bool inlined = primitive.TryGetUnifiedTriangle(out TriangleMesh mesh, out int triangleIndex);
                if (inlined && primitive is GeometricPrimitive geometric && geometric.cameraInvisible)
                {
                    inlined = false;
                }
                if (!inlined)
                {
                    for (int k = 0; k < LeafTriangleFloats; ++k)
                    {
                        record[k] = float.NaN;
                    }
                    continue;
                }
                mesh.Points(mesh.vertexIndices[3 * triangleIndex], mesh.vertexIndices[3 * triangleIndex + 1], mesh.vertexIndices[3 * triangleIndex + 2], 0,
                            out Point3f p0, out Point3f p1, out Point3f p2);
                record[0] = p0.x;
                record[1] = p0.y;
                record[2] = p0.z;
                record[3] = p1.x;
                record[4] = p1.y;
                record[5] = p1.z;
                record[6] = p2.x;
                record[7] = p2.y;
                record[8] = p2.z;
            }
        }

        // The native memory of the wide nodes and of the triangles of the leaves
        private const nuint NativeAlignment = 64;
        private bool disposed;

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
            System.Runtime.InteropServices.NativeMemory.AlignedFree(wideNodes);
            System.Runtime.InteropServices.NativeMemory.AlignedFree(leafTriangles);
            wideNodes = null;
            leafTriangles = null;
        }

        ~BVHAggregate()
        {
            Dispose(false);
        }

        // MAGI_BVHCHECK=1 keeps the binary tree and compares, for every ray, the distance of the hit (and whether there is one) of the wide traversal with
        // the one of the binary traversal; the first mismatches are written to the error output. Only exact ties between two triangles may give another
        // triangle, never another distance.
        private static readonly bool verifyWide = Environment.GetEnvironmentVariable("MAGI_BVHCHECK") == "1";
        private static long verifyRays, verifyMismatches, verifyTies;

        private static void VerifyWide(Ray ray, Float tMax, pstd.optional<ShapeIntersection> wideHit, pstd.optional<ShapeIntersection> binaryHit,
                                       bool wideAny, bool binaryAny)
        {
            long rays = Interlocked.Increment(ref verifyRays);
            if (rays == 1)
            {
                AppDomain.CurrentDomain.ProcessExit += (object sender, EventArgs arguments) =>
                {
                    Console.Error.WriteLine("BVHCHECK rays={0} mismatches={1} ties={2}", Interlocked.Read(ref verifyRays), Interlocked.Read(ref verifyMismatches),
                                            Interlocked.Read(ref verifyTies));
                };
            }
            bool wrong;
            if (wideHit || binaryHit)
            {
                wrong = (bool)wideHit != (bool)binaryHit;
                if (!wrong && wideHit.value().tHit != binaryHit.value().tHit)
                {
                    // Two triangles that share an edge, at distances that differ by rounding (the test of a triangle against tMax depends on what was found first)
                    Float difference = Math.Abs(wideHit.value().tHit - binaryHit.value().tHit);
                    if (difference <= 1e-5f * Math.Max(wideHit.value().tHit, binaryHit.value().tHit))
                    {
                        Interlocked.Increment(ref verifyTies);
                    }
                    else
                    {
                        wrong = true;
                    }
                }
            }
            else
            {
                wrong = wideAny != binaryAny;
            }
            if (wrong && Interlocked.Increment(ref verifyMismatches) <= 5)
            {
                Console.Error.WriteLine("BVHCHECK mismatch tMax={0} wide={1} binary={2} wideAny={3} binaryAny={4}", tMax,
                                        wideHit ? wideHit.value().tHit.ToString("R") : "none", binaryHit ? binaryHit.value().tHit.ToString("R") : "none",
                                        wideAny, binaryAny);
            }
        }

        // The test of the four boxes of a node: the mask of the lanes that the ray hits, and the distance at which it enters each one
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static uint WideBoxTest(float* node, int nearX, int farX, int nearY, int farY, int nearZ, int farZ,
                                        Vector128<float> originX, Vector128<float> originY, Vector128<float> originZ,
                                        Vector128<float> inverseX, Vector128<float> inverseY, Vector128<float> inverseZ,
                                        Vector128<float> rayTMax, out Vector128<float> entry)
        {
            Vector128<float> factor = Vector128.Create(robustBoundsFactor);
            Vector128<float> tMin = (Vector128.LoadAligned(node + nearX) - originX) * inverseX;
            Vector128<float> tMax = (Vector128.LoadAligned(node + farX) - originX) * inverseX;
            Vector128<float> tyMin = (Vector128.LoadAligned(node + nearY) - originY) * inverseY;
            Vector128<float> tyMax = (Vector128.LoadAligned(node + farY) - originY) * inverseY;
            tMax *= factor;
            tyMax *= factor;
            Vector128<float> reject = Vector128.GreaterThan(tMin, tyMax) | Vector128.GreaterThan(tyMin, tMax);
            tMin = Vector128.ConditionalSelect(Vector128.GreaterThan(tyMin, tMin), tyMin, tMin);
            tMax = Vector128.ConditionalSelect(Vector128.LessThan(tyMax, tMax), tyMax, tMax);
            Vector128<float> tzMin = (Vector128.LoadAligned(node + nearZ) - originZ) * inverseZ;
            Vector128<float> tzMax = (Vector128.LoadAligned(node + farZ) - originZ) * inverseZ;
            tzMax *= factor;
            reject |= Vector128.GreaterThan(tMin, tzMax) | Vector128.GreaterThan(tzMin, tMax);
            tMin = Vector128.ConditionalSelect(Vector128.GreaterThan(tzMin, tMin), tzMin, tMin);
            tMax = Vector128.ConditionalSelect(Vector128.LessThan(tzMax, tMax), tzMax, tMax);
            Vector128<float> hit = Vector128.AndNot(Vector128.LessThan(tMin, rayTMax) & Vector128.GreaterThan(tMax, Vector128<float>.Zero), reject);
            entry = tMin;
            return Vector128.ExtractMostSignificantBits(hit);
        }

        private pstd.optional<ShapeIntersection> IntersectWide(Ray ray, Float tMax)
        {
            float invX = 1 / ray.d.x, invY = 1 / ray.d.y, invZ = 1 / ray.d.z;
            int nearX = invX < 0 ? 12 : 0, farX = invX < 0 ? 0 : 12;
            int nearY = invY < 0 ? 16 : 4, farY = invY < 0 ? 4 : 16;
            int nearZ = invZ < 0 ? 20 : 8, farZ = invZ < 0 ? 8 : 20;
            Vector128<float> originX = Vector128.Create(ray.o.x), originY = Vector128.Create(ray.o.y), originZ = Vector128.Create(ray.o.z);
            Vector128<float> inverseX = Vector128.Create(invX), inverseY = Vector128.Create(invY), inverseZ = Vector128.Create(invZ);
            Vector128<float> rayTMax = Vector128.Create(tMax);

            int* stackItem = stackalloc int[256];
            float* stackEntry = stackalloc float[256];
            float* laneEntry = stackalloc float[4];
            int* order = stackalloc int[4];
            int top = 0;
            int current = 0;
            bool haveNode = true;
            DeferredHit nearestHit = default;
            TriangleIntersection leafHit = default;
            long leafHitPrimitive = -1;
            bool found = false;
            int nodesVisited = 0;
            while (true)
            {
                if (haveNode)
                {
                    haveNode = false;
                    ++nodesVisited;
                    float* node = wideNodes + (long)current * WideNodeFloats;
                    uint mask = WideBoxTest(node, nearX, farX, nearY, farY, nearZ, farZ, originX, originY, originZ, inverseX, inverseY, inverseZ,
                                            rayTMax, out Vector128<float> entry);
                    if (mask != 0)
                    {
                        entry.Store(laneEntry);
                        // The hit lanes by increasing distance of entry, pushed from the farthest, so that the nearest is popped first
                        int hits = 0;
                        for (int lane = 0; lane < 4; ++lane)
                        {
                            if ((mask & (1u << lane)) != 0)
                            {
                                int position = hits++;
                                while (position > 0 && laneEntry[order[position - 1]] > laneEntry[lane])
                                {
                                    order[position] = order[position - 1];
                                    --position;
                                }
                                order[position] = lane;
                            }
                        }
                        for (int k = hits - 1; k >= 0; --k)
                        {
                            int lane = order[k];
                            int child = ((int*)node)[24 + lane];
                            bool leaf = ((int*)node)[28 + lane] != 0;
                            stackItem[top] = leaf ? ~((current << 2) | lane) : child;
                            stackEntry[top] = laneEntry[lane];
                            ++top;
                        }
                    }
                }
                if (top == 0)
                {
                    break;
                }
                --top;
                int item = stackItem[top];
                if (!(stackEntry[top] < tMax))
                {
                    continue;
                }
                if (item >= 0)
                {
                    current = item;
                    haveNode = true;
                    continue;
                }
                item = ~item;
                float* leafNode = wideNodes + (long)(item >> 2) * WideNodeFloats;
                int offset = ((int*)leafNode)[24 + (item & 3)];
                int count = ((int*)leafNode)[28 + (item & 3)];
                bool tMaxChanged = false;
                for (int i = 0; i < count; ++i)
                {
                    long primitiveIndex = offset + i;
                    float* record = leafTriangles + primitiveIndex * LeafTriangleFloats;
                    if (!float.IsNaN(record[0]))
                    {
                        pstd.optional<TriangleIntersection> triangleHit = pbrt.IntersectTriangle(ray, tMax, new Point3f(record[0], record[1], record[2]),
                                                                                                 new Point3f(record[3], record[4], record[5]),
                                                                                                 new Point3f(record[6], record[7], record[8]));
                        if (triangleHit)
                        {
                            leafHit = triangleHit.value();
                            leafHitPrimitive = primitiveIndex;
                            tMax = leafHit.t;
                            found = true;
                            tMaxChanged = true;
                        }
                    }
                    else if (primitives[primitiveIndex].IntersectDeferred(ray, ref tMax, ref nearestHit))
                    {
                        leafHitPrimitive = -1;
                        found = true;
                        tMaxChanged = true;
                    }
                }
                if (tMaxChanged)
                {
                    rayTMax = Vector128.Create(tMax);
                }
            }

            bvhNodesVisited += nodesVisited;
            if (!found)
            {
                return default;
            }
            if (leafHitPrimitive >= 0)
            {
                return primitives[leafHitPrimitive].IntersectionFromTriangle(ray, leafHit);
            }
            return nearestHit.primitive != null ? nearestHit.primitive.ResolveDeferred(ray, nearestHit) : nearestHit.full;
        }

        private bool IntersectPWide(Ray ray, Float tMax)
        {
            float invX = 1 / ray.d.x, invY = 1 / ray.d.y, invZ = 1 / ray.d.z;
            int nearX = invX < 0 ? 12 : 0, farX = invX < 0 ? 0 : 12;
            int nearY = invY < 0 ? 16 : 4, farY = invY < 0 ? 4 : 16;
            int nearZ = invZ < 0 ? 20 : 8, farZ = invZ < 0 ? 8 : 20;
            Vector128<float> originX = Vector128.Create(ray.o.x), originY = Vector128.Create(ray.o.y), originZ = Vector128.Create(ray.o.z);
            Vector128<float> inverseX = Vector128.Create(invX), inverseY = Vector128.Create(invY), inverseZ = Vector128.Create(invZ);
            Vector128<float> rayTMax = Vector128.Create(tMax);

            int* stackItem = stackalloc int[256];
            int top = 0;
            int current = 0;
            int nodesVisited = 0;
            while (true)
            {
                ++nodesVisited;
                float* node = wideNodes + (long)current * WideNodeFloats;
                uint mask = WideBoxTest(node, nearX, farX, nearY, farY, nearZ, farZ, originX, originY, originZ, inverseX, inverseY, inverseZ,
                                        rayTMax, out Vector128<float> entry);
                // Leaves are tested at once, interior children wait on the stack (any hit ends the test, so the order does not matter)
                for (int lane = 0; lane < 4; ++lane)
                {
                    if ((mask & (1u << lane)) == 0)
                    {
                        continue;
                    }
                    int child = ((int*)node)[24 + lane];
                    int count = ((int*)node)[28 + lane];
                    if (count == 0)
                    {
                        stackItem[top++] = child;
                        continue;
                    }
                    for (int i = 0; i < count; ++i)
                    {
                        long primitiveIndex = (long)child + i;
                        float* record = leafTriangles + primitiveIndex * LeafTriangleFloats;
                        bool hit;
                        if (!float.IsNaN(record[0]))
                        {
                            hit = pbrt.IntersectTriangle(ray, tMax, new Point3f(record[0], record[1], record[2]), new Point3f(record[3], record[4], record[5]),
                                                         new Point3f(record[6], record[7], record[8]));
                        }
                        else
                        {
                            hit = primitives[primitiveIndex].IntersectP(ray, tMax);
                        }
                        if (hit)
                        {
                            bvhNodesVisited += nodesVisited;
                            return true;
                        }
                    }
                }
                if (top == 0)
                {
                    break;
                }
                current = stackItem[--top];
            }
            bvhNodesVisited += nodesVisited;
            return false;
        }
#endif

        public override Bounds3f Bounds()
        {
            CHECK(nodes != null || rootBounds.pMin.x <= rootBounds.pMax.x);
            return rootBounds;
        }

        public override void CollectLineOccluders(LineOccluderBuilder builder)
        {
            foreach (Primitive primitive in primitives)
            {
                primitive.CollectLineOccluders(builder);
            }
        }

        public override void CollectCasterBounds(CasterBoundsBuilder builder)
        {
            foreach (Primitive primitive in primitives)
            {
                primitive.CollectCasterBounds(builder);
            }
        }

        public override void CollectGeometry(GeometryCollector collector)
        {
            foreach (Primitive primitive in primitives)
            {
                primitive.CollectGeometry(collector);
            }
        }

        // (not in pbrt-v4) The slab test of Bounds3f.IntersectP(o, d, raytMax, invDir, dirIsNeg) with the same arithmetic, for the traversal below: the
        // bounds are read in place (no copy of the node, no indexer), the factor of the robust bounds is computed once, and the method is inlined
        private static readonly Float robustBoundsFactor = 1 + 2 * gamma(3);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool NodeBoundsHit(ref LinearBVHNode node, Float originX, Float originY, Float originZ, Float inverseX, Float inverseY, Float inverseZ,
                                          int negativeX, int negativeY, int negativeZ, Float rayTMax)
        {
            Float tMin = ((negativeX != 0 ? node.bounds.pMax.x : node.bounds.pMin.x) - originX) * inverseX;
            Float tMax = ((negativeX != 0 ? node.bounds.pMin.x : node.bounds.pMax.x) - originX) * inverseX;
            Float tyMin = ((negativeY != 0 ? node.bounds.pMax.y : node.bounds.pMin.y) - originY) * inverseY;
            Float tyMax = ((negativeY != 0 ? node.bounds.pMin.y : node.bounds.pMax.y) - originY) * inverseY;
            tMax *= robustBoundsFactor;
            tyMax *= robustBoundsFactor;
            if (tMin > tyMax || tyMin > tMax)
            {
                return false;
            }
            if (tyMin > tMin)
            {
                tMin = tyMin;
            }
            if (tyMax < tMax)
            {
                tMax = tyMax;
            }
            Float tzMin = ((negativeZ != 0 ? node.bounds.pMax.z : node.bounds.pMin.z) - originZ) * inverseZ;
            Float tzMax = ((negativeZ != 0 ? node.bounds.pMin.z : node.bounds.pMax.z) - originZ) * inverseZ;
            tzMax *= robustBoundsFactor;
            if (tMin > tzMax || tzMin > tMax)
            {
                return false;
            }
            if (tzMin > tMin)
            {
                tMin = tzMin;
            }
            if (tzMax < tMax)
            {
                tMax = tzMax;
            }
            return (tMin < rayTMax) && (tMax > 0);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static ref LinearBVHNode NodeAt(LinearBVHNode[] array, int index)
        {
            return ref Unsafe.Add(ref System.Runtime.InteropServices.MemoryMarshal.GetArrayDataReference(array), index);
        }

        public override pstd.optional<ShapeIntersection> Intersect(Ray ray, Float tMax = Infinity)
        {
#if !PBRT_FLOAT_AS_DOUBLE
            if (wideNodes != null)
            {
                pstd.optional<ShapeIntersection> wideHit = IntersectWide(ray, tMax);
                if (verifyWide)
                {
                    VerifyWide(ray, tMax, wideHit, IntersectBinary(ray, tMax), false, false);
                }
                return wideHit;
            }
#endif
            return IntersectBinary(ray, tMax);
        }

        private pstd.optional<ShapeIntersection> IntersectBinary(Ray ray, Float tMax)
        {
            if (nodes == null)
                return default;
            DeferredHit nearestHit = default;
            bool found = false;
            Vector3f invDir = new Vector3f(1 / ray.d.x, 1 / ray.d.y, 1 / ray.d.z);
            int* dirIsNeg = stackalloc int[3];
            dirIsNeg[0] = invDir.x < 0 ? 1 : 0;
            dirIsNeg[1] = invDir.y < 0 ? 1 : 0;
            dirIsNeg[2] = invDir.z < 0 ? 1 : 0;
            // Follow ray through BVH nodes to find primitive intersections
            int toVisitOffset = 0, currentNodeIndex = 0;
            int* nodesToVisit = stackalloc int[64];
            int nodesVisited = 0;
            while (true)
            {
                ++nodesVisited;
                ref LinearBVHNode node = ref NodeAt(nodes, currentNodeIndex);
                // Check ray against BVH node
                if (NodeBoundsHit(ref node, ray.o.x, ray.o.y, ray.o.z, invDir.x, invDir.y, invDir.z, dirIsNeg[0], dirIsNeg[1], dirIsNeg[2], tMax))
                {
                    if (node.nPrimitives > 0)
                    {
                        // Intersect ray with primitives in leaf BVH node
                        for (int i = 0; i < node.nPrimitives; ++i)
                        {
                            // Check for intersection with primitive in BVH node
                            if (primitives[node.primitivesOffset + i].IntersectDeferred(ray, ref tMax, ref nearestHit))
                            {
                                found = true;
                            }
                        }
                        if (toVisitOffset == 0)
                            break;
                        currentNodeIndex = nodesToVisit[--toVisitOffset];
                    }
                    else
                    {
                        // Put far BVH node on _nodesToVisit_ stack, advance to near node
                        if (dirIsNeg[node.axis] != 0)
                        {
                            nodesToVisit[toVisitOffset++] = currentNodeIndex + 1;
                            currentNodeIndex = node.secondChildOffset;
                        }
                        else
                        {
                            nodesToVisit[toVisitOffset++] = node.secondChildOffset;
                            currentNodeIndex = currentNodeIndex + 1;
                        }
                    }
                }
                else
                {
                    if (toVisitOffset == 0)
                        break;
                    currentNodeIndex = nodesToVisit[--toVisitOffset];
                }
            }

            bvhNodesVisited += nodesVisited;
            if (!found)
            {
                return default;
            }
            return nearestHit.primitive != null ? nearestHit.primitive.ResolveDeferred(ray, nearestHit) : nearestHit.full;
        }

        public override bool IntersectP(Ray ray, Float tMax = Infinity)
        {
#if !PBRT_FLOAT_AS_DOUBLE
            if (wideNodes != null)
            {
                bool wideHit = IntersectPWide(ray, tMax);
                if (verifyWide)
                {
                    VerifyWide(ray, tMax, default, default, wideHit, IntersectPBinary(ray, tMax));
                }
                return wideHit;
            }
#endif
            return IntersectPBinary(ray, tMax);
        }

        private bool IntersectPBinary(Ray ray, Float tMax)
        {
            if (nodes == null)
                return false;
            Vector3f invDir = new Vector3f(1.0f / ray.d.x, 1.0f / ray.d.y, 1.0f / ray.d.z);
            int* dirIsNeg = stackalloc int[3];
            dirIsNeg[0] = invDir.x < 0 ? 1 : 0;
            dirIsNeg[1] = invDir.y < 0 ? 1 : 0;
            dirIsNeg[2] = invDir.z < 0 ? 1 : 0;
            int* nodesToVisit = stackalloc int[64];
            int toVisitOffset = 0, currentNodeIndex = 0;
            int nodesVisited = 0;

            while (true)
            {
                ++nodesVisited;
                ref LinearBVHNode node = ref NodeAt(nodes, currentNodeIndex);
                if (NodeBoundsHit(ref node, ray.o.x, ray.o.y, ray.o.z, invDir.x, invDir.y, invDir.z, dirIsNeg[0], dirIsNeg[1], dirIsNeg[2], tMax))
                {
                    // Process BVH node _node_ for traversal
                    if (node.nPrimitives > 0)
                    {
                        for (int i = 0; i < node.nPrimitives; ++i)
                        {
                            if (primitives[node.primitivesOffset + i].IntersectP(ray, tMax))
                            {
                                bvhNodesVisited += nodesVisited;
                                return true;
                            }
                        }
                        if (toVisitOffset == 0)
                            break;
                        currentNodeIndex = nodesToVisit[--toVisitOffset];
                    }
                    else
                    {
                        if (dirIsNeg[node.axis] != 0)
                        {
                            /// second child first
                            nodesToVisit[toVisitOffset++] = currentNodeIndex + 1;
                            currentNodeIndex = node.secondChildOffset;
                        }
                        else
                        {
                            nodesToVisit[toVisitOffset++] = node.secondChildOffset;
                            currentNodeIndex = currentNodeIndex + 1;
                        }
                    }
                }
                else
                {
                    if (toVisitOffset == 0)
                        break;
                    currentNodeIndex = nodesToVisit[--toVisitOffset];
                }
            }
            bvhNodesVisited += nodesVisited;
            return false;
        }

        BVHBuildNode buildUpperSAH(Allocator alloc, BVHBuildNode[] treeletRoots,
                                   int start, int end, AtomicInt totalNodes)
        {
            CHECK_LT(start, end);
            int nNodes = end - start;
            if (nNodes == 1)
                return treeletRoots[start];
            Interlocked.Increment(ref totalNodes.v);
            BVHBuildNode node = new BVHBuildNode();

            // Compute bounds of all nodes under this HLBVH node
            Bounds3f bounds = new Bounds3f();
            for (int i = start; i < end; ++i)
                bounds = Union(bounds, treeletRoots[i].bounds);

            // Compute bound of HLBVH node centroids, choose split dimension _dim_
            Bounds3f centroidBounds = new Bounds3f();
            for (int i = start; i < end; ++i)
            {
                Point3f centroid =
                    (treeletRoots[i].bounds.pMin + treeletRoots[i].bounds.pMax) * 0.5f;
                centroidBounds = Union(centroidBounds, centroid);
            }
            int dim = centroidBounds.MaxDimension();
            // FIXME: if this hits, what do we need to do?
            // Make sure the SAH split below does something... ?
            CHECK_NE(centroidBounds.pMax[dim], centroidBounds.pMin[dim]);

            // Allocate _BVHSplitBucket_ for SAH partition buckets
            const int nBuckets = 12;
            BVHSplitBucket[] buckets = new BVHSplitBucket[nBuckets];
            for (int i = 0; i < nBuckets; ++i)
                buckets[i].bounds = new Bounds3f();

            // Initialize _BVHSplitBucket_ for HLBVH SAH partition buckets
            for (int i = start; i < end; ++i)
            {
                Float centroid =
                    (treeletRoots[i].bounds.pMin[dim] + treeletRoots[i].bounds.pMax[dim]) *
                    0.5f;
                int b = (int)(nBuckets * ((centroid - centroidBounds.pMin[dim]) /
                                          (centroidBounds.pMax[dim] - centroidBounds.pMin[dim])));
                if (b == nBuckets)
                    b = nBuckets - 1;
                CHECK_GE(b, 0);
                CHECK_LT(b, nBuckets);
                buckets[b].count++;
                buckets[b].bounds = Union(buckets[b].bounds, treeletRoots[i].bounds);
            }

            // Compute costs for splitting after each bucket
            Float[] cost = new Float[nBuckets - 1];
            for (int i = 0; i < nBuckets - 1; ++i)
            {
                Bounds3f b0 = new Bounds3f(), b1 = new Bounds3f();
                int count0 = 0, count1 = 0;
                for (int j = 0; j <= i; ++j)
                {
                    b0 = Union(b0, buckets[j].bounds);
                    count0 += buckets[j].count;
                }
                for (int j = i + 1; j < nBuckets; ++j)
                {
                    b1 = Union(b1, buckets[j].bounds);
                    count1 += buckets[j].count;
                }
                cost[i] = .125f + (count0 * b0.SurfaceArea() + count1 * b1.SurfaceArea()) /
                                      bounds.SurfaceArea();
            }

            // Find bucket to split at that minimizes SAH metric
            Float minCost = cost[0];
            int minCostSplitBucket = 0;
            for (int i = 1; i < nBuckets - 1; ++i)
            {
                if (cost[i] < minCost)
                {
                    minCost = cost[i];
                    minCostSplitBucket = i;
                }
            }

            // Split nodes and create interior HLBVH SAH node
            Bounds3f cb = centroidBounds;
            int mid = std.partition(treeletRoots, start, end, (BVHBuildNode n) =>
            {
                Float centroid = (n.bounds.pMin[dim] + n.bounds.pMax[dim]) * 0.5f;
                int b = (int)(nBuckets * ((centroid - cb.pMin[dim]) /
                                          (cb.pMax[dim] - cb.pMin[dim])));
                if (b == nBuckets)
                    b = nBuckets - 1;
                CHECK_GE(b, 0);
                CHECK_LT(b, nBuckets);
                return b <= minCostSplitBucket;
            });
            CHECK_GT(mid, start);
            CHECK_LT(mid, end);
            BVHBuildNode c0 = this.buildUpperSAH(alloc, treeletRoots, start, mid, totalNodes);
            BVHBuildNode c1 = this.buildUpperSAH(alloc, treeletRoots, mid, end, totalNodes);
            node.InitInterior(dim, c0, c1);
            return node;
        }  // sizeof(LinearBVHNode) in pbrt (alignas(32))

        public static BVHAggregate Create(List<Primitive> prims, ParameterDictionary parameters)
        {
            string splitMethodName = parameters.GetOneString("splitmethod", "sah");
            BVHAggregate.SplitMethod splitMethod;
            if (splitMethodName == "sah")
                splitMethod = BVHAggregate.SplitMethod.SAH;
            else if (splitMethodName == "hlbvh")
                splitMethod = BVHAggregate.SplitMethod.HLBVH;
            else if (splitMethodName == "middle")
                splitMethod = BVHAggregate.SplitMethod.Middle;
            else if (splitMethodName == "equal")
                splitMethod = BVHAggregate.SplitMethod.EqualCounts;
            else
            {
                Warning(StringPrintf("BVH split method \"%s\" unknown.  Using \"sah\".", splitMethodName));
                splitMethod = BVHAggregate.SplitMethod.SAH;
            }

            int maxPrimsInNode = parameters.GetOneInt("maxnodeprims", 4);
            // (not in pbrt-v4) How the "sah" split is chosen. The defaults are the split of pbrt-v4. For a large scene that has to fit in memory:
            // "integer sahbuckets" 32, "bool sahallaxes" true and "float sahtraversalcost" 2 give a tree of about 60% of the size (the cheese scene: 350 MiB
            // to 206 MiB) that is traversed as fast; the build is a few seconds slower
            int sahBuckets = parameters.GetOneInt("sahbuckets", 12);
            bool sahAllAxes = parameters.GetOneBool("sahallaxes", false);
            float sahTraversalCost = parameters.GetOneFloat("sahtraversalcost", 0.5f);
            return new BVHAggregate(prims, maxPrimsInNode, splitMethod, sahBuckets, sahAllAxes, sahTraversalCost);
        }

        // BVHAggregate Private Members
        int maxPrimsInNode;
        // (not in pbrt-v4) The choice of the "sah" split: the buckets of an axis, whether every axis is costed, and the cost of a node against that of a primitive
        int sahBuckets;
        bool sahAllAxes;
        float sahTraversalCost;
        Primitive[] primitives;
        SplitMethod splitMethod;
        LinearBVHNode[] nodes = null;
        Bounds3f rootBounds;
#if !PBRT_FLOAT_AS_DOUBLE
        // (not in pbrt-v4) The 4-wide BVH that rays traverse (the binary one above is its source, and is dropped once the wide one is built)
        float* wideNodes;
        float* leafTriangles;
#endif
    }

    // KdTreeAggregate Definition
    public sealed unsafe class KdTreeAggregate : Primitive
    {
        // KdNodeToVisit Definition
        struct KdNodeToVisit
        {
            public int node;
            public Float tMin, tMax;
        }

        // KdTreeNode Definition (the C++ union is kept as separate fields)
        struct KdTreeNode
        {
            // KdTreeNode Methods
            public void InitLeaf(pstd.span<int> primNums, List<int> primitiveIndices)
            {
                flags = 3u | ((uint32_t)primNums.size() << 2);
                // Store primitive ids for leaf node
                if (primNums.size() == 0)
                    onePrimitiveIndex = 0;
                else if (primNums.size() == 1)
                    onePrimitiveIndex = primNums[0];
                else
                {
                    primitiveIndicesOffset = primitiveIndices.Count;
                    for (int i = 0; i < (int)primNums.size(); ++i)
                        primitiveIndices.Add(primNums[i]);
                }
            }

            public void InitInterior(int axis, int aboveChild, Float s)
            {
                split = s;
                flags = (uint32_t)(axis | (aboveChild << 2));
            }

            public Float SplitPos() { return split; }
            public int nPrimitives() { return (int)(flags >> 2); }
            public int SplitAxis() { return (int)(flags & 3); }
            public bool IsLeaf() { return (flags & 3) == 3; }
            public int AboveChild() { return (int)(flags >> 2); }

            // union {
            public Float split;                 // Interior
            public int onePrimitiveIndex;       // Leaf
            public int primitiveIndicesOffset;  // Leaf
            // };

            uint32_t flags;
        }

        // EdgeType Definition
        enum EdgeType { Start, End }

        // BoundEdge Definition
        struct BoundEdge
        {
            // BoundEdge Public Methods
            public BoundEdge(Float t, int primNum, bool starting)
            {
                this.t = t;
                this.primNum = primNum;
                type = starting ? EdgeType.Start : EdgeType.End;
            }

            public Float t;
            public int primNum;
            public EdgeType type;
        }

        // STAT_PIXEL_COUNTER("Kd-Tree/Nodes visited", kdNodesVisited);
        [ThreadStatic] static long kdNodesVisited, kdNodesVisitedSum;
        static StatRegisterer KD_PIXEL_REG = new StatRegisterer(
            (StatsAccumulator accum) =>
            {
                // report sum, since if disabled, it all just goes into var...
                accum.ReportCounter("Kd-Tree/Nodes visited", kdNodesVisited + kdNodesVisitedSum);
                kdNodesVisitedSum = 0;
                kdNodesVisited = 0;
            },
            (Point2i p, int counterIndex, PixelStatsAccumulator accum) =>
            {
                accum.ReportCounter(p, counterIndex, "Kd-Tree/Nodes visited", kdNodesVisited);
                kdNodesVisitedSum += kdNodesVisited;
                kdNodesVisited = 0;
            });

        public override Bounds3f Bounds() { return bounds; }

        public override void CollectLineOccluders(LineOccluderBuilder builder)
        {
            foreach (Primitive primitive in primitives)
            {
                primitive.CollectLineOccluders(builder);
            }
        }

        public override void CollectCasterBounds(CasterBoundsBuilder builder)
        {
            foreach (Primitive primitive in primitives)
            {
                primitive.CollectCasterBounds(builder);
            }
        }

        public override void CollectGeometry(GeometryCollector collector)
        {
            foreach (Primitive primitive in primitives)
            {
                primitive.CollectGeometry(collector);
            }
        }

        // KdTreeAggregate Method Definitions
        public KdTreeAggregate(List<Primitive> p, int isectCost = 5, int traversalCost = 1,
                               Float emptyBonus = 0.5f, int maxPrims = 1, int maxDepth = -1)
        {
            this.isectCost = isectCost;
            this.traversalCost = traversalCost;
            this.maxPrims = maxPrims;
            this.emptyBonus = emptyBonus;
            this.primitives = p.ToArray();
            this.bounds = new Bounds3f();
            // Build kd-tree aggregate
            nextFreeNode = nAllocedNodes = 0;
            if (maxDepth <= 0)
                maxDepth = (int)std.round(8 + 1.3f * Log2Int((int64_t)primitives.Length));
            // Compute bounds for kd-tree construction
            List<Bounds3f> primBounds = new List<Bounds3f>(primitives.Length);
            foreach (Primitive prim in primitives)
            {
                Bounds3f b = prim.Bounds();
                bounds = Union(bounds, b);
                primBounds.Add(b);
            }

            // Allocate working memory for kd-tree construction
            BoundEdge[][] edges = new BoundEdge[3][];
            for (int i = 0; i < 3; ++i)
                edges[i] = new BoundEdge[2 * primitives.Length];

            int[] prims0 = new int[primitives.Length];
            int[] prims1 = new int[(maxDepth + 1) * primitives.Length];

            // Initialize _primNums_ for kd-tree construction
            int[] primNums = new int[primitives.Length];
            for (int i = 0; i < primitives.Length; ++i)
                primNums[i] = i;

            // Start recursive construction of kd-tree
            buildTree(0, bounds, primBounds, new pstd.span<int>(primNums), maxDepth, edges, new pstd.span<int>(prims0),
                      new pstd.span<int>(prims1), 0);
        }

        void buildTree(int nodeNum, Bounds3f nodeBounds,
                       List<Bounds3f> allPrimBounds,
                       pstd.span<int> primNums, int depth,
                       BoundEdge[][] edges, pstd.span<int> prims0,
                       pstd.span<int> prims1, int badRefines)
        {
            CHECK_EQ(nodeNum, nextFreeNode);
            // Get next free node from _nodes_ array
            if (nextFreeNode == nAllocedNodes)
            {
                int nNewAllocNodes = std.max(2 * nAllocedNodes, 512);
                KdTreeNode[] n = new KdTreeNode[nNewAllocNodes];
                if (nAllocedNodes > 0)
                    Array.Copy(nodes, n, nAllocedNodes);
                nodes = n;
                nAllocedNodes = nNewAllocNodes;
            }
            ++nextFreeNode;

            // Initialize leaf node if termination criteria met
            if ((int)primNums.size() <= maxPrims || depth == 0)
            {
                nodes[nodeNum].InitLeaf(primNums, primitiveIndices);
                return;
            }

            // Initialize interior node and continue recursion
            // Choose split axis position for interior node
            int bestAxis = -1, bestOffset = -1;
            Float bestCost = Infinity, leafCost = isectCost * (int)primNums.size();
            Float invTotalSA = 1 / nodeBounds.SurfaceArea();
            // Choose which axis to split along
            int axis = nodeBounds.MaxDimension();

            // Choose split along axis and attempt to partition primitives
            int retries = 0;
            int nPrimitives = (int)primNums.size();
        retrySplit:
            // Initialize edges for _axis_
            for (int i = 0; i < nPrimitives; ++i)
            {
                int pn = primNums[i];
                Bounds3f bounds = allPrimBounds[pn];
                edges[axis][2 * i] = new BoundEdge(bounds.pMin[axis], pn, true);
                edges[axis][2 * i + 1] = new BoundEdge(bounds.pMax[axis], pn, false);
            }
            // Sort _edges_ for _axis_
            Array.Sort(edges[axis], 0, 2 * nPrimitives, Comparer<BoundEdge>.Create((BoundEdge e0, BoundEdge e1) =>
            {
                // std::tie(e0.t, e0.type) < std::tie(e1.t, e1.type)
                if (e0.t < e1.t) return -1;
                if (e1.t < e0.t) return 1;
                if (e0.type < e1.type) return -1;
                if (e1.type < e0.type) return 1;
                return 0;
            }));

            // Compute cost of all splits for _axis_ to find best
            int nBelow = 0, nAbove = (int)primNums.size();
            for (int i = 0; i < 2 * (int)primNums.size(); ++i)
            {
                if (edges[axis][i].type == EdgeType.End)
                    --nAbove;
                Float edgeT = edges[axis][i].t;
                if (edgeT > nodeBounds.pMin[axis] && edgeT < nodeBounds.pMax[axis])
                {
                    // Compute child surface areas for split at _edgeT_
                    Vector3f d = nodeBounds.pMax - nodeBounds.pMin;
                    int otherAxis0 = (axis + 1) % 3, otherAxis1 = (axis + 2) % 3;
                    Float belowSA =
                        2 * (d[otherAxis0] * d[otherAxis1] +
                             (edgeT - nodeBounds.pMin[axis]) * (d[otherAxis0] + d[otherAxis1]));
                    Float aboveSA =
                        2 * (d[otherAxis0] * d[otherAxis1] +
                             (nodeBounds.pMax[axis] - edgeT) * (d[otherAxis0] + d[otherAxis1]));

                    // Compute cost for split at _i_th edge
                    Float pBelow = belowSA * invTotalSA, pAbove = aboveSA * invTotalSA;
                    Float eb = (nAbove == 0 || nBelow == 0) ? emptyBonus : 0;
                    Float cost = traversalCost +
                                 isectCost * (1 - eb) * (pBelow * nBelow + pAbove * nAbove);
                    // Update best split if this is lowest cost so far
                    if (cost < bestCost)
                    {
                        bestCost = cost;
                        bestAxis = axis;
                        bestOffset = i;
                    }
                }
                if (edges[axis][i].type == EdgeType.Start)
                    ++nBelow;
            }
            CHECK(nBelow == nPrimitives && nAbove == 0);

            // Try to split along another axis if no good splits were found
            if (bestAxis == -1 && retries < 2)
            {
                ++retries;
                axis = (axis + 1) % 3;
                goto retrySplit;
            }

            // Create leaf if no good splits were found
            if (bestCost > leafCost)
                ++badRefines;
            if ((bestCost > 4 * leafCost && nPrimitives < 16) || bestAxis == -1 ||
                badRefines == 3)
            {
                nodes[nodeNum].InitLeaf(primNums, primitiveIndices);
                return;
            }

            // Classify primitives with respect to split
            int n0 = 0, n1 = 0;
            for (int i = 0; i < bestOffset; ++i)
                if (edges[bestAxis][i].type == EdgeType.Start)
                    prims0[n0++] = edges[bestAxis][i].primNum;
            for (int i = bestOffset + 1; i < 2 * nPrimitives; ++i)
                if (edges[bestAxis][i].type == EdgeType.End)
                    prims1[n1++] = edges[bestAxis][i].primNum;

            // Recursively initialize kd-tree node's children
            Float tSplit = edges[bestAxis][bestOffset].t;
            Bounds3f bounds0 = nodeBounds, bounds1 = nodeBounds;
            bounds0.pMax[bestAxis] = bounds1.pMin[bestAxis] = tSplit;
            buildTree(nodeNum + 1, bounds0, allPrimBounds, prims0.subspan(0, (ulong)n0), depth - 1,
                      edges, prims0, prims1.subspan((ulong)n1), badRefines);
            int aboveChild = nextFreeNode;
            nodes[nodeNum].InitInterior(bestAxis, aboveChild, tSplit);
            buildTree(aboveChild, bounds1, allPrimBounds, prims1.subspan(0, (ulong)n1), depth - 1, edges,
                      prims0, prims1.subspan((ulong)n1), badRefines);
        }

        public override pstd.optional<ShapeIntersection> Intersect(Ray ray, Float rayTMax = Infinity)
        {
            // Compute initial parametric range of ray inside kd-tree extent
            Float tMin, tMax;
            if (!bounds.IntersectP(ray.o, ray.d, rayTMax, &tMin, &tMax))
                return default;

            // Prepare to traverse kd-tree for ray
            Vector3f invDir = new Vector3f(1 / ray.d.x, 1 / ray.d.y, 1 / ray.d.z);
            const int maxToVisit = 64;
            KdNodeToVisit[] toVisit = new KdNodeToVisit[maxToVisit];
            int toVisitIndex = 0;
            int nodesVisited = 0;

            // Traverse kd-tree nodes in order for ray
            pstd.optional<ShapeIntersection> si = default;
            int node = 0;
            while (node >= 0)
            {
                // Bail out if we found a hit closer than the current node
                if (rayTMax < tMin)
                    break;

                ++nodesVisited;
                if (!nodes[node].IsLeaf())
                {
                    // Visit kd-tree interior node
                    // Compute parametric distance along ray to split plane
                    int axis = nodes[node].SplitAxis();
                    Float tSplit = (nodes[node].SplitPos() - ray.o[axis]) * invDir[axis];

                    // Get node child pointers for ray
                    int firstChild, secondChild;
                    bool belowFirst = (ray.o[axis] < nodes[node].SplitPos()) ||
                                      (ray.o[axis] == nodes[node].SplitPos() && ray.d[axis] <= 0);
                    if (belowFirst)
                    {
                        firstChild = node + 1;
                        secondChild = nodes[node].AboveChild();
                    }
                    else
                    {
                        firstChild = nodes[node].AboveChild();
                        secondChild = node + 1;
                    }

                    // Advance to next child node, possibly enqueue other child
                    if (tSplit > tMax || tSplit <= 0)
                        node = firstChild;
                    else if (tSplit < tMin)
                        node = secondChild;
                    else
                    {
                        // Enqueue _secondChild_ in todo list
                        toVisit[toVisitIndex].node = secondChild;
                        toVisit[toVisitIndex].tMin = tSplit;
                        toVisit[toVisitIndex].tMax = tMax;
                        ++toVisitIndex;

                        node = firstChild;
                        tMax = tSplit;
                    }
                }
                else
                {
                    // Check for intersections inside leaf node
                    int nPrimitives = nodes[node].nPrimitives();
                    if (nPrimitives == 1)
                    {
                        Primitive p = primitives[nodes[node].onePrimitiveIndex];
                        // Check one primitive inside leaf node
                        pstd.optional<ShapeIntersection> primSi = p.Intersect(ray, rayTMax);
                        if (primSi)
                        {
                            si = primSi;
                            rayTMax = si.value().tHit;
                        }
                    }
                    else
                    {
                        for (int i = 0; i < nPrimitives; ++i)
                        {
                            int index = primitiveIndices[nodes[node].primitiveIndicesOffset + i];
                            Primitive p = primitives[index];
                            // Check one primitive inside leaf node
                            pstd.optional<ShapeIntersection> primSi = p.Intersect(ray, rayTMax);
                            if (primSi)
                            {
                                si = primSi;
                                rayTMax = si.value().tHit;
                            }
                        }
                    }

                    // Grab next node to visit from todo list
                    if (toVisitIndex > 0)
                    {
                        --toVisitIndex;
                        node = toVisit[toVisitIndex].node;
                        tMin = toVisit[toVisitIndex].tMin;
                        tMax = toVisit[toVisitIndex].tMax;
                    }
                    else
                        break;
                }
            }
            kdNodesVisited += nodesVisited;
            return si;
        }

        public override bool IntersectP(Ray ray, Float raytMax = Infinity)
        {
            // Compute initial parametric range of ray inside kd-tree extent
            Float tMin, tMax;
            if (!bounds.IntersectP(ray.o, ray.d, raytMax, &tMin, &tMax))
                return false;

            // Prepare to traverse kd-tree for ray
            Vector3f invDir = new Vector3f(1 / ray.d.x, 1 / ray.d.y, 1 / ray.d.z);
            const int maxTodo = 64;
            KdNodeToVisit[] toVisit = new KdNodeToVisit[maxTodo];
            int toVisitIndex = 0;
            int nodesVisited = 0;
            int node = 0;
            while (node >= 0)
            {
                ++nodesVisited;
                if (nodes[node].IsLeaf())
                {
                    // Check for shadow ray intersections inside leaf node
                    int nPrimitives = nodes[node].nPrimitives();
                    if (nPrimitives == 1)
                    {
                        Primitive p = primitives[nodes[node].onePrimitiveIndex];
                        if (p.IntersectP(ray, raytMax))
                        {
                            kdNodesVisited += nodesVisited;
                            return true;
                        }
                    }
                    else
                    {
                        for (int i = 0; i < nPrimitives; ++i)
                        {
                            int primitiveIndex =
                                primitiveIndices[nodes[node].primitiveIndicesOffset + i];
                            Primitive prim = primitives[primitiveIndex];
                            if (prim.IntersectP(ray, raytMax))
                            {
                                kdNodesVisited += nodesVisited;
                                return true;
                            }
                        }
                    }

                    // Grab next node to process from todo list
                    if (toVisitIndex > 0)
                    {
                        --toVisitIndex;
                        node = toVisit[toVisitIndex].node;
                        tMin = toVisit[toVisitIndex].tMin;
                        tMax = toVisit[toVisitIndex].tMax;
                    }
                    else
                        break;
                }
                else
                {
                    // Process kd-tree interior node

                    // Compute parametric distance along ray to split plane
                    int axis = nodes[node].SplitAxis();
                    Float tSplit = (nodes[node].SplitPos() - ray.o[axis]) * invDir[axis];

                    // Get node children pointers for ray
                    int firstChild, secondChild;
                    int belowFirst = ((ray.o[axis] < nodes[node].SplitPos()) ||
                                      (ray.o[axis] == nodes[node].SplitPos() && ray.d[axis] <= 0)) ? 1 : 0;
                    if (belowFirst != 0)
                    {
                        firstChild = node + 1;
                        secondChild = nodes[node].AboveChild();
                    }
                    else
                    {
                        firstChild = nodes[node].AboveChild();
                        secondChild = node + 1;
                    }

                    // Advance to next child node, possibly enqueue other child
                    if (tSplit > tMax || tSplit <= 0)
                        node = firstChild;
                    else if (tSplit < tMin)
                        node = secondChild;
                    else
                    {
                        // Enqueue _secondChild_ in todo list
                        toVisit[toVisitIndex].node = secondChild;
                        toVisit[toVisitIndex].tMin = tSplit;
                        toVisit[toVisitIndex].tMax = tMax;
                        ++toVisitIndex;
                        node = firstChild;
                        tMax = tSplit;
                    }
                }
            }
            kdNodesVisited += nodesVisited;
            return false;
        }

        public static KdTreeAggregate Create(List<Primitive> prims, ParameterDictionary parameters)
        {
            int isectCost = parameters.GetOneInt("intersectcost", 5);
            int travCost = parameters.GetOneInt("traversalcost", 1);
            Float emptyBonus = parameters.GetOneFloat("emptybonus", 0.5f);
            int maxPrims = parameters.GetOneInt("maxprims", 1);
            int maxDepth = parameters.GetOneInt("maxdepth", -1);
            return new KdTreeAggregate(prims, isectCost, travCost, emptyBonus,
                                       maxPrims, maxDepth);
        }

        // KdTreeAggregate Private Members
        int isectCost, traversalCost, maxPrims;
        Float emptyBonus;
        Primitive[] primitives;
        List<int> primitiveIndices = new List<int>();
        KdTreeNode[] nodes;
        int nAllocedNodes, nextFreeNode;
        Bounds3f bounds;
    }

}  // namespace pbrt
