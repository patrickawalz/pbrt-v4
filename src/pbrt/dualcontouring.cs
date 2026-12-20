// (not in pbrt-v4) dualcontouring.cs
//
// Dual Contouring of Signed Distance Data (Carrera, Sellan, Jacobson, SIGGRAPH 2026): a triangle mesh from the signed distance values at
// the nodes of a regular grid. The method keeps one vertex for each cell that the surface crosses and one Hermite tuple (point, normal) for
// each grid edge that it crosses. It repeats an outer loop: the quad mesh M^k that the vertices make is used to assign each distance sample
// (u_j, s_j) to the cell that holds the closest point of M^k to u_j; each cell then moves its vertex by an inner loop of least squares
// problems, in which the distance rows (the closest point of the cell's local mesh to u_j is moved onto the sphere of centre u_j and radius
// |s_j|), the Hermite rows (w_H n . x = w_H n . h) and a proximal row (sqrt(mu) x = sqrt(mu) x^r) are solved in the normal equations; the
// Hermite tuples are then moved towards the plane that the four vertices of each edge fit by a principal component analysis.
//
//   Shape "fieldmesh" "string method" "carrera"    "integer resolution" 64
//        "float hermiteweight" 0.02 "float updateweight" 0.2 "float regularization" 0.1 "integer maxouter" 100 "integer maxinner" 100
//        "integer maxbatch" 200000 "float narrowband" 3 (in cell diagonals, 0 for all the samples) "float tolerance" 1e-4 (cell sizes)
//
// What is not in the paper: its tolerance of the inner loop is not given (here tolerance times the cell size), and the outer loop also stops
// when no vertex moves by more than tolerance times the cell size (the paper runs 100 outer iterations). The mesh is a triangle mesh of the
// quads (each quad is split along the diagonal whose two triangles agree best with the Hermite normal). The mesh is an approximation of the
// field with a bias of the order of the cell size: it is opt-in and never the default of a shape.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace pbrt
{
    // ContouringMesh Definition
    public sealed class ContouringMesh
    {
        public readonly List<SdfVector> vertices = new List<SdfVector>();
        public readonly List<int> triangles = new List<int>();
    }

    // ContouringGrid Definition: cubic cells of one size over a box that is grown to a whole number of cells
    public sealed class ContouringGrid
    {
        public readonly SdfVector lower;
        public readonly double cell;
        public readonly int cellsX, cellsY, cellsZ;

        public ContouringGrid(SdfVector lower, SdfVector upper, int resolution)
        {
            this.lower = lower;
            double extent = Math.Max(upper.x - lower.x, Math.Max(upper.y - lower.y, upper.z - lower.z));
            cell = extent / Math.Max(resolution, 2);
            cellsX = Math.Max(2, (int)Math.Ceiling((upper.x - lower.x) / cell - 1e-9));
            cellsY = Math.Max(2, (int)Math.Ceiling((upper.y - lower.y) / cell - 1e-9));
            cellsZ = Math.Max(2, (int)Math.Ceiling((upper.z - lower.z) / cell - 1e-9));
        }

        public int NodeCount
        {
            get { return (cellsX + 1) * (cellsY + 1) * (cellsZ + 1); }
        }

        public int CellCount
        {
            get { return cellsX * cellsY * cellsZ; }
        }

        public int NodeIndex(int i, int j, int k)
        {
            return (k * (cellsY + 1) + j) * (cellsX + 1) + i;
        }

        public int CellIndex(int i, int j, int k)
        {
            return (k * cellsY + j) * cellsX + i;
        }

        public void CellCoordinates(int index, out int i, out int j, out int k)
        {
            i = index % cellsX;
            j = (index / cellsX) % cellsY;
            k = index / (cellsX * cellsY);
        }

        public void NodeCoordinates(int index, out int i, out int j, out int k)
        {
            i = index % (cellsX + 1);
            j = (index / (cellsX + 1)) % (cellsY + 1);
            k = index / ((cellsX + 1) * (cellsY + 1));
        }

        public SdfVector NodePosition(int i, int j, int k)
        {
            return new SdfVector(lower.x + i * cell, lower.y + j * cell, lower.z + k * cell);
        }

        public int CellsAlong(int axis)
        {
            return axis == 0 ? cellsX : (axis == 1 ? cellsY : cellsZ);
        }

        // The values of the field at the nodes
        public double[] Sample(Func<SdfVector, double> field)
        {
            double[] values = new double[NodeCount];
            Parallel.For(0, cellsZ + 1, (int k) =>
            {
                for (int j = 0; j <= cellsY; ++j)
                {
                    for (int i = 0; i <= cellsX; ++i)
                    {
                        values[NodeIndex(i, j, k)] = field(NodePosition(i, j, k));
                    }
                }
            });
            return values;
        }

        // The trilinear interpolant of values at the nodes (the nearest cell for a point outside)
        public double Interpolate(double[] values, SdfVector p)
        {
            double x = (p.x - lower.x) / cell, y = (p.y - lower.y) / cell, z = (p.z - lower.z) / cell;
            int i = Math.Max(0, Math.Min(cellsX - 1, (int)Math.Floor(x)));
            int j = Math.Max(0, Math.Min(cellsY - 1, (int)Math.Floor(y)));
            int k = Math.Max(0, Math.Min(cellsZ - 1, (int)Math.Floor(z)));
            double u = x - i, v = y - j, w = z - k;
            double c00 = values[NodeIndex(i, j, k)] * (1 - u) + values[NodeIndex(i + 1, j, k)] * u;
            double c10 = values[NodeIndex(i, j + 1, k)] * (1 - u) + values[NodeIndex(i + 1, j + 1, k)] * u;
            double c01 = values[NodeIndex(i, j, k + 1)] * (1 - u) + values[NodeIndex(i + 1, j, k + 1)] * u;
            double c11 = values[NodeIndex(i, j + 1, k + 1)] * (1 - u) + values[NodeIndex(i + 1, j + 1, k + 1)] * u;
            return (c00 * (1 - v) + c10 * v) * (1 - w) + (c01 * (1 - v) + c11 * v) * w;
        }

        public static double Component(SdfVector v, int axis)
        {
            return axis == 0 ? v.x : (axis == 1 ? v.y : v.z);
        }

        public static SdfVector Unit(int axis)
        {
            return axis == 0 ? new SdfVector(1, 0, 0) : (axis == 1 ? new SdfVector(0, 1, 0) : new SdfVector(0, 0, 1));
        }
    }

    // CarreraOptions Definition: the defaults are those of the authors' code (their lengths are for a box of unit size, so the grid is scaled
    // to a box whose longest side is 1 before the optimization)
    public sealed class CarreraOptions
    {
        public double hermiteWeight = 0.02;
        public double sphereWeight = 1.0;
        public double regularization = 0.1;
        public double svdThreshold = 0.01;
        public double updateWeight = 0.2;
        public double pointWeight = 0.2;
        public double faceWeight = 0.2;
        public int maxOuter = 100;
        public int maxInner = 100;
        public int maxBatch = 200000;
        public double narrowBand = 3.0;
        public double innerTolerance = 1e-6;
        public int seed = 1;
    }

    // TriangleTree Definition: a bounding volume hierarchy of triangles for closest point queries
    internal sealed class TriangleTree
    {
        private readonly SdfVector[] vertices;
        private readonly int[] triangles;
        private readonly int[] order;
        private readonly double[] boxes;
        private readonly int[] first;
        private readonly int[] count;
        private readonly int[] right;
        private int nodeCount;

        public TriangleTree(SdfVector[] vertices, int[] triangles)
        {
            this.vertices = vertices;
            this.triangles = triangles;
            int n = triangles.Length / 3;
            order = new int[n];
            for (int i = 0; i < n; ++i)
            {
                order[i] = i;
            }
            int capacity = Math.Max(1, 2 * n);
            boxes = new double[6 * capacity];
            first = new int[capacity];
            count = new int[capacity];
            right = new int[capacity];
            if (n > 0)
            {
                Build(0, n);
            }
        }

        private SdfVector Centroid(int triangle)
        {
            return (vertices[triangles[3 * triangle]] + vertices[triangles[3 * triangle + 1]] + vertices[triangles[3 * triangle + 2]]) / 3.0;
        }

        private int Build(int begin, int end)
        {
            int node = nodeCount++;
            double[] lo = { double.MaxValue, double.MaxValue, double.MaxValue };
            double[] hi = { double.MinValue, double.MinValue, double.MinValue };
            double[] clo = { double.MaxValue, double.MaxValue, double.MaxValue };
            double[] chi = { double.MinValue, double.MinValue, double.MinValue };
            for (int t = begin; t < end; ++t)
            {
                int triangle = order[t];
                SdfVector c = Centroid(triangle);
                for (int axis = 0; axis < 3; ++axis)
                {
                    double cc = ContouringGrid.Component(c, axis);
                    clo[axis] = Math.Min(clo[axis], cc);
                    chi[axis] = Math.Max(chi[axis], cc);
                    for (int v = 0; v < 3; ++v)
                    {
                        double x = ContouringGrid.Component(vertices[triangles[3 * triangle + v]], axis);
                        lo[axis] = Math.Min(lo[axis], x);
                        hi[axis] = Math.Max(hi[axis], x);
                    }
                }
            }
            for (int axis = 0; axis < 3; ++axis)
            {
                boxes[6 * node + axis] = lo[axis];
                boxes[6 * node + 3 + axis] = hi[axis];
            }
            if (end - begin <= 4)
            {
                first[node] = begin;
                count[node] = end - begin;
                return node;
            }
            int split = 0;
            for (int axis = 1; axis < 3; ++axis)
            {
                if (chi[axis] - clo[axis] > chi[split] - clo[split])
                {
                    split = axis;
                }
            }
            int middle = (begin + end) / 2;
            SelectNth(begin, end, middle, split);
            count[node] = 0;
            Build(begin, middle);
            right[node] = Build(middle, end);
            return node;
        }

        // Quickselect of the triangles by the centroid component along axis
        private void SelectNth(int begin, int end, int nth, int axis)
        {
            int lo = begin;
            int hi = end - 1;
            while (lo < hi)
            {
                double pivot = ContouringGrid.Component(Centroid(order[(lo + hi) / 2]), axis);
                int i = lo;
                int j = hi;
                while (i <= j)
                {
                    while (ContouringGrid.Component(Centroid(order[i]), axis) < pivot)
                    {
                        ++i;
                    }
                    while (ContouringGrid.Component(Centroid(order[j]), axis) > pivot)
                    {
                        --j;
                    }
                    if (i <= j)
                    {
                        int swap = order[i];
                        order[i] = order[j];
                        order[j] = swap;
                        ++i;
                        --j;
                    }
                }
                if (nth <= j)
                {
                    hi = j;
                }
                else if (nth >= i)
                {
                    lo = i;
                }
                else
                {
                    break;
                }
            }
        }

        private double BoxDistanceSquared(int node, SdfVector p)
        {
            double sum = 0;
            for (int axis = 0; axis < 3; ++axis)
            {
                double x = ContouringGrid.Component(p, axis);
                double d = Math.Max(boxes[6 * node + axis] - x, Math.Max(0, x - boxes[6 * node + 3 + axis]));
                sum += d * d;
            }
            return sum;
        }

        // The closest point of the triangles to p and the index of its triangle (the first of equally close triangles)
        public int Closest(SdfVector p, out SdfVector closest, out double distanceSquared)
        {
            closest = p;
            distanceSquared = double.MaxValue;
            int best = -1;
            if (nodeCount == 0)
            {
                return best;
            }
            int[] stack = new int[128];
            int top = 0;
            stack[top++] = 0;
            while (top > 0)
            {
                int node = stack[--top];
                if (BoxDistanceSquared(node, p) >= distanceSquared)
                {
                    continue;
                }
                if (count[node] > 0)
                {
                    for (int t = first[node]; t < first[node] + count[node]; ++t)
                    {
                        int triangle = order[t];
                        double wa, wb, wc;
                        SdfVector q = CarreraDualContouring.ClosestPointOnTriangle(p, vertices[triangles[3 * triangle]], vertices[triangles[3 * triangle + 1]],
                            vertices[triangles[3 * triangle + 2]], out wa, out wb, out wc);
                        double d = (q - p).LengthSquared();
                        if (d < distanceSquared || (d == distanceSquared && triangle < best))
                        {
                            distanceSquared = d;
                            closest = q;
                            best = triangle;
                        }
                    }
                }
                else
                {
                    int a = node + 1;
                    int b = right[node];
                    if (BoxDistanceSquared(a, p) < BoxDistanceSquared(b, p))
                    {
                        stack[top++] = b;
                        stack[top++] = a;
                    }
                    else
                    {
                        stack[top++] = a;
                        stack[top++] = b;
                    }
                }
            }
            return best;
        }
    }

    // CarreraDualContouring Definition
    public static class CarreraDualContouring
    {
        // The corner order of the authors' code: the corners of the cell and the edges between them
        internal static readonly int[] CornerX = { 0, 1, 1, 0, 0, 1, 1, 0 };
        internal static readonly int[] CornerY = { 0, 0, 1, 1, 0, 0, 1, 1 };
        internal static readonly int[] CornerZ = { 0, 0, 0, 0, 1, 1, 1, 1 };
        internal static readonly int[] EdgePairs = { 0, 1, 1, 2, 2, 3, 3, 0, 4, 5, 5, 6, 6, 7, 7, 4, 0, 4, 1, 5, 2, 6, 3, 7 };

        // The corners of the faces +X, -X, +Y, -Y, +Z, -Z in cyclic order
        internal static readonly int[] FaceCorners = { 1, 5, 6, 2, 0, 3, 7, 4, 2, 6, 7, 3, 0, 4, 5, 1, 4, 7, 6, 5, 0, 1, 2, 3 };

        // The edge between two corners of a cell
        private static int EdgeIndex(int a, int b)
        {
            for (int e = 0; e < 12; ++e)
            {
                if ((EdgePairs[2 * e] == a && EdgePairs[2 * e + 1] == b) || (EdgePairs[2 * e] == b && EdgePairs[2 * e + 1] == a))
                {
                    return e;
                }
            }
            return -1;
        }

        // The edge of a cell along axis whose node at the lower end of the cell is offset by (first, second) along the other two axes
        // (the next axis and the one after it)
        private static readonly int[] LocalXEdges = { 0, 2, 4, 6 };
        private static readonly int[] LocalYEdges = { 3, 1, 7, 5 };
        private static readonly int[] LocalZEdges = { 8, 9, 11, 10 };

        // The two other axes of an edge in the order of the cells around it in the authors' code: (y, z), (x, z) and (x, y)
        private static int FirstAxis(int axis)
        {
            return axis == 0 ? 1 : 0;
        }

        private static int SecondAxis(int axis)
        {
            return axis == 2 ? 1 : 2;
        }

        private static int LocalEdge(int axis, int offsetFirst, int offsetSecond)
        {
            int slot = offsetFirst + 2 * offsetSecond;
            return axis == 0 ? LocalXEdges[slot] : (axis == 1 ? LocalYEdges[slot] : LocalZEdges[slot]);
        }

        public static ContouringMesh Extract(Func<SdfVector, double> field, SdfVector lower, SdfVector upper, int resolution, CarreraOptions options)
        {
            ContouringGrid grid = new ContouringGrid(lower, upper, resolution);
            return Extract(grid, grid.Sample(field), options);
        }

        public static ContouringMesh Extract(ContouringGrid grid, double[] values, CarreraOptions options)
        {
            CarreraState state = new CarreraState(grid, values, options);
            return state.Run();
        }

        // The four cells around the edge that leaves node ijk along axis, in the order in which their vertices make a quad whose normal
        // points from the inside to the outside; null where the edge is on the border of the box
        public static int[] QuadCells(ContouringGrid grid, int axis, int[] ijk, bool lowerInside)
        {
            int axisU = (axis + 1) % 3;
            int axisV = (axis + 2) % 3;
            int[] offsetU = { -1, 0, 0, -1 };
            int[] offsetV = { -1, -1, 0, 0 };
            int[] quad = new int[4];
            for (int n = 0; n < 4; ++n)
            {
                int[] cell = { ijk[0], ijk[1], ijk[2] };
                cell[axisU] += offsetU[n];
                cell[axisV] += offsetV[n];
                if (cell[axisU] < 0 || cell[axisU] >= grid.CellsAlong(axisU) || cell[axisV] < 0 || cell[axisV] >= grid.CellsAlong(axisV))
                {
                    return null;
                }
                quad[n] = grid.CellIndex(cell[0], cell[1], cell[2]);
            }
            if (!lowerInside)
            {
                int swap = quad[1];
                quad[1] = quad[3];
                quad[3] = swap;
            }
            return quad;
        }


        // The closest point of a triangle to p, and the barycentric weights of its three vertices (Ericson, Real-Time Collision Detection)
        public static SdfVector ClosestPointOnTriangle(SdfVector p, SdfVector a, SdfVector b, SdfVector c, out double wa, out double wb, out double wc)
        {
            SdfVector ab = b - a;
            SdfVector ac = c - a;
            SdfVector ap = p - a;
            double d1 = SdfVector.Dot(ab, ap);
            double d2 = SdfVector.Dot(ac, ap);
            if (d1 <= 0 && d2 <= 0)
            {
                wa = 1; wb = 0; wc = 0;
                return a;
            }
            SdfVector bp = p - b;
            double d3 = SdfVector.Dot(ab, bp);
            double d4 = SdfVector.Dot(ac, bp);
            if (d3 >= 0 && d4 <= d3)
            {
                wa = 0; wb = 1; wc = 0;
                return b;
            }
            double vc = d1 * d4 - d3 * d2;
            if (vc <= 0 && d1 >= 0 && d3 <= 0)
            {
                double v = d1 / (d1 - d3);
                wa = 1 - v; wb = v; wc = 0;
                return a + v * ab;
            }
            SdfVector cp = p - c;
            double d5 = SdfVector.Dot(ab, cp);
            double d6 = SdfVector.Dot(ac, cp);
            if (d6 >= 0 && d5 <= d6)
            {
                wa = 0; wb = 0; wc = 1;
                return c;
            }
            double vb = d5 * d2 - d1 * d6;
            if (vb <= 0 && d2 >= 0 && d6 <= 0)
            {
                double w = d2 / (d2 - d6);
                wa = 1 - w; wb = 0; wc = w;
                return a + w * ac;
            }
            double va = d3 * d6 - d5 * d4;
            if (va <= 0 && (d4 - d3) >= 0 && (d5 - d6) >= 0)
            {
                double w = (d4 - d3) / ((d4 - d3) + (d5 - d6));
                wa = 0; wb = 1 - w; wc = w;
                return b + w * (c - b);
            }
            double denominator = 1.0 / (va + vb + vc);
            double bv = vb * denominator;
            double cw = vc * denominator;
            wa = 1 - bv - cw; wb = bv; wc = cw;
            return a + bv * ab + cw * ac;
        }


        // The normal equations of one row: the row r with right side b and weight w (that is, sqrt(w) r x = sqrt(w) b)
        internal static void Accumulate(double[] matrix, double[] right, SdfVector row, double rhs, double weight)
        {
            matrix[0] += weight * row.x * row.x;
            matrix[1] += weight * row.x * row.y;
            matrix[2] += weight * row.x * row.z;
            matrix[4] += weight * row.y * row.y;
            matrix[5] += weight * row.y * row.z;
            matrix[8] += weight * row.z * row.z;
            right[0] += weight * row.x * rhs;
            right[1] += weight * row.y * rhs;
            right[2] += weight * row.z * rhs;
        }

        internal static SdfVector Solve3(double[] m, double[] b, SdfVector fallback)
        {
            double a00 = m[0], a01 = m[1], a02 = m[2], a11 = m[4], a12 = m[5], a22 = m[8];
            double c00 = a11 * a22 - a12 * a12;
            double c01 = a02 * a12 - a01 * a22;
            double c02 = a01 * a12 - a02 * a11;
            double determinant = a00 * c00 + a01 * c01 + a02 * c02;
            if (!(Math.Abs(determinant) > 1e-300))
            {
                return fallback;
            }
            double c11 = a00 * a22 - a02 * a02;
            double c12 = a01 * a02 - a00 * a12;
            double c22 = a00 * a11 - a01 * a01;
            double x = (c00 * b[0] + c01 * b[1] + c02 * b[2]) / determinant;
            double y = (c01 * b[0] + c11 * b[1] + c12 * b[2]) / determinant;
            double z = (c02 * b[0] + c12 * b[1] + c22 * b[2]) / determinant;
            return new SdfVector(x, y, z);
        }


        // The eigenvalues and eigenvectors of a symmetric 3x3 matrix (cyclic Jacobi sweeps): vectors[r + 3 n] is component r of the vector of values[n]
        internal static void EigenSymmetric(double[] symmetric, out double[] values, out double[] vectors)
        {
            double[,] a = new double[3, 3];
            double[,] v = new double[3, 3];
            for (int i = 0; i < 3; ++i)
            {
                for (int j = 0; j < 3; ++j)
                {
                    a[i, j] = symmetric[3 * i + j];
                    v[i, j] = i == j ? 1 : 0;
                }
            }
            for (int sweep = 0; sweep < 32; ++sweep)
            {
                double off = Math.Abs(a[0, 1]) + Math.Abs(a[0, 2]) + Math.Abs(a[1, 2]);
                if (off < 1e-300)
                {
                    break;
                }
                for (int p = 0; p < 2; ++p)
                {
                    for (int q = p + 1; q < 3; ++q)
                    {
                        if (Math.Abs(a[p, q]) < 1e-300)
                        {
                            continue;
                        }
                        double theta = (a[q, q] - a[p, p]) / (2 * a[p, q]);
                        double t = Math.Sign(theta == 0 ? 1 : theta) / (Math.Abs(theta) + Math.Sqrt(theta * theta + 1));
                        double cosine = 1 / Math.Sqrt(t * t + 1);
                        double sine = t * cosine;
                        for (int r = 0; r < 3; ++r)
                        {
                            double arp = a[r, p];
                            double arq = a[r, q];
                            a[r, p] = cosine * arp - sine * arq;
                            a[r, q] = sine * arp + cosine * arq;
                        }
                        for (int r = 0; r < 3; ++r)
                        {
                            double apr = a[p, r];
                            double aqr = a[q, r];
                            a[p, r] = cosine * apr - sine * aqr;
                            a[q, r] = sine * apr + cosine * aqr;
                        }
                        for (int r = 0; r < 3; ++r)
                        {
                            double vrp = v[r, p];
                            double vrq = v[r, q];
                            v[r, p] = cosine * vrp - sine * vrq;
                            v[r, q] = sine * vrp + cosine * vrq;
                        }
                    }
                }
            }
            values = new double[] { a[0, 0], a[1, 1], a[2, 2] };
            vectors = new double[9];
            for (int n = 0; n < 3; ++n)
            {
                for (int r = 0; r < 3; ++r)
                {
                    vectors[r + 3 * n] = v[r, n];
                }
            }
        }

        // The unit eigenvector of the smallest eigenvalue of a symmetric 3x3 matrix
        public static SdfVector SmallestEigenvector(double[] symmetric)
        {
            double[] values;
            double[] vectors;
            EigenSymmetric(symmetric, out values, out vectors);
            int smallest = 0;
            for (int i = 1; i < 3; ++i)
            {
                if (values[i] < values[smallest])
                {
                    smallest = i;
                }
            }
            return new SdfVector(vectors[3 * smallest], vectors[1 + 3 * smallest], vectors[2 + 3 * smallest]);
        }

        public static void AddTriangle(ContouringMesh mesh, int a, int b, int c)
        {
            mesh.triangles.Add(a);
            mesh.triangles.Add(b);
            mesh.triangles.Add(c);
        }

        // The state of the optimization, in the scaled frame in which the longest side of the box is 1
        private sealed class CarreraState
        {
            private readonly ContouringGrid grid;
            private readonly CarreraOptions options;
            private readonly int cx, cy, cz;
            private readonly int cellCount;
            private readonly double h;
            private readonly double scale;
            private readonly double[] s;
            private readonly bool[] hasVertex;
            private readonly SdfVector[] vertex;
            private readonly SdfVector[] hermitePoint;
            private readonly SdfVector[] hermiteNormal;
            private readonly ushort[] hermiteMask;
            private readonly SdfVector[] facePoint;
            private readonly byte[] faceMask;
            private int[] edgeCells = new int[0];
            private int[] edgeLocals = new int[0];

            // The spheres assigned to the cells, by cell and sorted by radius
            private int[] sphereStart = new int[0];
            private SdfVector[] sphereCentre = new SdfVector[0];
            private double[] sphereRadius = new double[0];
            private sbyte[] sphereSign = new sbyte[0];

            public CarreraState(ContouringGrid grid, double[] values, CarreraOptions options)
            {
                this.grid = grid;
                this.options = options;
                cx = grid.cellsX;
                cy = grid.cellsY;
                cz = grid.cellsZ;
                cellCount = grid.CellCount;
                double extent = grid.cell * Math.Max(cx, Math.Max(cy, cz));
                scale = 1.0 / extent;
                h = grid.cell * scale;
                s = new double[values.Length];
                for (int i = 0; i < values.Length; ++i)
                {
                    // A node that is exactly on the surface is moved off it by a tiny amount: the method needs strict sign changes
                    s[i] = values[i] == 0 ? 1e-9 : values[i] * scale;
                }
                hasVertex = new bool[cellCount];
                vertex = new SdfVector[cellCount];
                hermitePoint = new SdfVector[12 * cellCount];
                hermiteNormal = new SdfVector[12 * cellCount];
                hermiteMask = new ushort[cellCount];
                facePoint = new SdfVector[6 * cellCount];
                faceMask = new byte[cellCount];
            }

            private SdfVector Node(int i, int j, int k)
            {
                return new SdfVector(i * h, j * h, k * h);
            }

            private double NodeValue(int i, int j, int k)
            {
                return s[grid.NodeIndex(i, j, k)];
            }

            // The gradient of the trilinear interpolant of the eight values of a cell at p (clamped to the cell)
            private SdfVector TrilinearGradientAt(double[] c, int ci, int cj, int ck, SdfVector p)
            {
                double u = Math.Max(0, Math.Min(1, (p.x - ci * h) / h));
                double v = Math.Max(0, Math.Min(1, (p.y - cj * h) / h));
                double w = Math.Max(0, Math.Min(1, (p.z - ck * h) / h));
                double omu = 1 - u, omv = 1 - v, omw = 1 - w;
                double du = (c[1] - c[0]) * omv * omw + (c[2] - c[3]) * v * omw + (c[5] - c[4]) * omv * w + (c[6] - c[7]) * v * w;
                double dv = (c[3] - c[0]) * omu * omw + (c[2] - c[1]) * u * omw + (c[7] - c[4]) * omu * w + (c[6] - c[5]) * u * w;
                double dw = (c[4] - c[0]) * omu * omv + (c[5] - c[1]) * u * omv + (c[7] - c[3]) * omu * v + (c[6] - c[2]) * u * v;
                return new SdfVector(du / h, dv / h, dw / h);
            }

            // The Hermite points and normals of the cells, from the values at the nodes only
            private void GenerateCells()
            {
                Parallel.For(0, cz, (int k) =>
                {
                    double[] c = new double[8];
                    for (int j = 0; j < cy; ++j)
                    {
                        for (int i = 0; i < cx; ++i)
                        {
                            int cell = grid.CellIndex(i, j, k);
                            bool negative = false;
                            bool positive = false;
                            for (int n = 0; n < 8; ++n)
                            {
                                c[n] = NodeValue(i + CornerX[n], j + CornerY[n], k + CornerZ[n]);
                                negative |= c[n] < 0;
                                positive |= c[n] > 0;
                            }
                            if (!(negative && positive))
                            {
                                continue;
                            }
                            hasVertex[cell] = true;
                            for (int e = 0; e < 12; ++e)
                            {
                                int a = EdgePairs[2 * e];
                                int b = EdgePairs[2 * e + 1];
                                double fa = c[a];
                                double fb = c[b];
                                if (fa * fb > 0)
                                {
                                    continue;
                                }
                                double t = fa / (fa - fb + 1e-16);
                                SdfVector pa = Node(i + CornerX[a], j + CornerY[a], k + CornerZ[a]);
                                SdfVector pb = Node(i + CornerX[b], j + CornerY[b], k + CornerZ[b]);
                                SdfVector p = (1 - t) * pa + t * pb;
                                SdfVector n = TrilinearGradientAt(c, i, j, k, p);
                                double length = n.Length();
                                if (length > 0)
                                {
                                    n = n / length;
                                }
                                hermitePoint[12 * cell + e] = p;
                                hermiteNormal[12 * cell + e] = n;
                                hermiteMask[cell] |= (ushort)(1 << e);
                            }
                        }
                    }
                });
            }

            // The edges of the grid that have the four cells around them, a vertex in each of them and Hermite data in the first: the four cells
            // (the one at the lower node of the edge first) and the number of the edge in each of them
            private void FindEdges()
            {
                List<int> cellList = new List<int>();
                List<int> localList = new List<int>();
                for (int k = 0; k <= cz; ++k)
                {
                    for (int j = 0; j <= cy; ++j)
                    {
                        for (int i = 0; i <= cx; ++i)
                        {
                            int[] node = { i, j, k };
                            for (int axis = 0; axis < 3; ++axis)
                            {
                                if (node[axis] >= grid.CellsAlong(axis))
                                {
                                    continue;
                                }
                                int first = FirstAxis(axis);
                                int second = SecondAxis(axis);
                                if (node[first] < 1 || node[first] > grid.CellsAlong(first) - 1 || node[second] < 1 || node[second] > grid.CellsAlong(second) - 1)
                                {
                                    continue;
                                }
                                int[] cells = new int[4];
                                int[] locals = new int[4];
                                bool valid = true;
                                for (int n = 0; n < 4; ++n)
                                {
                                    int offsetFirst = n == 1 || n == 3 ? 1 : 0;
                                    int offsetSecond = n == 2 || n == 3 ? 1 : 0;
                                    int[] cell = { i, j, k };
                                    cell[first] -= offsetFirst;
                                    cell[second] -= offsetSecond;
                                    cells[n] = grid.CellIndex(cell[0], cell[1], cell[2]);
                                    locals[n] = LocalEdge(axis, offsetFirst, offsetSecond);
                                    valid &= hasVertex[cells[n]];
                                }
                                if (!valid || (hermiteMask[cells[0]] & (1 << locals[0])) == 0)
                                {
                                    continue;
                                }
                                for (int n = 0; n < 4; ++n)
                                {
                                    cellList.Add(cells[n]);
                                    localList.Add(locals[n]);
                                }
                            }
                        }
                    }
                }
                edgeCells = cellList.ToArray();
                edgeLocals = localList.ToArray();
            }

            // The normals of an edge are averaged over its four cells
            private void AverageHermiteNormals()
            {
                for (int e = 0; e < edgeCells.Length / 4; ++e)
                {
                    SdfVector sum = new SdfVector(0, 0, 0);
                    for (int n = 0; n < 4; ++n)
                    {
                        SdfVector normal = hermiteNormal[12 * edgeCells[4 * e + n] + edgeLocals[4 * e + n]];
                        if (normal.Length() > 0)
                        {
                            sum = sum + normal;
                        }
                    }
                    double length = sum.Length();
                    if (length > 0)
                    {
                        sum = sum / length;
                    }
                    for (int n = 0; n < 4; ++n)
                    {
                        hermiteNormal[12 * edgeCells[4 * e + n] + edgeLocals[4 * e + n]] = sum;
                    }
                }
            }

            private SdfVector Centroid(int cell)
            {
                SdfVector sum = new SdfVector(0, 0, 0);
                int n = 0;
                for (int e = 0; e < 12; ++e)
                {
                    if ((hermiteMask[cell] & (1 << e)) != 0)
                    {
                        sum = sum + hermitePoint[12 * cell + e];
                        ++n;
                    }
                }
                return n > 0 ? sum / n : sum;
            }

            // The point that the normal equations ata x = atb give with the singular values of ata that are at most the threshold dropped,
            // as the pseudoinverse of ata applied to the right side with the centroid taken out: x = centroid + pinv(ata) (atb - ata centroid)
            private static SdfVector SolveTruncated(double[] ata, double[] atb, SdfVector centroid, double threshold)
            {
                double[] values;
                double[] vectors;
                CarreraDualContouring.EigenSymmetric(ata, out values, out vectors);
                double[] rhs = new double[3];
                double[] c = { centroid.x, centroid.y, centroid.z };
                for (int r = 0; r < 3; ++r)
                {
                    rhs[r] = atb[r] - (ata[3 * r] * c[0] + ata[3 * r + 1] * c[1] + ata[3 * r + 2] * c[2]);
                }
                double[] x = { 0, 0, 0 };
                for (int n = 0; n < 3; ++n)
                {
                    if (values[n] > threshold)
                    {
                        double projection = (vectors[0 + 3 * n] * rhs[0] + vectors[1 + 3 * n] * rhs[1] + vectors[2 + 3 * n] * rhs[2]) / values[n];
                        for (int r = 0; r < 3; ++r)
                        {
                            x[r] += vectors[r + 3 * n] * projection;
                        }
                    }
                }
                return new SdfVector(c[0] + x[0], c[1] + x[1], c[2] + x[2]);
            }

            private static void AddRow(double[] ata, double[] atb, SdfVector row, double rhs)
            {
                double x = row.x, y = row.y, z = row.z;
                ata[0] += x * x; ata[1] += x * y; ata[2] += x * z;
                ata[3] += y * x; ata[4] += y * y; ata[5] += y * z;
                ata[6] += z * x; ata[7] += z * y; ata[8] += z * z;
                atb[0] += x * rhs; atb[1] += y * rhs; atb[2] += z * rhs;
            }

            // The initial vertices: the least squares point of the planes of the Hermite data
            private void InitialVertices()
            {
                Parallel.For(0, cellCount, (int cell) =>
                {
                    if (!hasVertex[cell])
                    {
                        return;
                    }
                    if (hermiteMask[cell] == 0)
                    {
                        hasVertex[cell] = false;
                        return;
                    }
                    double[] ata = new double[9];
                    double[] atb = new double[3];
                    for (int e = 0; e < 12; ++e)
                    {
                        if ((hermiteMask[cell] & (1 << e)) == 0)
                        {
                            continue;
                        }
                        SdfVector n = hermiteNormal[12 * cell + e];
                        double length = n.Length();
                        if (length > 0)
                        {
                            n = n / length;
                        }
                        AddRow(ata, atb, n, SdfVector.Dot(n, hermitePoint[12 * cell + e]));
                    }
                    vertex[cell] = SolveTruncated(ata, atb, Centroid(cell), 0.01);
                });
            }

            // The quads of the vertices around the edges that change sign: the vertex index of each cell and the quads (four indices each)
            private SdfVector[] ExtractQuads(out int[] quads)
            {
                int[] cellVertex = new int[cellCount];
                List<SdfVector> positions = new List<SdfVector>();
                for (int cell = 0; cell < cellCount; ++cell)
                {
                    cellVertex[cell] = -1;
                    if (hasVertex[cell])
                    {
                        cellVertex[cell] = positions.Count;
                        positions.Add(vertex[cell]);
                    }
                }
                List<int> quadList = new List<int>();
                int[] cellsOfEdge = new int[4];
                for (int axis = 0; axis < 3; ++axis)
                {
                    int first = FirstAxis(axis);
                    int second = SecondAxis(axis);
                    for (int k = 0; k <= cz; ++k)
                    {
                        for (int j = 0; j <= cy; ++j)
                        {
                            for (int i = 0; i <= cx; ++i)
                            {
                                int[] node = { i, j, k };
                                if (node[axis] >= grid.CellsAlong(axis) || node[first] < 1 || node[first] > grid.CellsAlong(first) - 1
                                    || node[second] < 1 || node[second] > grid.CellsAlong(second) - 1)
                                {
                                    continue;
                                }
                                int[] next = { i, j, k };
                                next[axis] += 1;
                                double s0 = NodeValue(i, j, k);
                                double s1 = NodeValue(next[0], next[1], next[2]);
                                if (!(s0 * s1 < 0))
                                {
                                    continue;
                                }
                                // The cells in the cyclic order of the authors' code: (-1,-1), (0,-1), (0,0), (-1,0) along the other two axes
                                int[] offsetFirst = { -1, 0, 0, -1 };
                                int[] offsetSecond = { -1, -1, 0, 0 };
                                bool valid = true;
                                for (int n = 0; n < 4; ++n)
                                {
                                    int[] cell = { i, j, k };
                                    cell[first] += offsetFirst[n];
                                    cell[second] += offsetSecond[n];
                                    cellsOfEdge[n] = cellVertex[grid.CellIndex(cell[0], cell[1], cell[2])];
                                    valid &= cellsOfEdge[n] >= 0;
                                }
                                if (!valid)
                                {
                                    continue;
                                }
                                // The quad faces the side where the field grows. The authors flip it where its normal disagrees with the gradient
                                // of the grid at the edge; that test is wrong for a folded quad and leaves an inconsistent mesh, so the same
                                // decision is made from the order of the cells and the sign change (the same where their test is right)
                                bool rightHanded = axis != 1;
                                bool growsAlong = s1 > s0;
                                int c1 = cellsOfEdge[1];
                                int c3 = cellsOfEdge[3];
                                if (growsAlong != rightHanded)
                                {
                                    int swap = c1;
                                    c1 = c3;
                                    c3 = swap;
                                }
                                quadList.Add(cellsOfEdge[0]);
                                quadList.Add(c1);
                                quadList.Add(cellsOfEdge[2]);
                                quadList.Add(c3);
                            }
                        }
                    }
                }
                quads = quadList.ToArray();
                return positions.ToArray();
            }

            // The spheres of the grid nodes assigned to the cell of their closest point of the mesh
            private void AssignSpheres(SdfVector[] positions, int[] quads, int outer)
            {
                int quadCount = quads.Length / 4;
                int[] triangles = new int[6 * quadCount];
                for (int q = 0; q < quadCount; ++q)
                {
                    triangles[6 * q + 0] = quads[4 * q + 0];
                    triangles[6 * q + 1] = quads[4 * q + 1];
                    triangles[6 * q + 2] = quads[4 * q + 2];
                    triangles[6 * q + 3] = quads[4 * q + 0];
                    triangles[6 * q + 4] = quads[4 * q + 2];
                    triangles[6 * q + 5] = quads[4 * q + 3];
                }
                sphereStart = new int[cellCount + 1];
                if (positions.Length == 0 || quadCount == 0)
                {
                    sphereCentre = new SdfVector[0];
                    sphereRadius = new double[0];
                    sphereSign = new sbyte[0];
                    return;
                }
                double cellDiagonal = h * Math.Sqrt(3.0);
                int nodeCount = s.Length;
                int bounded = Math.Min(options.maxBatch, nodeCount);
                List<int> batch = new List<int>();
                List<int> others = new List<int>();
                double band = options.narrowBand > 0 ? options.narrowBand * cellDiagonal : double.MaxValue;
                for (int node = 0; node < nodeCount; ++node)
                {
                    if (Math.Abs(s[node]) < band)
                    {
                        batch.Add(node);
                    }
                    else
                    {
                        others.Add(node);
                    }
                }
                if (batch.Count < bounded)
                {
                    int needed = bounded - batch.Count;
                    Random random = new Random(unchecked(options.seed * 7919 + outer));
                    for (int n = 0; n < needed && n < others.Count; ++n)
                    {
                        int pick = n + random.Next(others.Count - n);
                        int swap = others[n];
                        others[n] = others[pick];
                        others[pick] = swap;
                        batch.Add(others[n]);
                    }
                }
                TriangleTree tree = new TriangleTree(positions, triangles);
                int batchCount = batch.Count;
                int[] chosenCell = new int[batchCount];
                Parallel.For(0, batchCount, (int b) =>
                {
                    int node = batch[b];
                    chosenCell[b] = -1;
                    int ci, cj, ck;
                    grid.NodeCoordinates(node, out ci, out cj, out ck);
                    SdfVector centre = Node(ci, cj, ck);
                    SdfVector closest;
                    double distanceSquared;
                    if (tree.Closest(centre, out closest, out distanceSquared) < 0)
                    {
                        return;
                    }
                    double radius = Math.Abs(s[node]);
                    if (Math.Sqrt(distanceSquared) - radius >= cellDiagonal)
                    {
                        return;
                    }
                    int i = Math.Max(0, Math.Min(cx - 1, (int)Math.Floor(closest.x / h)));
                    int j = Math.Max(0, Math.Min(cy - 1, (int)Math.Floor(closest.y / h)));
                    int k = Math.Max(0, Math.Min(cz - 1, (int)Math.Floor(closest.z / h)));
                    chosenCell[b] = grid.CellIndex(i, j, k);
                });
                int total = 0;
                for (int b = 0; b < batchCount; ++b)
                {
                    if (chosenCell[b] >= 0)
                    {
                        ++sphereStart[chosenCell[b] + 1];
                        ++total;
                    }
                }
                for (int cell = 0; cell < cellCount; ++cell)
                {
                    sphereStart[cell + 1] += sphereStart[cell];
                }
                int[] fill = new int[cellCount];
                int[] members = new int[total];
                for (int b = 0; b < batchCount; ++b)
                {
                    if (chosenCell[b] >= 0)
                    {
                        members[sphereStart[chosenCell[b]] + fill[chosenCell[b]]++] = batch[b];
                    }
                }
                sphereCentre = new SdfVector[total];
                sphereRadius = new double[total];
                sphereSign = new sbyte[total];
                Parallel.For(0, cellCount, (int cell) =>
                {
                    int begin = sphereStart[cell];
                    int length = sphereStart[cell + 1] - begin;
                    if (length == 0)
                    {
                        return;
                    }
                    double[] keys = new double[length];
                    int[] items = new int[length];
                    for (int n = 0; n < length; ++n)
                    {
                        items[n] = members[begin + n];
                        keys[n] = Math.Abs(s[items[n]]);
                    }
                    Array.Sort(keys, items);
                    for (int n = 0; n < length; ++n)
                    {
                        int ci, cj, ck;
                        grid.NodeCoordinates(items[n], out ci, out cj, out ck);
                        sphereCentre[begin + n] = Node(ci, cj, ck);
                        sphereRadius[begin + n] = keys[n];
                        sphereSign[begin + n] = (sbyte)(s[items[n]] >= 0 ? 1 : -1);
                    }
                });
            }

            // The point where the segment between the vertices of two neighbouring cells crosses their common face, moved by weight towards
            // the new point from the one of the previous outer iteration
            private void ComputeFaceIntersections()
            {
                int[,] directions = { { 1, 0, 0 }, { -1, 0, 0 }, { 0, 1, 0 }, { 0, -1, 0 }, { 0, 0, 1 }, { 0, 0, -1 } };
                double weight = options.faceWeight;
                Parallel.For(0, cz, (int k) =>
                {
                    for (int j = 0; j < cy; ++j)
                    {
                        for (int i = 0; i < cx; ++i)
                        {
                            int cell = grid.CellIndex(i, j, k);
                            if (!hasVertex[cell])
                            {
                                continue;
                            }
                            SdfVector v = vertex[cell];
                            SdfVector lowCorner = Node(i, j, k);
                            SdfVector highCorner = Node(i + 1, j + 1, k + 1);
                            for (int d = 0; d < 6; ++d)
                            {
                                int ni = i + directions[d, 0];
                                int nj = j + directions[d, 1];
                                int nk = k + directions[d, 2];
                                if (ni < 0 || ni >= cx || nj < 0 || nj >= cy || nk < 0 || nk >= cz)
                                {
                                    continue;
                                }
                                int neighbour = grid.CellIndex(ni, nj, nk);
                                if (!hasVertex[neighbour])
                                {
                                    continue;
                                }
                                SdfVector direction = vertex[neighbour] - v;
                                int axis = d / 2;
                                double plane = (d % 2 == 0) ? ContouringGrid.Component(highCorner, axis) : ContouringGrid.Component(lowCorner, axis);
                                double numerator = plane - ContouringGrid.Component(v, axis);
                                double denominator = ContouringGrid.Component(direction, axis);
                                if (Math.Abs(denominator) < 1e-9)
                                {
                                    continue;
                                }
                                double t = numerator / denominator;
                                if (t >= -1e-6 && t <= 1.0 + 1e-6)
                                {
                                    SdfVector intersection = v + t * direction;
                                    if ((faceMask[cell] & (1 << d)) == 0)
                                    {
                                        facePoint[6 * cell + d] = intersection;
                                        faceMask[cell] |= (byte)(1 << d);
                                    }
                                    else
                                    {
                                        facePoint[6 * cell + d] = intersection * weight + facePoint[6 * cell + d] * (1.0 - weight);
                                    }
                                }
                            }
                        }
                    }
                });
            }

            // Equations 6 and 7: the Hermite tuples of each edge move towards the plane that the four vertices around the edge fit
            private void UpdateHermiteData()
            {
                for (int e = 0; e < edgeCells.Length / 4; ++e)
                {
                    SdfVector[] around = new SdfVector[4];
                    SdfVector centroid = new SdfVector(0, 0, 0);
                    for (int n = 0; n < 4; ++n)
                    {
                        around[n] = vertex[edgeCells[4 * e + n]];
                        centroid = centroid + around[n];
                    }
                    centroid = centroid / 4.0;
                    double[] covariance = new double[9];
                    for (int n = 0; n < 4; ++n)
                    {
                        SdfVector d = around[n] - centroid;
                        double[] r = { d.x, d.y, d.z };
                        for (int a = 0; a < 3; ++a)
                        {
                            for (int b = 0; b < 3; ++b)
                            {
                                covariance[3 * a + b] += r[a] * r[b];
                            }
                        }
                    }
                    SdfVector normal = CarreraDualContouring.SmallestEigenvector(covariance).Normalized();
                    int cell0 = edgeCells[4 * e];
                    int local0 = edgeLocals[4 * e];
                    int cornerA = EdgePairs[2 * local0];
                    int cornerB = EdgePairs[2 * local0 + 1];
                    int ci, cj, ck;
                    grid.CellCoordinates(cell0, out ci, out cj, out ck);
                    SdfVector pA = Node(ci + CornerX[cornerA], cj + CornerY[cornerA], ck + CornerZ[cornerA]);
                    SdfVector pB = Node(ci + CornerX[cornerB], cj + CornerY[cornerB], ck + CornerZ[cornerB]);
                    double sA = NodeValue(ci + CornerX[cornerA], cj + CornerY[cornerA], ck + CornerZ[cornerA]);
                    SdfVector outward = (pB - pA).Normalized() * (sA < 0 ? -1.0 : 1.0);
                    if (SdfVector.Dot(normal, outward) > 0)
                    {
                        normal = -normal;
                    }
                    for (int n = 0; n < 4; ++n)
                    {
                        int index = 12 * edgeCells[4 * e + n] + edgeLocals[4 * e + n];
                        SdfVector existing = hermiteNormal[index];
                        if (normal.Length() > 0)
                        {
                            hermiteNormal[index] = ((1.0 - options.updateWeight) * existing + options.updateWeight * normal).Normalized();
                        }
                    }
                    SdfVector edgeDirection = (pB - pA).Normalized();
                    double denominator = SdfVector.Dot(normal, edgeDirection);
                    if (Math.Abs(denominator) > 1e-6)
                    {
                        double t = SdfVector.Dot(normal, centroid - pA) / denominator;
                        double edgeLength = (pB - pA).Length();
                        if (t < 0 || t > edgeLength)
                        {
                            continue;
                        }
                        SdfVector intersection = pA + t * edgeDirection;
                        for (int n = 0; n < 4; ++n)
                        {
                            int index = 12 * edgeCells[4 * e + n] + edgeLocals[4 * e + n];
                            hermitePoint[index] = (1.0 - options.pointWeight) * hermitePoint[index] + options.pointWeight * intersection;
                        }
                    }
                }
            }

            // The memory of one thread for the inner loop
            private sealed class Scratch
            {
                public readonly SdfVector[] localVertex = new SdfVector[1 + 12 + 6];
                public readonly int[] localTriangle = new int[3 * 24];
                public readonly int[] hermiteLocal = new int[12];
                public readonly double[] ata = new double[9];
                public readonly double[] atb = new double[3];
                public int triangleCount;
                public double[] alpha = new double[0];
                public double[] beta = new double[0];
                public double[] gamma = new double[0];
                public SdfVector[] hermiteOfSphere = new SdfVector[0];
                public SdfVector[] faceOfSphere = new SdfVector[0];
                public double[] radiusOfSphere = new double[0];
            }

            private static SdfVector Barycentric(SdfVector p, SdfVector v0, SdfVector v1, SdfVector v2)
            {
                SdfVector e1 = v1 - v0;
                SdfVector e2 = v2 - v0;
                SdfVector ep = p - v0;
                double d11 = SdfVector.Dot(e1, e1);
                double d12 = SdfVector.Dot(e1, e2);
                double d22 = SdfVector.Dot(e2, e2);
                double p1 = SdfVector.Dot(ep, e1);
                double p2 = SdfVector.Dot(ep, e2);
                double denominator = d11 * d22 - d12 * d12;
                if (Math.Abs(denominator) < 1e-12)
                {
                    return new SdfVector(1, 0, 0);
                }
                double beta = (d22 * p1 - d12 * p2) / denominator;
                double gamma = (d11 * p2 - d12 * p1) / denominator;
                return new SdfVector(1.0 - beta - gamma, beta, gamma);
            }

            // The local mesh of a cell (the vertex, the Hermite points and the face points) and the closest point of it to each sphere; false
            // where the cell has no face points or no triangles
            private bool Refine(int cell, Scratch scratch, SdfVector current)
            {
                if (faceMask[cell] == 0)
                {
                    return false;
                }
                int vertexCountLocal = 0;
                scratch.localVertex[vertexCountLocal++] = current;
                for (int e = 0; e < 12; ++e)
                {
                    scratch.hermiteLocal[e] = -1;
                    if ((hermiteMask[cell] & (1 << e)) != 0)
                    {
                        scratch.hermiteLocal[e] = vertexCountLocal;
                        scratch.localVertex[vertexCountLocal++] = hermitePoint[12 * cell + e];
                    }
                }
                int triangleCount = 0;
                for (int f = 0; f < 6; ++f)
                {
                    if ((faceMask[cell] & (1 << f)) == 0)
                    {
                        continue;
                    }
                    int faceIndex = vertexCountLocal;
                    scratch.localVertex[vertexCountLocal++] = facePoint[6 * cell + f];
                    for (int n = 0; n < 4; ++n)
                    {
                        int e = EdgeIndex(FaceCorners[4 * f + n], FaceCorners[4 * f + (n + 1) % 4]);
                        int hermiteIndex = scratch.hermiteLocal[e];
                        if (hermiteIndex >= 0)
                        {
                            scratch.localTriangle[3 * triangleCount + 0] = 0;
                            scratch.localTriangle[3 * triangleCount + 1] = hermiteIndex;
                            scratch.localTriangle[3 * triangleCount + 2] = faceIndex;
                            ++triangleCount;
                        }
                    }
                }
                if (triangleCount == 0)
                {
                    return false;
                }
                scratch.triangleCount = triangleCount;
                int begin = sphereStart[cell];
                int spheres = sphereStart[cell + 1] - begin;
                if (scratch.alpha.Length < spheres)
                {
                    int size = Math.Max(spheres, 2 * scratch.alpha.Length);
                    scratch.alpha = new double[size];
                    scratch.beta = new double[size];
                    scratch.gamma = new double[size];
                    scratch.hermiteOfSphere = new SdfVector[size];
                    scratch.faceOfSphere = new SdfVector[size];
                    scratch.radiusOfSphere = new double[size];
                }
                for (int n = 0; n < spheres; ++n)
                {
                    SdfVector centre = sphereCentre[begin + n];
                    double best = double.MaxValue;
                    int bestTriangle = -1;
                    SdfVector bestPoint = centre;
                    for (int t = 0; t < triangleCount; ++t)
                    {
                        double wa, wb, wc;
                        SdfVector q = ClosestPointOnTriangle(centre, scratch.localVertex[scratch.localTriangle[3 * t]],
                            scratch.localVertex[scratch.localTriangle[3 * t + 1]], scratch.localVertex[scratch.localTriangle[3 * t + 2]],
                            out wa, out wb, out wc);
                        double d = (q - centre).LengthSquared();
                        if (d < best)
                        {
                            best = d;
                            bestTriangle = t;
                            bestPoint = q;
                        }
                    }
                    SdfVector v0 = scratch.localVertex[scratch.localTriangle[3 * bestTriangle]];
                    SdfVector v1 = scratch.localVertex[scratch.localTriangle[3 * bestTriangle + 1]];
                    SdfVector v2 = scratch.localVertex[scratch.localTriangle[3 * bestTriangle + 2]];
                    SdfVector b = Barycentric(bestPoint, v0, v1, v2);
                    scratch.alpha[n] = b.x;
                    scratch.beta[n] = b.y;
                    scratch.gamma[n] = b.z;
                    scratch.hermiteOfSphere[n] = v1;
                    scratch.faceOfSphere[n] = v2;
                    // The radius of the sphere through the closest point q of the sphere to the mesh point: zero where the mesh point is the centre
                    scratch.radiusOfSphere[n] = (bestPoint - centre).Length() < 1e-9 ? 0.0 : sphereRadius[begin + n];
                }
                return spheres > 0;
            }

            // One solve of the inner loop: the Hermite rows, the distance rows and the proximal rows
            private SdfVector MinimizeQef(int cell, Scratch scratch, SdfVector previous)
            {
                double[] ata = scratch.ata;
                double[] atb = scratch.atb;
                Array.Clear(ata, 0, 9);
                Array.Clear(atb, 0, 3);
                for (int e = 0; e < 12; ++e)
                {
                    if ((hermiteMask[cell] & (1 << e)) == 0)
                    {
                        continue;
                    }
                    SdfVector scaled = options.hermiteWeight * hermiteNormal[12 * cell + e];
                    AddRow(ata, atb, scaled, SdfVector.Dot(scaled, hermitePoint[12 * cell + e]));
                }
                int begin = sphereStart[cell];
                int spheres = sphereStart[cell + 1] - begin;
                double rootSphereWeight = Math.Sqrt(options.sphereWeight);
                for (int n = 0; n < spheres; ++n)
                {
                    double alpha = scratch.alpha[n];
                    double beta = scratch.beta[n];
                    double gamma = scratch.gamma[n];
                    if (Math.Abs(alpha) < 1e-6)
                    {
                        alpha = 1.0;
                        beta = 0.0;
                        gamma = 0.0;
                    }
                    SdfVector centre = sphereCentre[begin + n];
                    SdfVector p = scratch.hermiteOfSphere[n];
                    SdfVector fip = scratch.faceOfSphere[n];
                    SdfVector t = alpha * previous + beta * p + gamma * fip;
                    SdfVector toMesh = t - centre;
                    double rho = toMesh.Length();
                    double radius = scratch.radiusOfSphere[n];
                    if (rho > radius && sphereSign[begin + n] < 0)
                    {
                        continue;
                    }
                    SdfVector q = rho < 1e-9 ? centre : centre + (toMesh / rho) * radius;
                    SdfVector d = q - centre;
                    double rhs = SdfVector.Dot(q, d) - beta * SdfVector.Dot(p, d) - gamma * SdfVector.Dot(fip, d);
                    AddRow(ata, atb, (alpha * rootSphereWeight) * d, rootSphereWeight * rhs);
                }
                double rootMu = Math.Sqrt(options.regularization);
                AddRow(ata, atb, new SdfVector(rootMu, 0, 0), rootMu * previous.x);
                AddRow(ata, atb, new SdfVector(0, rootMu, 0), rootMu * previous.y);
                AddRow(ata, atb, new SdfVector(0, 0, rootMu), rootMu * previous.z);
                return SolveTruncated(ata, atb, Centroid(cell), options.svdThreshold);
            }

            private void UpdateVertices()
            {
                double tolerance = options.innerTolerance;
                Parallel.For(0, cellCount, () => new Scratch(), (int cell, ParallelLoopState state, Scratch scratch) =>
                {
                    if (!hasVertex[cell])
                    {
                        return scratch;
                    }
                    SdfVector current = vertex[cell];
                    for (int inner = 0; inner < options.maxInner; ++inner)
                    {
                        SdfVector previous = current;
                        bool refined = Refine(cell, scratch, previous);
                        if (refined)
                        {
                            current = MinimizeQef(cell, scratch, previous);
                        }
                        if ((current - previous).Length() < tolerance)
                        {
                            break;
                        }
                    }
                    vertex[cell] = current;
                    return scratch;
                }, (Scratch scratch) => { });
            }

            public ContouringMesh Run()
            {
                GenerateCells();
                FindEdges();
                AverageHermiteNormals();
                InitialVertices();
                AverageHermiteNormals();
                int[] quads;
                SdfVector[] positions = ExtractQuads(out quads);
                // The method starts the outer loop from the centroids of the Hermite points, with the mesh of the first solve for the spheres
                for (int cell = 0; cell < cellCount; ++cell)
                {
                    if (hasVertex[cell])
                    {
                        vertex[cell] = Centroid(cell);
                    }
                }
                for (int outer = 0; outer < options.maxOuter; ++outer)
                {
                    AssignSpheres(positions, quads, outer);
                    ComputeFaceIntersections();
                    if (outer > 0)
                    {
                        UpdateHermiteData();
                    }
                    UpdateVertices();
                    positions = ExtractQuads(out quads);
                }
                return Output(positions, quads);
            }

            // The triangle mesh: each quad is split along its shorter diagonal
            private ContouringMesh Output(SdfVector[] positions, int[] quads)
            {
                ContouringMesh mesh = new ContouringMesh();
                for (int i = 0; i < positions.Length; ++i)
                {
                    mesh.vertices.Add(grid.lower + positions[i] / scale);
                }
                for (int q = 0; q < quads.Length / 4; ++q)
                {
                    int a = quads[4 * q], b = quads[4 * q + 1], c = quads[4 * q + 2], d = quads[4 * q + 3];
                    if ((positions[a] - positions[c]).LengthSquared() <= (positions[b] - positions[d]).LengthSquared())
                    {
                        AddTriangle(mesh, a, b, c);
                        AddTriangle(mesh, a, c, d);
                    }
                    else
                    {
                        AddTriangle(mesh, a, b, d);
                        AddTriangle(mesh, b, c, d);
                    }
                }
                return mesh;
            }
        }
    }
}
