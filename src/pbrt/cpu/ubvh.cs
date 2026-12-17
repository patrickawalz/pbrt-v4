// (not in pbrt-v4) cpu/ubvh.cs
//
// The unified bounding volume hierarchy of Kacerik and Bittner, "UBVH: Unified Bounding Volume and Scene Geometry Representation for Ray
// Tracing" (High-Performance Graphics 2025), after the reference implementation (https://dcgi.fel.cvut.cz/projects/ubvh/): the k-DOP normals, the
// fit of the skewed oriented bounding box, the discovery of the triangle pairs, the build of the tree, the encoding of the slabs and the traversal.
//
//   * A node is 4-wide. The bounding volume of a child is a skewed oriented bounding box (SOBB), the intersection of three slabs. A slab is a
//     normal n and an offset w, scaled by 1000 over the width of the slab (dSlabEncode of the reference), so that u = (n . p - w) / 1000 is in [0, 1].
//   * A leaf is one triangle, or a pair of triangles that share an edge, in the place of a bounding volume. A triangle is a thin SOBB (slab 0 is the
//     barycentric coordinate u, slab 1 is v, slab 2 is its plane). A parallelogram pair is one SOBB with the two triangles u + v <= 1 and the rest;
//     a butterfly pair is one SOBB where the first triangle is the face w = 0 (u + v <= 1) and the second the face u = 0 (v + w <= 1), the pair of
//     the wrong orientation being flipped. The leaf test is that of the reference: the point where the ray enters the SOBB (and, for a butterfly,
//     where it leaves it), the coordinate of the face it is on rounded, and u + v <= 1.005.
//   * The SOBB of an inner child is fitted from the 32-slab k-DOP of its triangles (FitSOBB_k2 of the reference).
//   * The build is that of the reference: Morton order of the triangles (the box of the scene made a cube, 10 bits per axis); the pairs by the
//     greedy merge of consecutive triangles of a mesh ("greedy"), or by 4 iterations of PLOC of radius 8 over the Morton order ("ploc"); PLOC++ of
//     radius 16 over the clusters into a binary tree; the SOBBs from the k-DOPs bottom up, with no collapse; and the binary tree made 4-wide by
//     opening the child of the largest SOBB area, the leaves first (rearrange_bvh4_ubvh_ext.comp).
//   * The slabs, the ray and the traversal are in Float (pbrt's float type, whatever it is set to), in the coordinates of the scene, as in the
//     reference: there is no padding of the slabs and no test of the bounds of the tree before the first node. The limit of the slab test of the
//     ray is the distance of the closest hit. A ray in the plane of a slab, or nearly (|n . d| <= 1e-5), takes 1e-5 for n . d, as the reference does.
//
// What is different from the reference:
//   * The triangle that the leaf test chooses is intersected by pbrt-v4's triangle test, IntersectTrianglePbrt (triangle_pbrt.cs), in the precision
//     of Float, and that test decides the hit, its distance and its barycentric coordinates (the reference takes the distance of the entry point
//     of the SOBB). A ray that the SOBB lets through but whose chosen triangle is missed by it is a miss.
//   * The SurfaceInteraction of the closest hit is made once, when the traversal is over.
//   * What is not a triangle that does not deform and has no alpha texture (spheres, curves, SDFs, instances, triangles with an alpha texture or
//     in motion) is a leaf as well: its bounding box is encoded as three slabs, and the primitive intersects the ray as in BVHAggregate. It is
//     a cluster of its own for the build and never a member of a pair.
//   * The build runs in double precision; the slabs it makes are rounded to Float.

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using System.Threading;

namespace pbrt
{
    public unsafe struct UnifiedBVHNode
    {
        // The slabs of the 4 children, a number at a time for all the children, so that the four are tested together: for the slab s = 0, 1, 2 and the
        // component c = 0, 1, 2, 3 (normal x, y, z, offset), data[16 * s + 4 * c + child]
        public fixed Float data[48];
        // Per child: an inner node (>= 0), or a leaf (the complement of the item, with UnifiedBVHAggregate.OpaqueBit set for a primitive that is not a
        // triangle, or the complement of the pair with UnifiedBVHAggregate.PairBit set for a pair of triangles)
        public fixed int ids[4];
        public int count;
    }

    // How the triangles that share an edge are put in one leaf
    public enum UnifiedBVHPairing
    {
        // Every triangle is a leaf
        None,
        // Each triangle merges with its successor in the mesh (the "greedy" discovery of the paper)
        Greedy,
        // Four iterations of locally ordered clustering over the triangles in the order of the Morton code (the "PLOC-based" discovery of the paper)
        Ploc
    }

    public sealed unsafe class UnifiedBVHAggregate : Primitive
    {
        // The leaf of a primitive that is not a triangle that the tree holds, and the leaf of a pair of triangles
        public const int OpaqueBit = 1 << 30;
        public const int PairBit = 1 << 29;
        const int Width = 4;
        const int ChildStride = 12;
        // The slabs are scaled to this length (SLAB_SCALE of the reference), and the narrowest slab has this width (EPS_D_SLAB), the distance
        // under which a ray is taken to be parallel to a slab (EPS_BV_INTERSECT), and the tolerance of the test of the barycentric coordinates
        const double SlabScale = 1e3;
        const double MinimumSlabWidth = 1e-7;
        const double ParallelDistance = 1e-5;
        const double TriangleTolerance = 1.005;
        // The far end of the interval of a slab test is made longer by 1 + 2 gamma(3), as pbrt-v4 does in its box test, for the rounding of the
        // distances to the planes
        static readonly Float FarScale = (Float)(1 + 2 * (3 * (sizeof(Float) == sizeof(float) ? 5.9604644775390625e-8 : 1.1102230246251565e-16)) /
                                                         (1 - 3 * (sizeof(Float) == sizeof(float) ? 5.9604644775390625e-8 : 1.1102230246251565e-16)));
        const int DopSlabs = 32;
        // The types of a pair, the numbers of the reference
        const int LeafTriangle = 0;
        const int LeafButterfly = 1;
        const int LeafParallelogram = 2;
        // The radius and the iterations of the discovery of pairs, the radius of PLOC++ (the values of the reference)
        const int PairRadius = 8;
        const int PairIterations = 4;
        const int PlocRadius = 16;
        const float BigFloat = 1e38f;

        // The counts of the last traversal on the thread (tests of the nodes and of the triangles)
        [ThreadStatic] public static long nodesVisited, slabTests, leafTests, exactTests, exactHits;

        // The normals of the 32 slabs of the k-DOP ("DOP_64" of the reference implementation), unit length
        static readonly double[] dopNx, dopNy, dopNz;

        static UnifiedBVHAggregate()
        {
            double[][] normals = new double[][]
            {
                new double[] { 1.0000000, 0.0000000, 0.0000000 },
                new double[] { 0.0000000, 1.0000000, 0.0000000 },
                new double[] { 0.0000000, 0.0000000, 1.0000000 },
                new double[] { 0.5773500, 0.5773500, 0.5773500 },
                new double[] { 0.5773500, 0.5773500, -0.5773500 },
                new double[] { 0.5773500, -0.5773500, 0.5773500 },
                new double[] { 0.5773500, -0.5773500, -0.5773500 },
                new double[] { 0.8781121, 0.4222081, 0.2250765 },
                new double[] { 0.4189224, 0.9013987, 0.1094726 },
                new double[] { 0.3942707, 0.3350082, 0.8557570 },
                new double[] { 0.6506034, -0.7361511, 0.1865395 },
                new double[] { 0.4086958, -0.9040436, -0.1251910 },
                new double[] { 0.8960515, 0.3126782, -0.3151574 },
                new double[] { 0.6998061, -0.1960467, 0.6869040 },
                new double[] { 0.9188009, -0.0382776, 0.3928610 },
                new double[] { 0.7262040, 0.2162261, 0.6525903 },
                new double[] { 0.5429468, 0.1993937, -0.8157517 },
                new double[] { 0.2861640, -0.7912006, -0.5404736 },
                new double[] { 0.3952306, -0.0781091, 0.9152551 },
                new double[] { 0.0039680, 0.9378997, 0.3468838 },
                new double[] { 0.0101463, 0.6762564, 0.7365965 },
                new double[] { 0.2592854, -0.8995353, 0.3515786 },
                new double[] { 0.0001768, 0.3569931, 0.9341070 },
                new double[] { 0.1543407, -0.6660178, 0.7297938 },
                new double[] { 0.9061446, -0.3975331, 0.1444632 },
                new double[] { 0.4407558, -0.2489748, -0.8624070 },
                new double[] { 0.2349309, 0.8781776, -0.4166673 },
                new double[] { 0.8643772, -0.4023126, -0.3016564 },
                new double[] { 0.1655813, 0.3981661, -0.9022452 },
                new double[] { 0.7067736, 0.6912504, -0.1504794 },
                new double[] { 0.2925457, 0.7942019, 0.5325980 },
                new double[] { 0.8164847, -0.0584882, -0.5743970 },
            };
            dopNx = new double[DopSlabs];
            dopNy = new double[DopSlabs];
            dopNz = new double[DopSlabs];
            for (int i = 0; i < DopSlabs; ++i)
            {
                double length = Math.Sqrt(normals[i][0] * normals[i][0] + normals[i][1] * normals[i][1] + normals[i][2] * normals[i][2]);
                dopNx[i] = normals[i][0] / length;
                dopNy[i] = normals[i][1] / length;
                dopNz[i] = normals[i][2] / length;
            }
        }

        // ---- the tree ----

        // A pair of triangles: the leaf that holds it in a node (the slabs are in pairSlabs)
        struct PairLeaf
        {
            // The items of the triangles, the first being the one on the face w = 0 of a butterfly (or the half u + v <= 1 of a parallelogram)
            public int first, second;
            public int type;
        }

        Primitive[] primitives;
        // Per item: 0 skipped (a triangle that has no area is never hit), 1 triangle, 2 other primitive
        byte[] itemKind;
        // The vertices of the triangle items, in render space, in the order of the mesh (3 per item)
        Point3f[] triangleVertices;
        // Per triangle item: the mesh, the index of the triangle in it, the indices of the vertices (3 per item)
        TriangleMesh[] itemMesh;
        int[] itemTriangle;
        int[] itemCorner;
        UnifiedBVHNode[] nodes;
        int nodeCount;
        Bounds3f bounds;
        int stackSize;
        // The widening of the slabs for each unit of the sum of the absolute values of the normal (0 unless the slabs are conservative)
        double slabSlack;

        // The pairs and single primitives that the binary tree is made from (build only)
        double[] itemMin, itemMax;
        int clusterCount;
        int[] clusterFirst, clusterSecond, clusterPair;
        double[] clusterBox;
        PairLeaf[] pairs;
        Float[] pairSlabs;
        int pairCount;
        // How many pairs of each kind the tree has
        public int ParallelogramCount, ButterflyCount;

        // The binary tree that the wide tree is made from (build only); the leaves are the clusters, the numbers of its nodes 0 ... clusterCount - 1
        int[] binaryLeft, binaryRight, binaryItem;
        double[] binaryBox, binaryArea;
        int binaryRoot;
        int binaryDepth;
        int wideDepth;

        // With conservativeSlabs the slabs are made wider by the rounding error of Float (see EncodeSlab); the reference does not
        public UnifiedBVHAggregate(List<Primitive> prims, UnifiedBVHPairing pairing, bool conservativeSlabs = false)
        {
            primitives = prims.ToArray();
            int count = primitives.Length;
            itemKind = new byte[count];
            triangleVertices = new Point3f[3 * count];
            itemMesh = new TriangleMesh[count];
            itemTriangle = new int[count];
            itemCorner = new int[3 * count];
            itemMin = new double[3 * count];
            itemMax = new double[3 * count];
            int active = 0;
            double[] allMin = new double[] { double.PositiveInfinity, double.PositiveInfinity, double.PositiveInfinity };
            double[] allMax = new double[] { double.NegativeInfinity, double.NegativeInfinity, double.NegativeInfinity };
            for (int i = 0; i < count; ++i)
            {
                if (primitives[i].TryGetUnifiedTriangle(out TriangleMesh mesh, out int triangleIndex))
                {
                    Point3f p0 = mesh.p[mesh.vertexIndices[3 * triangleIndex]];
                    Point3f p1 = mesh.p[mesh.vertexIndices[3 * triangleIndex + 1]];
                    Point3f p2 = mesh.p[mesh.vertexIndices[3 * triangleIndex + 2]];
                    if (pbrt.LengthSquared(pbrt.Cross(p2 - p0, p1 - p0)) == 0)
                    {
                        // pbrt-v4's triangle test returns no intersection for it
                        itemKind[i] = 0;
                        continue;
                    }
                    itemKind[i] = 1;
                    itemMesh[i] = mesh;
                    itemTriangle[i] = triangleIndex;
                    itemCorner[3 * i] = mesh.vertexIndices[3 * triangleIndex];
                    itemCorner[3 * i + 1] = mesh.vertexIndices[3 * triangleIndex + 1];
                    itemCorner[3 * i + 2] = mesh.vertexIndices[3 * triangleIndex + 2];
                    triangleVertices[3 * i] = p0;
                    triangleVertices[3 * i + 1] = p1;
                    triangleVertices[3 * i + 2] = p2;
                    for (int axis = 0; axis < 3; ++axis)
                    {
                        itemMin[3 * i + axis] = Math.Min((double)p0[axis], Math.Min((double)p1[axis], (double)p2[axis]));
                        itemMax[3 * i + axis] = Math.Max((double)p0[axis], Math.Max((double)p1[axis], (double)p2[axis]));
                    }
                }
                else
                {
                    Bounds3f box = primitives[i].Bounds();
                    itemKind[i] = 2;
                    for (int axis = 0; axis < 3; ++axis)
                    {
                        itemMin[3 * i + axis] = box.pMin[axis];
                        itemMax[3 * i + axis] = box.pMax[axis];
                    }
                    if (!(itemMin[3 * i] <= itemMax[3 * i]) || double.IsInfinity(itemMin[3 * i]) || double.IsInfinity(itemMax[3 * i]) ||
                        !(itemMin[3 * i + 1] <= itemMax[3 * i + 1]) || !(itemMin[3 * i + 2] <= itemMax[3 * i + 2]))
                    {
                        throw new InvalidOperationException("UnifiedBVHAggregate: a primitive has no finite bounds");
                    }
                }
                ++active;
                for (int axis = 0; axis < 3; ++axis)
                {
                    allMin[axis] = Math.Min(allMin[axis], itemMin[3 * i + axis]);
                    allMax[axis] = Math.Max(allMax[axis], itemMax[3 * i + axis]);
                }
            }
            if (active == 0)
            {
                bounds = new Bounds3f();
                return;
            }

            bounds = new Bounds3f(new Point3f(RoundDown(allMin[0]), RoundDown(allMin[1]), RoundDown(allMin[2])),
                                  new Point3f(RoundUp(allMax[0]), RoundUp(allMax[1]), RoundUp(allMax[2])));

            if (conservativeSlabs)
            {
                double magnitude = 0;
                for (int axis = 0; axis < 3; ++axis)
                {
                    magnitude = Math.Max(magnitude, Math.Max(Math.Abs(allMin[axis]), Math.Abs(allMax[axis])));
                }
                double epsilonFloat = sizeof(Float) == sizeof(float) ? 5.9604644775390625e-8 : 1.1102230246251565e-16;
                slabSlack = 16 * epsilonFloat * magnitude;
            }
            BuildClusters(pairing, active, allMin, allMax);
            BuildBinary();
            nodes = new UnifiedBVHNode[Math.Max(1, clusterCount)];
            nodeCount = 0;
            int rootIndex = BuildWide(binaryRoot, new double[64 * (binaryDepth + 3)], 1);
            if (rootIndex != 0)
            {
                throw new InvalidOperationException("UnifiedBVHAggregate: the root is not the first node");
            }
            stackSize = 3 * (wideDepth + 2) + 8;
            itemMin = itemMax = null;
            itemMesh = null;
            itemTriangle = null;
            itemCorner = null;
            clusterFirst = clusterSecond = clusterPair = null;
            clusterBox = null;
            pairSlabs = null;
            binaryLeft = binaryRight = binaryItem = null;
            binaryBox = binaryArea = null;
        }

        static Float RoundDown(double value)
        {
            Float f = (Float)value;
            if ((double)f > value)
            {
                f = PreviousFloat(f);
            }
            return f;
        }

        static Float RoundUp(double value)
        {
            Float f = (Float)value;
            return (double)f < value ? NextFloat(f) : f;
        }

        static Float NextFloat(Float f)
        {
            if (sizeof(Float) == sizeof(float))
            {
                return (Float)MathF.BitIncrement((float)f);
            }
            return (Float)Math.BitIncrement((double)f);
        }

        static Float PreviousFloat(Float f)
        {
            if (sizeof(Float) == sizeof(float))
            {
                return (Float)MathF.BitDecrement((float)f);
            }
            return (Float)Math.BitDecrement((double)f);
        }

        // ---- the clusters: single primitives and pairs of triangles, in the order of the Morton code ----

        // The Morton code of a point of the box of the scene made a cube (30 bits, 10 for every axis), as the reference does
        static uint MortonPart(uint a)
        {
            uint x = a & 0x000003ff;
            x = (x | x << 16) & 0x30000ff;
            x = (x | x << 8) & 0x0300f00f;
            x = (x | x << 4) & 0x30c30c3;
            x = (x | x << 2) & 0x9249249;
            return x;
        }

        static uint MortonQuantize(double value, double minimum, double scale)
        {
            double q = (value - minimum) * scale * 1023.0;
            if (!(q > 0))
            {
                return 0;
            }
            return q >= 1023.0 ? 1023u : (uint)q;
        }

        // The order of the n boxes (6 numbers each: minimum, maximum) by the Morton code of their centres, equal codes in the order of the boxes
        static int[] MortonOrder(double[] boxes, int n, double[] cubeMinimum, double cubeEdge)
        {
            double scale = 1.0 / Math.Max(cubeEdge, 1e-30);
            ulong[] keys = new ulong[n];
            for (int i = 0; i < n; ++i)
            {
                double cx = 0.5 * (boxes[6 * i] + boxes[6 * i + 3]);
                double cy = 0.5 * (boxes[6 * i + 1] + boxes[6 * i + 4]);
                double cz = 0.5 * (boxes[6 * i + 2] + boxes[6 * i + 5]);
                uint code = MortonPart(MortonQuantize(cx, cubeMinimum[0], scale)) | (MortonPart(MortonQuantize(cy, cubeMinimum[1], scale)) << 1) |
                            (MortonPart(MortonQuantize(cz, cubeMinimum[2], scale)) << 2);
                keys[i] = ((ulong)code << 32) | (uint)i;
            }
            Array.Sort(keys);
            int[] order = new int[n];
            for (int i = 0; i < n; ++i)
            {
                order[i] = (int)(keys[i] & 0xFFFFFFFF);
            }
            return order;
        }

        // The pair of two triangles of one mesh that have two vertices (by index) in common, as triPairByIndices of the reference: 0 if the two are not
        // a pair, else 1 for a butterfly and 2 for a parallelogram. The vertices, if v is not null: v[0..2] the corner of the first that is not shared,
        // v[3..5] and v[6..8] the shared corners in the order of the first, v[9..11] the corner of the second that is not shared.
        int ClassifyPair(int first, int second, double* v)
        {
            if (itemKind[first] != 1 || itemKind[second] != 1 || itemMesh[first] != itemMesh[second])
            {
                return LeafTriangle;
            }
            int a0 = itemCorner[3 * first], a1 = itemCorner[3 * first + 1], a2 = itemCorner[3 * first + 2];
            int b0 = itemCorner[3 * second], b1 = itemCorner[3 * second + 1], b2 = itemCorner[3 * second + 2];
            bool s0 = a0 == b0 || a0 == b1 || a0 == b2;
            bool s1 = a1 == b0 || a1 == b1 || a1 == b2;
            bool s2 = a2 == b0 || a2 == b1 || a2 == b2;
            if ((s0 ? 1 : 0) + (s1 ? 1 : 0) + (s2 ? 1 : 0) != 2)
            {
                return LeafTriangle;
            }
            int apexFirst = !s0 ? 0 : (!s1 ? 1 : 2);
            int sharedX = -1, sharedY = -1;
            for (int k = 0; k < 3; ++k)
            {
                if (k != apexFirst)
                {
                    if (sharedX < 0)
                    {
                        sharedX = k;
                    }
                    else
                    {
                        sharedY = k;
                    }
                }
            }
            int indexX = itemCorner[3 * first + sharedX], indexY = itemCorner[3 * first + sharedY];
            int apexSecond = -1;
            for (int k = 0; k < 3; ++k)
            {
                int b = itemCorner[3 * second + k];
                if (b != indexX && b != indexY)
                {
                    apexSecond = k;
                }
            }
            if (apexSecond < 0)
            {
                return LeafTriangle;
            }
            Point3f p0 = triangleVertices[3 * first + apexFirst];
            Point3f p1 = triangleVertices[3 * first + sharedX];
            Point3f p2 = triangleVertices[3 * first + sharedY];
            Point3f p3 = triangleVertices[3 * second + apexSecond];
            double e0x = (double)p0.x - p1.x, e0y = (double)p0.y - p1.y, e0z = (double)p0.z - p1.z;
            double e1x = (double)p2.x - p1.x, e1y = (double)p2.y - p1.y, e1z = (double)p2.z - p1.z;
            double e2x = (double)p3.x - p1.x, e2y = (double)p3.y - p1.y, e2z = (double)p3.z - p1.z;
            double c0x = e0y * e1z - e0z * e1y, c0y = e0z * e1x - e0x * e1z, c0z = e0x * e1y - e0y * e1x;
            double c1x = e2y * e1z - e2z * e1y, c1y = e2z * e1x - e2x * e1z, c1z = e2x * e1y - e2y * e1x;
            double l0 = Math.Sqrt(c0x * c0x + c0y * c0y + c0z * c0z), l1 = Math.Sqrt(c1x * c1x + c1y * c1y + c1z * c1z);
            double test = Math.Abs((c0x * c1x + c0y * c1y + c0z * c1z) / (l0 * l1));
            int type;
            if (test > 0.9999)
            {
                // coplanar: a parallelogram if the pair is symmetric over the middle of the shared edge, else two triangles
                double mx = 0.5 * ((double)p1.x + p2.x) - 0.5 * ((double)p0.x + p3.x);
                double my = 0.5 * ((double)p1.y + p2.y) - 0.5 * ((double)p0.y + p3.y);
                double mz = 0.5 * ((double)p1.z + p2.z) - 0.5 * ((double)p0.z + p3.z);
                type = Math.Sqrt(mx * mx + my * my + mz * mz) < 1e-4 ? LeafParallelogram : LeafTriangle;
            }
            else
            {
                type = LeafButterfly;
            }
            if (type != LeafTriangle && v != null)
            {
                v[0] = p0.x; v[1] = p0.y; v[2] = p0.z;
                v[3] = p1.x; v[4] = p1.y; v[5] = p1.z;
                v[6] = p2.x; v[7] = p2.y; v[8] = p2.z;
                v[9] = p3.x; v[10] = p3.y; v[11] = p3.z;
            }
            return type;
        }

        // The clusters of the tree, in the order of their Morton code (the pairs are made of the triangles in the order that the pairing wants)
        void BuildClusters(UnifiedBVHPairing pairing, int active, double[] allMin, double[] allMax)
        {
            double cubeEdge = Math.Max(Math.Max(allMax[0] - allMin[0], allMax[1] - allMin[1]), allMax[2] - allMin[2]);
            double[] cubeMinimum = new double[] { allMin[0], allMin[1], allMin[2] };
            int[] activeItems = new int[active];
            double[] boxes = new double[6 * active];
            int next = 0;
            for (int i = 0; i < itemKind.Length; ++i)
            {
                if (itemKind[i] != 0)
                {
                    activeItems[next] = i;
                    for (int a = 0; a < 3; ++a)
                    {
                        boxes[6 * next + a] = itemMin[3 * i + a];
                        boxes[6 * next + 3 + a] = itemMax[3 * i + a];
                    }
                    ++next;
                }
            }

            // The members of the clusters, in order: first item, second item (-1 for a single primitive), type
            int[] memberFirst = new int[active];
            int[] memberSecond = new int[active];
            int[] memberType = new int[active];
            int members = 0;
            if (pairing == UnifiedBVHPairing.Greedy)
            {
                // Each triangle merges with its successor in the mesh, from the first to the last
                bool[] consumed = new bool[active];
                for (int k = 0; k < active; ++k)
                {
                    if (consumed[k])
                    {
                        continue;
                    }
                    int first = activeItems[k];
                    int type = LeafTriangle;
                    if (k + 1 < active)
                    {
                        int second = activeItems[k + 1];
                        if (itemKind[first] == 1 && itemKind[second] == 1 && itemMesh[first] == itemMesh[second] &&
                            itemTriangle[second] == itemTriangle[first] + 1)
                        {
                            type = ClassifyPair(first, second, null);
                        }
                    }
                    memberFirst[members] = first;
                    memberSecond[members] = type != LeafTriangle ? activeItems[k + 1] : -1;
                    memberType[members] = type;
                    ++members;
                    if (type != LeafTriangle)
                    {
                        consumed[k + 1] = true;
                    }
                }
            }
            else
            {
                int[] sorted = MortonOrder(boxes, active, cubeMinimum, cubeEdge);
                int[] list = new int[active];
                for (int k = 0; k < active; ++k)
                {
                    list[k] = activeItems[sorted[k]];
                }
                int[] partner = new int[itemKind.Length];
                int[] partnerType = new int[itemKind.Length];
                for (int i = 0; i < partner.Length; ++i)
                {
                    partner[i] = -1;
                }
                if (pairing == UnifiedBVHPairing.Ploc)
                {
                    DiscoverPairsPloc(list, partner, partnerType);
                }
                bool[] consumedItem = new bool[itemKind.Length];
                for (int k = 0; k < active; ++k)
                {
                    if (partner[list[k]] >= 0)
                    {
                        consumedItem[partner[list[k]]] = true;
                    }
                }
                for (int k = 0; k < active; ++k)
                {
                    int item = list[k];
                    if (consumedItem[item])
                    {
                        // the second triangle of a pair: it is in the cluster of the first
                        continue;
                    }
                    memberFirst[members] = item;
                    memberSecond[members] = partner[item];
                    memberType[members] = partner[item] >= 0 ? partnerType[item] : LeafTriangle;
                    ++members;
                }
            }

            // The boxes of the clusters, and for the greedy pairs the order of the Morton code of them
            double[] memberBox = new double[6 * members];
            for (int m = 0; m < members; ++m)
            {
                for (int a = 0; a < 3; ++a)
                {
                    double lo = itemMin[3 * memberFirst[m] + a], hi = itemMax[3 * memberFirst[m] + a];
                    if (memberSecond[m] >= 0)
                    {
                        lo = Math.Min(lo, itemMin[3 * memberSecond[m] + a]);
                        hi = Math.Max(hi, itemMax[3 * memberSecond[m] + a]);
                    }
                    memberBox[6 * m + a] = lo;
                    memberBox[6 * m + 3 + a] = hi;
                }
            }
            int[] clusterOrder;
            if (pairing == UnifiedBVHPairing.Greedy)
            {
                clusterOrder = MortonOrder(memberBox, members, cubeMinimum, cubeEdge);
            }
            else
            {
                clusterOrder = new int[members];
                for (int m = 0; m < members; ++m)
                {
                    clusterOrder[m] = m;
                }
            }

            clusterCount = members;
            clusterFirst = new int[members];
            clusterSecond = new int[members];
            clusterPair = new int[members];
            clusterBox = new double[6 * members];
            pairs = new PairLeaf[members];
            pairSlabs = new Float[ChildStride * members];
            pairCount = 0;
            for (int c = 0; c < members; ++c)
            {
                int m = clusterOrder[c];
                clusterFirst[c] = memberFirst[m];
                clusterSecond[c] = memberSecond[m];
                for (int e = 0; e < 6; ++e)
                {
                    clusterBox[6 * c + e] = memberBox[6 * m + e];
                }
                if (memberSecond[m] >= 0)
                {
                    int p = pairCount++;
                    clusterPair[c] = p;
                    BuildPairLeaf(p, memberFirst[m], memberSecond[m], memberType[m]);
                    if (memberType[m] == LeafParallelogram)
                    {
                        ++ParallelogramCount;
                    }
                    else
                    {
                        ++ButterflyCount;
                    }
                }
                else
                {
                    clusterPair[c] = -1;
                }
            }
        }

        // The pairs of the PLOC-based discovery (ubvh_ext_ploc_pairs.comp of the reference): four iterations over the list of the triangles in the
        // order of their Morton code. In each, a triangle looks at the 8 triangles after it and the 8 before it; a pair of triangles that share an edge
        // is a candidate, with the area of the box of the two as its distance (a parallelogram counts a quarter of it), and two triangles that are
        // each other's nearest candidate become a pair. The pairs leave the list, and so do the triangles that have no candidate in reach.
        void DiscoverPairsPloc(int[] list, int[] partner, int[] partnerType)
        {
            int count = list.Length;
            int[] current = new int[count];
            Array.Copy(list, current, count);
            ulong[] nearest = new ulong[count];
            int[] next = new int[count];
            for (int iteration = 0; iteration < PairIterations && count > 1; ++iteration)
            {
                for (int i = 0; i < count; ++i)
                {
                    nearest[i] = ulong.MaxValue;
                }
                for (int i = 0; i < count; ++i)
                {
                    int itemI = current[i];
                    for (int radius = 0; radius < PairRadius; ++radius)
                    {
                        int j = i + radius + 1;
                        if (j >= count)
                        {
                            break;
                        }
                        int itemJ = current[j];
                        float distance = BigFloat;
                        int type = ClassifyPair(itemJ, itemI, null);
                        if (type != LeafTriangle)
                        {
                            float dx = (float)(Math.Max(itemMax[3 * itemI], itemMax[3 * itemJ]) - Math.Min(itemMin[3 * itemI], itemMin[3 * itemJ]));
                            float dy = (float)(Math.Max(itemMax[3 * itemI + 1], itemMax[3 * itemJ + 1]) - Math.Min(itemMin[3 * itemI + 1], itemMin[3 * itemJ + 1]));
                            float dz = (float)(Math.Max(itemMax[3 * itemI + 2], itemMax[3 * itemJ + 2]) - Math.Min(itemMin[3 * itemI + 2], itemMin[3 * itemJ + 2]));
                            distance = 2f * (dx * dy + dx * dz + dz * dy);
                            if (type == LeafParallelogram)
                            {
                                distance *= 0.25f;
                            }
                        }
                        ulong high = (ulong)BitConverter.SingleToUInt32Bits(distance) << 32;
                        ulong forI = high | (uint)((j << 2) | type);
                        ulong forJ = high | (uint)((i << 2) | type);
                        nearest[i] = Math.Min(nearest[i], forI);
                        nearest[j] = Math.Min(nearest[j], forJ);
                    }
                }
                int nextCount = 0;
                for (int i = 0; i < count; ++i)
                {
                    ulong value = nearest[i];
                    float distance = BitConverter.UInt32BitsToSingle((uint)(value >> 32));
                    int type = (int)(value & 3);
                    int mine = (int)((uint)value >> 2);
                    bool keep = true;
                    int his = (int)((uint)nearest[mine] >> 2);
                    if (i == his && distance < BigFloat)
                    {
                        if (i < mine)
                        {
                            partner[current[i]] = current[mine];
                            partnerType[current[i]] = type;
                        }
                        keep = false;
                    }
                    if (distance == BigFloat)
                    {
                        // no triangle in reach can merge with it: it is a leaf of its own, and leaves the iterations
                        keep = false;
                    }
                    if (keep)
                    {
                        next[nextCount++] = current[i];
                    }
                }
                int[] swap = current;
                current = next;
                next = swap;
                count = nextCount;
            }
        }

        // ---- the leaves that are pairs ----

        // The slab of the normal n over the distances [dmin, dmax] of two points along it (dSlabEncode of the reference): the normal and the offset
        // scaled so that the width of the slab is SlabScale. With conservative slabs the slab is first made wider at both ends by what Float
        // arithmetic can be wrong by in n . p for the points of the scene (the error of the product and of the rounding of the normal), so that the
        // slab holds the triangle in spite of the rounding of what is stored.
        void EncodeSlab(double nx, double ny, double nz, double dmin, double dmax, Float* slab)
        {
            double slack = slabSlack * (Math.Abs(nx) + Math.Abs(ny) + Math.Abs(nz));
            dmin -= slack;
            dmax += slack;
            double scale = SlabScale / Math.Max(dmax - dmin, MinimumSlabWidth);
            slab[0] = (Float)(nx * scale);
            slab[1] = (Float)(ny * scale);
            slab[2] = (Float)(nz * scale);
            slab[3] = (Float)(dmin * scale);
        }

        // The slab over two distances in any order
        void EncodeSlabOf(double nx, double ny, double nz, double da, double db, Float* slab)
        {
            EncodeSlab(nx, ny, nz, Math.Min(da, db), Math.Max(da, db), slab);
        }

        // The same, widened by MinimumSlabWidth (dSlabEncodeWider of the reference)
        void EncodeSlabWider(double nx, double ny, double nz, double da, double db, Float* slab)
        {
            EncodeSlab(nx, ny, nz, Math.Min(da, db) - MinimumSlabWidth, Math.Max(da, db) + MinimumSlabWidth, slab);
        }

        static void Normalize(ref double x, ref double y, ref double z)
        {
            double length = Math.Sqrt(x * x + y * y + z * z);
            x /= length;
            y /= length;
            z /= length;
        }

        static void CrossProduct(double ax, double ay, double az, double bx, double by, double bz, out double x, out double y, out double z)
        {
            x = ay * bz - az * by;
            y = az * bx - ax * bz;
            z = ax * by - ay * bx;
        }

        // The slabs of a pair of triangles (the leaves of transform_aabb_ubvh_ext_64.comp of the reference), made at the place pairSlabs[12 * pair],
        // and the data of the leaf.
        void BuildPairLeaf(int pair, int first, int second, int type)
        {
            double* w = stackalloc double[12];
            ClassifyPair(first, second, w);
            double v0x = w[0], v0y = w[1], v0z = w[2];
            double v1x = w[3], v1y = w[4], v1z = w[5];
            double v2x = w[6], v2y = w[7], v2z = w[8];
            double v3x = w[9], v3y = w[10], v3z = w[11];
            PairLeaf leaf = new PairLeaf();
            leaf.type = type;
            leaf.first = first;
            leaf.second = second;
            Float* slabs;
            fixed (Float* slabBase = pairSlabs)
            {
                slabs = slabBase + ChildStride * pair;
                double n0x, n0y, n0z, n1x, n1y, n1z, n2x, n2y, n2z;
                if (type == LeafButterfly)
                {
                    double e0x = v0x - v1x, e0y = v0y - v1y, e0z = v0z - v1z;
                    double e1x = v2x - v1x, e1y = v2y - v1y, e1z = v2z - v1z;
                    double e2x = v3x - v1x, e2y = v3y - v1y, e2z = v3z - v1z;
                    CrossProduct(e1x, e1y, e1z, e0x, e0y, e0z, out n2x, out n2y, out n2z);
                    n2x = -n2x;
                    n2y = -n2y;
                    n2z = -n2z;
                    if (e2x * n2x + e2y * n2y + e2z * n2z < 0)
                    {
                        // a concave pair: the triangles change places, as in the reference
                        double tx = v0x, ty = v0y, tz = v0z;
                        v0x = v3x;
                        v0y = v3y;
                        v0z = v3z;
                        v3x = tx;
                        v3y = ty;
                        v3z = tz;
                        e0x = v0x - v1x;
                        e0y = v0y - v1y;
                        e0z = v0z - v1z;
                        e2x = v3x - v1x;
                        e2y = v3y - v1y;
                        e2z = v3z - v1z;
                        CrossProduct(e1x, e1y, e1z, e0x, e0y, e0z, out n2x, out n2y, out n2z);
                        n2x = -n2x;
                        n2y = -n2y;
                        n2z = -n2z;
                        leaf.first = second;
                        leaf.second = first;
                    }
                    CrossProduct(e0x, e0y, e0z, e2x, e2y, e2z, out n1x, out n1y, out n1z);
                    n1x = -n1x;
                    n1y = -n1y;
                    n1z = -n1z;
                    CrossProduct(e2x, e2y, e2z, e1x, e1y, e1z, out n0x, out n0y, out n0z);
                    n0x = -n0x;
                    n0y = -n0y;
                    n0z = -n0z;
                    Normalize(ref n0x, ref n0y, ref n0z);
                    Normalize(ref n1x, ref n1y, ref n1z);
                    Normalize(ref n2x, ref n2y, ref n2z);
                    EncodeSlabWider(n0x, n0y, n0z, n0x * v1x + n0y * v1y + n0z * v1z, n0x * v0x + n0y * v0y + n0z * v0z, slabs);
                    EncodeSlabWider(n1x, n1y, n1z, n1x * v1x + n1y * v1y + n1z * v1z, n1x * v2x + n1y * v2y + n1z * v2z, slabs + 4);
                    EncodeSlabWider(n2x, n2y, n2z, n2x * v1x + n2y * v1y + n2z * v1z, n2x * v3x + n2y * v3y + n2z * v3z, slabs + 8);
                }
                else
                {
                    // A parallelogram: the first triangle is v0, v1, v2; the second is the rest of the box
                    double e0x = v1x - v0x, e0y = v1y - v0y, e0z = v1z - v0z;
                    double e1x = v2x - v0x, e1y = v2y - v0y, e1z = v2z - v0z;
                    CrossProduct(e0x, e0y, e0z, e1x, e1y, e1z, out n2x, out n2y, out n2z);
                    Normalize(ref n2x, ref n2y, ref n2z);
                    CrossProduct(n2x, n2y, n2z, e0x, e0y, e0z, out n1x, out n1y, out n1z);
                    Normalize(ref n1x, ref n1y, ref n1z);
                    CrossProduct(e1x, e1y, e1z, n2x, n2y, n2z, out n0x, out n0y, out n0z);
                    Normalize(ref n0x, ref n0y, ref n0z);
                    EncodeSlabOf(n0x, n0y, n0z, n0x * v0x + n0y * v0y + n0z * v0z, n0x * v1x + n0y * v1y + n0z * v1z, slabs);
                    EncodeSlabOf(n1x, n1y, n1z, n1x * v0x + n1y * v0y + n1z * v0z, n1x * v2x + n1y * v2y + n1z * v2z, slabs + 4);
                    double plane = n2x * v0x + n2y * v0y + n2z * v0z;
                    EncodeSlabOf(n2x, n2y, n2z, plane, plane, slabs + 8);
                }
            }
            pairs[pair] = leaf;
        }

        // ---- the binary tree: PLOC++ over the clusters ----

        static float MergedArea(double[] box, int a, int b)
        {
            float dx = (float)(Math.Max(box[6 * a + 3], box[6 * b + 3]) - Math.Min(box[6 * a], box[6 * b]));
            float dy = (float)(Math.Max(box[6 * a + 4], box[6 * b + 4]) - Math.Min(box[6 * a + 1], box[6 * b + 1]));
            float dz = (float)(Math.Max(box[6 * a + 5], box[6 * b + 5]) - Math.Min(box[6 * a + 2], box[6 * b + 2]));
            return 2f * (dx * dy + dx * dz + dz * dy);
        }

        // The binary tree of the clusters by parallel locally-ordered clustering (PLOC++, plocpp_aabb_PLOCpp.comp of the reference): in every
        // iteration each cluster finds the one of the 16 before it and the 16 after it that makes the box of the least surface with it, and two
        // clusters that find each other merge. The merged cluster takes the place of the first of the two.
        void BuildBinary()
        {
            int capacity = 2 * clusterCount;
            binaryLeft = new int[capacity];
            binaryRight = new int[capacity];
            binaryItem = new int[capacity];
            binaryBox = new double[6 * capacity];
            binaryArea = new double[capacity];
            int[] depth = new int[capacity];
            for (int i = 0; i < clusterCount; ++i)
            {
                binaryItem[i] = i;
                binaryLeft[i] = binaryRight[i] = -1;
                for (int e = 0; e < 6; ++e)
                {
                    binaryBox[6 * i + e] = clusterBox[6 * i + e];
                }
                depth[i] = 1;
            }
            int[] list = new int[clusterCount];
            int[] listNext = new int[clusterCount];
            ulong[] nearest = new ulong[clusterCount];
            for (int i = 0; i < clusterCount; ++i)
            {
                list[i] = i;
            }
            int count = clusterCount;
            int nextNode = clusterCount;
            while (count > 1)
            {
                for (int i = 0; i < count; ++i)
                {
                    nearest[i] = ulong.MaxValue;
                }
                for (int i = 0; i < count; ++i)
                {
                    for (int radius = 0; radius < PlocRadius; ++radius)
                    {
                        int j = i + radius + 1;
                        if (j >= count)
                        {
                            break;
                        }
                        ulong high = (ulong)BitConverter.SingleToUInt32Bits(MergedArea(binaryBox, list[i], list[j])) << 32;
                        nearest[i] = Math.Min(nearest[i], high | (uint)j);
                        nearest[j] = Math.Min(nearest[j], high | (uint)i);
                    }
                }
                int nextCount = 0;
                for (int i = 0; i < count; ++i)
                {
                    int mine = (int)(uint)nearest[i];
                    int his = (int)(uint)nearest[mine];
                    if (i == his)
                    {
                        if (i < mine)
                        {
                            int node = nextNode++;
                            int left = list[i], right = list[mine];
                            binaryItem[node] = -1;
                            binaryLeft[node] = left;
                            binaryRight[node] = right;
                            for (int a = 0; a < 3; ++a)
                            {
                                binaryBox[6 * node + a] = Math.Min(binaryBox[6 * left + a], binaryBox[6 * right + a]);
                                binaryBox[6 * node + 3 + a] = Math.Max(binaryBox[6 * left + 3 + a], binaryBox[6 * right + 3 + a]);
                            }
                            depth[node] = 1 + Math.Max(depth[left], depth[right]);
                            listNext[nextCount++] = node;
                        }
                    }
                    else
                    {
                        listNext[nextCount++] = list[i];
                    }
                }
                int[] swap = list;
                list = listNext;
                listNext = swap;
                count = nextCount;
            }
            binaryRoot = list[0];
            binaryDepth = depth[binaryRoot];
        }

        // ---- the wide tree ----

        // The index of the wide node made from the interior binary node, with the encoded slabs of its children: the child of the largest area of the
        // SOBB is opened until there are 4 children, or none of them is an interior node, as rearrange_bvh4_ubvh_ext.comp of the reference does; the
        // leaves are first in the node
        int BuildWide(int root, double[] scratch, int depth)
        {
            wideDepth = Math.Max(wideDepth, depth);
            if (depth == 1)
            {
                // the areas of the SOBBs of the interior nodes, from the k-DOPs
                if (binaryItem[root] < 0)
                {
                    ComputeDop(root, scratch, 0, true);
                }
            }
            int* kids = stackalloc int[Width];
            double* areas = stackalloc double[Width];
            int kidCount;
            if (binaryItem[root] >= 0)
            {
                // The tree is one cluster: one node with one leaf
                kids[0] = root;
                kidCount = 1;
            }
            else
            {
                kids[0] = root;
                areas[0] = -1;
                kidCount = 1;
                int replace = 0;
                double largest = 1;
                while (true)
                {
                    if (kidCount < Width && largest > 0)
                    {
                        int opened = kids[replace];
                        areas[replace] = -1;
                        kids[replace] = binaryLeft[opened];
                        kids[kidCount++] = binaryRight[opened];
                        largest = 0;
                        replace = -1;
                    }
                    else
                    {
                        break;
                    }
                    for (int k = 0; k < kidCount; ++k)
                    {
                        if (binaryItem[kids[k]] >= 0)
                        {
                            areas[k] = 0;
                        }
                        else if (areas[k] <= 0)
                        {
                            areas[k] = binaryArea[kids[k]];
                        }
                        if (areas[k] > largest)
                        {
                            largest = areas[k];
                            replace = k;
                        }
                    }
                }
            }

            int index = nodeCount++;
            nodes[index].count = kidCount;
            // (the children that are not there are not tested: the traversal masks them by the count)
            Float* slabs = stackalloc Float[ChildStride];
            // The leaves are put first, then the interior nodes
            int place = 0;
            for (int pass = 0; pass < 2; ++pass)
            {
                for (int k = 0; k < kidCount; ++k)
                {
                    int kid = kids[k];
                    bool inner = binaryItem[kid] < 0;
                    if (inner != (pass == 1))
                    {
                        continue;
                    }
                    int id = 0;
                    if (!inner)
                    {
                        LeafSlabs(binaryItem[kid], slabs, out id);
                    }
                    else
                    {
                        ComputeDop(kid, scratch, 0, false);
                        FitSlabs(scratch, 0, slabs);
                    }
                    for (int e = 0; e < 12; ++e)
                    {
                        nodes[index].data[4 * e + place] = slabs[e];
                    }
                    if (inner)
                    {
                        nodes[index].ids[place] = BuildWide(kid, scratch, depth + 1);
                    }
                    else
                    {
                        nodes[index].ids[place] = id;
                    }
                    ++place;
                }
            }
            return index;
        }

        // The slabs and the id of the leaf of a cluster
        void LeafSlabs(int cluster, Float* slabs, out int id)
        {
            int first = clusterFirst[cluster];
            if (clusterSecond[cluster] >= 0)
            {
                int pair = clusterPair[cluster];
                for (int e = 0; e < ChildStride; ++e)
                {
                    slabs[e] = pairSlabs[ChildStride * pair + e];
                }
                id = ~(PairBit | pair);
            }
            else if (itemKind[first] == 1)
            {
                TriangleSlabs(first, slabs);
                id = ~first;
            }
            else
            {
                BoxSlabs(first, slabs);
                id = ~(first | OpaqueBit);
            }
        }

        // ---- the encoding of the slabs ----

        // The slabs of the bounding box of a primitive that is not a triangle
        void BoxSlabs(int item, Float* slabs)
        {
            EncodeSlab(1, 0, 0, itemMin[3 * item], itemMax[3 * item], slabs);
            EncodeSlab(0, 1, 0, itemMin[3 * item + 1], itemMax[3 * item + 1], slabs + 4);
            EncodeSlab(0, 0, 1, itemMin[3 * item + 2], itemMax[3 * item + 2], slabs + 8);
        }

        // The slabs of a triangle (the leaves of transform_aabb_ubvh_ext_64.comp of the reference): u is 1 at the first vertex and 0 on the opposite
        // edge, v is 1 at the second vertex and 0 on the edge of the first and third, so that the triangle is u, v >= 0 and u + v <= 1; and the
        // plane of the triangle
        void TriangleSlabs(int item, Float* slabs)
        {
            Point3f q0 = triangleVertices[3 * item], q1 = triangleVertices[3 * item + 1], q2 = triangleVertices[3 * item + 2];
            double v0x = q0.x, v0y = q0.y, v0z = q0.z;
            double v1x = q1.x, v1y = q1.y, v1z = q1.z;
            double v2x = q2.x, v2y = q2.y, v2z = q2.z;
            double e0x = v1x - v2x, e0y = v1y - v2y, e0z = v1z - v2z;
            double e1x = v2x - v0x, e1y = v2y - v0y, e1z = v2z - v0z;
            CrossProduct(e0x, e0y, e0z, e1x, e1y, e1z, out double n2x, out double n2y, out double n2z);
            Normalize(ref n2x, ref n2y, ref n2z);
            CrossProduct(e0x, e0y, e0z, n2x, n2y, n2z, out double n0x, out double n0y, out double n0z);
            Normalize(ref n0x, ref n0y, ref n0z);
            CrossProduct(e1x, e1y, e1z, n2x, n2y, n2z, out double n1x, out double n1y, out double n1z);
            Normalize(ref n1x, ref n1y, ref n1z);
            EncodeSlabOf(n0x, n0y, n0z, n0x * v0x + n0y * v0y + n0z * v0z, n0x * v2x + n0y * v2y + n0z * v2z, slabs);
            EncodeSlabOf(n1x, n1y, n1z, n1x * v0x + n1y * v0y + n1z * v0z, n1x * v1x + n1y * v1y + n1z * v1z, slabs + 4);
            double plane = n2x * v0x + n2y * v0y + n2z * v0z;
            EncodeSlabOf(n2x, n2y, n2z, plane, plane, slabs + 8);
        }

        // The k-DOP of an item: 32 minima, then 32 maxima, of the distances along the normals, relative to the centre
        void ItemDop(int item, double[] dop, int offset)
        {
            if (itemKind[item] == 1)
            {
                Point3f q0 = triangleVertices[3 * item], q1 = triangleVertices[3 * item + 1], q2 = triangleVertices[3 * item + 2];
                double ax = q0.x, ay = q0.y, az = q0.z;
                double bx = q1.x, by = q1.y, bz = q1.z;
                double cx = q2.x, cy = q2.y, cz = q2.z;
                for (int s = 0; s < DopSlabs; ++s)
                {
                    double d0 = dopNx[s] * ax + dopNy[s] * ay + dopNz[s] * az;
                    double d1 = dopNx[s] * bx + dopNy[s] * by + dopNz[s] * bz;
                    double d2 = dopNx[s] * cx + dopNy[s] * cy + dopNz[s] * cz;
                    dop[offset + s] = Math.Min(d0, Math.Min(d1, d2));
                    dop[offset + DopSlabs + s] = Math.Max(d0, Math.Max(d1, d2));
                }
            }
            else
            {
                for (int s = 0; s < DopSlabs; ++s)
                {
                    double lo = double.PositiveInfinity, hi = double.NegativeInfinity;
                    for (int corner = 0; corner < 8; ++corner)
                    {
                        double x = ((corner & 1) != 0 ? itemMax[3 * item] : itemMin[3 * item]);
                        double y = ((corner & 2) != 0 ? itemMax[3 * item + 1] : itemMin[3 * item + 1]);
                        double z = ((corner & 4) != 0 ? itemMax[3 * item + 2] : itemMin[3 * item + 2]);
                        double d = dopNx[s] * x + dopNy[s] * y + dopNz[s] * z;
                        lo = Math.Min(lo, d);
                        hi = Math.Max(hi, d);
                    }
                    dop[offset + s] = lo;
                    dop[offset + DopSlabs + s] = hi;
                }
            }
        }

        // The k-DOP of the items below a binary node, at dop[offset ...]; the scratch above it is used by the children. With recordArea the area
        // of the SOBB of the k-DOP of every interior node is kept, to open the nodes by it.
        void ComputeDop(int binaryNode, double[] dop, int offset, bool recordArea)
        {
            if (binaryItem[binaryNode] >= 0)
            {
                int cluster = binaryItem[binaryNode];
                ItemDop(clusterFirst[cluster], dop, offset);
                if (clusterSecond[cluster] >= 0)
                {
                    ItemDop(clusterSecond[cluster], dop, offset + 2 * DopSlabs);
                    for (int s = 0; s < DopSlabs; ++s)
                    {
                        dop[offset + s] = Math.Min(dop[offset + s], dop[offset + 2 * DopSlabs + s]);
                        dop[offset + DopSlabs + s] = Math.Max(dop[offset + DopSlabs + s], dop[offset + 3 * DopSlabs + s]);
                    }
                }
                return;
            }
            ComputeDop(binaryLeft[binaryNode], dop, offset, recordArea);
            ComputeDop(binaryRight[binaryNode], dop, offset + 2 * DopSlabs, recordArea);
            for (int s = 0; s < DopSlabs; ++s)
            {
                dop[offset + s] = Math.Min(dop[offset + s], dop[offset + 2 * DopSlabs + s]);
                dop[offset + DopSlabs + s] = Math.Max(dop[offset + DopSlabs + s], dop[offset + 3 * DopSlabs + s]);
            }
            if (recordArea)
            {
                binaryArea[binaryNode] = FitSobb(dop, offset, out int i, out int j, out int k);
            }
        }

        // The skewed oriented bounding box of the k-DOP at dop[offset ...]: FitSOBB_k2 of the reference implementation. The first slab is the thinnest
        // of the k-DOP; the other two make the parallelepiped of the least surface with it. Returns that surface (0 if there is none).
        double FitSobb(double[] dop, int offset, out int besti, out int bestj, out int bestk)
        {
            double* d = stackalloc double[DopSlabs];
            besti = 0;
            for (int s = 0; s < DopSlabs; ++s)
            {
                d[s] = dop[offset + DopSlabs + s] - dop[offset + s];
                if (d[s] < d[besti])
                {
                    besti = s;
                }
            }
            bestj = (besti == 0) ? 1 : 0;
            bestk = 0;
            while (bestk == besti || bestk == bestj)
            {
                ++bestk;
            }
            double bestArea = double.PositiveInfinity;
            double n1x = dopNx[besti], n1y = dopNy[besti], n1z = dopNz[besti];
            for (int j = 0; j < DopSlabs; ++j)
            {
                if (j == besti)
                {
                    continue;
                }
                double detX = n1y * dopNz[j] - n1z * dopNy[j];
                double detY = n1z * dopNx[j] - n1x * dopNz[j];
                double detZ = n1x * dopNy[j] - n1y * dopNx[j];
                double a1 = d[besti] * d[j];
                double a2 = d[besti] + d[j];
                for (int k = 0; k < DopSlabs; ++k)
                {
                    if (k == besti || k == j)
                    {
                        continue;
                    }
                    double det = Math.Abs(detX * dopNx[k] + detY * dopNy[k] + detZ * dopNz[k]);
                    double area = 2 * Math.Abs(a1 + d[k] * a2) / det;
                    if (area < bestArea)
                    {
                        bestArea = area;
                        bestk = k;
                        bestj = j;
                    }
                }
            }
            // The area of the encoded box (the widths of the slabs are not less than the floor of EncodeSlab)
            double floor = MinimumSlabWidth;
            double wi = Math.Max(d[besti], floor), wj = Math.Max(d[bestj], floor), wk = Math.Max(d[bestk], floor);
            double cdx = dopNy[bestj] * dopNz[bestk] - dopNz[bestj] * dopNy[bestk];
            double cdy = dopNz[bestj] * dopNx[bestk] - dopNx[bestj] * dopNz[bestk];
            double cdz = dopNx[bestj] * dopNy[bestk] - dopNy[bestj] * dopNx[bestk];
            double determinant = Math.Abs(n1x * cdx + n1y * cdy + n1z * cdz);
            double result = 2 * (wi * wj + wi * wk + wj * wk) / determinant;
            return double.IsFinite(result) ? result : 0;
        }

        // The slabs of the skewed oriented bounding box of the k-DOP
        void FitSlabs(double[] dop, int offset, Float* slabs)
        {
            FitSobb(dop, offset, out int besti, out int bestj, out int bestk);
            EncodeSlab(dopNx[besti], dopNy[besti], dopNz[besti], dop[offset + besti], dop[offset + DopSlabs + besti], slabs);
            EncodeSlab(dopNx[bestj], dopNy[bestj], dopNz[bestj], dop[offset + bestj], dop[offset + DopSlabs + bestj], slabs + 4);
            EncodeSlab(dopNx[bestk], dopNy[bestk], dopNz[bestk], dop[offset + bestk], dop[offset + DopSlabs + bestk], slabs + 8);
        }

        // ---- traversal ----

        // The test of the ray against the slabs of the children of a node, a vector of children at a time, as dSlabIntersect of the reference does it:
        // the ray (ox, oy, oz) + t (dx, dy, dz) enters the slab at the smaller of the two distances to its planes and leaves at the larger, and it is in the
        // SOBB for the t of the interval from the largest entry (and 0) to the smallest exit (and the limit). Returns the bits of the children whose
        // interval is not empty, and in "nearest" the entry of every child.
        static uint SlabLanes(Float* data, int offset, Vector128<Float> ox, Vector128<Float> oy, Vector128<Float> oz, Vector128<Float> dx,
                              Vector128<Float> dy, Vector128<Float> dz, Vector128<Float> limit, out Vector128<Float> nearest)
        {
            Vector128<Float> zero = Vector128<Float>.Zero;
            Vector128<Float> epsilon = Vector128.Create((Float)ParallelDistance);
            Vector128<Float> negativeEpsilon = Vector128.Create((Float)(-ParallelDistance));
            Vector128<Float> scale = Vector128.Create((Float)SlabScale);
            Vector128<Float> tNear = zero;
            Vector128<Float> tFar = limit;
            for (int s = 0; s < 3; ++s)
            {
                Vector128<Float> nx = Vector128.Load(data + 16 * s + offset);
                Vector128<Float> ny = Vector128.Load(data + 16 * s + 4 + offset);
                Vector128<Float> nz = Vector128.Load(data + 16 * s + 8 + offset);
                Vector128<Float> w = Vector128.Load(data + 16 * s + 12 + offset);
                Vector128<Float> o = nx * ox + ny * oy + nz * oz;
                Vector128<Float> v = nx * dx + ny * dy + nz * dz;
                Vector128<Float> denominator = Vector128.ConditionalSelect(Vector128.GreaterThan(Vector128.Abs(v), epsilon), v,
                                                                           Vector128.ConditionalSelect(Vector128.LessThan(v, zero), negativeEpsilon, epsilon));
                Vector128<Float> a = (w - o) / denominator;
                Vector128<Float> b = (w + scale - o) / denominator;
                tNear = Vector128.Max(tNear, Vector128.Min(a, b));
                tFar = Vector128.Min(tFar, Vector128.Max(a, b));
            }
            nearest = tNear;
            return Vector128.GreaterThanOrEqual(tFar * Vector128.Create(FarScale), tNear).ExtractMostSignificantBits();
        }

        // The two distances at which the ray meets the planes of the slab s of a child
        static void SlabDistances(Float* data, int child, int s, Float ox, Float oy, Float oz, Float dx, Float dy, Float dz, out Float a, out Float b)
        {
            Float nx = data[16 * s + child], ny = data[16 * s + 4 + child], nz = data[16 * s + 8 + child], w = data[16 * s + 12 + child];
            Float o = nx * ox + ny * oy + nz * oz;
            Float v = nx * dx + ny * dy + nz * dz;
            Float denominator = Math.Abs(v) > (Float)ParallelDistance ? v : (v < 0 ? (Float)(-ParallelDistance) : (Float)ParallelDistance);
            a = (w - o) / denominator;
            b = (w + (Float)SlabScale - o) / denominator;
        }

        // The coordinates u, v, w of the point of the ray at t in the SOBB of a child, the one of the face the point is on (the slab whose interval
        // limit it is) rounded, as the reference does to drop the error of the projection
        static void SobbCoordinates(Float* data, int child, Float ox, Float oy, Float oz, Float dx, Float dy, Float dz, Float t, Float limit0, Float limit1,
                                    Float limit2, out Float u, out Float v, out Float w)
        {
            Float px = ox + t * dx, py = oy + t * dy, pz = oz + t * dz;
            Float inverse = (Float)(1 / SlabScale);
            u = (px * data[child] + py * data[4 + child] + pz * data[8 + child] - data[12 + child]) * inverse;
            v = (px * data[16 + child] + py * data[20 + child] + pz * data[24 + child] - data[28 + child]) * inverse;
            w = (px * data[32 + child] + py * data[36 + child] + pz * data[40 + child] - data[44 + child]) * inverse;
            if (t == limit0)
            {
                u = (Float)Math.Round((double)u);
            }
            if (t == limit1)
            {
                v = (Float)Math.Round((double)v);
            }
            if (t == limit2)
            {
                w = (Float)Math.Round((double)w);
            }
        }

        // The leaf test of the reference: which triangles of the leaf (bit 1 the first, bit 2 the second, 0 none) the ray can be on, from the point
        // where it enters the SOBB, and for a butterfly, if that is on neither of its faces, from the point where it leaves it. (Where the point of a
        // parallelogram is within the tolerance of the diagonal both are chosen: the reference takes the first, and takes the distance of the point
        // of the SOBB; here the triangle that is chosen is intersected exactly, so it is not left to the tolerance which of the two is hit.)
        static int ChooseTriangle(Float* data, int child, Float ox, Float oy, Float oz, Float dx, Float dy, Float dz, Float limit, int type)
        {
            SlabDistances(data, child, 0, ox, oy, oz, dx, dy, dz, out Float a0, out Float b0);
            SlabDistances(data, child, 1, ox, oy, oz, dx, dy, dz, out Float a1, out Float b1);
            SlabDistances(data, child, 2, ox, oy, oz, dx, dy, dz, out Float a2, out Float b2);
            Float near0 = Math.Min(a0, b0), near1 = Math.Min(a1, b1), near2 = Math.Min(a2, b2);
            Float far0 = Math.Max(a0, b0), far1 = Math.Max(a1, b1), far2 = Math.Max(a2, b2);
            Float tNear = Math.Max(Math.Max(near0, near1), Math.Max(near2, (Float)0));
            Float tFar = Math.Min(Math.Min(far0, far1), Math.Min(far2, limit));
            if (!(tFar * FarScale >= tNear))
            {
                return 0;
            }
            Float tolerance = (Float)TriangleTolerance;
            SobbCoordinates(data, child, ox, oy, oz, dx, dy, dz, tNear, near0, near1, near2, out Float u, out Float v, out Float w);
            if (type == LeafTriangle)
            {
                return u + v <= tolerance ? 1 : 0;
            }
            if (type == LeafParallelogram)
            {
                return (u + v <= tolerance ? 1 : 0) | (u + v >= 1 / tolerance ? 2 : 0);
            }
            // The reference takes the one triangle whose face the point is on (the coordinate of the face is exactly 0 once rounded). Here a point
            // within the tolerance of a face (and of the edge that the two faces share) is on it, and the point where the ray leaves the SOBB
            // is looked at as well as the one where it enters: pbrt-v4's test of the triangle is watertight over the two triangles of the pair, but
            // a ray through their shared edge, or just past a face, can be on the face that the point is not on.
            Float faceTolerance = tolerance - 1;
            int chosen = 0;
            if (Math.Abs(w) <= faceTolerance && u + v <= tolerance)
            {
                chosen |= 1;
            }
            if (Math.Abs(u) <= faceTolerance && w + v <= tolerance)
            {
                chosen |= 2;
            }
            SobbCoordinates(data, child, ox, oy, oz, dx, dy, dz, tFar, far0, far1, far2, out u, out v, out w);
            if (Math.Abs(w) <= faceTolerance && u + v <= tolerance)
            {
                chosen |= 1;
            }
            if (Math.Abs(u) <= faceTolerance && w + v <= tolerance)
            {
                chosen |= 2;
            }
            return chosen;
        }

        // The test of one triangle of the tree in pbrt-v4's precision; a hit nearer than the best so far is the best
        bool ExactTriangle(Ray ray, int item, ref Float bestT, ref int hitItem, ref TriangleIntersection hitTriangle,
                           ref pstd.optional<ShapeIntersection> hitOther)
        {
            ++exactTests;
            pstd.optional<TriangleIntersection> exact = pbrt.IntersectTrianglePbrt(ray, bestT, triangleVertices[3 * item], triangleVertices[3 * item + 1],
                                                                                  triangleVertices[3 * item + 2]);
            if (!exact)
            {
                return false;
            }
            ++exactHits;
            hitItem = item;
            hitTriangle = exact.value();
            hitOther = default;
            bestT = exact.value().t;
            return true;
        }

        // The traversal. For a shadow ray, returns at the first hit.
        bool Traverse(Ray ray, Float tMax, bool shadow, out int hitItem, out TriangleIntersection hitTriangle, out pstd.optional<ShapeIntersection> hitOther)
        {
            hitItem = -1;
            hitTriangle = default;
            hitOther = default;
            if (nodes == null || nodeCount == 0)
            {
                return false;
            }
            Float ox = ray.o.x, oy = ray.o.y, oz = ray.o.z;
            Float dx = ray.d.x, dy = ray.d.y, dz = ray.d.z;
            Float bestT = tMax;
            int laneCount = Vector128<Float>.Count;
            Vector128<Float> vox = Vector128.Create(ox), voy = Vector128.Create(oy), voz = Vector128.Create(oz);
            Vector128<Float> vdx = Vector128.Create(dx), vdy = Vector128.Create(dy), vdz = Vector128.Create(dz);

            int* stack = stackalloc int[stackSize];
            Float* stackT = stackalloc Float[stackSize];
            Float* childT = stackalloc Float[Width];
            int* childId = stackalloc int[Width];
            Float* nearest = stackalloc Float[Width];
            stack[0] = 0;
            stackT[0] = 0;
            int top = 1;
            long visited = 0, tests = 0, leaves = 0;
            bool found = false;
            fixed (UnifiedBVHNode* nodeBase = nodes)
            {
                while (top > 0)
                {
                    --top;
                    if (stackT[top] > bestT)
                    {
                        continue;
                    }
                    UnifiedBVHNode* node = nodeBase + stack[top];
                    ++visited;
                    Vector128<Float> vlimit = Vector128.Create(bestT);
                    uint lanes = 0;
                    for (int chunk = 0; chunk < Width; chunk += laneCount)
                    {
                        lanes |= SlabLanes(node->data, chunk, vox, voy, voz, vdx, vdy, vdz, vlimit, out Vector128<Float> nearestLanes) << chunk;
                        nearestLanes.Store(nearest + chunk);
                    }
                    lanes &= (1u << node->count) - 1;
                    tests += node->count;
                    int m = 0;
                    while (lanes != 0)
                    {
                        int c = System.Numerics.BitOperations.TrailingZeroCount(lanes);
                        lanes &= lanes - 1;
                        int id = node->ids[c];
                        if (id >= 0)
                        {
                            childT[m] = nearest[c];
                            childId[m] = id;
                            ++m;
                            continue;
                        }
                        int item = ~id;
                        if ((item & OpaqueBit) != 0)
                        {
                            item &= ~OpaqueBit;
                            if (shadow)
                            {
                                if (primitives[item].IntersectP(ray, bestT))
                                {
                                    found = true;
                                    break;
                                }
                                continue;
                            }
                            pstd.optional<ShapeIntersection> other = primitives[item].Intersect(ray, bestT);
                            if (other)
                            {
                                found = true;
                                hitItem = item;
                                hitOther = other;
                                bestT = other.value().tHit;
                            }
                            continue;
                        }

                        // A triangle, or a pair of triangles, whose SOBB the ray meets
                        ++leaves;
                        int firstItem = item, secondItem = -1, type = LeafTriangle;
                        if ((item & PairBit) != 0)
                        {
                            PairLeaf pair = pairs[item & ~PairBit];
                            firstItem = pair.first;
                            secondItem = pair.second;
                            type = pair.type;
                        }
                        int chosen = ChooseTriangle(node->data, c, ox, oy, oz, dx, dy, dz, bestT, type);
                        if ((chosen & 1) != 0 && ExactTriangle(ray, firstItem, ref bestT, ref hitItem, ref hitTriangle, ref hitOther))
                        {
                            found = true;
                            if (shadow)
                            {
                                break;
                            }
                        }
                        if ((chosen & 2) != 0 && ExactTriangle(ray, secondItem, ref bestT, ref hitItem, ref hitTriangle, ref hitOther))
                        {
                            found = true;
                            if (shadow)
                            {
                                break;
                            }
                        }
                    }
                    if (shadow && found)
                    {
                        break;
                    }

                    // Push the inner children, the nearest on top
                    for (int a = 1; a < m; ++a)
                    {
                        Float keyT = childT[a];
                        int keyId = childId[a];
                        int b = a - 1;
                        while (b >= 0 && childT[b] < keyT)
                        {
                            childT[b + 1] = childT[b];
                            childId[b + 1] = childId[b];
                            --b;
                        }
                        childT[b + 1] = keyT;
                        childId[b + 1] = keyId;
                    }
                    for (int a = 0; a < m; ++a)
                    {
                        stack[top] = childId[a];
                        stackT[top] = childT[a];
                        ++top;
                    }
                }
            }
            nodesVisited += visited;
            slabTests += tests;
            leafTests += leaves;
            return found;
        }

        public override Bounds3f Bounds()
        {
            return bounds;
        }

        public override pstd.optional<ShapeIntersection> Intersect(Ray ray, Float tMax = Infinity)
        {
            if (!Traverse(ray, tMax, false, out int item, out TriangleIntersection triangle, out pstd.optional<ShapeIntersection> other))
            {
                return default;
            }
            if (other)
            {
                return other;
            }
            return primitives[item].IntersectionFromTriangle(ray, triangle);
        }

        public override bool IntersectP(Ray ray, Float tMax = Infinity)
        {
            return Traverse(ray, tMax, true, out int item, out TriangleIntersection triangle, out pstd.optional<ShapeIntersection> other);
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

        static UnifiedBVHPairing ParsePairing(ParameterDictionary parameters)
        {
            string name = parameters.GetOneString("pairing", "ploc");
            switch (name)
            {
                case "none":
                    return UnifiedBVHPairing.None;
                case "greedy":
                    return UnifiedBVHPairing.Greedy;
                case "ploc":
                    return UnifiedBVHPairing.Ploc;
            }
            throw new InvalidOperationException("Accelerator \"ubvh\": the pairing \"" + name + "\" is not one of \"none\", \"greedy\", \"ploc\"");
        }

        // "ubvh": one tree over all the primitives
        public static UnifiedBVHAggregate Create(List<Primitive> prims, ParameterDictionary parameters)
        {
            return new UnifiedBVHAggregate(prims, ParsePairing(parameters), parameters.GetOneBool("conservative", false));
        }

        // "ubvhmesh": one tree for every mesh of at least "minmeshtriangles" triangles that do not deform and have no alpha texture, and the
        // BVHAggregate over the trees and the other primitives
        public static Primitive CreatePerMesh(List<Primitive> prims, ParameterDictionary parameters)
        {
            return BVHAggregate.Create(TreesPerMesh(prims, parameters.GetOneInt("minmeshtriangles", 128), ParsePairing(parameters),
                                                        parameters.GetOneBool("conservative", false)), parameters);
        }

        // The primitives of the top of "ubvhmesh": the tree of every mesh of at least minimum triangles, and the other primitives
        public static List<Primitive> TreesPerMesh(List<Primitive> prims, int minimum, UnifiedBVHPairing pairing, bool conservativeSlabs = false)
        {
            Dictionary<TriangleMesh, List<Primitive>> groups = new Dictionary<TriangleMesh, List<Primitive>>();
            List<TriangleMesh> groupOrder = new List<TriangleMesh>();
            List<Primitive> rest = new List<Primitive>();
            foreach (Primitive primitive in prims)
            {
                if (primitive.TryGetUnifiedTriangle(out TriangleMesh mesh, out int triangleIndex))
                {
                    if (!groups.TryGetValue(mesh, out List<Primitive> group))
                    {
                        group = new List<Primitive>();
                        groups[mesh] = group;
                        groupOrder.Add(mesh);
                    }
                    group.Add(primitive);
                }
                else
                {
                    rest.Add(primitive);
                }
            }
            List<Primitive> top = new List<Primitive>();
            foreach (TriangleMesh mesh in groupOrder)
            {
                List<Primitive> group = groups[mesh];
                if (group.Count >= minimum)
                {
                    top.Add(new UnifiedBVHAggregate(group, pairing, conservativeSlabs));
                }
                else
                {
                    rest.AddRange(group);
                }
            }
            top.AddRange(rest);
            return top;
        }
    }
}
