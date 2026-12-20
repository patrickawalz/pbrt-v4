// (not in pbrt-v4) occupancycontouring.cs
//
// Occupancy-Based Dual Contouring (Hwang and Sung, 2024): a triangle mesh from an inside/outside test (the sign of the field, nothing
// else) at arbitrary points. It adapts Manifold Dual Contouring (Schaefer, Ju and Warren 2007, on the Dual Marching Cubes of Nielson 2004):
//   1D points   the crossing of every grid edge, by a binary search on the occupancy (15 iterations);
//   2D points   for the two 1D points that one primal face has on a grid face, the point where the flat planes at the two 1D points meet the
//               plane of the grid face, found by three line-binary searches (section 5.2 and appendix A.1.3, A.1.4);
//   3D points   for each primal face of a cell (the groups of the Dual Marching Cubes table) the point of the quadric error function of the
//               planes through each 1D point and its two adjacent 2D points;
//   mesh        the 3D points of the four cells around every crossing edge make a quad, split into two or four triangles by the
//               intersection-free rule of Ju and Udeshi 2006 with the concave tests of Wang 2009.
// The manifold fix for the coincidence of the ambiguities of the cases C12 and C18 (Wenger 2013) is the table of ambiguous cases of
// dualcontouringtables.cs (the table of FlexiCubes, which ODC takes as its Manifold Dual Contouring code).
//
//   Shape "fieldmesh" "string method" "odc"   "integer resolution" 64   "integer edgeiterations" 15
//
// What is not in the paper: the pairing of the 1D points on a grid face where all four edges cross and one primal face covers all four (the
// pairs are then those that share an inside corner, the rule of every group of the table that separates the two pairs); the 2D point is
// the middle of the two 1D points where the two lines are parallel or meet farther than a cell diagonal from it; the QEF is solved with
// the regularization of FlexiCubes (1e-3 toward the centroid). The mesh is an approximation of the field with a bias of the order of
// the cell size: it is opt-in and never the default of a shape.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace pbrt
{
    public sealed class OccupancyOptions
    {
        public int edgeIterations = 15;
        public double firstRange = 0.8;
        public int firstLinear = 4;
        public int firstBinary = 11;
        public double secondRange = Math.Sqrt(2.0) / 2;
        public int secondLinear = 3;
        public int secondBinary = 12;
        public double regularization = 1e-3;
    }

    public static class OccupancyDualContouring
    {
        private static readonly int[] edgeOfCorners = BuildEdgeOfCorners();
        private static readonly int[][] faceEdges = BuildFaceEdges();

        // One group of a cell: a primal face, with its 3D point
        private sealed class Vertex
        {
            public int cellIndex;
            public int caseEffective;
            public int[] edges;
            public SdfVector position;
        }

        private struct FaceWork
        {
            public int cellIndex;
            public int face;
            public int edgeA;
            public int edgeB;
        }

        private static int[] BuildEdgeOfCorners()
        {
            int[] table = new int[64];
            for (int n = 0; n < 64; ++n)
            {
                table[n] = -1;
            }
            for (int e = 0; e < 12; ++e)
            {
                int a = DualContouringTables.CubeEdges[2 * e];
                int b = DualContouringTables.CubeEdges[2 * e + 1];
                table[a * 8 + b] = e;
                table[b * 8 + a] = e;
            }
            return table;
        }

        // The four edges of each face of a cell (face = 2 axis + side)
        private static int[][] BuildFaceEdges()
        {
            int[][] faces = new int[6][];
            for (int axis = 0; axis < 3; ++axis)
            {
                for (int side = 0; side < 2; ++side)
                {
                    List<int> list = new List<int>();
                    for (int e = 0; e < 12; ++e)
                    {
                        int a = DualContouringTables.CubeEdges[2 * e];
                        int b = DualContouringTables.CubeEdges[2 * e + 1];
                        if (((a >> axis) & 1) == side && ((b >> axis) & 1) == side)
                        {
                            list.Add(e);
                        }
                    }
                    faces[2 * axis + side] = list.ToArray();
                }
            }
            return faces;
        }

        public static ContouringMesh Extract(Func<SdfVector, bool> inside, SdfVector lower, SdfVector upper, int resolution, OccupancyOptions options)
        {
            ContouringGrid grid = new ContouringGrid(lower, upper, resolution);
            bool[] nodeInside = new bool[grid.NodeCount];
            Parallel.For(0, grid.cellsZ + 1, (int k) =>
            {
                for (int j = 0; j <= grid.cellsY; ++j)
                {
                    for (int i = 0; i <= grid.cellsX; ++i)
                    {
                        nodeInside[grid.NodeIndex(i, j, k)] = inside(grid.NodePosition(i, j, k));
                    }
                }
            });
            // The cases of the cells
            int[] originalCase = new int[grid.CellCount];
            List<int> surfaceCells = new List<int>();
            for (int k = 0; k < grid.cellsZ; ++k)
            {
                for (int j = 0; j < grid.cellsY; ++j)
                {
                    for (int i = 0; i < grid.cellsX; ++i)
                    {
                        int caseId = 0;
                        for (int corner = 0; corner < 8; ++corner)
                        {
                            if (nodeInside[grid.NodeIndex(i + (corner & 1), j + ((corner >> 1) & 1), k + ((corner >> 2) & 1))])
                            {
                                caseId += 1 << corner;
                            }
                        }
                        originalCase[grid.CellIndex(i, j, k)] = caseId;
                        if (caseId != 0 && caseId != 255)
                        {
                            surfaceCells.Add(grid.CellIndex(i, j, k));
                        }
                    }
                }
            }
            // The ambiguity of C16 and C19: where the neighbour that the table names is also one of them, both take the inverted case
            int[] effectiveCase = (int[])originalCase.Clone();
            foreach (int cellIndex in surfaceCells)
            {
                int caseId = originalCase[cellIndex];
                if (DualContouringTables.Ambiguity[caseId * 5] != 1)
                {
                    continue;
                }
                int i, j, k;
                grid.CellCoordinates(cellIndex, out i, out j, out k);
                int ni = i + DualContouringTables.Ambiguity[caseId * 5 + 1];
                int nj = j + DualContouringTables.Ambiguity[caseId * 5 + 2];
                int nk = k + DualContouringTables.Ambiguity[caseId * 5 + 3];
                if (ni < 0 || nj < 0 || nk < 0 || ni >= grid.cellsX || nj >= grid.cellsY || nk >= grid.cellsZ)
                {
                    continue;
                }
                if (DualContouringTables.Ambiguity[originalCase[grid.CellIndex(ni, nj, nk)] * 5] == 1)
                {
                    effectiveCase[cellIndex] = DualContouringTables.Ambiguity[caseId * 5 + 4];
                }
            }
            // The vertices: one for each group of each surface cell
            List<Vertex> vertices = new List<Vertex>();
            Dictionary<int, int> firstVertexOfCell = new Dictionary<int, int>();
            foreach (int cellIndex in surfaceCells)
            {
                int caseId = effectiveCase[cellIndex];
                firstVertexOfCell.Add(cellIndex, vertices.Count);
                for (int g = 0; g < DualContouringTables.GroupCount[caseId]; ++g)
                {
                    List<int> groupEdges = new List<int>();
                    for (int n = 0; n < 7; ++n)
                    {
                        int e = DualContouringTables.Groups[caseId * 28 + g * 7 + n];
                        if (e >= 0)
                        {
                            groupEdges.Add(e);
                        }
                    }
                    Vertex vertex = new Vertex();
                    vertex.cellIndex = cellIndex;
                    vertex.caseEffective = caseId;
                    vertex.edges = groupEdges.ToArray();
                    vertices.Add(vertex);
                }
            }
            // The 1D points of the grid edges that the surface crosses
            Dictionary<int, int> edgeIndex = new Dictionary<int, int>();
            List<int> edgeIds = new List<int>();
            foreach (Vertex vertex in vertices)
            {
                int i, j, k;
                grid.CellCoordinates(vertex.cellIndex, out i, out j, out k);
                foreach (int e in vertex.edges)
                {
                    int id = GridEdgeId(grid, i, j, k, e);
                    if (!edgeIndex.ContainsKey(id))
                    {
                        edgeIndex.Add(id, edgeIds.Count);
                        edgeIds.Add(id);
                    }
                }
            }
            SdfVector[] edgePoints = new SdfVector[edgeIds.Count];
            Parallel.For(0, edgeIds.Count, (int n) =>
            {
                int lowerNode = edgeIds[n] / 3;
                int axis = edgeIds[n] % 3;
                int i, j, k;
                grid.NodeCoordinates(lowerNode, out i, out j, out k);
                SdfVector lowerPosition = grid.NodePosition(i, j, k);
                SdfVector upperPosition = lowerPosition + grid.cell * ContouringGrid.Unit(axis);
                bool lowerIsInside = nodeInside[lowerNode];
                SdfVector insidePoint = lowerIsInside ? lowerPosition : upperPosition;
                SdfVector outsidePoint = lowerIsInside ? upperPosition : lowerPosition;
                for (int iteration = 0; iteration < options.edgeIterations; ++iteration)
                {
                    SdfVector middle = 0.5 * (insidePoint + outsidePoint);
                    if (inside(middle))
                    {
                        insidePoint = middle;
                    }
                    else
                    {
                        outsidePoint = middle;
                    }
                }
                edgePoints[n] = 0.5 * (insidePoint + outsidePoint);
            });
            // The 2D points: for each pair of 1D points that a primal face has on a face of the grid
            Dictionary<long, int> pairIndex = new Dictionary<long, int>();
            List<FaceWork> work = new List<FaceWork>();
            foreach (Vertex vertex in vertices)
            {
                int i, j, k;
                grid.CellCoordinates(vertex.cellIndex, out i, out j, out k);
                for (int face = 0; face < 6; ++face)
                {
                    foreach (int[] pair in PairsOnFace(vertex.caseEffective, vertex.edges, face))
                    {
                        int idA = GridEdgeId(grid, i, j, k, pair[0]);
                        int idB = GridEdgeId(grid, i, j, k, pair[1]);
                        long key = PairKey(idA, idB);
                        if (!pairIndex.ContainsKey(key))
                        {
                            pairIndex.Add(key, work.Count);
                            FaceWork item = new FaceWork();
                            item.cellIndex = vertex.cellIndex;
                            item.face = face;
                            item.edgeA = idA;
                            item.edgeB = idB;
                            work.Add(item);
                        }
                    }
                }
            }
            SdfVector[] facePoints = new SdfVector[work.Count];
            Parallel.For(0, work.Count, (int n) =>
            {
                facePoints[n] = FacePoint(grid, nodeInside, inside, edgePoints[edgeIndex[work[n].edgeA]], edgePoints[edgeIndex[work[n].edgeB]],
                                          work[n].cellIndex, work[n].face, options);
            });
            // The 3D points
            Parallel.For(0, vertices.Count, (int n) =>
            {
                vertices[n].position = SolveVertex(grid, vertices[n], edgeIndex, edgePoints, pairIndex, facePoints, options);
            });
            // The mesh
            ContouringMesh mesh = new ContouringMesh();
            foreach (Vertex vertex in vertices)
            {
                mesh.vertices.Add(vertex.position);
            }
            for (int n = 0; n < edgeIds.Count; ++n)
            {
                int lowerNode = edgeIds[n] / 3;
                int axis = edgeIds[n] % 3;
                int i, j, k;
                grid.NodeCoordinates(lowerNode, out i, out j, out k);
                int[] ijk = { i, j, k };
                bool lowerIsInside = nodeInside[lowerNode];
                int[] quad = CarreraDualContouring.QuadCells(grid, axis, ijk, lowerIsInside);
                if (quad == null)
                {
                    continue;
                }
                int[] corner = new int[4];
                bool complete = true;
                for (int m = 0; m < 4; ++m)
                {
                    corner[m] = QuadVertex(grid, firstVertexOfCell, vertices, quad[m], edgeIds[n]);
                    if (corner[m] < 0)
                    {
                        complete = false;
                    }
                }
                if (!complete)
                {
                    continue;
                }
                SdfVector lowerPosition = grid.NodePosition(i, j, k);
                SdfVector upperPosition = lowerPosition + grid.cell * ContouringGrid.Unit(axis);
                SdfVector vertexIn = lowerIsInside ? lowerPosition : upperPosition;
                SdfVector vertexOut = lowerIsInside ? upperPosition : lowerPosition;
                SdfVector c1 = vertices[corner[0]].position, c2 = vertices[corner[1]].position, c3 = vertices[corner[2]].position, c4 = vertices[corner[3]].position;
                bool firstEnclosed = !Concave(c1, c2, c3, vertexIn, vertexOut) && !Concave(c3, c4, c1, vertexIn, vertexOut);
                bool secondEnclosed = !Concave(c2, c3, c4, vertexIn, vertexOut) && !Concave(c4, c1, c2, vertexIn, vertexOut);
                if (firstEnclosed)
                {
                    CarreraDualContouring.AddTriangle(mesh, corner[0], corner[1], corner[2]);
                    CarreraDualContouring.AddTriangle(mesh, corner[0], corner[2], corner[3]);
                }
                else if (secondEnclosed)
                {
                    CarreraDualContouring.AddTriangle(mesh, corner[0], corner[1], corner[3]);
                    CarreraDualContouring.AddTriangle(mesh, corner[1], corner[2], corner[3]);
                }
                else
                {
                    int centre = mesh.vertices.Count;
                    mesh.vertices.Add(edgePoints[n]);
                    for (int m = 0; m < 4; ++m)
                    {
                        CarreraDualContouring.AddTriangle(mesh, centre, corner[m], corner[(m + 1) % 4]);
                    }
                }
            }
            return mesh;
        }

        // The vertex of the cell that has the grid edge, found by its edge in the cell's groups
        private static int QuadVertex(ContouringGrid grid, Dictionary<int, int> firstVertexOfCell, List<Vertex> vertices, int cellIndex, int edgeId)
        {
            if (!firstVertexOfCell.TryGetValue(cellIndex, out int first))
            {
                return -1;
            }
            int i, j, k;
            grid.CellCoordinates(cellIndex, out i, out j, out k);
            int lowerNode = edgeId / 3;
            int axis = edgeId % 3;
            int ei, ej, ek;
            grid.NodeCoordinates(lowerNode, out ei, out ej, out ek);
            int[] lowerOffset = { ei - i, ej - j, ek - k };
            int[] upperOffset = { ei - i, ej - j, ek - k };
            upperOffset[axis] += 1;
            int cornerA = lowerOffset[0] + 2 * lowerOffset[1] + 4 * lowerOffset[2];
            int cornerB = upperOffset[0] + 2 * upperOffset[1] + 4 * upperOffset[2];
            int local = edgeOfCorners[cornerA * 8 + cornerB];
            for (int v = first; v < vertices.Count && vertices[v].cellIndex == cellIndex; ++v)
            {
                if (Array.IndexOf(vertices[v].edges, local) >= 0)
                {
                    return v;
                }
            }
            return -1;
        }

        // Equations 3 and 4 (Wang 2009): the corner "middle" of the three consecutive 3D points of a quad is concave if it is below the
        // oriented triangle of its neighbours and the grid vertex out of the edge, or above it and the grid vertex in
        private static bool Concave(SdfVector previous, SdfVector middle, SdfVector next, SdfVector vertexIn, SdfVector vertexOut)
        {
            double out0 = SdfVector.Dot(middle - vertexOut, SdfVector.Cross(previous - vertexOut, next - vertexOut));
            double in0 = SdfVector.Dot(middle - vertexIn, SdfVector.Cross(previous - vertexIn, next - vertexIn));
            return out0 < 0 || in0 > 0;
        }

        public static int GridEdgeId(ContouringGrid grid, int ci, int cj, int ck, int e)
        {
            int a = DualContouringTables.CubeEdges[2 * e];
            int b = DualContouringTables.CubeEdges[2 * e + 1];
            int axis = DualContouringTables.EdgeAxis[e];
            int corner = ((a >> axis) & 1) == 0 ? a : b;
            return grid.NodeIndex(ci + (corner & 1), cj + ((corner >> 1) & 1), ck + ((corner >> 2) & 1)) * 3 + axis;
        }

        private static long PairKey(int a, int b)
        {
            return a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;
        }

        // The pairs of the edges of one group that are consecutive on its primal face and lie on the face of the cell: the two crossings of a
        // face are a pair; where all four cross, the pairs are the edges that share a corner that is inside in the case that the cell uses
        private static List<int[]> PairsOnFace(int caseId, int[] groupEdges, int face)
        {
            List<int[]> pairs = new List<int[]>();
            List<int> crossing = new List<int>();
            foreach (int e in faceEdges[face])
            {
                if (Array.IndexOf(groupEdges, e) >= 0)
                {
                    crossing.Add(e);
                }
            }
            if (crossing.Count == 2)
            {
                pairs.Add(new int[] { crossing[0], crossing[1] });
            }
            else if (crossing.Count == 4)
            {
                for (int a = 0; a < 4; ++a)
                {
                    for (int b = a + 1; b < 4; ++b)
                    {
                        for (int s = 0; s < 2; ++s)
                        {
                            int corner = DualContouringTables.CubeEdges[2 * crossing[a] + s];
                            if (((caseId >> corner) & 1) == 1 &&
                                (DualContouringTables.CubeEdges[2 * crossing[b]] == corner || DualContouringTables.CubeEdges[2 * crossing[b] + 1] == corner))
                            {
                                pairs.Add(new int[] { crossing[a], crossing[b] });
                            }
                        }
                    }
                }
            }
            return pairs;
        }

        // Section 5.2: the 2D point of two 1D points on a face
        private static SdfVector FacePoint(ContouringGrid grid, bool[] nodeInside, Func<SdfVector, bool> inside, SdfVector p1, SdfVector p2, int cellIndex,
                                           int face, OccupancyOptions options)
        {
            double h = grid.cell;
            SdfVector m = 0.5 * (p1 + p2);
            SdfVector l = p1 - p2;
            if (l.Length() < 1e-12 * h)
            {
                return m;
            }
            bool labelOfM = inside(m);
            int axis = face / 2;
            int side = face % 2;
            int i, j, k;
            grid.CellCoordinates(cellIndex, out i, out j, out k);
            SdfVector perpendicular = SdfVector.Cross(ContouringGrid.Unit(axis), l).Normalized();
            // The side of the 1D points on which a corner of the face has the other label (the nearest such corner)
            double bestDistance = double.PositiveInfinity;
            double sign = 1;
            for (int corner = 0; corner < 8; ++corner)
            {
                if (((corner >> axis) & 1) != side)
                {
                    continue;
                }
                int ci = i + (corner & 1), cj = j + ((corner >> 1) & 1), ck = k + ((corner >> 2) & 1);
                if (nodeInside[grid.NodeIndex(ci, cj, ck)] == labelOfM)
                {
                    continue;
                }
                SdfVector toCorner = grid.NodePosition(ci, cj, ck) - m;
                double distance = toCorner.Length();
                double along = SdfVector.Dot(toCorner, perpendicular);
                if (distance < bestDistance && Math.Abs(along) > 1e-12 * h)
                {
                    bestDistance = distance;
                    sign = along > 0 ? 1 : -1;
                }
            }
            SdfVector direction = sign * perpendicular;
            double firstRange = options.firstRange * h;
            SdfVector q = LineBinarySearch(inside, m, direction, labelOfM, firstRange, options.firstLinear, options.firstBinary);
            double resolution = firstRange / options.firstLinear / Math.Pow(2.0, options.firstBinary);
            if ((q - m).Length() <= 2 * resolution)
            {
                return m;
            }
            double secondRange = options.secondRange * h;
            SdfVector toP1 = (p1 - m).Normalized();
            SdfVector toP2 = (p2 - m).Normalized();
            SdfVector q1 = LineBinarySearch(inside, q, toP1, labelOfM, secondRange, options.secondLinear, options.secondBinary);
            SdfVector q2 = LineBinarySearch(inside, q, toP2, labelOfM, secondRange, options.secondLinear, options.secondBinary);
            // The lines p1 q1 and p2 q2 meet at the 2D point (the middle of the segment between their closest points where they miss
            // each other by the error of the searches)
            SdfVector d1 = q1 - p1;
            SdfVector d2 = q2 - p2;
            double a = SdfVector.Dot(d1, d1);
            double b = SdfVector.Dot(d1, d2);
            double c = SdfVector.Dot(d2, d2);
            SdfVector w = p1 - p2;
            double d = SdfVector.Dot(d1, w);
            double e = SdfVector.Dot(d2, w);
            double denominator = a * c - b * b;
            if (a < 1e-24 * h * h || c < 1e-24 * h * h || denominator < 1e-9 * a * c)
            {
                return m;
            }
            double s = (b * e - c * d) / denominator;
            double t = (a * e - b * d) / denominator;
            SdfVector meet = 0.5 * ((p1 + s * d1) + (p2 + t * d2));
            if ((meet - m).Length() > Math.Sqrt(2.0) * h)
            {
                return m;
            }
            return meet;
        }

        // Appendix A.1.3: N samples at uniform intervals along the ray find the first interval in which the label changes (the last interval
        // where it never does), a binary search refines it, and the point returned is the end of the interval closer to the origin
        private static SdfVector LineBinarySearch(Func<SdfVector, bool> inside, SdfVector origin, SdfVector direction, bool label, double range, int linear,
                                                  int binary)
        {
            double low = 0;
            double high = range;
            for (int i = 1; i <= linear; ++i)
            {
                double t = range * i / linear;
                if (inside(origin + t * direction) != label)
                {
                    high = t;
                    low = range * (i - 1) / linear;
                    break;
                }
                low = t - range / linear;
                high = t;
            }
            for (int iteration = 0; iteration < binary; ++iteration)
            {
                double middle = 0.5 * (low + high);
                if (inside(origin + middle * direction) == label)
                {
                    low = middle;
                }
                else
                {
                    high = middle;
                }
            }
            return origin + low * direction;
        }

        // Section 5.3 and equation 2: the QEF of the planes through the 1D points of a group and their two 2D points
        private static SdfVector SolveVertex(ContouringGrid grid, Vertex vertex, Dictionary<int, int> edgeIndex, SdfVector[] edgePoints,
                                             Dictionary<long, int> pairIndex, SdfVector[] facePoints, OccupancyOptions options)
        {
            int i, j, k;
            grid.CellCoordinates(vertex.cellIndex, out i, out j, out k);
            SdfVector origin = grid.NodePosition(i, j, k);
            SdfVector centroid = new SdfVector(0, 0, 0);
            double[] matrix = new double[9];
            double[] right = new double[3];
            foreach (int e in vertex.edges)
            {
                int id = GridEdgeId(grid, i, j, k, e);
                SdfVector point = edgePoints[edgeIndex[id]];
                centroid = centroid + point;
                List<SdfVector> neighbours = new List<SdfVector>();
                for (int face = 0; face < 6; ++face)
                {
                    if (Array.IndexOf(faceEdges[face], e) < 0)
                    {
                        continue;
                    }
                    foreach (int[] pair in PairsOnFace(vertex.caseEffective, vertex.edges, face))
                    {
                        if (pair[0] == e || pair[1] == e)
                        {
                            int otherId = GridEdgeId(grid, i, j, k, pair[0] == e ? pair[1] : pair[0]);
                            neighbours.Add(facePoints[pairIndex[PairKey(id, otherId)]]);
                        }
                    }
                }
                if (neighbours.Count < 2)
                {
                    continue;
                }
                SdfVector normal = SdfVector.Cross(neighbours[0] - point, neighbours[1] - point);
                double length = normal.Length();
                if (!(length > 1e-12 * grid.cell * grid.cell))
                {
                    continue;
                }
                normal = normal / length;
                CarreraDualContouring.Accumulate(matrix, right, normal, SdfVector.Dot(normal, point - origin), 1.0);
            }
            centroid = centroid / vertex.edges.Length;
            double weight = options.regularization * options.regularization;
            SdfVector relativeCentroid = centroid - origin;
            CarreraDualContouring.Accumulate(matrix, right, new SdfVector(1, 0, 0), relativeCentroid.x, weight);
            CarreraDualContouring.Accumulate(matrix, right, new SdfVector(0, 1, 0), relativeCentroid.y, weight);
            CarreraDualContouring.Accumulate(matrix, right, new SdfVector(0, 0, 1), relativeCentroid.z, weight);
            return origin + CarreraDualContouring.Solve3(matrix, right, relativeCentroid);
        }
    }
}
