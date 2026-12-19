// (not in pbrt-v4) sdfmesh.cs
//
// Triangle meshes as signed distance fields (what Octane calls vectorizing a mesh). SdfMeshDistance is the exact field: the distance
// to the closest point of the mesh found with a bounding volume hierarchy, signed by the angle weighted pseudonormal of the closest
// feature (Baerentzen and Aanaes 2005), which is exact for a closed, consistently oriented mesh. SdfGrid is a field sampled on a
// regular grid (baked from the exact one, or from any other field) with a cubic or a linear reconstruction.

using System;
using System.Collections.Generic;

namespace pbrt
{

    // How the inside of a mesh is told from the outside: by the pseudonormal of the closest feature (exact for a closed mesh, wrong near
    // holes), by the generalized winding number (Jacobson et al. 2013; a hole only blurs the sign), or by the pseudonormal for a closed
    // mesh and the hybrid of the two for any other
    public enum SdfMeshSign
    {
        Pseudonormal,
        Winding,
        Automatic
    }

    // SdfMeshDistance Definition
    public sealed class SdfMeshDistance : SdfNode
    {
        // The mesh is given by its vertices and the three indices of every triangle (counter clockwise seen from outside)
        public SdfMeshDistance(SdfVector[] vertices, int[] indices, SdfMeshSign sign)
        {
            this.vertices = vertices;
            int triangleCount = indices.Length / 3;
            this.indices = indices;
            faceNormals = new SdfVector[triangleCount];
            vertexNormals = new SdfVector[vertices.Length];
            Dictionary<long, SdfVector> edgeSums = new Dictionary<long, SdfVector>();
            Dictionary<long, int> edgeUses = new Dictionary<long, int>();
            for (int t = 0; t < triangleCount; ++t)
            {
                int i0 = indices[3 * t], i1 = indices[3 * t + 1], i2 = indices[3 * t + 2];
                SdfVector p0 = vertices[i0], p1 = vertices[i1], p2 = vertices[i2];
                SdfVector n = SdfVector.Cross(p1 - p0, p2 - p0);
                double length = n.Length();
                SdfVector faceNormal = length > 0 ? n / length : new SdfVector(0, 0, 0);
                faceNormals[t] = faceNormal;
                AddEdge(edgeSums, edgeUses, i0, i1, faceNormal);
                AddEdge(edgeSums, edgeUses, i1, i2, faceNormal);
                AddEdge(edgeSums, edgeUses, i2, i0, faceNormal);
                vertexNormals[i0] = vertexNormals[i0] + Angle(p1 - p0, p2 - p0) * faceNormal;
                vertexNormals[i1] = vertexNormals[i1] + Angle(p2 - p1, p0 - p1) * faceNormal;
                vertexNormals[i2] = vertexNormals[i2] + Angle(p0 - p2, p1 - p2) * faceNormal;
            }
            edgeNormals = edgeSums;
            // A closed mesh has every edge in exactly two triangles
            closed = true;
            foreach (KeyValuePair<long, int> use in edgeUses)
            {
                if (use.Value != 2)
                {
                    closed = false;
                    break;
                }
            }
            signMode = sign == SdfMeshSign.Winding ? 1 : 0;
            BuildHierarchy();
            if (sign == SdfMeshSign.Automatic)
            {
                // The pseudonormal is wrong where the shells of a closed mesh overlap or intersect themselves, and the winding number is
                // wrong (near 0.5) around the openings of a mesh that is not closed. The hybrid takes the winding number where it is
                // decisive and the pseudonormal where it is not. A closed mesh keeps the pseudonormal unless the two signs ever disagree
                // at the points of a grid.
                signMode = !closed || SignsDisagree() ? 2 : 0;
            }
        }

        // Whether the pseudonormal and the winding number give a different sign at the points of a grid over the box of the mesh
        // (points within a thousandth of the box of the surface are left out, where either can flip)
        private bool SignsDisagree()
        {
            VertexBounds(out SdfVector lowerBound, out SdfVector upperBound);
            SdfVector size = upperBound - lowerBound;
            double tolerance = 1e-3 * size.Length();
            const int count = 14;
            int disagreements = 0;
            for (int z = 0; z < count; ++z)
            {
                for (int y = 0; y < count; ++y)
                {
                    for (int x = 0; x < count; ++x)
                    {
                        // The grid covers the box with a jitter that is the same on every run
                        double jx = 0.5 + 0.37 * Math.Sin(12.9898 * x + 78.233 * y + 37.719 * z);
                        double jy = 0.5 + 0.37 * Math.Sin(39.346 * x + 11.135 * y + 83.155 * z);
                        double jz = 0.5 + 0.37 * Math.Sin(73.156 * x + 52.235 * y + 9.151 * z);
                        SdfVector p = new SdfVector(lowerBound.x + size.x * (x + jx) / count, lowerBound.y + size.y * (y + jy) / count,
                                                    lowerBound.z + size.z * (z + jz) / count);
                        double byPseudonormal = Signed(p, 0);
                        if (Math.Abs(byPseudonormal) < tolerance)
                        {
                            continue;
                        }
                        if ((byPseudonormal < 0) != (WindingNumber(p) > 0.5))
                        {
                            ++disagreements;
                        }
                    }
                }
            }
            return disagreements > 0;
        }

        // Whether every edge of the mesh belongs to two triangles
        public bool IsClosed()
        {
            return closed;
        }

        // Whether the winding number takes part in the sign (alone, or with the pseudonormal)
        public bool UsesWinding()
        {
            return signMode != 0;
        }

        private static double Angle(SdfVector a, SdfVector b)
        {
            double denominator = a.Length() * b.Length();
            if (denominator == 0)
            {
                return 0;
            }
            return Math.Acos(Math.Min(Math.Max(SdfVector.Dot(a, b) / denominator, -1), 1));
        }

        private static long EdgeKey(int i, int j)
        {
            return i < j ? (((long)i) << 32) | (uint)j : (((long)j) << 32) | (uint)i;
        }

        private static void AddEdge(Dictionary<long, SdfVector> sums, Dictionary<long, int> uses, int i, int j, SdfVector faceNormal)
        {
            long key = EdgeKey(i, j);
            sums.TryGetValue(key, out SdfVector current);
            sums[key] = current + faceNormal;
            uses.TryGetValue(key, out int count);
            uses[key] = count + 1;
        }

        // The bounds of the mesh vertices
        public void VertexBounds(out SdfVector lower, out SdfVector upper)
        {
            double x0 = double.MaxValue, y0 = double.MaxValue, z0 = double.MaxValue;
            double x1 = double.MinValue, y1 = double.MinValue, z1 = double.MinValue;
            for (int i = 0; i < vertices.Length; ++i)
            {
                x0 = Math.Min(x0, vertices[i].x);
                y0 = Math.Min(y0, vertices[i].y);
                z0 = Math.Min(z0, vertices[i].z);
                x1 = Math.Max(x1, vertices[i].x);
                y1 = Math.Max(y1, vertices[i].y);
                z1 = Math.Max(z1, vertices[i].z);
            }
            lower = new SdfVector(x0, y0, z0);
            upper = new SdfVector(x1, y1, z1);
        }

        // The hierarchy: nodes in depth first order; a leaf holds triangleCount triangles from firstTriangle of the ordered list
        private struct HierarchyNode
        {
            public double x0, y0, z0, x1, y1, z1;
            public int secondChild;
            public int firstTriangle;
            public int triangleCount;
            // For the winding number: the area vector (the sum of the area weighted normals), the area weighted center and the
            // radius about the center of the triangles of the node
            public double ax, ay, az, area, cx, cy, cz, radius;
        }

        private void BuildHierarchy()
        {
            int triangleCount = indices.Length / 3;
            order = new int[triangleCount];
            SdfVector[] centroids = new SdfVector[triangleCount];
            for (int t = 0; t < triangleCount; ++t)
            {
                order[t] = t;
                centroids[t] = (vertices[indices[3 * t]] + vertices[indices[3 * t + 1]] + vertices[indices[3 * t + 2]]) / 3.0;
            }
            nodes = new List<HierarchyNode>();
            Build(0, triangleCount, centroids);
        }

        private int Build(int begin, int end, SdfVector[] centroids)
        {
            HierarchyNode node = new HierarchyNode();
            node.x0 = node.y0 = node.z0 = double.MaxValue;
            node.x1 = node.y1 = node.z1 = double.MinValue;
            double cx0 = double.MaxValue, cy0 = double.MaxValue, cz0 = double.MaxValue;
            double cx1 = double.MinValue, cy1 = double.MinValue, cz1 = double.MinValue;
            for (int i = begin; i < end; ++i)
            {
                int t = order[i];
                for (int k = 0; k < 3; ++k)
                {
                    SdfVector v = vertices[indices[3 * t + k]];
                    node.x0 = Math.Min(node.x0, v.x);
                    node.y0 = Math.Min(node.y0, v.y);
                    node.z0 = Math.Min(node.z0, v.z);
                    node.x1 = Math.Max(node.x1, v.x);
                    node.y1 = Math.Max(node.y1, v.y);
                    node.z1 = Math.Max(node.z1, v.z);
                }
                cx0 = Math.Min(cx0, centroids[t].x);
                cy0 = Math.Min(cy0, centroids[t].y);
                cz0 = Math.Min(cz0, centroids[t].z);
                cx1 = Math.Max(cx1, centroids[t].x);
                cy1 = Math.Max(cy1, centroids[t].y);
                cz1 = Math.Max(cz1, centroids[t].z);
            }
            int index = nodes.Count;
            nodes.Add(node);
            if (end - begin <= 4)
            {
                node.firstTriangle = begin;
                node.triangleCount = end - begin;
                AggregateLeaf(ref node, begin, end);
                nodes[index] = node;
                return index;
            }
            // Split at the median of the centroids along the longest axis of the centroid bounds
            double ex = cx1 - cx0, ey = cy1 - cy0, ez = cz1 - cz0;
            int axis = ex >= ey && ex >= ez ? 0 : (ey >= ez ? 1 : 2);
            Array.Sort(order, begin, end - begin, Comparer<int>.Create((int a, int b) =>
            {
                return centroids[a][axis].CompareTo(centroids[b][axis]);
            }));
            int middle = (begin + end) / 2;
            Build(begin, middle, centroids);
            node.secondChild = Build(middle, end, centroids);
            AggregateChildren(ref node, nodes[index + 1], nodes[node.secondChild]);
            nodes[index] = node;
            return index;
        }

        private void AggregateLeaf(ref HierarchyNode node, int begin, int end)
        {
            double ax = 0, ay = 0, az = 0, area = 0, cx = 0, cy = 0, cz = 0;
            for (int i = begin; i < end; ++i)
            {
                int t = order[i];
                SdfVector p0 = vertices[indices[3 * t]], p1 = vertices[indices[3 * t + 1]], p2 = vertices[indices[3 * t + 2]];
                SdfVector areaVector = 0.5 * SdfVector.Cross(p1 - p0, p2 - p0);
                double triangleArea = areaVector.Length();
                SdfVector center = (p0 + p1 + p2) / 3.0;
                ax += areaVector.x;
                ay += areaVector.y;
                az += areaVector.z;
                area += triangleArea;
                cx += triangleArea * center.x;
                cy += triangleArea * center.y;
                cz += triangleArea * center.z;
            }
            if (area > 0)
            {
                cx /= area;
                cy /= area;
                cz /= area;
            }
            else
            {
                cx = 0.5 * (node.x0 + node.x1);
                cy = 0.5 * (node.y0 + node.y1);
                cz = 0.5 * (node.z0 + node.z1);
            }
            double radius = 0;
            for (int i = begin; i < end; ++i)
            {
                int t = order[i];
                for (int k = 0; k < 3; ++k)
                {
                    SdfVector v = vertices[indices[3 * t + k]];
                    radius = Math.Max(radius, new SdfVector(v.x - cx, v.y - cy, v.z - cz).Length());
                }
            }
            node.ax = ax;
            node.ay = ay;
            node.az = az;
            node.area = area;
            node.cx = cx;
            node.cy = cy;
            node.cz = cz;
            node.radius = radius;
        }

        private static void AggregateChildren(ref HierarchyNode node, HierarchyNode first, HierarchyNode second)
        {
            node.ax = first.ax + second.ax;
            node.ay = first.ay + second.ay;
            node.az = first.az + second.az;
            node.area = first.area + second.area;
            if (node.area > 0)
            {
                node.cx = (first.area * first.cx + second.area * second.cx) / node.area;
                node.cy = (first.area * first.cy + second.area * second.cy) / node.area;
                node.cz = (first.area * first.cz + second.area * second.cz) / node.area;
            }
            else
            {
                node.cx = 0.5 * (node.x0 + node.x1);
                node.cy = 0.5 * (node.y0 + node.y1);
                node.cz = 0.5 * (node.z0 + node.z1);
            }
            double r0 = new SdfVector(first.cx - node.cx, first.cy - node.cy, first.cz - node.cz).Length() + first.radius;
            double r1 = new SdfVector(second.cx - node.cx, second.cy - node.cy, second.cz - node.cz).Length() + second.radius;
            node.radius = Math.Max(r0, r1);
        }

        // The signed solid angle of a triangle seen from p, divided by 4 pi (Van Oosterom and Strackee 1983): the winding number of
        // the triangle, positive when p is on the side that the counter clockwise normal points away from
        private static double TriangleWinding(SdfVector p, SdfVector v0, SdfVector v1, SdfVector v2)
        {
            SdfVector a = v0 - p, b = v1 - p, c = v2 - p;
            double la = a.Length(), lb = b.Length(), lc = c.Length();
            double numerator = SdfVector.Dot(a, SdfVector.Cross(b, c));
            double denominator = la * lb * lc + SdfVector.Dot(a, b) * lc + SdfVector.Dot(a, c) * lb + SdfVector.Dot(b, c) * la;
            return 2 * Math.Atan2(numerator, denominator) / (4 * Math.PI);
        }

        // The generalized winding number at p, 1 inside a closed mesh and 0 outside: the sum over the triangles of their solid
        // angles, where a node of the hierarchy that is far from p compared with its radius is replaced by the dipole of its area
        // vector (Barill et al. 2018, order 0 with beta = 4)
        public double WindingNumber(SdfVector p)
        {
            double sum = 0;
            Span<int> stack = stackalloc int[64];
            int stackSize = 0;
            stack[stackSize++] = 0;
            while (stackSize > 0)
            {
                int nodeIndex = stack[--stackSize];
                HierarchyNode node = nodes[nodeIndex];
                double dx = node.cx - p.x, dy = node.cy - p.y, dz = node.cz - p.z;
                double distanceSquared = dx * dx + dy * dy + dz * dz;
                double reach = 4 * node.radius;
                if (distanceSquared > reach * reach)
                {
                    double distance = Math.Sqrt(distanceSquared);
                    sum += (node.ax * dx + node.ay * dy + node.az * dz) / (4 * Math.PI * distanceSquared * distance);
                }
                else if (node.triangleCount > 0)
                {
                    for (int i = 0; i < node.triangleCount; ++i)
                    {
                        int t = order[node.firstTriangle + i];
                        sum += TriangleWinding(p, vertices[indices[3 * t]], vertices[indices[3 * t + 1]], vertices[indices[3 * t + 2]]);
                    }
                }
                else
                {
                    stack[stackSize++] = node.secondChild;
                    stack[stackSize++] = nodeIndex + 1;
                }
            }
            return sum;
        }

        // The same sum over all triangles, without the approximation
        public double WindingNumberExact(SdfVector p)
        {
            double sum = 0;
            for (int t = 0; t < indices.Length / 3; ++t)
            {
                sum += TriangleWinding(p, vertices[indices[3 * t]], vertices[indices[3 * t + 1]], vertices[indices[3 * t + 2]]);
            }
            return sum;
        }

        // The squared distance from p to a node's box
        private static double BoxDistanceSquared(HierarchyNode node, SdfVector p)
        {
            double dx = Math.Max(Math.Max(node.x0 - p.x, 0), p.x - node.x1);
            double dy = Math.Max(Math.Max(node.y0 - p.y, 0), p.y - node.y1);
            double dz = Math.Max(Math.Max(node.z0 - p.z, 0), p.z - node.z1);
            return dx * dx + dy * dy + dz * dz;
        }

        // The closest point of a triangle to p and the feature it lies on: 0 the face, 1..3 the vertices, 4..6 the edges ab, bc, ca
        public static SdfVector ClosestOnTriangle(SdfVector p, SdfVector a, SdfVector b, SdfVector c, out int feature)
        {
            SdfVector ab = b - a, ac = c - a, ap = p - a;
            double d1 = SdfVector.Dot(ab, ap), d2 = SdfVector.Dot(ac, ap);
            if (d1 <= 0 && d2 <= 0)
            {
                feature = 1;
                return a;
            }
            SdfVector bp = p - b;
            double d3 = SdfVector.Dot(ab, bp), d4 = SdfVector.Dot(ac, bp);
            if (d3 >= 0 && d4 <= d3)
            {
                feature = 2;
                return b;
            }
            double vc = d1 * d4 - d3 * d2;
            if (vc <= 0 && d1 >= 0 && d3 <= 0)
            {
                feature = 4;
                return a + ab * (d1 / (d1 - d3));
            }
            SdfVector cp = p - c;
            double d5 = SdfVector.Dot(ab, cp), d6 = SdfVector.Dot(ac, cp);
            if (d6 >= 0 && d5 <= d6)
            {
                feature = 3;
                return c;
            }
            double vb = d5 * d2 - d1 * d6;
            if (vb <= 0 && d2 >= 0 && d6 <= 0)
            {
                feature = 6;
                return a + ac * (d2 / (d2 - d6));
            }
            double va = d3 * d6 - d5 * d4;
            if (va <= 0 && (d4 - d3) >= 0 && (d5 - d6) >= 0)
            {
                feature = 5;
                return b + (c - b) * ((d4 - d3) / ((d4 - d3) + (d5 - d6)));
            }
            double denominator = 1 / (va + vb + vc);
            feature = 0;
            return a + ab * (vb * denominator) + ac * (vc * denominator);
        }

        public override bool Bounds(out SdfVector lower, out SdfVector upper, out bool grows)
        {
            VertexBounds(out lower, out upper);
            grows = true;
            return true;
        }

        public override double Evaluate(SdfVector p)
        {
            return Signed(p, signMode);
        }

        // The squared distance from p to the mesh, with the closest triangle, the feature of it that is closest and the point
        private double Nearest(SdfVector p, out int bestTriangle, out int bestFeature, out SdfVector bestPoint)
        {
            double best = double.MaxValue;
            bestTriangle = -1;
            bestFeature = 0;
            bestPoint = new SdfVector(0, 0, 0);
            Span<int> stack = stackalloc int[64];
            int stackSize = 0;
            stack[stackSize++] = 0;
            while (stackSize > 0)
            {
                int nodeIndex = stack[--stackSize];
                HierarchyNode node = nodes[nodeIndex];
                if (BoxDistanceSquared(node, p) >= best)
                {
                    continue;
                }
                if (node.triangleCount > 0)
                {
                    for (int i = 0; i < node.triangleCount; ++i)
                    {
                        int t = order[node.firstTriangle + i];
                        SdfVector q = ClosestOnTriangle(p, vertices[indices[3 * t]], vertices[indices[3 * t + 1]],
                                                        vertices[indices[3 * t + 2]], out int feature);
                        double distanceSquared = (q - p).LengthSquared();
                        if (distanceSquared < best)
                        {
                            best = distanceSquared;
                            bestTriangle = t;
                            bestFeature = feature;
                            bestPoint = q;
                        }
                    }
                }
                else
                {
                    // Visit the nearer child first (it is pushed last)
                    int first = nodeIndex + 1, second = node.secondChild;
                    if (BoxDistanceSquared(nodes[first], p) > BoxDistanceSquared(nodes[second], p))
                    {
                        int swap = first;
                        first = second;
                        second = swap;
                    }
                    stack[stackSize++] = second;
                    stack[stackSize++] = first;
                }
            }
            return best;
        }

        // The distance from p to the closest point of the mesh, without a sign (macrofacetvdb.cs)
        public double UnsignedDistance(SdfVector p)
        {
            return Math.Sqrt(Nearest(p, out int bestTriangle, out int bestFeature, out SdfVector bestPoint));
        }

        private double Signed(SdfVector p, int mode)
        {
            double best = Nearest(p, out int bestTriangle, out int bestFeature, out SdfVector bestPoint);
            if (bestTriangle < 0)
            {
                return double.MaxValue;
            }
            double distance = Math.Sqrt(best);
            return IsInside(p, bestPoint, bestTriangle, bestFeature, mode) ? -distance : distance;
        }

        // Whether p is inside, given the triangle, feature and point of the mesh that are closest to it: by the way the mesh
        // tells its sign
        public bool IsInside(SdfVector p, SdfVector bestPoint, int bestTriangle, int bestFeature)
        {
            return IsInside(p, bestPoint, bestTriangle, bestFeature, signMode);
        }

        private bool IsInside(SdfVector p, SdfVector bestPoint, int bestTriangle, int bestFeature, int mode)
        {
            if (mode == 1)
            {
                return WindingNumber(p) > 0.5;
            }
            if (mode == 2)
            {
                // A winding number that is clearly 0 or clearly 1 (or more) decides; one near 0.5 is the blur of an opening
                double winding = WindingNumber(p);
                if (winding > 0.8)
                {
                    return true;
                }
                if (winding < 0.2)
                {
                    return false;
                }
            }
            return IsBehind(p, bestPoint, bestTriangle, bestFeature);
        }

        // Whether p is on the inner side of the feature of a triangle that is closest to it, by the pseudonormal of the feature
        private bool IsBehind(SdfVector p, SdfVector bestPoint, int bestTriangle, int bestFeature)
        {
            SdfVector pseudonormal = faceNormals[bestTriangle];
            int i0 = indices[3 * bestTriangle], i1 = indices[3 * bestTriangle + 1], i2 = indices[3 * bestTriangle + 2];
            if (bestFeature == 1)
            {
                pseudonormal = vertexNormals[i0];
            }
            else if (bestFeature == 2)
            {
                pseudonormal = vertexNormals[i1];
            }
            else if (bestFeature == 3)
            {
                pseudonormal = vertexNormals[i2];
            }
            else if (bestFeature == 4)
            {
                pseudonormal = edgeNormals[EdgeKey(i0, i1)];
            }
            else if (bestFeature == 5)
            {
                pseudonormal = edgeNormals[EdgeKey(i1, i2)];
            }
            else if (bestFeature == 6)
            {
                pseudonormal = edgeNormals[EdgeKey(i2, i0)];
            }
            return SdfVector.Dot(p - bestPoint, pseudonormal) < 0;
        }

        public SdfVector Corner(int triangle, int corner)
        {
            return vertices[indices[3 * triangle + corner]];
        }

        // The largest distance from a point to a triangle, which is at one of its corners
        public double Farthest(SdfVector a, int triangle)
        {
            return Math.Sqrt(Math.Max((Corner(triangle, 0) - a).LengthSquared(),
                                      Math.Max((Corner(triangle, 1) - a).LengthSquared(), (Corner(triangle, 2) - a).LengthSquared())));
        }

        // Whether a triangle whose closest point to the center is q can be the closest triangle to some point of the ball, when
        // the point a of the mesh is the closest one to the center. Two tests, each of which rules a triangle out for certain:
        //  - by radius (Pujol, "Efficient discretization of signed distance fields", 2022, section 5.1, for a ball instead of
        //    the box of an octree node): the closest triangle of a point of the ball is no farther from the center than a
        //    is plus twice the radius;
        //  - by the plane halfway between a and a point b of the triangle: the ball is on the side of a if
        //    (|c - b|^2 - |c - a|^2) / (2 |a - b|) > radius, and over the triangle |c - b| is at least |c - q| and |a - b| at
        //    most the distance from a to its farthest corner. Then a is nearer than the triangle everywhere in the ball.
        public bool CanBeClosest(SdfVector center, double radius, SdfVector a, SdfVector q, int triangle)
        {
            double nearest = (a - center).LengthSquared(), distance = (q - center).LengthSquared();
            double reach = Math.Sqrt(nearest) + 2 * radius;
            if (distance > reach * reach * (1 + 1e-9))
            {
                return false;
            }
            return distance - nearest <= 2 * radius * Farthest(a, triangle) * (1 + 1e-9);
        }

        // The field of a cell (SdfNode.Prune): only the triangles that can be the closest one to a point of the ball. The
        // distance is then from the list; the sign is that of the center for a ball that the surface does not cross, and
        // asked of the mesh (its pseudonormals or its winding number) for one that it does.
        public override SdfNode Prune(SdfVector center, double radius, out double lower, out double upper)
        {
            double squared = Nearest(center, out int closestTriangle, out int closestFeature, out SdfVector a);
            if (closestTriangle < 0)
            {
                lower = upper = double.MaxValue;
                return this;
            }
            double value = IsInside(center, a, closestTriangle, closestFeature) ? -Math.Sqrt(squared) : Math.Sqrt(squared);
            lower = value - radius;
            upper = value + radius;
            double reach = Math.Abs(value) + 2 * radius, reachSquared = reach * reach * (1 + 1e-9);
            List<int> near = new List<int>();
            Span<int> stack = stackalloc int[64];
            int stackSize = 0;
            stack[stackSize++] = 0;
            while (stackSize > 0)
            {
                int nodeIndex = stack[--stackSize];
                HierarchyNode node = nodes[nodeIndex];
                if (BoxDistanceSquared(node, center) > reachSquared)
                {
                    continue;
                }
                if (node.triangleCount == 0)
                {
                    stack[stackSize++] = node.secondChild;
                    stack[stackSize++] = nodeIndex + 1;
                    continue;
                }
                for (int i = 0; i < node.triangleCount; ++i)
                {
                    int t = order[node.firstTriangle + i];
                    SdfVector q = ClosestOnTriangle(center, vertices[indices[3 * t]], vertices[indices[3 * t + 1]], vertices[indices[3 * t + 2]],
                                                    out int feature);
                    if (t == closestTriangle || CanBeClosest(center, radius, a, q, t))
                    {
                        near.Add(t);
                        if (near.Count > SdfMeshPart.MostTriangles)
                        {
                            // Too many for a list that is gone through one by one: the hierarchy is the faster way
                            return this;
                        }
                    }
                }
            }
            near.Sort();
            return new SdfMeshPart(this, near.ToArray(), Math.Abs(value) <= radius ? 0 : (value < 0 ? -1 : 1));
        }

        private readonly SdfVector[] vertices;
        private readonly int[] indices;
        private readonly SdfVector[] faceNormals, vertexNormals;
        private readonly Dictionary<long, SdfVector> edgeNormals;
        private readonly bool closed;
        // 0 the pseudonormal, 1 the winding number, 2 the winding number where it is decisive and the pseudonormal elsewhere
        private int signMode;
        private List<HierarchyNode> nodes;
        private int[] order;
    }

    // SdfMeshPart Definition: the exact distance to a mesh from a short list of its triangles, for a region in which no other
    // triangle can be the closest (SdfMeshDistance.Prune). side is the sign of the whole region (-1 inside, 1 outside), or 0
    // for a region that the surface crosses, where the mesh tells the sign as it does for itself.
    public sealed class SdfMeshPart : SdfNode
    {
        public const int MostTriangles = 48;

        public SdfMeshPart(SdfMeshDistance mesh, int[] triangles, int side)
        {
            this.mesh = mesh;
            this.triangles = triangles;
            this.side = side;
        }

        public override double Evaluate(SdfVector p)
        {
            double best = double.MaxValue;
            int bestTriangle = -1, bestFeature = 0;
            SdfVector bestPoint = new SdfVector(0, 0, 0);
            for (int i = 0; i < triangles.Length; ++i)
            {
                int t = triangles[i];
                SdfVector q = SdfMeshDistance.ClosestOnTriangle(p, mesh.Corner(t, 0), mesh.Corner(t, 1), mesh.Corner(t, 2), out int feature);
                double distanceSquared = (q - p).LengthSquared();
                if (distanceSquared < best)
                {
                    best = distanceSquared;
                    bestTriangle = t;
                    bestFeature = feature;
                    bestPoint = q;
                }
            }
            if (bestTriangle < 0)
            {
                return double.MaxValue;
            }
            double distance = Math.Sqrt(best);
            if (side != 0)
            {
                return side * distance;
            }
            return mesh.IsInside(p, bestPoint, bestTriangle, bestFeature) ? -distance : distance;
        }

        public override bool IsRigorous()
        {
            return mesh.IsRigorous();
        }

        public override bool Bounds(out SdfVector lower, out SdfVector upper, out bool grows)
        {
            return mesh.Bounds(out lower, out upper, out grows);
        }

        // A smaller region inside the one of this list: the same tests among the triangles of the list
        public override SdfNode Prune(SdfVector center, double radius, out double lower, out double upper)
        {
            double value = Evaluate(center);
            lower = value - radius;
            upper = value + radius;
            double best = double.MaxValue;
            int closest = -1;
            SdfVector a = new SdfVector(0, 0, 0);
            SdfVector[] points = new SdfVector[triangles.Length];
            for (int i = 0; i < triangles.Length; ++i)
            {
                int t = triangles[i];
                points[i] = SdfMeshDistance.ClosestOnTriangle(center, mesh.Corner(t, 0), mesh.Corner(t, 1), mesh.Corner(t, 2), out int feature);
                double distanceSquared = (points[i] - center).LengthSquared();
                if (distanceSquared < best)
                {
                    best = distanceSquared;
                    closest = i;
                    a = points[i];
                }
            }
            List<int> near = new List<int>();
            for (int i = 0; i < triangles.Length; ++i)
            {
                if (i == closest || mesh.CanBeClosest(center, radius, a, points[i], triangles[i]))
                {
                    near.Add(triangles[i]);
                }
            }
            int sign = side != 0 ? side : (Math.Abs(value) <= radius ? 0 : (value < 0 ? -1 : 1));
            return near.Count == triangles.Length && sign == side ? this : new SdfMeshPart(mesh, near.ToArray(), sign);
        }

        public override void Signature(System.Text.StringBuilder key)
        {
            key.Append("MP").Append(SdfIdentity.Of(mesh)).Append('|').Append(side);
            for (int i = 0; i < triangles.Length; ++i)
            {
                key.Append(',').Append(triangles[i]);
            }
        }

        private readonly SdfMeshDistance mesh;
        private readonly int[] triangles;
        private readonly int side;
    }

    // SdfGrid Definition
    public sealed class SdfGrid : SdfNode
    {
        // values holds (resolution.x + 1) * (resolution.y + 1) * (resolution.z + 1) samples at the corners of the cells of the box
        public SdfGrid(SdfVector lower, SdfVector upper, int resolutionX, int resolutionY, int resolutionZ, float[] values,
                       bool cubic)
        {
            this.lower = lower;
            this.upper = upper;
            countX = resolutionX + 1;
            countY = resolutionY + 1;
            countZ = resolutionZ + 1;
            this.values = values;
            this.cubic = cubic;
            spacing = new SdfVector((upper.x - lower.x) / resolutionX, (upper.y - lower.y) / resolutionY,
                                    (upper.z - lower.z) / resolutionZ);
        }

        // Samples a field at the grid points, in parallel
        public static SdfGrid Bake(SdfNode field, SdfVector lower, SdfVector upper, int resolutionX, int resolutionY,
                                   int resolutionZ, bool cubic)
        {
            int cx = resolutionX + 1, cy = resolutionY + 1, cz = resolutionZ + 1;
            float[] values = new float[cx * cy * cz];
            double sx = (upper.x - lower.x) / resolutionX, sy = (upper.y - lower.y) / resolutionY,
                   sz = (upper.z - lower.z) / resolutionZ;
            pbrt.ParallelFor(0, cz, (int z) =>
            {
                for (int y = 0; y < cy; ++y)
                {
                    for (int x = 0; x < cx; ++x)
                    {
                        values[x + cx * (y + cy * z)] =
                            (float)field.Evaluate(new SdfVector(lower.x + x * sx, lower.y + y * sy, lower.z + z * sz));
                    }
                }
            });
            return new SdfGrid(lower, upper, resolutionX, resolutionY, resolutionZ, values, cubic);
        }

        private double Sample(int x, int y, int z)
        {
            x = Math.Min(Math.Max(x, 0), countX - 1);
            y = Math.Min(Math.Max(y, 0), countY - 1);
            z = Math.Min(Math.Max(z, 0), countZ - 1);
            return values[x + countX * (y + countY * z)];
        }

        private static void CubicWeights(double t, Span<double> w)
        {
            double t2 = t * t, t3 = t2 * t;
            w[0] = -0.5 * t3 + t2 - 0.5 * t;
            w[1] = 1.5 * t3 - 2.5 * t2 + 1;
            w[2] = -1.5 * t3 + 2 * t2 + 0.5 * t;
            w[3] = 0.5 * t3 - 0.5 * t2;
        }

        public override double Evaluate(SdfVector p)
        {
            // Outside the box the field continues as the distance to the box added to the border value
            double cx = Math.Min(Math.Max(p.x, lower.x), upper.x);
            double cy = Math.Min(Math.Max(p.y, lower.y), upper.y);
            double cz = Math.Min(Math.Max(p.z, lower.z), upper.z);
            double outside = new SdfVector(p.x - cx, p.y - cy, p.z - cz).Length();
            double gx = (cx - lower.x) / spacing.x, gy = (cy - lower.y) / spacing.y, gz = (cz - lower.z) / spacing.z;
            int ix = Math.Min((int)gx, countX - 2), iy = Math.Min((int)gy, countY - 2), iz = Math.Min((int)gz, countZ - 2);
            double fx = gx - ix, fy = gy - iy, fz = gz - iz;
            double value;
            if (cubic)
            {
                Span<double> wx = stackalloc double[4];
                Span<double> wy = stackalloc double[4];
                Span<double> wz = stackalloc double[4];
                CubicWeights(fx, wx);
                CubicWeights(fy, wy);
                CubicWeights(fz, wz);
                value = 0;
                for (int k = 0; k < 4; ++k)
                {
                    double plane = 0;
                    for (int j = 0; j < 4; ++j)
                    {
                        double row = wx[0] * Sample(ix - 1, iy + j - 1, iz + k - 1) + wx[1] * Sample(ix, iy + j - 1, iz + k - 1) +
                                     wx[2] * Sample(ix + 1, iy + j - 1, iz + k - 1) + wx[3] * Sample(ix + 2, iy + j - 1, iz + k - 1);
                        plane += wy[j] * row;
                    }
                    value += wz[k] * plane;
                }
            }
            else
            {
                double c00 = Sample(ix, iy, iz) * (1 - fx) + Sample(ix + 1, iy, iz) * fx;
                double c10 = Sample(ix, iy + 1, iz) * (1 - fx) + Sample(ix + 1, iy + 1, iz) * fx;
                double c01 = Sample(ix, iy, iz + 1) * (1 - fx) + Sample(ix + 1, iy, iz + 1) * fx;
                double c11 = Sample(ix, iy + 1, iz + 1) * (1 - fx) + Sample(ix + 1, iy + 1, iz + 1) * fx;
                value = (c00 * (1 - fy) + c10 * fy) * (1 - fz) + (c01 * (1 - fy) + c11 * fy) * fz;
            }
            // Outside the box the closest point of the box is at a right angle or more to everything inside it, so the distance
            // is at least sqrt(outside^2 + value^2). (The sum of the two, which this used to return, is an upper bound of the
            // distance, not a lower one: a tracer could step past a thin part, and a carving could cut into the object.)
            if (outside == 0)
            {
                return value;
            }
            return value > 0 ? Math.Sqrt(outside * outside + value * value) : value + outside;
        }

        // The box of the grid, which holds the mesh and its padding
        public override bool Bounds(out SdfVector lowerBound, out SdfVector upperBound, out bool grows)
        {
            lowerBound = lower;
            upperBound = upper;
            grows = false;
            return true;
        }

        // The reconstruction can overshoot a little between the samples of a distance
        public override double Lipschitz()
        {
            return cubic ? 1.15 : 1.0;
        }

        private readonly SdfVector lower, upper, spacing;
        private readonly int countX, countY, countZ;
        private readonly float[] values;
        private readonly bool cubic;
    }

    // SdfMeshLoader Definition
    public static class SdfMeshLoader
    {
        // Reads a PLY file and makes its signed distance field: exact for a resolution of 0 or less, otherwise baked on a grid with
        // that many cells along the longest side of the mesh box, which is padded on every side by padding times that side; sign is
        // "auto" (the pseudonormal of a closed mesh, the winding number of any other), "winding" or "pseudonormal"
        public static SdfNode Load(string filename, int resolution, double padding, string sign)
        {
            TriQuadMesh mesh = TriQuadMesh.ReadPLY(pbrt.ResolveFilename(filename));
            mesh.ConvertToOnlyTriangles();
            if (mesh.triIndices.empty())
            {
                pbrt.ErrorExit(filename + ": no triangles in the mesh.");
            }
            SdfVector[] vertices = new SdfVector[mesh.p.size()];
            for (int i = 0; i < vertices.Length; ++i)
            {
                vertices[i] = new SdfVector(mesh.p[i].x, mesh.p[i].y, mesh.p[i].z);
            }
            int[] indices = new int[mesh.triIndices.size()];
            for (int i = 0; i < indices.Length; ++i)
            {
                indices[i] = mesh.triIndices[i];
            }
            SdfMeshSign meshSign = SdfMeshSign.Automatic;
            if (sign == "winding")
            {
                meshSign = SdfMeshSign.Winding;
            }
            else if (sign == "pseudonormal")
            {
                meshSign = SdfMeshSign.Pseudonormal;
            }
            else if (sign != "auto")
            {
                pbrt.ErrorExit(filename + ": the mesh sign must be \"auto\", \"winding\" or \"pseudonormal\".");
            }
            return FromTriangles(vertices, indices, resolution, padding, meshSign);
        }

        public static SdfNode FromTriangles(SdfVector[] vertices, int[] indices, int resolution, double padding, SdfMeshSign sign)
        {
            SdfMeshDistance exact = new SdfMeshDistance(vertices, indices, sign);
            if (resolution <= 0)
            {
                return exact;
            }
            exact.VertexBounds(out SdfVector lower, out SdfVector upper);
            double side = Math.Max(upper.x - lower.x, Math.Max(upper.y - lower.y, upper.z - lower.z));
            double pad = padding * side;
            lower = new SdfVector(lower.x - pad, lower.y - pad, lower.z - pad);
            upper = new SdfVector(upper.x + pad, upper.y + pad, upper.z + pad);
            double longest = Math.Max(upper.x - lower.x, Math.Max(upper.y - lower.y, upper.z - lower.z));
            int rx = Math.Max(2, (int)Math.Ceiling(resolution * (upper.x - lower.x) / longest));
            int ry = Math.Max(2, (int)Math.Ceiling(resolution * (upper.y - lower.y) / longest));
            int rz = Math.Max(2, (int)Math.Ceiling(resolution * (upper.z - lower.z) / longest));
            return SdfGrid.Bake(exact, lower, upper, rx, ry, rz, true);
        }
    }

}  // namespace pbrt
