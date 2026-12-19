// (not in pbrt-v4) macrofacetvdb.cs: the generator of the "macrofacetvdb" medium (macrofacetmedium.cs) from a PLY mesh, and the writer of
// NanoVDB files of float grids that it needs (the NanoVDB of Magi reads files; it has no GridBuilder and no writeGrids).
//
// MacrofacetVdbGenerator is cmd/macrofcaet_vdb_generator.cpp of the code of Macrofacet (Huang et al. 2026) without its dependencies on
// libigl: the distance to the closest point of the mesh is the exact one of SdfMeshDistance (a hierarchy of the triangles), the winding
// number is its fast winding number (Barill et al. 2018), and the signed distance is, as there, the distance times (1 - 2 |w|). The
// voxels within three sigma of the surface get
//     "density"  k phi(d) / Phi(d) of the signed distance d to the surface of the standard deviation sigma (k = 1)
//     "alpha"    the roughness of the normals
//     "sdf"      the signed distance d
// on the grid of the voxel size dx that the mesh box padded by three sigma has 'x' by 'y' by 'z' of at its smallest side.
//
// The writer builds the tree of NanoVDB (root, upper nodes of 32^3, lower nodes of 16^3, leaves of 8^3) from the active voxels of a
// grid, with the minimum, maximum, average and standard deviation of every node, and writes the grids as one segment of the file
// format of nanovdb::io (no compression).

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using NanoLayout = nanovdb.Layout<float>;

namespace pbrt
{
    // The active voxels of a grid of floats whose inactive voxels are 0, and its voxel size
    public sealed class NanoVdbFloatGrid
    {
        public NanoVdbFloatGrid(string name, double voxelSize)
        {
            this.name = name;
            this.voxelSize = voxelSize;
        }

        public void Set(int i, int j, int k, float value)
        {
            voxels[(i, j, k)] = value;
        }

        public readonly string name;
        public readonly double voxelSize;
        public readonly Dictionary<(int, int, int), float> voxels = new Dictionary<(int, int, int), float>();
    }

    public static unsafe class NanoVdbWriter
    {
        // The statistics of the active voxels of a node
        private struct Statistics
        {
            public long count;
            public double sum, sumOfSquares;
            public float minimum, maximum;
            public int minI, minJ, minK, maxI, maxJ, maxK;

            public static Statistics Empty()
            {
                Statistics s = new Statistics();
                s.minimum = float.MaxValue;
                s.maximum = float.MinValue;
                s.minI = s.minJ = s.minK = int.MaxValue;
                s.maxI = s.maxJ = s.maxK = int.MinValue;
                return s;
            }

            public void Add(int i, int j, int k, float value)
            {
                ++count;
                sum += value;
                sumOfSquares += (double)value * value;
                minimum = Math.Min(minimum, value);
                maximum = Math.Max(maximum, value);
                minI = Math.Min(minI, i);
                minJ = Math.Min(minJ, j);
                minK = Math.Min(minK, k);
                maxI = Math.Max(maxI, i);
                maxJ = Math.Max(maxJ, j);
                maxK = Math.Max(maxK, k);
            }

            public void Add(Statistics other)
            {
                if (other.count == 0)
                {
                    return;
                }
                count += other.count;
                sum += other.sum;
                sumOfSquares += other.sumOfSquares;
                minimum = Math.Min(minimum, other.minimum);
                maximum = Math.Max(maximum, other.maximum);
                minI = Math.Min(minI, other.minI);
                minJ = Math.Min(minJ, other.minJ);
                minK = Math.Min(minK, other.minK);
                maxI = Math.Max(maxI, other.maxI);
                maxJ = Math.Max(maxJ, other.maxJ);
                maxK = Math.Max(maxK, other.maxK);
            }

            public float Average()
            {
                return count > 0 ? (float)(sum / count) : 0f;
            }

            public float StandardDeviation()
            {
                if (count == 0)
                {
                    return 0f;
                }
                double mean = sum / count;
                return (float)Math.Sqrt(Math.Max(0.0, sumOfSquares / count - mean * mean));
            }
        }

        private sealed class Leaf
        {
            public int originI, originJ, originK;
            public readonly float[] values = new float[512];
            public readonly ulong[] mask = new ulong[8];
            public Statistics statistics = Statistics.Empty();
            public long offset;
        }

        private sealed class Internal
        {
            public int originI, originJ, originK;
            public readonly Dictionary<int, object> children = new Dictionary<int, object>();
            public Statistics statistics = Statistics.Empty();
            public long offset;
        }

        private static long Align32(long n)
        {
            return (n + 31) / 32 * 32;
        }

        // The bytes of one grid
        private static byte[] BuildGrid(NanoVdbFloatGrid source, out nanovdb.io.IO.GridMetaData metadata)
        {
            // The leaves
            Dictionary<(int, int, int), Leaf> leaves = new Dictionary<(int, int, int), Leaf>();
            foreach (KeyValuePair<(int, int, int), float> voxel in source.voxels)
            {
                int i = voxel.Key.Item1, j = voxel.Key.Item2, k = voxel.Key.Item3;
                (int, int, int) key = (i >> 3, j >> 3, k >> 3);
                Leaf leaf;
                if (!leaves.TryGetValue(key, out leaf))
                {
                    leaf = new Leaf();
                    leaf.originI = (i >> 3) << 3;
                    leaf.originJ = (j >> 3) << 3;
                    leaf.originK = (k >> 3) << 3;
                    leaves[key] = leaf;
                }
                int offset = ((i & 7) << 6) | ((j & 7) << 3) | (k & 7);
                leaf.values[offset] = voxel.Value;
                leaf.mask[offset >> 6] |= 1UL << (offset & 63);
                leaf.statistics.Add(i, j, k, voxel.Value);
            }
            // The lower nodes (16^3 leaves) and the upper nodes (32^3 lower nodes)
            Dictionary<(int, int, int), Internal> lowers = new Dictionary<(int, int, int), Internal>();
            foreach (KeyValuePair<(int, int, int), Leaf> entry in leaves)
            {
                Leaf leaf = entry.Value;
                (int, int, int) key = (leaf.originI >> 7, leaf.originJ >> 7, leaf.originK >> 7);
                Internal lower;
                if (!lowers.TryGetValue(key, out lower))
                {
                    lower = new Internal();
                    lower.originI = (leaf.originI >> 7) << 7;
                    lower.originJ = (leaf.originJ >> 7) << 7;
                    lower.originK = (leaf.originK >> 7) << 7;
                    lowers[key] = lower;
                }
                int slot = (((leaf.originI & 127) >> 3) << 8) | (((leaf.originJ & 127) >> 3) << 4) | ((leaf.originK & 127) >> 3);
                lower.children[slot] = leaf;
                lower.statistics.Add(leaf.statistics);
            }
            Dictionary<(int, int, int), Internal> uppers = new Dictionary<(int, int, int), Internal>();
            foreach (KeyValuePair<(int, int, int), Internal> entry in lowers)
            {
                Internal lower = entry.Value;
                (int, int, int) key = (lower.originI >> 12, lower.originJ >> 12, lower.originK >> 12);
                Internal upper;
                if (!uppers.TryGetValue(key, out upper))
                {
                    upper = new Internal();
                    upper.originI = (lower.originI >> 12) << 12;
                    upper.originJ = (lower.originJ >> 12) << 12;
                    upper.originK = (lower.originK >> 12) << 12;
                    uppers[key] = upper;
                }
                int slot = (((lower.originI & 4095) >> 7) << 10) | (((lower.originJ & 4095) >> 7) << 5) | ((lower.originK & 4095) >> 7);
                upper.children[slot] = lower;
                upper.statistics.Add(lower.statistics);
            }
            Statistics total = Statistics.Empty();
            foreach (Internal upper in uppers.Values)
            {
                total.Add(upper.statistics);
            }
            if (total.count == 0)
            {
                throw new InvalidOperationException("The grid \"" + source.name + "\" has no active voxel.");
            }

            // The root tiles by their keys (the key of nanovdb::RootNode: the coordinates of the upper node, 21 bits each)
            List<Internal> upperList = new List<Internal>(uppers.Values);
            upperList.Sort((Internal a, Internal b) => TileKey(a).CompareTo(TileKey(b)));
            List<Internal> lowerList = new List<Internal>();
            List<Leaf> leafList = new List<Leaf>();
            foreach (Internal upper in upperList)
            {
                List<int> slots = new List<int>(upper.children.Keys);
                slots.Sort();
                foreach (int slot in slots)
                {
                    lowerList.Add((Internal)upper.children[slot]);
                }
            }
            foreach (Internal lower in lowerList)
            {
                List<int> slots = new List<int>(lower.children.Keys);
                slots.Sort();
                foreach (int slot in slots)
                {
                    leafList.Add((Leaf)lower.children[slot]);
                }
            }

            // The layout: grid data, tree data, then the root with its tiles, the upper nodes, the lower nodes and the leaves
            const int gridBytes = 672, treeBytes = 64;
            long rootOffset = treeBytes;
            long rootBytes = Align32(NanoLayout.rootSize + (long)upperList.Count * NanoLayout.tileSize);
            long upperOffset = rootOffset + rootBytes;
            long upperBytes = NanoLayout.internalSize(5);
            long lowerBytes = NanoLayout.internalSize(4);
            long leafBytes = NanoLayout.leafSize;
            long lowerOffset = upperOffset + upperList.Count * upperBytes;
            long leafOffset = lowerOffset + lowerList.Count * lowerBytes;
            long end = leafOffset + leafList.Count * leafBytes;
            for (int n = 0; n < upperList.Count; ++n)
            {
                upperList[n].offset = upperOffset + n * upperBytes;
            }
            for (int n = 0; n < lowerList.Count; ++n)
            {
                lowerList[n].offset = lowerOffset + n * lowerBytes;
            }
            for (int n = 0; n < leafList.Count; ++n)
            {
                leafList[n].offset = leafOffset + n * leafBytes;
            }
            long gridSize = gridBytes + end;
            byte[] bytes = new byte[gridSize];
            fixed (byte* basePointer = bytes)
            {
                byte* tree = basePointer + gridBytes;
                // The leaves
                foreach (Leaf leaf in leafList)
                {
                    byte* p = tree + leaf.offset;
                    ((int*)p)[0] = leaf.statistics.minI;
                    ((int*)p)[1] = leaf.statistics.minJ;
                    ((int*)p)[2] = leaf.statistics.minK;
                    p[12] = (byte)(leaf.statistics.maxI - leaf.statistics.minI);
                    p[13] = (byte)(leaf.statistics.maxJ - leaf.statistics.minJ);
                    p[14] = (byte)(leaf.statistics.maxK - leaf.statistics.minK);
                    p[15] = 2;
                    for (int w = 0; w < 8; ++w)
                    {
                        ((ulong*)(p + NanoLayout.leafMask))[w] = leaf.mask[w];
                    }
                    *(float*)(p + NanoLayout.leafMinimum) = leaf.statistics.minimum;
                    *(float*)(p + NanoLayout.leafMaximum) = leaf.statistics.maximum;
                    *(float*)(p + NanoLayout.leafAverage) = leaf.statistics.Average();
                    *(float*)(p + NanoLayout.leafStdDevi) = leaf.statistics.StandardDeviation();
                    for (int n = 0; n < 512; ++n)
                    {
                        ((float*)(p + NanoLayout.leafValues))[n] = leaf.values[n];
                    }
                }
                // The lower and the upper nodes
                foreach (Internal lower in lowerList)
                {
                    WriteInternal(tree, lower, 4);
                }
                foreach (Internal upper in upperList)
                {
                    WriteInternal(tree, upper, 5);
                }
                // The root
                byte* root = tree + rootOffset;
                CoordBounds(root, total);
                *(uint*)(root + 24) = (uint)upperList.Count;
                *(float*)(root + NanoLayout.rootBackground) = 0f;
                *(float*)(root + NanoLayout.rootMinimum) = total.minimum;
                *(float*)(root + NanoLayout.rootMaximum) = total.maximum;
                *(float*)(root + NanoLayout.rootAverage) = total.Average();
                *(float*)(root + NanoLayout.rootStdDevi) = total.StandardDeviation();
                for (int n = 0; n < upperList.Count; ++n)
                {
                    byte* tile = root + NanoLayout.rootSize + (long)n * NanoLayout.tileSize;
                    *(ulong*)tile = TileKey(upperList[n]);
                    *(long*)(tile + 8) = upperList[n].offset - rootOffset;
                    *(uint*)(tile + NanoLayout.tileState) = 0;
                    *(float*)(tile + NanoLayout.tileValue) = 0f;
                }
                // The tree data
                nanovdb.TreeData* treeData = (nanovdb.TreeData*)tree;
                treeData->mNodeOffset[0] = (ulong)leafOffset;
                treeData->mNodeOffset[1] = (ulong)lowerOffset;
                treeData->mNodeOffset[2] = (ulong)upperOffset;
                treeData->mNodeOffset[3] = (ulong)rootOffset;
                treeData->mNodeCount[0] = (uint)leafList.Count;
                treeData->mNodeCount[1] = (uint)lowerList.Count;
                treeData->mNodeCount[2] = (uint)upperList.Count;
                treeData->mTileCount[0] = treeData->mTileCount[1] = treeData->mTileCount[2] = 0;
                treeData->mVoxelCount = (ulong)total.count;
                // The grid data
                nanovdb.GridData* grid = (nanovdb.GridData*)basePointer;
                grid->mMagic = nanovdb.Defs.NANOVDB_MAGIC_NUMBER;
                grid->mChecksum = ulong.MaxValue;
                grid->mVersion = nanovdb.Version.Default();
                grid->mFlags = (uint)(nanovdb.GridFlags.HasBBox | nanovdb.GridFlags.HasMinMax | nanovdb.GridFlags.HasAverage | nanovdb.GridFlags.HasStdDeviation);
                // (every grid is a handle of its own, as the readers of nanovdb::io give them: index 0 of a count of 1)
                grid->mGridIndex = 0;
                grid->mGridCount = 1;
                grid->mGridSize = (ulong)gridSize;
                byte[] nameBytes = Encoding.UTF8.GetBytes(source.name);
                for (int n = 0; n < nameBytes.Length && n < nanovdb.GridData.MaxNameSize - 1; ++n)
                {
                    grid->mGridName[n] = nameBytes[n];
                }
                double dx = source.voxelSize;
                for (int n = 0; n < 9; ++n)
                {
                    bool diagonal = n % 4 == 0;
                    grid->mMap.mMatF[n] = diagonal ? (float)dx : 0f;
                    grid->mMap.mInvMatF[n] = diagonal ? (float)(1.0 / dx) : 0f;
                    grid->mMap.mMatD[n] = diagonal ? dx : 0.0;
                    grid->mMap.mInvMatD[n] = diagonal ? 1.0 / dx : 0.0;
                }
                for (int n = 0; n < 3; ++n)
                {
                    grid->mMap.mVecF[n] = 0f;
                    grid->mMap.mVecD[n] = 0.0;
                }
                grid->mMap.mTaperF = 1f;
                grid->mMap.mTaperD = 1.0;
                // (the box of the voxels, with the extent of the last one)
                grid->mWorldBBox = new nanovdb.BBox<double>(new nanovdb.Vec3<double>(total.minI * dx, total.minJ * dx, total.minK * dx),
                                                            new nanovdb.Vec3<double>((total.maxI + 1) * dx, (total.maxJ + 1) * dx, (total.maxK + 1) * dx));
                grid->mVoxelSize = new nanovdb.Vec3<double>(dx, dx, dx);
                grid->mGridClass = nanovdb.GridClass.Unknown;
                grid->mGridType = nanovdb.GridType.Float;
                grid->mBlindMetadataOffset = 0;
                grid->mBlindMetadataCount = 0;
            }
            metadata = new nanovdb.io.IO.GridMetaData();
            metadata.gridSize = (ulong)gridSize;
            metadata.fileSize = (ulong)gridSize;
            metadata.nameKey = nanovdb.io.IO.stringHash(source.name);
            metadata.voxelCount = (ulong)total.count;
            metadata.gridType = nanovdb.GridType.Float;
            metadata.gridClass = nanovdb.GridClass.Unknown;
            metadata.worldBBox = new nanovdb.BBox<double>(new nanovdb.Vec3<double>(total.minI * source.voxelSize, total.minJ * source.voxelSize, total.minK * source.voxelSize),
                                                          new nanovdb.Vec3<double>((total.maxI + 1) * source.voxelSize, (total.maxJ + 1) * source.voxelSize, (total.maxK + 1) * source.voxelSize));
            metadata.indexBBox = new nanovdb.CoordBBox(new nanovdb.Coord(total.minI, total.minJ, total.minK), new nanovdb.Coord(total.maxI, total.maxJ, total.maxK));
            metadata.voxelSize = new nanovdb.Vec3<double>(source.voxelSize, source.voxelSize, source.voxelSize);
            metadata.nameSize = (uint)Encoding.UTF8.GetByteCount(source.name) + 1;
            metadata.nodeCount[0] = (uint)leafList.Count;
            metadata.nodeCount[1] = (uint)lowerList.Count;
            metadata.nodeCount[2] = (uint)upperList.Count;
            metadata.nodeCount[3] = 1;
            metadata.codec = nanovdb.io.Codec.NONE;
            metadata.version = nanovdb.Version.Default();
            metadata.gridName = source.name;
            return bytes;
        }

        private static ulong TileKey(Internal upper)
        {
            return nanovdb.NanoRoot<float>.CoordToKey(new nanovdb.Coord(upper.originI, upper.originJ, upper.originK));
        }

        private static void CoordBounds(byte* p, Statistics s)
        {
            ((int*)p)[0] = s.minI;
            ((int*)p)[1] = s.minJ;
            ((int*)p)[2] = s.minK;
            ((int*)p)[3] = s.maxI;
            ((int*)p)[4] = s.maxJ;
            ((int*)p)[5] = s.maxK;
        }

        // An internal node: its box, flags, masks (no tile has a value of its own: every slot with content has a child), statistics
        // and the offsets of the children from the node
        private static void WriteInternal(byte* tree, Internal node, int log2dim)
        {
            byte* p = tree + node.offset;
            CoordBounds(p, node.statistics);
            *(ulong*)(p + 24) = 2;
            int maskBytes = NanoLayout.internalMaskBytes(log2dim);
            byte* childMask = p + 32 + maskBytes;
            long table = NanoLayout.internalTable(log2dim);
            foreach (KeyValuePair<int, object> child in node.children)
            {
                int slot = child.Key;
                ((ulong*)childMask)[slot >> 6] |= 1UL << (slot & 63);
                long childOffset = child.Value is Leaf ? ((Leaf)child.Value).offset : ((Internal)child.Value).offset;
                *(long*)(p + table + (long)slot * 8) = childOffset - node.offset;
            }
            *(float*)(p + NanoLayout.internalMinimum(log2dim)) = node.statistics.minimum;
            *(float*)(p + NanoLayout.internalMaximum(log2dim)) = node.statistics.maximum;
            *(float*)(p + NanoLayout.internalAverage(log2dim)) = node.statistics.Average();
            *(float*)(p + NanoLayout.internalStdDevi(log2dim)) = node.statistics.StandardDeviation();
        }

        // One segment with the grids, as nanovdb::io::writeGrids writes it without a codec: the header, the metadata of every grid
        // with its name, then the grids
        public static void Write(string filename, List<NanoVdbFloatGrid> grids)
        {
            byte[][] blobs = new byte[grids.Count][];
            nanovdb.io.IO.GridMetaData[] metadata = new nanovdb.io.IO.GridMetaData[grids.Count];
            for (int g = 0; g < grids.Count; ++g)
            {
                blobs[g] = BuildGrid(grids[g], out metadata[g]);
            }
            using (BinaryWriter writer = new BinaryWriter(new FileStream(filename, FileMode.Create, FileAccess.Write)))
            {
                writer.Write(nanovdb.Defs.NANOVDB_MAGIC_NUMBER);
                writer.Write(nanovdb.Version.Default().id());
                writer.Write((ushort)grids.Count);
                writer.Write((ushort)nanovdb.io.Codec.NONE);
                for (int g = 0; g < grids.Count; ++g)
                {
                    nanovdb.io.IO.GridMetaData m = metadata[g];
                    byte[] record = new byte[nanovdb.io.IO.GridMetaData.SIZEOF];
                    fixed (byte* p = record)
                    {
                        *(ulong*)(p + 0) = m.gridSize;
                        *(ulong*)(p + 8) = m.fileSize;
                        *(ulong*)(p + 16) = m.nameKey;
                        *(ulong*)(p + 24) = m.voxelCount;
                        *(nanovdb.GridType*)(p + 32) = m.gridType;
                        *(nanovdb.GridClass*)(p + 36) = m.gridClass;
                        *(nanovdb.BBox<double>*)(p + 40) = m.worldBBox;
                        *(nanovdb.CoordBBox*)(p + 88) = m.indexBBox;
                        *(nanovdb.Vec3<double>*)(p + 112) = m.voxelSize;
                        *(uint*)(p + 136) = m.nameSize;
                        for (int n = 0; n < 4; ++n)
                        {
                            *(uint*)(p + 140 + 4 * n) = m.nodeCount[n];
                        }
                        for (int n = 0; n < 3; ++n)
                        {
                            *(uint*)(p + 156 + 4 * n) = 0;
                        }
                        *(ushort*)(p + 168) = (ushort)m.codec;
                        *(ushort*)(p + 170) = 0;
                        *(nanovdb.Version*)(p + 172) = m.version;
                    }
                    writer.Write(record);
                    byte[] name = new byte[m.nameSize];
                    Encoding.UTF8.GetBytes(m.gridName, 0, m.gridName.Length, name, 0);
                    writer.Write(name);
                }
                for (int g = 0; g < grids.Count; ++g)
                {
                    writer.Write(blobs[g]);
                }
            }
        }
    }

    public static class MacrofacetVdbGenerator
    {
        // The density k phi(x) / Phi(x) of the signed distance x for the standard deviation sigma (k = 1 in the generator)
        public static float Density(float x, float sigma, float k)
        {
            double pdf = Math.Exp(-0.5 * (double)x * x / ((double)sigma * sigma)) / ((double)sigma * Math.Sqrt(2 * Math.PI));
            double cdf = 0.5 * (1.0 + pbrt.Erf((double)x / ((double)sigma * Math.Sqrt(2.0))));
            return (float)(k * pdf / cdf);
        }

        // The three grids of the file "out.nvdb" of the generator, written to filename
        public static void Generate(string meshFilename, string filename, float sigma, float alpha, int xRes, int yRes, int zRes)
        {
            TriQuadMesh mesh = TriQuadMesh.ReadPLY(meshFilename);
            mesh.ConvertToOnlyTriangles();
            if (mesh.triIndices.empty())
            {
                throw new InvalidOperationException(meshFilename + ": no triangles in the mesh.");
            }
            SdfVector[] vertices = new SdfVector[mesh.p.size()];
            double minX = double.MaxValue, minY = double.MaxValue, minZ = double.MaxValue;
            double maxX = double.MinValue, maxY = double.MinValue, maxZ = double.MinValue;
            for (int v = 0; v < vertices.Length; ++v)
            {
                vertices[v] = new SdfVector(mesh.p[v].x, mesh.p[v].y, mesh.p[v].z);
                minX = Math.Min(minX, vertices[v].x);
                minY = Math.Min(minY, vertices[v].y);
                minZ = Math.Min(minZ, vertices[v].z);
                maxX = Math.Max(maxX, vertices[v].x);
                maxY = Math.Max(maxY, vertices[v].y);
                maxZ = Math.Max(maxZ, vertices[v].z);
            }
            int[] indices = new int[mesh.triIndices.size()];
            for (int n = 0; n < indices.Length; ++n)
            {
                indices[n] = mesh.triIndices[n];
            }
            SdfMeshDistance distance = new SdfMeshDistance(vertices, indices, SdfMeshSign.Winding);
            // The box of the mesh padded by three sigma, and the voxel size that gives its smallest side the resolution
            double offset = 3.0 * sigma;
            minX -= offset;
            minY -= offset;
            minZ -= offset;
            maxX += offset;
            maxY += offset;
            maxZ += offset;
            double dx = Math.Min((maxX - minX) / xRes, Math.Min((maxY - minY) / yRes, (maxZ - minZ) / zRes));
            Console.WriteLine("sigma={0}\nalpha={1}\nx={2}\ny={3}\nz={4}\ndx={5}", sigma, alpha, xRes, yRes, zRes, dx);
            int firstI = (int)Math.Floor(minX / dx), lastI = (int)Math.Floor(maxX / dx);
            int firstJ = (int)Math.Floor(minY / dx), lastJ = (int)Math.Floor(maxY / dx);
            int firstK = (int)Math.Floor(minZ / dx), lastK = (int)Math.Floor(maxZ / dx);
            NanoVdbFloatGrid density = new NanoVdbFloatGrid("density", dx);
            NanoVdbFloatGrid alphas = new NanoVdbFloatGrid("alpha", dx);
            NanoVdbFloatGrid sdf = new NanoVdbFloatGrid("sdf", dx);
            object guard = new object();
            Parallel.For(firstI, lastI + 1, (int i) =>
            {
                for (int j = firstJ; j <= lastJ; ++j)
                {
                    for (int k = firstK; k <= lastK; ++k)
                    {
                        SdfVector p = new SdfVector(i * dx, j * dx, k * dx);
                        double unsignedDistance = distance.UnsignedDistance(p);
                        double winding = distance.WindingNumber(p);
                        float signedDistance = (float)(unsignedDistance * (1.0 - 2.0 * Math.Abs(winding)));
                        if (-3f * sigma < signedDistance && signedDistance < 3f * sigma)
                        {
                            lock (guard)
                            {
                                density.Set(i, j, k, Density(signedDistance, sigma, 1f));
                                alphas.Set(i, j, k, alpha);
                                sdf.Set(i, j, k, signedDistance);
                            }
                        }
                    }
                }
            });
            Console.WriteLine("{0} voxels", density.voxels.Count);
            NanoVdbWriter.Write(filename, new List<NanoVdbFloatGrid> { density, alphas, sdf });
        }
    }
}
