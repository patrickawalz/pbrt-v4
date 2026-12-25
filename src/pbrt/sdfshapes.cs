// (not in pbrt-v4) sdfshapes.cs
//
// More solids and surfaces for the signed distance fields (sdf.cs):
//
//   SdfConvexPolyhedron   any convex polyhedron from its planes, with the exact distance outside (to the faces and the edges)
//                         and inside (to the nearest face plane), and an optional rounding of every edge and corner. The
//                         tetrahedron, the dodecahedron, the icosahedron, the n-gon prism (with a chamfer) and the rounded
//                         pyramid are sets of planes for it.
//   SdfRoundedBox         a box with a radius of its own at each of the eight corners
//   SdfExactEllipsoid     the exact distance to an ellipsoid (Eberly, "Distance from a point to an ellipsoid", 2008)
//   SdfFrame              a shape along y moved so that its axis runs from one given point to another (the capped cone and
//                         the round cone between two points)
//   SdfCurveTube          the tube about a closed parametric curve (the torus knot)
//   SdfParametricSurface  the sheet of a parametric surface with a thickness (Moebius strip, Klein bottle, helicoid,
//                         catenoid, Dini's surface, seashell)
//   SdfSupershape         the Gielis supershape, with a bound of the gradient that makes it safe to sphere trace
//
// The polyhedron, the rounded box, the cones between two points and the shapes built on them have compiled forms
// (sdfcompile.cs). The ellipsoid, the curve tube, the surfaces and the supershape search for a closest point or call
// functions of the angle with loops and powers, and are called through their Evaluate by the compiled function.

using System;
using System.Collections.Generic;
using System.Linq.Expressions;
using System.Runtime.CompilerServices;

namespace pbrt
{

    // SdfConvexPolyhedron Definition
    // The set of the points that are behind every plane n . p <= d (n is made a unit vector), moved inward by the rounding and
    // then offset outward by it: the corners and edges are rounded and the faces stay where they are. Outside, the distance is
    // that to the nearest face (when the point projects into it) or edge, which is the distance to the hull and so exact. A
    // plane that does not make a face (a redundant one) is left out. Inside, the distance to the nearest plane is exact.
    public sealed class SdfConvexPolyhedron : SdfExactNode
    {
        public SdfConvexPolyhedron(double[] planes, double rounding)
        {
            if (planes.Length < 16 || planes.Length % 4 != 0)
            {
                throw new ArgumentException("a polyhedron needs at least four planes of four numbers (nx, ny, nz, d)");
            }
            if (rounding < 0)
            {
                throw new ArgumentException("the rounding of a polyhedron cannot be negative");
            }
            int count = planes.Length / 4;
            double[] nx = new double[count], ny = new double[count], nz = new double[count], d = new double[count];
            double scale = 0;
            for (int i = 0; i < count; ++i)
            {
                double length = Math.Sqrt(planes[4 * i] * planes[4 * i] + planes[4 * i + 1] * planes[4 * i + 1] + planes[4 * i + 2] * planes[4 * i + 2]);
                if (length == 0)
                {
                    throw new ArgumentException("a plane of a polyhedron needs a normal that is not zero");
                }
                nx[i] = planes[4 * i] / length;
                ny[i] = planes[4 * i + 1] / length;
                nz[i] = planes[4 * i + 2] / length;
                d[i] = planes[4 * i + 3] / length - rounding;
                scale = Math.Max(scale, Math.Abs(d[i]) + rounding);
            }
            double tolerance = 1e-9 * Math.Max(scale, 1e-12);
            this.rounding = rounding;

            // The corners: the points where three planes meet that are behind all of the planes
            List<SdfVector> corners = new List<SdfVector>();
            for (int i = 0; i < count; ++i)
            {
                for (int j = i + 1; j < count; ++j)
                {
                    for (int k = j + 1; k < count; ++k)
                    {
                        double determinant = nx[i] * (ny[j] * nz[k] - nz[j] * ny[k]) - ny[i] * (nx[j] * nz[k] - nz[j] * nx[k]) +
                                             nz[i] * (nx[j] * ny[k] - ny[j] * nx[k]);
                        if (Math.Abs(determinant) < 1e-9)
                        {
                            continue;
                        }
                        SdfVector c = SdfVector.Cross(new SdfVector(nx[j], ny[j], nz[j]), new SdfVector(nx[k], ny[k], nz[k])) * d[i] +
                                      SdfVector.Cross(new SdfVector(nx[k], ny[k], nz[k]), new SdfVector(nx[i], ny[i], nz[i])) * d[j] +
                                      SdfVector.Cross(new SdfVector(nx[i], ny[i], nz[i]), new SdfVector(nx[j], ny[j], nz[j])) * d[k];
                        SdfVector corner = c / determinant;
                        bool behind = true;
                        for (int m = 0; m < count && behind; ++m)
                        {
                            behind = nx[m] * corner.x + ny[m] * corner.y + nz[m] * corner.z <= d[m] + tolerance;
                        }
                        bool known = false;
                        for (int m = 0; m < corners.Count && !known; ++m)
                        {
                            known = (corners[m] - corner).Length() < 1e-7 * Math.Max(scale, 1e-12);
                        }
                        if (behind && !known)
                        {
                            corners.Add(corner);
                        }
                    }
                }
            }
            if (corners.Count < 4)
            {
                throw new ArgumentException("the planes of the polyhedron do not enclose a volume (is the rounding too large?)");
            }

            // The planes that make a face have at least three corners; the others are redundant
            List<int> kept = new List<int>();
            for (int i = 0; i < count; ++i)
            {
                int on = 0;
                foreach (SdfVector corner in corners)
                {
                    on += Math.Abs(nx[i] * corner.x + ny[i] * corner.y + nz[i] * corner.z - d[i]) <= 1e-7 * Math.Max(scale, 1e-12) ? 1 : 0;
                }
                if (on >= 3)
                {
                    kept.Add(i);
                }
            }
            normalX = new double[kept.Count];
            normalY = new double[kept.Count];
            normalZ = new double[kept.Count];
            offset = new double[kept.Count];
            for (int i = 0; i < kept.Count; ++i)
            {
                normalX[i] = nx[kept[i]];
                normalY[i] = ny[kept[i]];
                normalZ[i] = nz[kept[i]];
                offset[i] = d[kept[i]];
            }
            int faces = kept.Count;

            // The edges: two corners that lie on two of the planes
            List<double> edgeValues = new List<double>();
            List<List<int>> sides = new List<List<int>>();
            List<List<double>> sideValues = new List<List<double>>();
            for (int i = 0; i < faces; ++i)
            {
                sides.Add(new List<int>());
                sideValues.Add(new List<double>());
            }
            SdfVector[] centroid = new SdfVector[faces];
            for (int i = 0; i < faces; ++i)
            {
                SdfVector sum = new SdfVector(0, 0, 0);
                int on = 0;
                foreach (SdfVector corner in corners)
                {
                    if (Math.Abs(normalX[i] * corner.x + normalY[i] * corner.y + normalZ[i] * corner.z - offset[i]) <= 1e-7 * Math.Max(scale, 1e-12))
                    {
                        sum = sum + corner;
                        ++on;
                    }
                }
                centroid[i] = sum / on;
            }
            for (int u = 0; u < corners.Count; ++u)
            {
                for (int v = u + 1; v < corners.Count; ++v)
                {
                    List<int> shared = new List<int>();
                    for (int i = 0; i < faces; ++i)
                    {
                        double tu = normalX[i] * corners[u].x + normalY[i] * corners[u].y + normalZ[i] * corners[u].z - offset[i];
                        double tv = normalX[i] * corners[v].x + normalY[i] * corners[v].y + normalZ[i] * corners[v].z - offset[i];
                        if (Math.Abs(tu) <= 1e-7 * Math.Max(scale, 1e-12) && Math.Abs(tv) <= 1e-7 * Math.Max(scale, 1e-12))
                        {
                            shared.Add(i);
                        }
                    }
                    if (shared.Count < 2)
                    {
                        continue;
                    }
                    SdfVector a = corners[u], b = corners[v], e = b - a;
                    edgeValues.Add(a.x);
                    edgeValues.Add(a.y);
                    edgeValues.Add(a.z);
                    edgeValues.Add(e.x);
                    edgeValues.Add(e.y);
                    edgeValues.Add(e.z);
                    edgeValues.Add(1 / SdfVector.Dot(e, e));
                    foreach (int i in shared)
                    {
                        // The plane through the edge at a right angle to the face, facing away from the face
                        SdfVector m = SdfVector.Cross(e, new SdfVector(normalX[i], normalY[i], normalZ[i])).Normalized();
                        if (SdfVector.Dot(m, centroid[i] - a) > 0)
                        {
                            m = -m;
                        }
                        sides[i].Add(sideValues[i].Count / 4);
                        sideValues[i].Add(m.x);
                        sideValues[i].Add(m.y);
                        sideValues[i].Add(m.z);
                        sideValues[i].Add(SdfVector.Dot(m, a));
                    }
                }
            }
            edges = edgeValues.ToArray();
            sideCount = new int[faces];
            sidePlanes = new double[faces][];
            for (int i = 0; i < faces; ++i)
            {
                sideCount[i] = sides[i].Count;
                sidePlanes[i] = sideValues[i].ToArray();
            }
            SdfVector low = corners[0], high = corners[0];
            foreach (SdfVector corner in corners)
            {
                low = new SdfVector(Math.Min(low.x, corner.x), Math.Min(low.y, corner.y), Math.Min(low.z, corner.z));
                high = new SdfVector(Math.Max(high.x, corner.x), Math.Max(high.y, corner.y), Math.Max(high.z, corner.z));
            }
            lower = new SdfVector(low.x - rounding, low.y - rounding, low.z - rounding);
            upper = new SdfVector(high.x + rounding, high.y + rounding, high.z + rounding);
        }

        public override bool Bounds(out SdfVector lower, out SdfVector upper, out bool grows)
        {
            lower = this.lower;
            upper = this.upper;
            grows = true;
            return true;
        }

        public override double Evaluate(SdfVector p)
        {
            double behind = double.NegativeInfinity;
            for (int i = 0; i < offset.Length; ++i)
            {
                behind = Math.Max(behind, normalX[i] * p.x + normalY[i] * p.y + normalZ[i] * p.z - offset[i]);
            }
            if (behind <= 0)
            {
                return behind - rounding;
            }
            double best = double.PositiveInfinity;
            for (int e = 0; e < edges.Length; e += 7)
            {
                double px = p.x - edges[e], py = p.y - edges[e + 1], pz = p.z - edges[e + 2];
                double t = Math.Min(Math.Max((px * edges[e + 3] + py * edges[e + 4] + pz * edges[e + 5]) * edges[e + 6], 0), 1);
                double dx = px - edges[e + 3] * t, dy = py - edges[e + 4] * t, dz = pz - edges[e + 5] * t;
                best = Math.Min(best, dx * dx + dy * dy + dz * dz);
            }
            for (int i = 0; i < offset.Length; ++i)
            {
                double s = normalX[i] * p.x + normalY[i] * p.y + normalZ[i] * p.z - offset[i];
                if (s <= 0 || s * s >= best)
                {
                    continue;
                }
                bool inside = true;
                double[] planes = sidePlanes[i];
                for (int k = 0; k < sideCount[i] && inside; ++k)
                {
                    inside = planes[4 * k] * p.x + planes[4 * k + 1] * p.y + planes[4 * k + 2] * p.z - planes[4 * k + 3] <= 0;
                }
                if (inside)
                {
                    best = s * s;
                }
            }
            return Math.Sqrt(best) - rounding;
        }

        public override Expression Compile(SdfCompileContext context, Expression x, Expression y, Expression z)
        {
            Expression zero = context.Constant(0);
            Expression behind = null;
            Expression[] distances = new Expression[offset.Length];
            for (int i = 0; i < offset.Length; ++i)
            {
                distances[i] = context.Define(context.Subtract(context.Add(context.Add(context.Multiply(x, context.Constant(normalX[i])),
                                                                                         context.Multiply(y, context.Constant(normalY[i]))),
                                                                             context.Multiply(z, context.Constant(normalZ[i]))), context.Constant(offset[i])));
                behind = behind == null ? distances[i] : context.Max(behind, distances[i]);
            }
            behind = context.Define(behind);
            Expression best = context.Constant(double.PositiveInfinity);
            for (int e = 0; e < edges.Length; e += 7)
            {
                Expression px = context.Define(context.Subtract(x, context.Constant(edges[e])));
                Expression py = context.Define(context.Subtract(y, context.Constant(edges[e + 1])));
                Expression pz = context.Define(context.Subtract(z, context.Constant(edges[e + 2])));
                Expression along = context.Add(context.Add(context.Multiply(px, context.Constant(edges[e + 3])),
                                                           context.Multiply(py, context.Constant(edges[e + 4]))),
                                               context.Multiply(pz, context.Constant(edges[e + 5])));
                Expression t = context.Define(context.Clamp(context.Multiply(along, context.Constant(edges[e + 6])), 0, 1));
                Expression dx = context.Define(context.Subtract(px, context.Multiply(context.Constant(edges[e + 3]), t)));
                Expression dy = context.Define(context.Subtract(py, context.Multiply(context.Constant(edges[e + 4]), t)));
                Expression dz = context.Define(context.Subtract(pz, context.Multiply(context.Constant(edges[e + 5]), t)));
                best = context.Min(best, context.Define(context.Add(context.Add(context.Multiply(dx, dx), context.Multiply(dy, dy)), context.Multiply(dz, dz))));
            }
            for (int i = 0; i < offset.Length; ++i)
            {
                Expression test = Expression.GreaterThan(distances[i], zero);
                double[] planes = sidePlanes[i];
                for (int k = 0; k < sideCount[i]; ++k)
                {
                    Expression side = context.Subtract(context.Add(context.Add(context.Multiply(x, context.Constant(planes[4 * k])),
                                                                                context.Multiply(y, context.Constant(planes[4 * k + 1]))),
                                                                    context.Multiply(z, context.Constant(planes[4 * k + 2]))), context.Constant(planes[4 * k + 3]));
                    test = Expression.AndAlso(test, Expression.LessThanOrEqual(side, zero));
                }
                Expression face = Expression.Condition(test, context.Multiply(distances[i], distances[i]), context.Constant(double.PositiveInfinity));
                best = context.Min(best, context.Define(face));
            }
            Expression value = Expression.Condition(Expression.LessThanOrEqual(behind, zero), behind, context.Sqrt(best));
            return context.Subtract(value, context.Constant(rounding));
        }

        private readonly double[] normalX, normalY, normalZ, offset;
        // For each edge: a corner, the vector to the other corner, and 1 / its squared length
        private readonly double[] edges;
        // For each face: the planes through its edges at a right angle to it (nx, ny, nz, d each) that hold the points that
        // project into the face behind them
        private readonly double[][] sidePlanes;
        private readonly int[] sideCount;
        private readonly double rounding;
        private readonly SdfVector lower, upper;
    }

    // SdfPolyhedra Definition
    // The planes (nx, ny, nz, d) of the usual solids
    public static class SdfPolyhedra
    {
        private const double GoldenRatio = 1.618033988749895;

        // The regular tetrahedron with its corners at the given distance from the center, one of them up (+y)
        public static SdfConvexPolyhedron Tetrahedron(double circumradius, double rounding)
        {
            double inradius = circumradius / 3;
            double[] planes = { 0, -1, 0, inradius,
                                0, 1.0 / 3, 0.9428090415820634, inradius,
                                0.816496580927726, 1.0 / 3, -0.4714045207910317, inradius,
                                -0.816496580927726, 1.0 / 3, -0.4714045207910317, inradius };
            return new SdfConvexPolyhedron(planes, rounding);
        }

        // The regular dodecahedron: its faces face the corners of the icosahedron
        public static SdfConvexPolyhedron Dodecahedron(double circumradius, double rounding)
        {
            double inradius = circumradius * Math.Sqrt((5 + 2 * Math.Sqrt(5)) / 15);
            return new SdfConvexPolyhedron(Faces(Cyclic(0, 1, GoldenRatio), inradius), rounding);
        }

        // The regular icosahedron: its faces face the corners of the dodecahedron
        public static SdfConvexPolyhedron Icosahedron(double circumradius, double rounding)
        {
            double inradius = circumradius * Math.Sqrt((5 + 2 * Math.Sqrt(5)) / 15);
            List<double[]> normals = new List<double[]>();
            for (int a = -1; a <= 1; a += 2)
            {
                for (int b = -1; b <= 1; b += 2)
                {
                    for (int c = -1; c <= 1; c += 2)
                    {
                        normals.Add(new double[] { a, b, c });
                    }
                }
            }
            normals.AddRange(Cyclic(0, 1 / GoldenRatio, GoldenRatio));
            return new SdfConvexPolyhedron(Faces(normals, inradius), rounding);
        }

        // The directions (0, +-a, +-b) and their cyclic permutations
        private static List<double[]> Cyclic(double zero, double a, double b)
        {
            List<double[]> directions = new List<double[]>();
            for (int s = -1; s <= 1; s += 2)
            {
                for (int t = -1; t <= 1; t += 2)
                {
                    directions.Add(new double[] { zero, s * a, t * b });
                    directions.Add(new double[] { s * a, t * b, zero });
                    directions.Add(new double[] { t * b, zero, s * a });
                }
            }
            return directions;
        }

        private static double[] Faces(List<double[]> normals, double inradius)
        {
            double[] planes = new double[4 * normals.Count];
            for (int i = 0; i < normals.Count; ++i)
            {
                planes[4 * i] = normals[i][0];
                planes[4 * i + 1] = normals[i][1];
                planes[4 * i + 2] = normals[i][2];
                planes[4 * i + 3] = inradius * Math.Sqrt(normals[i][0] * normals[i][0] + normals[i][1] * normals[i][1] + normals[i][2] * normals[i][2]);
            }
            return planes;
        }

        // A prism along z over a regular polygon with the given apothem, the first side facing +y (like hexprism); the edges
        // of the two ends are cut off by the chamfer (the length on each end and each side) and rounded by the rounding
        public static SdfConvexPolyhedron NgonPrism(int sides, double apothem, double halfHeight, double chamfer, double rounding)
        {
            if (sides < 3)
            {
                throw new ArgumentException("ngonprism needs at least three sides");
            }
            if (chamfer < 0)
            {
                throw new ArgumentException("the chamfer of ngonprism cannot be negative");
            }
            List<double> planes = new List<double>();
            for (int k = 0; k < sides; ++k)
            {
                double angle = Math.PI / 2 + 2 * Math.PI * k / sides, c = Math.Cos(angle), s = Math.Sin(angle);
                planes.AddRange(new double[] { c, s, 0, apothem });
                if (chamfer > 0)
                {
                    planes.AddRange(new double[] { c, s, 1, apothem + halfHeight - chamfer });
                    planes.AddRange(new double[] { c, s, -1, apothem + halfHeight - chamfer });
                }
            }
            planes.AddRange(new double[] { 0, 0, 1, halfHeight, 0, 0, -1, halfHeight });
            return new SdfConvexPolyhedron(planes.ToArray(), rounding);
        }

        // A pyramid on a square base of the given half side, from y = 0 to its tip at y = height, its edges and corners rounded
        public static SdfConvexPolyhedron Pyramid(double halfBase, double height, double rounding)
        {
            double[] planes = { 0, -1, 0, 0,
                                height, halfBase, 0, height * halfBase,
                                -height, halfBase, 0, height * halfBase,
                                0, halfBase, height, height * halfBase,
                                0, halfBase, -height, height * halfBase };
            return new SdfConvexPolyhedron(planes, rounding);
        }
    }

    // SdfRoundedBox Definition
    // A box along z whose four edges parallel to z each have a radius of their own (the corners of its rectangle, in the order
    // (+x +y), (-x +y), (+x -y), (-x -y)), and whose two ends are rounded by the end rounding. It is the offset of the prism over
    // the rectangle with corner radii (the exact distance of the rectangle, put through the exact distance of a prism), which
    // is exact. (A radius of its own at each of the eight corners cannot be exact: where a rounded edge changes its radius
    // along its length there is a step in the surface, so it is not offered.)
    public sealed class SdfRoundedBox : SdfExactNode
    {
        public SdfRoundedBox(double hx, double hy, double hz, double[] radii, double endRounding)
        {
            if (radii.Length != 4)
            {
                throw new ArgumentException("roundedbox needs a radius for each of the four vertical edges");
            }
            if (endRounding < 0 || endRounding > hz || endRounding > Math.Min(hx, hy))
            {
                throw new ArgumentException("the end rounding of roundedbox is between 0 and the smallest half size");
            }
            this.endRounding = endRounding;
            this.hx = hx;
            this.hy = hy;
            this.hz = hz;
            // The prism that is offset by the end rounding: smaller by it all round, with smaller radii
            insetX = hx - endRounding;
            insetY = hy - endRounding;
            insetZ = hz - endRounding;
            this.radii = new double[4];
            for (int i = 0; i < 4; ++i)
            {
                this.radii[i] = radii[i] - endRounding;
                if (this.radii[i] < -1e-12 || radii[i] > Math.Min(hx, hy))
                {
                    throw new ArgumentException("the radius of an edge of roundedbox is between the end rounding and the smaller half size of the box");
                }
                this.radii[i] = Math.Max(this.radii[i], 0);
            }
        }

        public override bool Bounds(out SdfVector lower, out SdfVector upper, out bool grows)
        {
            return SdfExtent.Symmetric(hx, hy, hz, out lower, out upper, out grows);
        }

        public override double Evaluate(SdfVector p)
        {
            double r = p.x >= 0 ? (p.y >= 0 ? radii[0] : radii[2]) : (p.y >= 0 ? radii[1] : radii[3]);
            double qx = Math.Abs(p.x) - insetX + r, qy = Math.Abs(p.y) - insetY + r;
            double ox = Math.Max(qx, 0), oy = Math.Max(qy, 0);
            double outline = Math.Sqrt(ox * ox + oy * oy) + Math.Min(Math.Max(qx, qy), 0) - r;
            double cap = Math.Abs(p.z) - insetZ;
            double ow = Math.Max(outline, 0), oc = Math.Max(cap, 0);
            return Math.Min(Math.Max(outline, cap), 0) + Math.Sqrt(ow * ow + oc * oc) - endRounding;
        }

        public override Expression Compile(SdfCompileContext context, Expression x, Expression y, Expression z)
        {
            Expression zero = context.Constant(0);
            Expression right = Expression.GreaterThanOrEqual(x, zero), above = Expression.GreaterThanOrEqual(y, zero);
            Expression r = context.Define(Expression.Condition(right, Expression.Condition(above, context.Constant(radii[0]), context.Constant(radii[2])),
                                                               Expression.Condition(above, context.Constant(radii[1]), context.Constant(radii[3]))));
            Expression qx = context.Define(context.Add(context.Subtract(context.Abs(x), context.Constant(insetX)), r));
            Expression qy = context.Define(context.Add(context.Subtract(context.Abs(y), context.Constant(insetY)), r));
            Expression ox = context.Define(context.Max(qx, zero));
            Expression oy = context.Define(context.Max(qy, zero));
            Expression outline = context.Define(context.Subtract(context.Add(context.Sqrt(context.Add(context.Multiply(ox, ox), context.Multiply(oy, oy))),
                                                                              context.Min(context.Max(qx, qy), zero)), r));
            Expression cap = context.Define(context.Subtract(context.Abs(z), context.Constant(insetZ)));
            Expression ow = context.Define(context.Max(outline, zero));
            Expression oc = context.Define(context.Max(cap, zero));
            Expression value = context.Add(context.Min(context.Max(outline, cap), zero), context.Sqrt(context.Add(context.Multiply(ow, ow), context.Multiply(oc, oc))));
            return context.Subtract(value, context.Constant(endRounding));
        }

        private readonly double hx, hy, hz, insetX, insetY, insetZ, endRounding;
        private readonly double[] radii;
    }

    // SdfFrame Definition
    // A shape made along y, moved so that y = 0 is at the point a and the +y direction points at b (a rigid move, which keeps
    // the distance exact)
    public static class SdfFrame
    {
        public static SdfNode Along(SdfNode shape, SdfVector a, SdfVector b)
        {
            SdfVector axis = (b - a).Normalized();
            // Any two directions at a right angle to the axis and to each other
            SdfVector other = Math.Abs(axis.x) < 0.6 ? new SdfVector(1, 0, 0) : new SdfVector(0, 0, 1);
            SdfVector first = SdfVector.Cross(axis, other).Normalized();
            SdfVector second = SdfVector.Cross(first, axis);
            // The shape sees the point as (first . (p - a), axis . (p - a), second . (p - a)), a turn that keeps the sense
            double[] matrix = { first.x, first.y, first.z, axis.x, axis.y, axis.z, second.x, second.y, second.z };
            SdfVector translation = new SdfVector(-(first.x * a.x + first.y * a.y + first.z * a.z),
                                                  -(axis.x * a.x + axis.y * a.y + axis.z * a.z),
                                                  -(second.x * a.x + second.y * a.y + second.z * a.z));
            return new SdfAffine(shape, matrix, translation);
        }

        // The capped cone from the point a, of radius ra, to the point b, of radius rb
        public static SdfNode CappedCone(SdfVector a, SdfVector b, double ra, double rb)
        {
            double length = (b - a).Length();
            if (length <= 0)
            {
                throw new ArgumentException("the two ends of a cone need to be different points");
            }
            return Along(new SdfCappedCone(length / 2, ra, rb), (a + b) / 2, b);
        }

        // The cone between a ball of radius ra at the point a and one of radius rb at the point b
        public static SdfNode RoundCone(SdfVector a, SdfVector b, double ra, double rb)
        {
            double length = (b - a).Length();
            if (length <= Math.Abs(ra - rb))
            {
                throw new ArgumentException("one ball of a round cone cannot lie inside the other");
            }
            return Along(new SdfRoundCone(ra, rb, length), a, b);
        }
    }

    // SdfExactEllipsoid Definition
    // The exact distance to the ellipsoid with the given radii. By its symmetries the point is taken into the first octant
    // and the axes are put in the order of the radii; the closest point is x_i = e_i^2 y_i / (t + e_i^2) with t the root of
    // sum (e_i y_i / (t + e_i^2))^2 = 1 above -e_2^2 (Newton's method from the left of the root, where the function is convex
    // and falls, so that it never passes it). The points in the planes of the axes are handled by the ellipses that they
    // are left with, or by the closest point in the plane (Eberly).
    public sealed class SdfExactEllipsoid : SdfExactNode
    {
        public SdfExactEllipsoid(double rx, double ry, double rz)
        {
            if (rx <= 0 || ry <= 0 || rz <= 0)
            {
                throw new ArgumentException("the radii of an ellipsoid are positive");
            }
            this.rx = rx;
            this.ry = ry;
            this.rz = rz;
            // The axes by decreasing radius
            axes = new int[] { 0, 1, 2 };
            double[] radii = { rx, ry, rz };
            Array.Sort(axes, (int a, int b) => radii[b].CompareTo(radii[a]));
            e0 = radii[axes[0]];
            e1 = radii[axes[1]];
            e2 = radii[axes[2]];
        }

        public override bool Bounds(out SdfVector lower, out SdfVector upper, out bool grows)
        {
            return SdfExtent.Symmetric(rx, ry, rz, out lower, out upper, out grows);
        }

        private double Pick(double x, double y, double z, int axis)
        {
            return axis == 0 ? x : (axis == 1 ? y : z);
        }

        public override SdfVector AnalyticGradient(SdfVector p, double h)
        {
            double ax = Math.Abs(p.x), ay = Math.Abs(p.y), az = Math.Abs(p.z);
            Closest(Pick(ax, ay, az, axes[0]), Pick(ax, ay, az, axes[1]), Pick(ax, ay, az, axes[2]), out double x0, out double x1, out double x2);
            double cx = 0, cy = 0, cz = 0;
            for (int i = 0; i < 3; ++i)
            {
                double value = i == 0 ? x0 : (i == 1 ? x1 : x2);
                cx = axes[i] == 0 ? value : cx;
                cy = axes[i] == 1 ? value : cy;
                cz = axes[i] == 2 ? value : cz;
            }
            double dx = ax - cx, dy = ay - cy, dz = az - cz;
            double length = Math.Sqrt(dx * dx + dy * dy + dz * dz);
            bool inside = p.x * p.x / (rx * rx) + p.y * p.y / (ry * ry) + p.z * p.z / (rz * rz) < 1;
            if (length == 0)
            {
                // On the surface: the normal of the ellipsoid
                return new SdfVector(p.x / (rx * rx), p.y / (ry * ry), p.z / (rz * rz)).Normalized();
            }
            double sign = inside ? -1 : 1;
            return new SdfVector(p.x < 0 ? -sign * dx / length : sign * dx / length, p.y < 0 ? -sign * dy / length : sign * dy / length,
                                 p.z < 0 ? -sign * dz / length : sign * dz / length);
        }

        public override double Evaluate(SdfVector p)
        {
            double ax = Math.Abs(p.x), ay = Math.Abs(p.y), az = Math.Abs(p.z);
            double y0 = Pick(ax, ay, az, axes[0]), y1 = Pick(ax, ay, az, axes[1]), y2 = Pick(ax, ay, az, axes[2]);
            Closest(y0, y1, y2, out double x0, out double x1, out double x2);
            double distance = Math.Sqrt((x0 - y0) * (x0 - y0) + (x1 - y1) * (x1 - y1) + (x2 - y2) * (x2 - y2));
            bool inside = p.x * p.x / (rx * rx) + p.y * p.y / (ry * ry) + p.z * p.z / (rz * rz) < 1;
            return inside ? -distance : distance;
        }

        // The closest point of the ellipsoid to (y0, y1, y2), all of them not negative, the axes in the order of e0 >= e1 >= e2
        private void Closest(double y0, double y1, double y2, out double x0, out double x1, out double x2)
        {
            if (y2 > 0)
            {
                if (y1 > 0)
                {
                    if (y0 > 0)
                    {
                        double t = Root3(y0, y1, y2);
                        x0 = e0 * e0 * y0 / (t + e0 * e0);
                        x1 = e1 * e1 * y1 / (t + e1 * e1);
                        x2 = e2 * e2 * y2 / (t + e2 * e2);
                    }
                    else
                    {
                        x0 = 0;
                        Closest2(e1, e2, y1, y2, out x1, out x2);
                    }
                }
                else if (y0 > 0)
                {
                    x1 = 0;
                    Closest2(e0, e2, y0, y2, out x0, out x2);
                }
                else
                {
                    x0 = 0;
                    x1 = 0;
                    x2 = e2;
                }
                return;
            }
            // In the plane of the two longer axes: the closest point is off the plane inside the evolute, in it outside
            double denominator0 = e0 * e0 - e2 * e2, denominator1 = e1 * e1 - e2 * e2, numerator0 = e0 * y0, numerator1 = e1 * y1;
            if (numerator0 < denominator0 && numerator1 < denominator1)
            {
                double xde0 = numerator0 / denominator0, xde1 = numerator1 / denominator1;
                double discriminant = 1 - xde0 * xde0 - xde1 * xde1;
                if (discriminant > 0)
                {
                    x0 = e0 * xde0;
                    x1 = e1 * xde1;
                    x2 = e2 * Math.Sqrt(discriminant);
                    return;
                }
            }
            x2 = 0;
            Closest2(e0, e1, y0, y1, out x0, out x1);
        }

        // The closest point of the ellipse with the half axes a >= b to (u, v), both not negative
        private static void Closest2(double a, double b, double u, double v, out double xa, out double xb)
        {
            if (v > 0)
            {
                if (u > 0)
                {
                    double wu = a * u * (a * u), wv = b * v * (b * v);
                    double t = -b * b + b * v, limit = -b * b + Math.Sqrt(wu + wv);
                    t = Newton(t, limit, wu, wv, a * a, b * b);
                    xa = a * a * u / (t + a * a);
                    xb = b * b * v / (t + b * b);
                }
                else
                {
                    xa = 0;
                    xb = b;
                }
                return;
            }
            double numerator = a * u, denominator = a * a - b * b;
            if (numerator < denominator)
            {
                double fraction = numerator / denominator;
                xa = a * fraction;
                xb = b * Math.Sqrt(1 - fraction * fraction);
            }
            else
            {
                xa = a;
                xb = 0;
            }
        }

        private double Root3(double y0, double y1, double y2)
        {
            double w0 = e0 * y0 * (e0 * y0), w1 = e1 * y1 * (e1 * y1), w2 = e2 * y2 * (e2 * y2);
            double t = -e2 * e2 + e2 * y2, limit = -e2 * e2 + Math.Sqrt(w0 + w1 + w2);
            return Newton3(t, limit, w0, w1, w2);
        }

        // The root of w0 / (t + s0)^2 + w1 / (t + s1)^2 - 1 between start and limit, found by Newton's method from the start,
        // where the function is not negative
        private static double Newton(double start, double limit, double w0, double w1, double s0, double s1)
        {
            double t = limit;
            for (int i = 0; i < 200; ++i)
            {
                double a = t + s0, b = t + s1;
                double f = w0 / (a * a) + w1 / (b * b) - 1;
                double slope = -2 * (w0 / (a * a * a) + w1 / (b * b * b));
                if ((f <= 0 && i > 0) || slope == 0)
                {
                    break;
                }
                double next = t - f / slope;
                if (next < start)
                {
                    next = start;
                }
                if (Math.Abs(next - t) <= 1e-15 * (1 + Math.Abs(t)))
                {
                    t = next;
                    break;
                }
                t = next;
            }
            return t;
        }

        private double Newton3(double start, double limit, double w0, double w1, double w2)
        {
            double s0 = e0 * e0, s1 = e1 * e1, s2 = e2 * e2;
            double t = limit;
            for (int i = 0; i < 200; ++i)
            {
                double a = t + s0, b = t + s1, c = t + s2;
                double f = w0 / (a * a) + w1 / (b * b) + w2 / (c * c) - 1;
                double slope = -2 * (w0 / (a * a * a) + w1 / (b * b * b) + w2 / (c * c * c));
                if ((f <= 0 && i > 0) || slope == 0)
                {
                    break;
                }
                double next = t - f / slope;
                if (next < start)
                {
                    next = start;
                }
                if (Math.Abs(next - t) <= 1e-15 * (1 + Math.Abs(t)))
                {
                    t = next;
                    break;
                }
                t = next;
            }
            return t;
        }

        private readonly double rx, ry, rz, e0, e1, e2;
        private readonly int[] axes;
    }

    // SdfCurve Definition
    public delegate SdfVector SdfCurveFunction(double t);

    // SdfCurveTube Definition
    // The tube of the given radius about a closed curve C(t), t from 0 to 2 pi: the distance to the curve (found from the
    // nearest of many points of it, then refined by Newton's method on the curve itself) less the radius. The distance is
    // exact where the radius is less than the radius of curvature of the curve and half the distance between two strands.
    public sealed class SdfCurveTube : SdfExactNode
    {
        public SdfCurveTube(SdfCurveFunction curve, double radius, int samples)
        {
            this.curve = curve;
            this.radius = radius;
            this.samples = samples;
            step = 2 * Math.PI / samples;
            pointX = new double[samples];
            pointY = new double[samples];
            pointZ = new double[samples];
            SdfVector low = new SdfVector(double.PositiveInfinity, double.PositiveInfinity, double.PositiveInfinity);
            SdfVector high = new SdfVector(double.NegativeInfinity, double.NegativeInfinity, double.NegativeInfinity);
            for (int i = 0; i < samples; ++i)
            {
                SdfVector c = curve(step * i);
                pointX[i] = c.x;
                pointY[i] = c.y;
                pointZ[i] = c.z;
                low = new SdfVector(Math.Min(low.x, c.x), Math.Min(low.y, c.y), Math.Min(low.z, c.z));
                high = new SdfVector(Math.Max(high.x, c.x), Math.Max(high.y, c.y), Math.Max(high.z, c.z));
            }
            chunks = (samples + ChunkSize - 1) / ChunkSize;
            centerX = new double[chunks];
            centerY = new double[chunks];
            centerZ = new double[chunks];
            chunkRadius = new double[chunks];
            for (int c = 0; c < chunks; ++c)
            {
                int begin = c * ChunkSize, end = Math.Min(samples, begin + ChunkSize);
                double sx = 0, sy = 0, sz = 0;
                for (int i = begin; i < end; ++i)
                {
                    sx += pointX[i];
                    sy += pointY[i];
                    sz += pointZ[i];
                }
                centerX[c] = sx / (end - begin);
                centerY[c] = sy / (end - begin);
                centerZ[c] = sz / (end - begin);
                double farthest = 0;
                for (int i = begin; i < end; ++i)
                {
                    double dx = pointX[i] - centerX[c], dy = pointY[i] - centerY[c], dz = pointZ[i] - centerZ[c];
                    farthest = Math.Max(farthest, dx * dx + dy * dy + dz * dz);
                }
                chunkRadius[c] = Math.Sqrt(farthest) * (1 + 1e-12) + 1e-300;
            }
            double margin = radius + 0.01 * Math.Max(high.x - low.x, Math.Max(high.y - low.y, high.z - low.z));
            lower = new SdfVector(low.x - margin, low.y - margin, low.z - margin);
            upper = new SdfVector(high.x + margin, high.y + margin, high.z + margin);
        }

        public override bool Bounds(out SdfVector lower, out SdfVector upper, out bool grows)
        {
            lower = this.lower;
            upper = this.upper;
            grows = true;
            return true;
        }

        public override double Evaluate(SdfVector p)
        {
            return Nearest(p, out double foot) - radius;
        }

        // The native (u, v), each from 0 to 1: u along the curve, v about the tube from a direction across the curve that is
        // fixed by the axis the curve's direction is least along
        public override bool NativeUv(SdfVector p, out double u, out double v)
        {
            Nearest(p, out double t);
            double h = step * 1e-3;
            SdfVector c = curve(t), tangent = (curve(t + h) - curve(t - h)).Normalized();
            SdfVector helper = Math.Abs(tangent.x) <= Math.Abs(tangent.y) && Math.Abs(tangent.x) <= Math.Abs(tangent.z) ? new SdfVector(1, 0, 0)
                             : (Math.Abs(tangent.y) <= Math.Abs(tangent.z) ? new SdfVector(0, 1, 0) : new SdfVector(0, 0, 1));
            SdfVector across = SdfVector.Cross(tangent, helper).Normalized(), around = SdfVector.Cross(tangent, across);
            SdfVector r = p - c;
            u = t / (2 * Math.PI);
            u -= Math.Floor(u);
            v = Math.Atan2(SdfVector.Dot(r, around), SdfVector.Dot(r, across)) / (2 * Math.PI) + 0.5;
            return true;
        }

        // The distance to the curve, and the parameter of its nearest point
        private double Nearest(SdfVector p, out double foot)
        {
            // The nearest sample, found chunk by chunk: the chunk whose center is nearest first, then only the chunks whose ball
            // is nearer than the nearest sample so far (the same sample as a scan of all of them)
            int nearest = 0;
            double least = double.PositiveInfinity;
            Span<double> gaps = stackalloc double[chunks];
            int firstChunk = 0;
            double nearestCenter = double.PositiveInfinity;
            for (int c = 0; c < chunks; ++c)
            {
                double dx = centerX[c] - p.x, dy = centerY[c] - p.y, dz = centerZ[c] - p.z;
                double squared = dx * dx + dy * dy + dz * dz;
                gaps[c] = squared;
                if (squared < nearestCenter)
                {
                    nearestCenter = squared;
                    firstChunk = c;
                }
            }
            for (int pass = 0; pass < 2; ++pass)
            {
                for (int c = 0; c < chunks; ++c)
                {
                    if (pass == 0 ? c != firstChunk : c == firstChunk)
                    {
                        continue;
                    }
                    double gap = Math.Sqrt(gaps[c]) - chunkRadius[c];
                    if (gap > 0 && gap * gap >= least)
                    {
                        continue;
                    }
                    int end = Math.Min(samples, (c + 1) * ChunkSize);
                    for (int i = c * ChunkSize; i < end; ++i)
                    {
                        double dx = pointX[i] - p.x, dy = pointY[i] - p.y, dz = pointZ[i] - p.z;
                        double squared = dx * dx + dy * dy + dz * dz;
                        if (squared < least)
                        {
                            least = squared;
                            nearest = i;
                        }
                    }
                }
            }
            // The start of the search: the foot of the point on the two chords next to the nearest sample (the chords that do not
            // run across the end of the range), which is within a small part of a step of the nearest point of the curve
            double t = step * nearest;
            for (int side = -1; side <= 1; side += 2)
            {
                int other = nearest + side;
                if (other < 0 || other >= samples)
                {
                    continue;
                }
                double ex = pointX[other] - pointX[nearest], ey = pointY[other] - pointY[nearest], ez = pointZ[other] - pointZ[nearest];
                double length = ex * ex + ey * ey + ez * ez;
                if (length > 0)
                {
                    double along = ((p.x - pointX[nearest]) * ex + (p.y - pointY[nearest]) * ey + (p.z - pointZ[nearest]) * ez) / length;
                    if (along > 0 && along < 1)
                    {
                        t = step * (nearest + side * along);
                    }
                }
            }
            double h = step * 1e-3;
            for (int iteration = 0; iteration < 8; ++iteration)
            {
                SdfVector c = curve(t), ahead = curve(t + h), behind = curve(t - h);
                SdfVector first = (ahead - behind) / (2 * h), second = (ahead - 2 * c + behind) / (h * h);
                SdfVector r = c - p;
                double denominator = SdfVector.Dot(first, first) + SdfVector.Dot(r, second);
                if (denominator <= 0)
                {
                    break;
                }
                double move = -SdfVector.Dot(r, first) / denominator;
                move = Math.Max(-step, Math.Min(step, move));
                if ((curve(t + move) - p).LengthSquared() >= r.LengthSquared())
                {
                    break;
                }
                t += move;
                if (Math.Abs(move) < 1e-7 * step)
                {
                    break;
                }
            }
            double refined = (curve(t) - p).Length(), sampled = Math.Sqrt(least);
            foot = refined < sampled ? t : step * nearest;
            return Math.Min(sampled, refined);
        }

        private readonly SdfCurveFunction curve;
        private readonly double radius, step;
        private readonly int samples;
        private const int ChunkSize = 16;
        private readonly int chunks;
        private readonly double[] pointX, pointY, pointZ, centerX, centerY, centerZ, chunkRadius;
        private readonly SdfVector lower, upper;
    }

    // SdfSurfaceFunction Definition
    public delegate SdfVector SdfSurfaceFunction(double u, double v);

    // SdfParametricSurface Definition
    // The points within the thickness of the sheet S(u, v) on [u0, u1] x [v0, v1]. The sheet is cut into a fine grid of
    // triangles (the counts of cells in u and in v), which are put in the boxes of a grid over the sheet, and the distance is
    // the exact distance to the nearest triangle (found box by box outward from the point) less the thickness. So the distance
    // is that of the triangles, which differs from that of the sheet by their chord error (the spacing squared times the
    // curvature over eight: about 1e-4 of the size of the sheet for the counts used), and where two parts of the sheet are
    // near it is the nearest of them.
    public sealed class SdfParametricSurface : SdfNode
    {
        public SdfParametricSurface(SdfSurfaceFunction surface, double u0, double u1, double v0, double v1, bool uWraps, bool vWraps,
                                    int uCount, int vCount, double thickness)
        {
            this.surface = surface;
            this.u0 = u0;
            this.u1 = u1;
            this.v0 = v0;
            this.v1 = v1;
            this.uWraps = uWraps;
            this.vWraps = vWraps;
            this.thickness = thickness;
            this.uCount = uCount;
            this.vCount = vCount;
            // (the samples include both ends of each range, so that a sheet that closes up on itself, or on itself turned over
            // as the Moebius strip does, needs no care at its seam)
            int rows = uCount + 1, columns = vCount + 1;
            double[] px = new double[rows * columns], py = new double[rows * columns], pz = new double[rows * columns];
            SdfVector low = new SdfVector(double.PositiveInfinity, double.PositiveInfinity, double.PositiveInfinity);
            SdfVector high = new SdfVector(double.NegativeInfinity, double.NegativeInfinity, double.NegativeInfinity);
            for (int i = 0; i < rows; ++i)
            {
                for (int j = 0; j < columns; ++j)
                {
                    SdfVector s = surface(u0 + (u1 - u0) * i / uCount, v0 + (v1 - v0) * j / vCount);
                    int index = i * columns + j;
                    px[index] = s.x;
                    py[index] = s.y;
                    pz[index] = s.z;
                    low = new SdfVector(Math.Min(low.x, s.x), Math.Min(low.y, s.y), Math.Min(low.z, s.z));
                    high = new SdfVector(Math.Max(high.x, s.x), Math.Max(high.y, s.y), Math.Max(high.z, s.z));
                }
            }
            double size = Math.Max(high.x - low.x, Math.Max(high.y - low.y, high.z - low.z));
            double margin = thickness + 0.005 * size;
            lower = new SdfVector(low.x - margin, low.y - margin, low.z - margin);
            upper = new SdfVector(high.x + margin, high.y + margin, high.z + margin);
            cellSize = new SdfVector((upper.x - lower.x) / GridResolution, (upper.y - lower.y) / GridResolution, (upper.z - lower.z) / GridResolution);
            inverseCell = new SdfVector(1 / cellSize.x, 1 / cellSize.y, 1 / cellSize.z);
            halfDiagonal = 0.5 * cellSize.Length();
            centerDistance = new double[GridResolution * GridResolution * GridResolution];
            Array.Fill(centerDistance, double.NaN);

            // The triangles, two for each cell of the grid
            int triangleCount = 2 * uCount * vCount;
            corners = new double[9 * triangleCount];
            double edgeSum = 0;
            int edges = 0;
            for (int i = 0; i < uCount; ++i)
            {
                for (int j = 0; j < vCount; ++j)
                {
                    int a = i * columns + j, b = (i + 1) * columns + j, c = i * columns + j + 1, d = (i + 1) * columns + j + 1;
                    int t = 2 * (i * vCount + j);
                    SetTriangle(t, px, py, pz, a, b, c);
                    SetTriangle(t + 1, px, py, pz, b, d, c);
                    edgeSum += Math.Sqrt(Sq(px[a] - px[b]) + Sq(py[a] - py[b]) + Sq(pz[a] - pz[b])) + Math.Sqrt(Sq(px[a] - px[c]) + Sq(py[a] - py[c]) + Sq(pz[a] - pz[c]));
                    edges += 2;
                }
            }
            // A tree of boxes over the triangles (leaves of at most four), split at the median of the middles along the longest side
            double[] middle = new double[3 * triangleCount];
            for (int t = 0; t < triangleCount; ++t)
            {
                for (int axis = 0; axis < 3; ++axis)
                {
                    middle[3 * t + axis] = (corners[9 * t + axis] + corners[9 * t + 3 + axis] + corners[9 * t + 6 + axis]) / 3;
                }
            }
            int[] order = new int[triangleCount];
            for (int t = 0; t < triangleCount; ++t)
            {
                order[t] = t;
            }
            System.Collections.Generic.List<double> boxes = new System.Collections.Generic.List<double>();
            System.Collections.Generic.List<int> first = new System.Collections.Generic.List<int>(), second = new System.Collections.Generic.List<int>();
            BuildNode(order, middle, 0, triangleCount, boxes, first, second);
            nodeBox = boxes.ToArray();
            nodeFirst = first.ToArray();
            nodeSecond = second.ToArray();
            double[] sorted = new double[9 * triangleCount];
            for (int t = 0; t < triangleCount; ++t)
            {
                Array.Copy(corners, 9 * order[t], sorted, 9 * t, 9);
            }
            corners = sorted;
            triangleOrder = order;
        }

        // The node for the triangles order[lo..hi): a leaf holds the start of its triangles as -(start + 1) and their number
        private int BuildNode(int[] order, double[] middle, int lo, int hi, System.Collections.Generic.List<double> boxes,
                              System.Collections.Generic.List<int> first, System.Collections.Generic.List<int> second)
        {
            int node = first.Count;
            first.Add(0);
            second.Add(0);
            double[] box = { double.PositiveInfinity, double.PositiveInfinity, double.PositiveInfinity,
                             double.NegativeInfinity, double.NegativeInfinity, double.NegativeInfinity };
            double[] center = { double.PositiveInfinity, double.PositiveInfinity, double.PositiveInfinity,
                                double.NegativeInfinity, double.NegativeInfinity, double.NegativeInfinity };
            for (int i = lo; i < hi; ++i)
            {
                int t = order[i];
                for (int k = 0; k < 3; ++k)
                {
                    for (int axis = 0; axis < 3; ++axis)
                    {
                        double value = corners[9 * t + 3 * k + axis];
                        box[axis] = Math.Min(box[axis], value);
                        box[3 + axis] = Math.Max(box[3 + axis], value);
                    }
                }
                for (int axis = 0; axis < 3; ++axis)
                {
                    center[axis] = Math.Min(center[axis], middle[3 * t + axis]);
                    center[3 + axis] = Math.Max(center[3 + axis], middle[3 * t + axis]);
                }
            }
            boxes.AddRange(box);
            if (hi - lo <= 4)
            {
                first[node] = -(lo + 1);
                second[node] = hi - lo;
                return node;
            }
            int longest = 0;
            for (int axis = 1; axis < 3; ++axis)
            {
                longest = center[3 + axis] - center[axis] > center[3 + longest] - center[longest] ? axis : longest;
            }
            int mid = (lo + hi) / 2;
            Select(order, middle, lo, hi - 1, mid, longest);
            first[node] = BuildNode(order, middle, lo, mid, boxes, first, second);
            second[node] = BuildNode(order, middle, mid, hi, boxes, first, second);
            return node;
        }

        // Puts the triangle of rank k by its middle along the axis at order[k], the smaller before it and the larger after it
        private static void Select(int[] order, double[] middle, int lo, int hi, int k, int axis)
        {
            while (lo < hi)
            {
                double pivot = middle[3 * order[(lo + hi) / 2] + axis];
                int i = lo, j = hi;
                while (i <= j)
                {
                    while (middle[3 * order[i] + axis] < pivot)
                    {
                        ++i;
                    }
                    while (middle[3 * order[j] + axis] > pivot)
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
                if (k <= j)
                {
                    hi = j;
                }
                else if (k >= i)
                {
                    lo = i;
                }
                else
                {
                    return;
                }
            }
        }

        private void SetTriangle(int t, double[] px, double[] py, double[] pz, int a, int b, int c)
        {
            int[] corner = { a, b, c };
            for (int k = 0; k < 3; ++k)
            {
                corners[9 * t + 3 * k] = px[corner[k]];
                corners[9 * t + 3 * k + 1] = py[corner[k]];
                corners[9 * t + 3 * k + 2] = pz[corner[k]];
            }
        }

        public override bool Bounds(out SdfVector lower, out SdfVector upper, out bool grows)
        {
            lower = this.lower;
            upper = this.upper;
            grows = true;
            return true;
        }

        // The squared distance from p to the triangle that starts at corners[o] (the regions of its corners, edges and face)
        private double TriangleSquared(double x, double y, double z, int o)
        {
            double ax = corners[o], ay = corners[o + 1], az = corners[o + 2];
            double abx = corners[o + 3] - ax, aby = corners[o + 4] - ay, abz = corners[o + 5] - az;
            double acx = corners[o + 6] - ax, acy = corners[o + 7] - ay, acz = corners[o + 8] - az;
            double apx = x - ax, apy = y - ay, apz = z - az;
            double d1 = abx * apx + aby * apy + abz * apz, d2 = acx * apx + acy * apy + acz * apz;
            if (d1 <= 0 && d2 <= 0)
            {
                return apx * apx + apy * apy + apz * apz;
            }
            double bpx = apx - abx, bpy = apy - aby, bpz = apz - abz;
            double d3 = abx * bpx + aby * bpy + abz * bpz, d4 = acx * bpx + acy * bpy + acz * bpz;
            if (d3 >= 0 && d4 <= d3)
            {
                return bpx * bpx + bpy * bpy + bpz * bpz;
            }
            double vc = d1 * d4 - d3 * d2;
            if (vc <= 0 && d1 >= 0 && d3 <= 0)
            {
                double w = d1 / (d1 - d3);
                double ex = apx - abx * w, ey = apy - aby * w, ez = apz - abz * w;
                return ex * ex + ey * ey + ez * ez;
            }
            double cpx = apx - acx, cpy = apy - acy, cpz = apz - acz;
            double d5 = abx * cpx + aby * cpy + abz * cpz, d6 = acx * cpx + acy * cpy + acz * cpz;
            if (d6 >= 0 && d5 <= d6)
            {
                return cpx * cpx + cpy * cpy + cpz * cpz;
            }
            double vb = d5 * d2 - d1 * d6;
            if (vb <= 0 && d2 >= 0 && d6 <= 0)
            {
                double w = d2 / (d2 - d6);
                double ex = apx - acx * w, ey = apy - acy * w, ez = apz - acz * w;
                return ex * ex + ey * ey + ez * ez;
            }
            double va = d3 * d6 - d5 * d4;
            if (va <= 0 && d4 - d3 >= 0 && d5 - d6 >= 0)
            {
                double w = (d4 - d3) / ((d4 - d3) + (d5 - d6));
                double ex = bpx - (acx - abx) * w, ey = bpy - (acy - aby) * w, ez = bpz - (acz - abz) * w;
                return ex * ex + ey * ey + ez * ez;
            }
            double denominator = 1 / (va + vb + vc), v = vb * denominator, wface = vc * denominator;
            double fx = apx - abx * v - acx * wface, fy = apy - aby * v - acy * wface, fz = apz - abz * v - acz * wface;
            return fx * fx + fy * fy + fz * fz;
        }

        private double BoxSquared(double x, double y, double z, int node)
        {
            int o = 6 * node;
            double dx = Math.Max(Math.Max(nodeBox[o] - x, x - nodeBox[o + 3]), 0);
            double dy = Math.Max(Math.Max(nodeBox[o + 1] - y, y - nodeBox[o + 4]), 0);
            double dz = Math.Max(Math.Max(nodeBox[o + 2] - z, z - nodeBox[o + 5]), 0);
            return dx * dx + dy * dy + dz * dz;
        }

        public override double Evaluate(SdfVector p)
        {
            if (FarBound(p, out double bound))
            {
                return bound;
            }
            return Math.Sqrt(Nearest(p, out int triangle)) - thickness;
        }

        // Far from the sheet (more than four half diagonals of a cell of a grid over the bounds) the least distance that the cell allows: the
        // distance from the center of the cell to the sheet, found once, less the distance to the center. It never exceeds the distance (so
        // sphere tracing steps are safe) and is within two half diagonals of it.
        public bool FarBound(SdfVector p, out double bound)
        {
            bound = 0;
            if (UseDistanceGrid)
            {
                double fx = (p.x - lower.x) * inverseCell.x, fy = (p.y - lower.y) * inverseCell.y, fz = (p.z - lower.z) * inverseCell.z;
                if (fx >= 0 && fy >= 0 && fz >= 0 && fx < GridResolution && fy < GridResolution && fz < GridResolution)
                {
                    int ix = (int)fx, iy = (int)fy, iz = (int)fz;
                    int cell = (iz * GridResolution + iy) * GridResolution + ix;
                    double toCenter = centerDistance[cell];
                    double cx = lower.x + (ix + 0.5) * cellSize.x, cy = lower.y + (iy + 0.5) * cellSize.y, cz = lower.z + (iz + 0.5) * cellSize.z;
                    if (double.IsNaN(toCenter))
                    {
                        toCenter = Math.Sqrt(Nearest(new SdfVector(cx, cy, cz), out int centerTriangle));
                        centerDistance[cell] = toCenter;
                    }
                    double away = Math.Sqrt((p.x - cx) * (p.x - cx) + (p.y - cy) * (p.y - cy) + (p.z - cz) * (p.z - cz));
                    bound = toCenter - away - thickness;
                    return bound > 4 * halfDiagonal;
                }
            }
            return false;
        }

        // The squared distance to the sheet and the native (u, v) of its nearest point, from one search of the triangles
        public double NearestParameters(SdfVector p, out double u, out double v)
        {
            double squared = Nearest(p, out int triangle);
            Parameters(p, triangle, out u, out v);
            return squared;
        }

        // Whether Evaluate may return the lower bound of the grid far from the sheet (true), or always the distance to the
        // triangles (false, what a test of the distance needs)
        public static bool UseDistanceGrid = true;
        private const int GridResolution = 64;

        // The native (u, v), each from 0 to 1, of the nearest point of the sheet: the parameters of the nearest point of its triangle
        public override bool NativeUv(SdfVector p, out double u, out double v)
        {
            Nearest(p, out int triangle);
            Parameters(p, triangle, out u, out v);
            return true;
        }

        // The native (u, v), each from 0 to 1, of the nearest point of the sheet: the parameters of the nearest point of its triangle
        private void Parameters(SdfVector p, int triangle, out double u, out double v)
        {
            int o = 9 * triangle;
            double ax = corners[o], ay = corners[o + 1], az = corners[o + 2];
            double abx = corners[o + 3] - ax, aby = corners[o + 4] - ay, abz = corners[o + 5] - az;
            double acx = corners[o + 6] - ax, acy = corners[o + 7] - ay, acz = corners[o + 8] - az;
            double apx = p.x - ax, apy = p.y - ay, apz = p.z - az;
            // The barycentric coordinates of the point's projection on the triangle's plane, kept inside the triangle
            double d00 = abx * abx + aby * aby + abz * abz, d01 = abx * acx + aby * acy + abz * acz, d11 = acx * acx + acy * acy + acz * acz;
            double d20 = apx * abx + apy * aby + apz * abz, d21 = apx * acx + apy * acy + apz * acz;
            double denominator = d00 * d11 - d01 * d01;
            double wb = denominator != 0 ? (d11 * d20 - d01 * d21) / denominator : 0, wc = denominator != 0 ? (d00 * d21 - d01 * d20) / denominator : 0;
            wb = Math.Min(Math.Max(wb, 0), 1);
            wc = Math.Min(Math.Max(wc, 0), 1);
            if (wb + wc > 1)
            {
                double scale = 1 / (wb + wc);
                wb *= scale;
                wc *= scale;
            }
            double wa = 1 - wb - wc;
            int original = triangleOrder[triangle];
            int cell = original / 2, i = cell / vCount, j = cell % vCount;
            // The first triangle of a cell is (i, j), (i + 1, j), (i, j + 1) and the second (i + 1, j), (i + 1, j + 1), (i, j + 1)
            double gridU, gridV;
            if ((original & 1) == 0)
            {
                gridU = wa * i + wb * (i + 1) + wc * i;
                gridV = wa * j + wb * j + wc * (j + 1);
            }
            else
            {
                gridU = wa * (i + 1) + wb * (i + 1) + wc * i;
                gridV = wa * j + wb * (j + 1) + wc * (j + 1);
            }
            u = gridU / uCount;
            v = gridV / vCount;
        }

        // The least squared distance to the triangles, and the triangle (its place in corners)
        private double Nearest(SdfVector p, out int triangle)
        {
            triangle = 0;
            // The nearest triangle: the tree is walked nearer child first, and a box that is no nearer than the best so far is left;
            // the distance of each box is found once, when its parent is walked, and kept with it on the stack
            Span<int> stack = stackalloc int[64];
            Span<double> distances = stackalloc double[64];
            int top = 0;
            stack[top] = 0;
            distances[top++] = BoxSquared(p.x, p.y, p.z, 0);
            double best = double.PositiveInfinity;
            while (top > 0)
            {
                --top;
                int node = stack[top];
                if (distances[top] >= best)
                {
                    continue;
                }
                if (nodeFirst[node] < 0)
                {
                    int start = -nodeFirst[node] - 1;
                    for (int t = start; t < start + nodeSecond[node]; ++t)
                    {
                        double squared = TriangleSquared(p.x, p.y, p.z, 9 * t);
                        if (squared < best)
                        {
                            best = squared;
                            triangle = t;
                        }
                    }
                    continue;
                }
                int left = nodeFirst[node], right = nodeSecond[node];
                double leftDistance = BoxSquared(p.x, p.y, p.z, left), rightDistance = BoxSquared(p.x, p.y, p.z, right);
                if (leftDistance <= rightDistance)
                {
                    stack[top] = right;
                    distances[top++] = rightDistance;
                    stack[top] = left;
                    distances[top++] = leftDistance;
                }
                else
                {
                    stack[top] = left;
                    distances[top++] = leftDistance;
                    stack[top] = right;
                    distances[top++] = rightDistance;
                }
            }
            return best;
        }

        private static double Sq(double a)
        {
            return a * a;
        }
        private readonly SdfSurfaceFunction surface;
        private readonly double u0, u1, v0, v1, thickness;
        private readonly bool uWraps, vWraps;
        private readonly int uCount, vCount;
        private double[] corners;
        private readonly int[] triangleOrder;
        private readonly double[] centerDistance;
        private readonly SdfVector cellSize, inverseCell;
        private readonly double halfDiagonal;
        private readonly double[] nodeBox;
        private readonly int[] nodeFirst, nodeSecond;
        private readonly SdfVector lower, upper;
    }

    // SdfCatenoid Definition
    // The sheet of revolution about y of the catenary x = c cosh(y / c) for |y| <= halfHeight, thickened by the thickness. A mesh
    // of the sheet cannot be searched fast: a point on the axis is as near to every triangle of the ring about the neck, and none
    // of them can be left out. The distance is instead the exact distance in the plane of (the distance from the axis, y) to the
    // profile: the nearest of a row of samples of the profile, and from each sample that is nearer than its neighbours a
    // search for the foot of the perpendicular (Newton's method kept inside the two neighbouring samples).
    public sealed class SdfCatenoid : SdfNode
    {
        private const int Samples = 17;

        public SdfCatenoid(double neck, double halfHeight, double thickness)
        {
            if (!(neck > 0) || !(halfHeight > 0))
            {
                throw new ArgumentException("the neck and the half height must be above 0");
            }
            this.neck = neck;
            this.halfHeight = halfHeight;
            this.thickness = thickness;
            heights = new double[Samples];
            radii = new double[Samples];
            for (int i = 0; i < Samples; ++i)
            {
                heights[i] = -halfHeight + 2 * halfHeight * i / (Samples - 1);
                radii[i] = neck * Math.Cosh(heights[i] / neck);
            }
            for (int i = 1; i < Samples; ++i)
            {
                longestStep = Math.Max(longestStep, 1.05 * Math.Sqrt((heights[i] - heights[i - 1]) * (heights[i] - heights[i - 1]) + (radii[i] - radii[i - 1]) * (radii[i] - radii[i - 1])));
            }
        }

        public override bool Bounds(out SdfVector lower, out SdfVector upper, out bool grows)
        {
            double reach = neck * Math.Cosh(halfHeight / neck) + thickness + 0.005 * halfHeight;
            lower = new SdfVector(-reach, -halfHeight - thickness, -reach);
            upper = new SdfVector(reach, halfHeight + thickness, reach);
            grows = true;
            return true;
        }


        public override double Evaluate(SdfVector p)
        {
            return Math.Sqrt(Search(p, out double foot)) - thickness;
        }

        // The native (u, v), each from 0 to 1: u about the axis, v up it, of the nearest point of the sheet
        public override bool NativeUv(SdfVector p, out double u, out double v)
        {
            Search(p, out double foot);
            u = Math.Atan2(p.z, p.x) / (2 * Math.PI);
            u -= Math.Floor(u);
            v = (foot + halfHeight) / (2 * halfHeight);
            return true;
        }

        // The least squared distance in the plane of the profile, and the height of the foot of the perpendicular
        private double Search(SdfVector p, out double foot)
        {
            double radius = Math.Sqrt(p.x * p.x + p.z * p.z), height = p.y;
            Span<double> gaps = stackalloc double[Samples];
            int nearest = 0;
            for (int i = 0; i < Samples; ++i)
            {
                double dr = radius - radii[i], dy = height - heights[i];
                gaps[i] = dr * dr + dy * dy;
                nearest = gaps[i] < gaps[nearest] ? i : nearest;
            }
            double best = Refine(radius, height, nearest, gaps, out foot);
            // Any other sample that is nearer than both its neighbours can have a nearer foot of the perpendicular too, if it is
            // within the longest step between samples of being nearer than the best
            for (int i = 0; i < Samples; ++i)
            {
                if (i == nearest || (i > 0 && gaps[i] > gaps[i - 1]) || (i < Samples - 1 && gaps[i] > gaps[i + 1]))
                {
                    continue;
                }
                double bound = Math.Sqrt(gaps[i]) - longestStep;
                if (bound <= 0 || bound * bound < best)
                {
                    double other = Refine(radius, height, i, gaps, out double otherFoot);
                    if (other < best)
                    {
                        best = other;
                        foot = otherFoot;
                    }
                }
            }
            return best;
        }

        // The least squared distance on the part of the profile between the samples before and after a sample: the root of the
        // slope of the distance by Newton's method from the sample, with a bisection step wherever the Newton step leaves the part
        private double Refine(double radius, double height, int sample, Span<double> gaps, out double foot)
        {
            double low = heights[Math.Max(sample - 1, 0)], high = heights[Math.Min(sample + 1, Samples - 1)];
            double y = heights[sample];
            for (int iteration = 0; iteration < 30; ++iteration)
            {
                double exponential = Math.Exp(y / neck), cosh = 0.5 * (exponential + 1 / exponential), sinh = 0.5 * (exponential - 1 / exponential);
                double ring = neck * cosh;
                // d/dy of half the squared distance, and its derivative
                double g = (ring - radius) * sinh + (y - height);
                double h = sinh * sinh + (ring - radius) * cosh / neck + 1;
                if (g > 0)
                {
                    high = y;
                }
                else
                {
                    low = y;
                }
                double next = h > 0 ? y - g / h : 0.5 * (low + high);
                if (!(next > low && next < high))
                {
                    next = 0.5 * (low + high);
                }
                bool done = Math.Abs(next - y) <= 1e-7 * (1 + Math.Abs(y));
                y = next;
                if (done)
                {
                    break;
                }
            }
            double clamped = low < high ? Math.Min(Math.Max(y, low), high) : y;
            double footExponential = Math.Exp(clamped / neck);
            double ringGap = radius - 0.5 * neck * (footExponential + 1 / footExponential), heightGap = height - clamped;
            double end = ringGap * ringGap + heightGap * heightGap;
            foot = clamped;
            double least = end;
            int before = Math.Max(sample - 1, 0), after = Math.Min(sample + 1, Samples - 1);
            if (gaps[sample] < least)
            {
                least = gaps[sample];
                foot = heights[sample];
            }
            if (gaps[before] < least)
            {
                least = gaps[before];
                foot = heights[before];
            }
            if (gaps[after] < least)
            {
                least = gaps[after];
                foot = heights[after];
            }
            return least;
        }

        private readonly double neck, halfHeight, thickness, longestStep;
        private readonly double[] heights, radii;
    }

    // SdfRuledFunction Definition
    // The line of a ruled surface at u: the point a(u) and the direction d(u) of the line (the surface is a + v d, v from -w to w)
    // and the derivatives of both by u
    public delegate void SdfRuledFunction(double u, out SdfVector a, out SdfVector d, out SdfVector da, out SdfVector dd);

    // SdfRuledSurface Definition
    // The points within the thickness of a ruled sheet a(u) + v d(u), v from -halfWidth to halfWidth. The distance is exact (up to
    // the tolerance of the search): the least over u of the distance to the segment at u, found from the nearest of the samples
    // of u by a bracketed secant search on the slope of that distance (the same for any other sample that is a local minimum and
    // could be nearer, by the longest distance between the segments of two samples).
    public sealed class SdfRuledSurface : SdfNode
    {
        public SdfRuledSurface(SdfRuledFunction line, double u0, double u1, bool wraps, int samples, double halfWidth, double thickness)
        {
            if (samples < 8)
            {
                throw new ArgumentException("the ruled surface needs at least 8 samples");
            }
            this.line = line;
            this.wraps = wraps;
            this.samples = samples;
            this.halfWidth = halfWidth;
            this.thickness = thickness;
            this.u0 = u0;
            step = (u1 - u0) / (wraps ? samples : samples - 1);
            ax = new double[samples];
            ay = new double[samples];
            az = new double[samples];
            dx = new double[samples];
            dy = new double[samples];
            dz = new double[samples];
            inverseLength = new double[samples];
            SdfVector low = new SdfVector(double.PositiveInfinity, double.PositiveInfinity, double.PositiveInfinity);
            SdfVector high = new SdfVector(double.NegativeInfinity, double.NegativeInfinity, double.NegativeInfinity);
            double fastest = 0;
            for (int i = 0; i < samples; ++i)
            {
                line(u0 + step * i, out SdfVector a, out SdfVector d, out SdfVector da, out SdfVector dd);
                ax[i] = a.x;
                ay[i] = a.y;
                az[i] = a.z;
                dx[i] = d.x;
                dy[i] = d.y;
                dz[i] = d.z;
                inverseLength[i] = 1 / SdfVector.Dot(d, d);
                SdfVector near = a - halfWidth * d, far = a + halfWidth * d;
                low = new SdfVector(Math.Min(low.x, Math.Min(near.x, far.x)), Math.Min(low.y, Math.Min(near.y, far.y)), Math.Min(low.z, Math.Min(near.z, far.z)));
                high = new SdfVector(Math.Max(high.x, Math.Max(near.x, far.x)), Math.Max(high.y, Math.Max(near.y, far.y)), Math.Max(high.z, Math.Max(near.z, far.z)));
                fastest = Math.Max(fastest, da.Length() + halfWidth * dd.Length());
            }
            longestStep = 1.1 * fastest * step;
            double margin = thickness + 0.02 * Math.Max(high.x - low.x, Math.Max(high.y - low.y, high.z - low.z));
            lower = new SdfVector(low.x - margin, low.y - margin, low.z - margin);
            upper = new SdfVector(high.x + margin, high.y + margin, high.z + margin);
        }

        public override bool Bounds(out SdfVector lower, out SdfVector upper, out bool grows)
        {
            lower = this.lower;
            upper = this.upper;
            grows = true;
            return true;
        }

        public override double Evaluate(SdfVector p)
        {
            return Math.Sqrt(Search(p, out double foot)) - thickness;
        }

        // The native (u, v), each from 0 to 1: u along the sheet, v across it, of the nearest point of the sheet
        public override bool NativeUv(SdfVector p, out double u, out double v)
        {
            Search(p, out double foot);
            line(foot, out SdfVector a, out SdfVector d, out SdfVector da, out SdfVector dd);
            double t = Math.Min(Math.Max(-SdfVector.Dot(a - p, d) / SdfVector.Dot(d, d), -halfWidth), halfWidth);
            double span = step * (wraps ? samples : samples - 1);
            u = (foot - u0) / span;
            u -= Math.Floor(u);
            v = (t + halfWidth) / (2 * halfWidth);
            return true;
        }

        // The least squared distance to the sheet, and the u of its nearest point
        private double Search(SdfVector p, out double foot)
        {
            Span<double> gaps = stackalloc double[samples];
            int nearest = 0;
            for (int i = 0; i < samples; ++i)
            {
                double rx = ax[i] - p.x, ry = ay[i] - p.y, rz = az[i] - p.z;
                double t = Math.Min(Math.Max(-(rx * dx[i] + ry * dy[i] + rz * dz[i]) * inverseLength[i], -halfWidth), halfWidth);
                double qx = rx + t * dx[i], qy = ry + t * dy[i], qz = rz + t * dz[i];
                gaps[i] = qx * qx + qy * qy + qz * qz;
                nearest = gaps[i] < gaps[nearest] ? i : nearest;
            }
            double best = Refine(p, nearest, gaps, out foot);
            for (int i = 0; i < samples; ++i)
            {
                if (i == nearest)
                {
                    continue;
                }
                double before = i > 0 ? gaps[i - 1] : (wraps ? gaps[samples - 1] : double.PositiveInfinity);
                double after = i < samples - 1 ? gaps[i + 1] : (wraps ? gaps[0] : double.PositiveInfinity);
                if (gaps[i] > before || gaps[i] > after)
                {
                    continue;
                }
                double bound = Math.Sqrt(gaps[i]) - longestStep;
                if (bound <= 0 || bound * bound < best)
                {
                    double other = Refine(p, i, gaps, out double otherFoot);
                    if (other < best)
                    {
                        best = other;
                        foot = otherFoot;
                    }
                }
            }
            return best;
        }

        // Half the slope of the squared distance to the segment at u (the squared distance is its least over the segment, so by
        // the envelope theorem only the motion of the nearest point counts), and the squared distance
        private double Slope(SdfVector p, double u, out double squared)
        {
            line(u, out SdfVector a, out SdfVector d, out SdfVector da, out SdfVector dd);
            SdfVector r = a - p;
            double t = Math.Min(Math.Max(-SdfVector.Dot(r, d) / SdfVector.Dot(d, d), -halfWidth), halfWidth);
            SdfVector q = r + t * d;
            squared = SdfVector.Dot(q, q);
            return SdfVector.Dot(q, da + t * dd);
        }

        // The least squared distance for u within a step of the sample: the root of the slope by the secant method kept inside that
        // range, then the squared distance there and at the samples next to it
        private double Refine(SdfVector p, int sample, Span<double> gaps, out double foot)
        {
            double center = u0 + step * sample;
            double low = center - step, high = center + step;
            if (!wraps)
            {
                low = Math.Max(low, u0);
                high = Math.Min(high, u0 + step * (samples - 1));
            }
            double previous = center, current = center + 1e-4 * step;
            double previousSlope = Slope(p, previous, out double squared), currentSlope = Slope(p, current, out squared);
            for (int iteration = 0; iteration < 14; ++iteration)
            {
                double difference = currentSlope - previousSlope;
                if (difference == 0)
                {
                    break;
                }
                double next = Math.Min(Math.Max(current - currentSlope * (current - previous) / difference, low), high);
                previous = current;
                previousSlope = currentSlope;
                current = next;
                currentSlope = Slope(p, current, out squared);
                if (Math.Abs(current - previous) <= 1e-7 * step)
                {
                    break;
                }
            }
            double beforeGap = sample > 0 ? gaps[sample - 1] : (wraps ? gaps[samples - 1] : gaps[sample]);
            double afterGap = sample < samples - 1 ? gaps[sample + 1] : (wraps ? gaps[0] : gaps[sample]);
            foot = current;
            double least = squared;
            if (gaps[sample] < least)
            {
                least = gaps[sample];
                foot = center;
            }
            if (beforeGap < least)
            {
                least = beforeGap;
                foot = center - step;
            }
            if (afterGap < least)
            {
                least = afterGap;
                foot = center + step;
            }
            return least;
        }

        private readonly SdfRuledFunction line;
        private readonly bool wraps;
        private readonly int samples;
        private readonly double halfWidth, thickness, u0, step, longestStep;
        private readonly double[] ax, ay, az, dx, dy, dz, inverseLength;
        private readonly SdfVector lower, upper;
    }

    // Dini's surface with the exact distance at the cost of the mesh: the meshed sheet finds the nearest point (with the bounds of its grid
    // far from the sheet), and a few steps of Newton's method of SdfDini from there make the distance and the native uv exact. Should the
    // descent end farther than the mesh allows for its chords, the mesh value is kept.
    public sealed class SdfDiniMeshed : SdfNode
    {
        public SdfDiniMeshed(double a, double b, double turns, double thickness)
        {
            this.thickness = thickness;
            totalTurn = 2 * Math.PI * turns;
            mesh = new SdfParametricSurface((double u, double v) =>
            {
                return new SdfVector(a * Math.Cos(u) * Math.Sin(v), a * (Math.Cos(v) + Math.Log(Math.Tan(v / 2))) + b * u, a * Math.Sin(u) * Math.Sin(v));
            }, 0, 2 * Math.PI * turns, SdfDini.LowestV, SdfDini.HighestV, false, false, (int)Math.Max(384, 320 * turns), 160, thickness);
            exact = new SdfDini(a, b, turns, thickness);
        }

        public override bool Bounds(out SdfVector lower, out SdfVector upper, out bool grows)
        {
            return mesh.Bounds(out lower, out upper, out grows);
        }

        public override double Evaluate(SdfVector p)
        {
            if (mesh.FarBound(p, out double bound))
            {
                return bound;
            }
            return Polished(p, out double foundU, out double foundV);
        }

        public override bool NativeUv(SdfVector p, out double u, out double v)
        {
            Polished(p, out double foundU, out double foundV);
            u = foundU / totalTurn;
            v = (foundV - SdfDini.LowestV) / (SdfDini.HighestV - SdfDini.LowestV);
            return true;
        }

        private double Polished(SdfVector p, out double foundU, out double foundV)
        {
            double meshSquared = mesh.NearestParameters(p, out double meshU, out double meshV);
            double fromMesh = Math.Sqrt(meshSquared) - thickness;
            double startU = meshU * totalTurn, startV = SdfDini.LowestV + meshV * (SdfDini.HighestV - SdfDini.LowestV);
            double squared = exact.Polish(p, startU, startV, out foundU, out foundV);
            double distance = Math.Sqrt(squared) - thickness;
            if (!(distance <= fromMesh + ChordAllowance))
            {
                // (the descent left the basin of the mesh's nearest point: keep the mesh value, and the mesh's own parameters)
                foundU = startU;
                foundV = startV;
                return fromMesh;
            }
            return distance;
        }

        // What the polished value may exceed the mesh value by
        private const double ChordAllowance = 1e-4;
        private readonly double thickness, totalTurn;
        private readonly SdfParametricSurface mesh;
        private readonly SdfDini exact;
    }

    // SdfDini Definition
    // Dini's surface (a cos u sin v, a (cos v + ln tan (v / 2)) + b u, a sin u sin v), u from 0 to 2 pi times the turns and v from
    // 0.08 to 2, thickened by the thickness. It is the profile curve C(v) = (a sin v, a (cos v + ln tan (v / 2))) in a plane through
    // the y axis, turned by u about the axis and raised by b u. So with the point's coordinates in the plane at u (r = rho cos(u - theta)
    // along it, t = rho sin(theta - u) across it, and the height y - b u), the squared distance to the surface is the least over u of
    // t^2 + (the distance from (r, y - b u) to the profile curve)^2. The distance to the curve is tabulated on a grid (exactly, from
    // a search along the curve) and scanned over u to find the nearest few stretches of u; there the distance to the surface is
    // found exactly, by Newton's method on (u, v).
    public sealed class SdfDini : SdfNode
    {
        private const int CurveSamples = 96;
        public const double LowestV = 0.08, HighestV = 2.0;
        private const int PolishSteps = 8;
        private const double TableStep = 0.02;

        public SdfDini(double a, double b, double turns, double thickness)
        {
            if (!(a > 0) || !(turns > 0))
            {
                throw new ArgumentException("the radius and the turns of the surface must be above 0");
            }
            this.a = a;
            this.b = b;
            this.thickness = thickness;
            totalTurn = 2 * Math.PI * turns;
            // The samples of the curve, equally far apart along it
            double[] fine = new double[4001];
            double[] length = new double[4001];
            for (int i = 0; i <= 4000; ++i)
            {
                fine[i] = LowestV + (HighestV - LowestV) * i / 4000;
                if (i > 0)
                {
                    double v0 = fine[i - 1], v1 = fine[i];
                    double dr = a * (Math.Sin(v1) - Math.Sin(v0)), dh = a * (Math.Cos(v1) + Math.Log(Math.Tan(v1 / 2)) - Math.Cos(v0) - Math.Log(Math.Tan(v0 / 2)));
                    length[i] = length[i - 1] + Math.Sqrt(dr * dr + dh * dh);
                }
            }
            curveV = new double[CurveSamples];
            curveR = new double[CurveSamples];
            curveH = new double[CurveSamples];
            int at = 0;
            for (int i = 0; i < CurveSamples; ++i)
            {
                double wanted = length[4000] * i / (CurveSamples - 1);
                while (at < 4000 && length[at] < wanted)
                {
                    ++at;
                }
                curveV[i] = fine[at];
                curveR[i] = a * Math.Sin(curveV[i]);
                curveH[i] = a * (Math.Cos(curveV[i]) + Math.Log(Math.Tan(curveV[i] / 2)));
            }
            longestCurveStep = 0;
            for (int i = 1; i < CurveSamples; ++i)
            {
                longestCurveStep = Math.Max(longestCurveStep, 1.05 * Math.Sqrt(Sq(curveR[i] - curveR[i - 1]) + Sq(curveH[i] - curveH[i - 1])));
            }
            double lowest = double.PositiveInfinity, highest = double.NegativeInfinity;
            for (int i = 0; i < CurveSamples; ++i)
            {
                lowest = Math.Min(lowest, curveH[i]);
                highest = Math.Max(highest, curveH[i]);
            }
            double margin = thickness + 0.005 * (highest - lowest + b * totalTurn);
            double reach = a + margin;
            double low = Math.Min(lowest, lowest + b * totalTurn) - margin, high = Math.Max(highest, highest + b * totalTurn) + margin;
            lower = new SdfVector(-reach, low, -reach);
            upper = new SdfVector(reach, high, reach);
            cellSize = new SdfVector((upper.x - lower.x) / GridResolution, (upper.y - lower.y) / GridResolution, (upper.z - lower.z) / GridResolution);
            inverseCell = new SdfVector(1 / cellSize.x, 1 / cellSize.y, 1 / cellSize.z);
            halfDiagonal = 0.5 * cellSize.Length();
            centerDistance = new double[GridResolution * GridResolution * GridResolution];
            Array.Fill(centerDistance, double.NaN);
            // The table of the distance to the curve over the plane (r, h), r over the largest distance from the axis of a point of
            // the box and h over the heights of the plane at every u
            tableRadius = Math.Sqrt(2.0) * reach + TableStep;
            tableLow = Math.Min(low, low - b * totalTurn) - TableStep;
            tableColumns = (int)Math.Ceiling(2 * tableRadius / TableStep) + 2;
            tableRows = (int)Math.Ceiling((Math.Max(high, high - b * totalTurn) + TableStep - tableLow) / TableStep) + 2;
            tableDistance = new float[tableColumns * tableRows];
            tableFoot = new float[tableColumns * tableRows];
            for (int row = 0; row < tableRows; ++row)
            {
                for (int column = 0; column < tableColumns; ++column)
                {
                    double squared = CurveDistanceSquared(-tableRadius + column * TableStep, tableLow + row * TableStep, out double foot);
                    tableDistance[row * tableColumns + column] = (float)Math.Sqrt(squared);
                    tableFoot[row * tableColumns + column] = (float)foot;
                }
            }
            // The turn of each sample of u, as the cosine and sine
            uSamples = (int)Math.Ceiling(totalTurn / 0.14) + 1;
            uStep = totalTurn / (uSamples - 1);
            cosU = new double[uSamples];
            sinU = new double[uSamples];
            for (int i = 0; i < uSamples; ++i)
            {
                cosU[i] = Math.Cos(uStep * i);
                sinU[i] = Math.Sin(uStep * i);
            }
            // How far a point of the surface moves for a change of u (the longest of a sin v and b together), and the error of a value of the table
            speed = Math.Sqrt(a * a + b * b);
            tableError = 0.75 * TableStep;
        }

        public override bool Bounds(out SdfVector lower, out SdfVector upper, out bool grows)
        {
            lower = this.lower;
            upper = this.upper;
            grows = true;
            return true;
        }

        public override double Evaluate(SdfVector p)
        {
            if (UseFarBound)
            {
                // Far from the sheet (more than four half diagonals of a cell of a grid over the bounds) the least distance that the cell
                // allows is returned: the distance from the center of the cell to the sheet, found once, less the distance to the center.
                // It never exceeds the distance (so sphere tracing steps are safe) and is within two half diagonals of it.
                double fx = (p.x - lower.x) * inverseCell.x, fy = (p.y - lower.y) * inverseCell.y, fz = (p.z - lower.z) * inverseCell.z;
                if (fx >= 0 && fy >= 0 && fz >= 0 && fx < GridResolution && fy < GridResolution && fz < GridResolution)
                {
                    int ix = (int)fx, iy = (int)fy, iz = (int)fz;
                    int cell = (iz * GridResolution + iy) * GridResolution + ix;
                    double toCenter = centerDistance[cell];
                    double cx = lower.x + (ix + 0.5) * cellSize.x, cy = lower.y + (iy + 0.5) * cellSize.y, cz = lower.z + (iz + 0.5) * cellSize.z;
                    if (double.IsNaN(toCenter))
                    {
                        toCenter = Math.Sqrt(Search(new SdfVector(cx, cy, cz), false, out double centerU, out double centerV));
                        centerDistance[cell] = toCenter;
                    }
                    double away = Math.Sqrt((p.x - cx) * (p.x - cx) + (p.y - cy) * (p.y - cy) + (p.z - cz) * (p.z - cz));
                    double bound = toCenter - away - thickness;
                    if (bound > 4 * halfDiagonal)
                    {
                        return bound;
                    }
                }
            }
            return Math.Sqrt(Search(p, UseFarBound, out double foundU, out double foundV)) - thickness;
        }

        // The native (u, v), each from 0 to 1, of the nearest point of the sheet
        public override bool NativeUv(SdfVector p, out double u, out double v)
        {
            Search(p, false, out double foundU, out double foundV);
            u = foundU / totalTurn;
            v = (foundV - LowestV) / (HighestV - LowestV);
            return true;
        }

        // The least squared distance to the surface and the (u, v) of its nearest point
        private double Search(SdfVector p, bool farBound, out double bestU, out double bestV)
        {
            double rho = Math.Sqrt(p.x * p.x + p.z * p.z), cosTheta = rho > 0 ? p.x / rho : 1, sinTheta = rho > 0 ? p.z / rho : 0;
            Span<double> values = stackalloc double[uSamples];
            Span<double> feet = stackalloc double[uSamples];
            // The least squared distance of a sample is at most this much above the distance of the least point of its half step either side:
            // the distance to a turned plane changes by at most the speed of the point in the plane (rho and b together) for a change of u
            double slack = Math.Sqrt(rho * rho + b * b) * 0.5 * uStep + tableError;
            for (int i = 0; i < uSamples; ++i)
            {
                double cosDelta = cosTheta * cosU[i] + sinTheta * sinU[i], sinDelta = sinTheta * cosU[i] - cosTheta * sinU[i];
                double distance = TableLookup(rho * cosDelta, p.y - b * uStep * i, out feet[i], out double outside);
                double across = rho * sinDelta;
                values[i] = across * across + distance * distance;
                if (outside > 0)
                {
                    // (the table is clamped there: its value is the distance to the curve less at most the distance outside)
                    double reduced = Math.Max(Math.Sqrt(values[i]) - outside, 0);
                    values[i] = reduced * reduced;
                }
            }
            // The nearest sample is refined first, then each other sample that is nearer than both of its neighbours and could still hold
            // a nearer point (within the slack of the table and of the spacing of the samples)
            int nearestSample = 0;
            for (int i = 1; i < uSamples; ++i)
            {
                nearestSample = values[i] < values[nearestSample] ? i : nearestSample;
            }
            if (farBound)
            {
                // Far from the sheet the least sample, less the slack, is a lower bound of the distance that is within two slacks of it
                // (it is never above it, so the steps of a ray are safe), and the refinement is left out
                double lowerBound = Math.Sqrt(values[nearestSample]) - slack;
                if (lowerBound > 3 * slack)
                {
                    bestU = uStep * nearestSample;
                    bestV = feet[nearestSample];
                    return lowerBound * lowerBound;
                }
            }
            double best = Refine(p, uStep * nearestSample, feet[nearestSample], out bestU, out bestV);
            // (a sample is refined only if it is a least of the samples, less the error of the table that two of them can make, and it could
            // still be nearer than the best found)
            for (int i = 0; i < uSamples; ++i)
            {
                if (i == nearestSample || (i > 0 && Math.Sqrt(values[i]) > Math.Sqrt(values[i - 1]) + 2 * tableError) || (i < uSamples - 1 && Math.Sqrt(values[i]) > Math.Sqrt(values[i + 1]) + 2 * tableError))
                {
                    continue;
                }
                double bound = Math.Sqrt(values[i]) - slack;
                if (bound > 0 && bound * bound >= best)
                {
                    continue;
                }
                double refined = Refine(p, uStep * i, feet[i], out double u, out double v);
                if (refined < best)
                {
                    best = refined;
                    bestU = u;
                    bestV = v;
                }
            }
            // Where v is pi / 2 the curve has a cusp, at which the slope along v is zero for every point, so the descent can stop on it:
            // it is started again from both sides of it
            if (Math.Abs(bestV - 0.5 * Math.PI) < 0.35)
            {
                double centerU = bestU, centerV = bestV;
                for (int side = 0; side < 4; ++side)
                {
                    double seedV = 0.5 * Math.PI + ((side & 1) == 0 ? 1 : -1) * ((side & 2) == 0 ? 0.12 : 0.3);
                    double refined = Refine(p, centerU, seedV, out double u, out double v);
                    if (refined < best)
                    {
                        best = refined;
                        bestU = u;
                        bestV = v;
                    }
                }
            }
            return best;
        }

        // The table's distance to the curve at (r, h) (bilinear), and the nearest v of the nearest cell; outside is how far the
        // point is from the table, which is then read at its nearest edge
        private double TableLookup(double r, double h, out double foot, out double outside)
        {
            double fx = (r + tableRadius) / TableStep, fy = (h - tableLow) / TableStep;
            double clampedX = Math.Min(Math.Max(fx, 0), tableColumns - 1.001), clampedY = Math.Min(Math.Max(fy, 0), tableRows - 1.001);
            outside = TableStep * Math.Sqrt(Sq(fx - clampedX) + Sq(fy - clampedY));
            int ix = (int)clampedX, iy = (int)clampedY;
            double tx = clampedX - ix, ty = clampedY - iy;
            int o = iy * tableColumns + ix;
            double d00 = tableDistance[o], d10 = tableDistance[o + 1], d01 = tableDistance[o + tableColumns], d11 = tableDistance[o + tableColumns + 1];
            foot = tableFoot[o + (tx > 0.5 ? 1 : 0) + (ty > 0.5 ? tableColumns : 0)];
            return (d00 * (1 - tx) + d10 * tx) * (1 - ty) + (d01 * (1 - tx) + d11 * tx) * ty;
        }

        // The least squared distance and its (u, v) found from a start near the nearest point (the nearest point of a mesh of the sheet), by
        // a few steps of the descent alone: the samples of u are not scanned
        public double Polish(SdfVector p, double startU, double startV, out double foundU, out double foundV)
        {
            return Refine(p, startU, startV, PolishSteps, 1e-11, out foundU, out foundV);
        }

        private double Refine(SdfVector p, double startU, double startV, out double foundU, out double foundV)
        {
            return Refine(p, startU, startV, 30, 1e-14, out foundU, out foundV);
        }

        private double Refine(SdfVector p, double startU, double startV, int steps, double tolerance, out double foundU, out double foundV)
        {
            double u = startU, v = Math.Min(Math.Max(startV, LowestV), HighestV);
            double current = Squared(p, u, v);
            for (int iteration = 0; iteration < steps; ++iteration)
            {
                double sinV = Math.Sin(v), cosV = Math.Cos(v), sinU = Math.Sin(u), cosU = Math.Cos(u);
                double heightV = a * (cosV + Math.Log(Math.Tan(v / 2))) + b * u;
                double dx = a * sinV * cosU - p.x, dy = heightV - p.y, dz = a * sinV * sinU - p.z;
                double ux = -a * sinV * sinU, uy = b, uz = a * sinV * cosU;
                double heightSlope = a * cosV * cosV / sinV, heightCurvature = -a * cosV * (2 * sinV * sinV + cosV * cosV) / (sinV * sinV);
                double vx = a * cosV * cosU, vy = heightSlope, vz = a * cosV * sinU;
                double gu = dx * ux + dy * uy + dz * uz, gv = dx * vx + dy * vy + dz * vz;
                double huu = ux * ux + uy * uy + uz * uz + dx * (-a * sinV * cosU) + dz * (-a * sinV * sinU);
                double huv = ux * vx + uy * vy + uz * vz + dx * (-a * cosV * sinU) + dz * (a * cosV * cosU);
                double hvv = vx * vx + vy * vy + vz * vz + dx * (-a * sinV * cosU) + dy * heightCurvature + dz * (-a * sinV * sinU);
                if (gu * gu + gv * gv < 1e-28)
                {
                    break;
                }
                // The step of the damped Newton method: the damping is raised until the squared distance does not rise (the surface has
                // a cusp where v is pi / 2, at which the second derivatives do not describe it)
                double damping = 0;
                double trace = Math.Abs(huu) + Math.Abs(hvv);
                bool moved = false, accepted = false;
                for (int attempt = 0; attempt < 10 && !accepted; ++attempt)
                {
                    double ju = huu + damping, jv = hvv + damping;
                    double determinant = ju * jv - huv * huv;
                    double stepU, stepV;
                    if (ju > 0 && determinant > 1e-18 * Math.Max(ju * jv, 1e-300))
                    {
                        stepU = -(jv * gu - huv * gv) / determinant;
                        stepV = -(-huv * gu + ju * gv) / determinant;
                    }
                    else
                    {
                        damping = damping > 0 ? damping * 10 : 1e-3 * trace + 1e-9;
                        continue;
                    }
                    // (a step that leaves the sheet is cut at its edge, and the other parameter takes the step of the edge alone)
                    if (v + stepV < LowestV || v + stepV > HighestV)
                    {
                        stepV = v + stepV < LowestV ? LowestV - v : HighestV - v;
                        stepU = -(gu + huv * stepV) / ju;
                    }
                    if (u + stepU < 0 || u + stepU > totalTurn)
                    {
                        stepU = u + stepU < 0 ? -u : totalTurn - u;
                        stepV = -(gv + huv * stepU) / jv;
                    }
                    double nextU = Math.Min(Math.Max(u + stepU, 0), totalTurn), nextV = Math.Min(Math.Max(v + stepV, LowestV), HighestV);
                    double next = Squared(p, nextU, nextV);
                    if (next <= current)
                    {
                        moved = current - next > tolerance * next + 1e-24;
                        u = nextU;
                        v = nextV;
                        current = next;
                        accepted = true;
                    }
                    else
                    {
                        damping = damping > 0 ? damping * 10 : 1e-3 * trace + 1e-9;
                    }
                }
                if (!accepted || !moved)
                {
                    break;
                }
            }
            foundU = u;
            foundV = v;
            return current;
        }

        // (false makes every value exact, for the tests)
        public static bool UseFarBound = true;
        private double Squared(SdfVector p, double u, double v)
        {
            double sinV = Math.Sin(v);
            double dx = a * sinV * Math.Cos(u) - p.x, dy = a * (Math.Cos(v) + Math.Log(Math.Tan(v / 2))) + b * u - p.y, dz = a * sinV * Math.Sin(u) - p.z;
            return dx * dx + dy * dy + dz * dz;
        }

        // The squared distance from (r, h) to the profile curve, and the v of its nearest point: the nearest samples of the curve, each
        // that is nearer than its neighbours refined by Newton's method along the curve
        private double CurveDistanceSquared(double r, double h, out double foot)
        {
            Span<double> gaps = stackalloc double[CurveSamples];
            int nearest = 0;
            for (int i = 0; i < CurveSamples; ++i)
            {
                gaps[i] = Sq(r - curveR[i]) + Sq(h - curveH[i]);
                nearest = gaps[i] < gaps[nearest] ? i : nearest;
            }
            double best = gaps[nearest];
            foot = curveV[nearest];
            for (int i = 0; i < CurveSamples; ++i)
            {
                if ((i > 0 && gaps[i] > gaps[i - 1]) || (i < CurveSamples - 1 && gaps[i] > gaps[i + 1]))
                {
                    continue;
                }
                double bound = Math.Sqrt(gaps[i]) - longestCurveStep;
                if (i != nearest && bound > 0 && bound * bound >= best)
                {
                    continue;
                }
                double low = curveV[Math.Max(i - 1, 0)], high = curveV[Math.Min(i + 1, CurveSamples - 1)], v = curveV[i];
                for (int iteration = 0; iteration < 40; ++iteration)
                {
                    double sinV = Math.Sin(v), cosV = Math.Cos(v);
                    double cr = a * sinV, ch = a * (cosV + Math.Log(Math.Tan(v / 2)));
                    double dr = a * cosV, dh = a * cosV * cosV / sinV;
                    double ddr = -a * sinV, ddh = -a * cosV * (2 * sinV * sinV + cosV * cosV) / (sinV * sinV);
                    double g = (cr - r) * dr + (ch - h) * dh, slope = dr * dr + dh * dh + (cr - r) * ddr + (ch - h) * ddh;
                    if (g > 0)
                    {
                        high = v;
                    }
                    else
                    {
                        low = v;
                    }
                    double next = slope > 0 ? v - g / slope : 0.5 * (low + high);
                    if (!(next > low && next < high))
                    {
                        next = 0.5 * (low + high);
                    }
                    bool done = Math.Abs(next - v) <= 1e-13;
                    v = next;
                    if (done)
                    {
                        break;
                    }
                }
                double squared = Sq(r - a * Math.Sin(v)) + Sq(h - a * (Math.Cos(v) + Math.Log(Math.Tan(v / 2))));
                if (squared < best)
                {
                    best = squared;
                    foot = v;
                }
            }
            return best;
        }

        private static double Sq(double value)
        {
            return value * value;
        }

        private readonly double a, b, thickness, totalTurn, longestCurveStep, tableRadius, tableLow, uStep, speed, tableError;
        private readonly int tableColumns, tableRows, uSamples;
        private readonly double[] curveV, curveR, curveH, cosU, sinU;
        private readonly float[] tableDistance, tableFoot;
        private readonly SdfVector lower, upper;
        private readonly SdfVector cellSize, inverseCell;
        private readonly double halfDiagonal;
        private readonly double[] centerDistance;
        private const int GridResolution = 64;
    }

    // SdfSurfaces Definition
    // The sheets by name (the parameters follow the usual forms of the surfaces)
    public static class SdfSurfaces
    {
        // The strip of the given half width about a circle of radius R, with a half twist
        public static SdfNode Moebius(double radius, double halfWidth, double thickness)
        {
            return new SdfRuledSurface((double u, out SdfVector a, out SdfVector d, out SdfVector da, out SdfVector dd) =>
            {
                double cosU = Math.Cos(u), sinU = Math.Sin(u), cosH = Math.Cos(u / 2), sinH = Math.Sin(u / 2);
                a = new SdfVector(radius * cosU, 0, radius * sinU);
                da = new SdfVector(-radius * sinU, 0, radius * cosU);
                d = new SdfVector(cosH * cosU, sinH, cosH * sinU);
                dd = new SdfVector(-0.5 * sinH * cosU - cosH * sinU, 0.5 * cosH, -0.5 * sinH * sinU + cosH * cosU);
            }, 0, 2 * Math.PI, true, 48, halfWidth, thickness);
        }

        // The figure-eight immersion of the Klein bottle, scaled so that the radius of its ring is the scale
        public static SdfNode Klein(double scale, double thickness)
        {
            return new SdfParametricSurface((double u, double v) =>
            {
                double ring = scale + Math.Cos(u / 2) * Math.Sin(v) - Math.Sin(u / 2) * Math.Sin(2 * v);
                return new SdfVector(ring * Math.Cos(u), Math.Sin(u / 2) * Math.Sin(v) + Math.Cos(u / 2) * Math.Sin(2 * v), ring * Math.Sin(u));
            }, 0, 2 * Math.PI, 0, 2 * Math.PI, true, true, 320, 320, thickness);
        }

        // The ruled surface (v cos u, c u, v sin u) of the given radius, pitch c per radian and number of turns, about y
        public static SdfNode Helicoid(double radius, double pitch, double turns, double thickness)
        {
            double half = Math.PI * turns;
            return new SdfRuledSurface((double u, out SdfVector a, out SdfVector d, out SdfVector da, out SdfVector dd) =>
            {
                double cosU = Math.Cos(u), sinU = Math.Sin(u);
                a = new SdfVector(0, pitch * u, 0);
                da = new SdfVector(0, pitch, 0);
                d = new SdfVector(cosU, 0, sinU);
                dd = new SdfVector(-sinU, 0, cosU);
            }, -half, half, false, Math.Max(24, (int)Math.Ceiling(40 * turns)), radius, thickness);
        }

        // The surface of revolution about y of x = c cosh(y / c) from y = -halfHeight to halfHeight
        public static SdfNode Catenoid(double neck, double halfHeight, double thickness)
        {
            return new SdfCatenoid(neck, halfHeight, thickness);
        }

        // Dini's surface of constant negative curvature: (a cos u sin v, a (cos v + ln tan (v / 2)) + b u, a sin u sin v) about
        // y, v from a little above 0 to 2 and u over the given number of turns
        // The mode "" is the meshed sheet (the tessellation sets its accuracy); "exact" the meshed sheet with its nearest point polished by
        // Newton's method (SdfDiniMeshed: the exact distance and native uv at nearly the cost of the mesh); "search" the search over both
        // parameters of the screw alone (SdfDini: independent of the mesh, but slower near the sheet)
        public static SdfNode Dini(double a, double b, double turns, double thickness, string mode)
        {
            if (mode == "search")
            {
                return new SdfDini(a, b, turns, thickness);
            }
            if (mode == "exact")
            {
                return new SdfDiniMeshed(a, b, turns, thickness);
            }
            return new SdfParametricSurface((double u, double v) =>
            {
                return new SdfVector(a * Math.Cos(u) * Math.Sin(v), a * (Math.Cos(v) + Math.Log(Math.Tan(v / 2))) + b * u, a * Math.Sin(u) * Math.Sin(v));
            }, 0, 2 * Math.PI * turns, SdfDini.LowestV, SdfDini.HighestV, false, false, (int)Math.Max(384, 320 * turns), 160, thickness);
        }

        // A shell that winds up the y axis (the common parametrization with a = 1, b = 2, c = 0.1 and two turns per turn of v,
        // scaled by the scale)
        public static SdfNode Seashell(double scale, double thickness)
        {
            return new SdfParametricSurface((double u, double v) =>
            {
                double shrink = 1 - v / (2 * Math.PI);
                double x = scale * (shrink * Math.Cos(2 * v) * (1 + Math.Cos(u)) + 0.1 * Math.Cos(2 * v));
                double z = scale * (shrink * Math.Sin(2 * v) * (1 + Math.Cos(u)) + 0.1 * Math.Sin(2 * v));
                double y = scale * (2 * v / (2 * Math.PI) + shrink * Math.Sin(u));
                return new SdfVector(x, y, z);
            }, 0, 2 * Math.PI, 0, 2 * Math.PI, true, false, 256, 512, thickness);
        }

        // Steiner's Roman surface of the given scale: (cos t cos p sin p, sin t cos p sin p, cos t sin t cos^2 p) times the scale, for t
        // from 0 to 2 pi and p from -pi / 2 to pi / 2 (the quartic x^2 y^2 + y^2 z^2 + z^2 x^2 = scale x y z). It crosses itself along
        // three lines through the origin, and where it does the field is the distance to the nearer pass.
        public static SdfNode Roman(double scale, double thickness)
        {
            return new SdfParametricSurface((double t, double p) =>
            {
                double sinCos = Math.Cos(p) * Math.Sin(p);
                return new SdfVector(scale * Math.Cos(t) * sinCos, scale * Math.Sin(t) * sinCos, scale * Math.Cos(t) * Math.Sin(t) * Math.Cos(p) * Math.Cos(p));
            }, 0, 2 * Math.PI, -Math.PI / 2, Math.PI / 2, true, false, 320, 160, thickness);
        }

        // The tube of the given radius about the (p, q) torus knot, which winds p times about the axis and q times about the
        // core of a torus of the given major and minor radius
        public static SdfNode TorusKnot(int p, int q, double major, double minor, double tube)
        {
            return new SdfCurveTube((double t) =>
            {
                double ring = major + minor * Math.Cos(q * t);
                return new SdfVector(ring * Math.Cos(p * t), -minor * Math.Sin(q * t), ring * Math.Sin(p * t));
            }, tube, 64 * (Math.Abs(p) + Math.Abs(q)) + 128);
        }

        // The tube of the given radius about a helix on the y axis: the given radius, rising by the pitch per turn, for the given
        // number of turns (it need not be whole), centered on the origin; the ends are round caps
        public static SdfNode Helix(double helixRadius, double pitch, double turns, double tube)
        {
            if (!(turns > 0))
            {
                throw new ArgumentException("the number of turns must be above 0");
            }
            return new SdfCurveTube((double t) =>
            {
                double u = Math.Min(Math.Max(t / (2 * Math.PI), 0), 1);
                double angle = 2 * Math.PI * turns * u;
                return new SdfVector(helixRadius * Math.Cos(angle), pitch * turns * (u - 0.5), helixRadius * Math.Sin(angle));
            }, tube, 96 * (int)Math.Ceiling(turns) + 128);
        }

        // The tube of the given radius about the Catmull-Rom spline through the control points (a closed loop, or an open curve with
        // round caps at its ends). The points are x, y, z in turn, at least 4 of them.
        public static SdfNode Spline(double tube, bool closed, double[] coordinates)
        {
            int n = coordinates.Length / 3;
            if (coordinates.Length % 3 != 0 || n < 4)
            {
                throw new ArgumentException("the control points are at least 4, each x, y and z");
            }
            SdfVector[] points = new SdfVector[n];
            for (int i = 0; i < n; ++i)
            {
                points[i] = new SdfVector(coordinates[3 * i], coordinates[3 * i + 1], coordinates[3 * i + 2]);
            }
            int segments = closed ? n : n - 1;
            return new SdfCurveTube((double t) =>
            {
                double u = t / (2 * Math.PI) * segments;
                if (closed)
                {
                    u -= segments * Math.Floor(u / segments);
                }
                else
                {
                    u = Math.Min(Math.Max(u, 0), segments);
                }
                int segment = Math.Min((int)Math.Floor(u), segments - 1);
                double s = u - segment;
                SdfVector p0 = points[closed ? (segment + n - 1) % n : Math.Max(segment - 1, 0)];
                SdfVector p1 = points[segment];
                SdfVector p2 = points[closed ? (segment + 1) % n : segment + 1];
                SdfVector p3 = points[closed ? (segment + 2) % n : Math.Min(segment + 2, n - 1)];
                return 0.5 * (2 * p1 + (p2 - p0) * s + (2 * p0 - 5 * p1 + 4 * p2 - p3) * (s * s) + (3 * p1 - p0 - 3 * p2 + p3) * (s * s * s));
            }, tube, 64 * segments + 64);
        }

        // The tube of the given radius about the closed Lissajous curve (ax sin(fx t + phase), ay sin(fy t), az sin(fz t)), the
        // frequencies whole numbers (the phase in radians)
        public static SdfNode Lissajous(double ax, double ay, double az, int fx, int fy, int fz, double phase, double tube)
        {
            return new SdfCurveTube((double t) =>
            {
                return new SdfVector(ax * Math.Sin(fx * t + phase), ay * Math.Sin(fy * t), az * Math.Sin(fz * t));
            }, tube, 64 * (Math.Abs(fx) + Math.Abs(fy) + Math.Abs(fz)) + 128);
        }
    }

    // SdfSupershape Definition
    // The Gielis supershape: the radius in the direction with longitude theta and latitude phi' is that of the surface
    // (r1(theta) r2(phi) cos(theta) cos(phi), r1(theta) r2(phi) sin(theta) cos(phi), r2(phi) sin(phi)) with r(a) =
    // (|cos(m a / 4)|^n2 + |sin(m a / 4)|^n3)^(-1/n1), where tan(phi) = r1(theta) tan(phi') (the point of the surface in that
    // direction), times the scale. The field is the distance from the center less that radius, kept bounded inside (where the
    // direction is not defined at the center): it is not a distance, and its gradient is at most Lipschitz(), a bound found
    // from a grid of directions, which makes the steps of sphere tracing safe.
    public sealed class SdfSupershape : SdfNode
    {
        public override bool NativeUv(SdfVector p, out double u, out double v)
        {
            // The longitude and the latitude of the direction from the center, the angles that the shape is defined by (the pole is z)
            double length = p.Length();
            u = SdfNativeUv.Wrap((Math.Atan2(p.y, p.x) + Math.PI) / (2 * Math.PI));
            v = length > 0 ? (Math.Asin(Math.Max(-1, Math.Min(1, p.z / length))) + Math.PI / 2) / Math.PI : 0.5;
            return true;
        }

        public SdfSupershape(double m1, double n11, double n12, double n13, double m2, double n21, double n22, double n23, double scale)
        {
            this.m1 = m1;
            this.n11 = n11;
            this.n12 = n12;
            this.n13 = n13;
            this.m2 = m2;
            this.n21 = n21;
            this.n22 = n22;
            this.n23 = n23;
            this.scale = scale;
            if (scale <= 0 || n11 <= 0 || n21 <= 0)
            {
                throw new ArgumentException("the scale and the exponents n1 of a supershape are positive");
            }
            // The smallest and the largest radius and the steepest slope of the radius over the sphere
            double least = double.PositiveInfinity, most = 0, steepest = 0;
            int rings = 120, around = 240;
            for (int i = 1; i < rings; ++i)
            {
                double phi = -Math.PI / 2 + Math.PI * i / rings;
                for (int j = 0; j < around; ++j)
                {
                    double theta = -Math.PI + 2 * Math.PI * j / around;
                    double r = Radius(theta, phi);
                    least = Math.Min(least, r);
                    most = Math.Max(most, r);
                    double e = 1e-5;
                    double rt = (Radius(theta + e, phi) - Radius(theta - e, phi)) / (2 * e) / Math.Cos(phi);
                    double rp = (Radius(theta, phi + e) - Radius(theta, phi - e)) / (2 * e);
                    steepest = Math.Max(steepest, Math.Sqrt(rt * rt + rp * rp));
                }
            }
            if (!(least > 0) || double.IsInfinity(most) || double.IsNaN(most))
            {
                throw new ArgumentException("this supershape has points at the center or at infinity");
            }
            innerRadius = least;
            outerRadius = most;
            lipschitz = 1.1 * (1 + (most - least) / least + steepest / least);
        }

        // The Gielis profile (|cos(m a / 4)|^n2 + |sin(m a / 4)|^n3)^(-1 / n1) written for the compiler
        private static Expression CompiledProfile(SdfCompileContext context, Expression angle, double m, double n1, double n2, double n3)
        {
            Expression quarter = context.Define(context.Multiply(angle, context.Constant(m / 4)));
            Expression a = context.Pow(context.Abs(context.Cos(quarter)), context.Constant(n2));
            Expression b = context.Pow(context.Abs(context.Sin(quarter)), context.Constant(n3));
            return context.Define(context.Pow(context.Add(a, b), context.Constant(-1 / n1)));
        }

        // The compiled field: the same arithmetic as Evaluate, where the latitude of the surface point is atan2(r1 z, rho) (rho the
        // distance from the z axis, which is tan(phi') = z / rho) and the branch inside the inner radius is added to
        // the outside formula with a weight that is 0 from the inner radius out
        public override Expression Compile(SdfCompileContext context, Expression x, Expression y, Expression z)
        {
            Expression rho2 = context.Define(context.Add(context.Multiply(x, x), context.Multiply(y, y)));
            Expression rho = context.Define(context.Sqrt(rho2));
            Expression length = context.Define(context.Sqrt(context.Add(rho2, context.Multiply(z, z))));
            Expression theta = context.Define(context.Atan2(y, x));
            Expression r1 = CompiledProfile(context, theta, m1, n11, n12, n13);
            Expression latitude = context.Define(context.Atan2(context.Multiply(r1, z), rho));
            Expression r2 = CompiledProfile(context, latitude, m2, n21, n22, n23);
            Expression s = context.Define(context.Sin(latitude)), c = context.Define(context.Cos(latitude));
            Expression r1c = context.Multiply(r1, c);
            Expression r = context.Define(context.Multiply(context.Constant(scale), context.Multiply(r2, context.Sqrt(context.Add(context.Multiply(r1c, r1c), context.Multiply(s, s))))));
            Expression outside = context.Subtract(length, r);
            // Inside the inner radius the field is outside + (r - innerRadius) (1 - length / innerRadius): the same as the branch of Evaluate
            Expression weight = context.Max(context.Subtract(context.Constant(1), context.Divide(length, context.Constant(innerRadius))), context.Constant(0));
            return context.Add(outside, context.Multiply(context.Subtract(r, context.Constant(innerRadius)), weight));
        }

        private static double Profile(double angle, double m, double n1, double n2, double n3)
        {
            double a = Math.Pow(Math.Abs(Math.Cos(m * angle / 4)), n2), b = Math.Pow(Math.Abs(Math.Sin(m * angle / 4)), n3);
            return Math.Pow(a + b, -1 / n1);
        }

        // The distance from the center to the surface in the direction (theta, phi')
        private double Radius(double theta, double phi)
        {
            double r1 = Profile(theta, m1, n11, n12, n13);
            // (the latitude of the surface point whose direction has the latitude phi')
            double latitude = Math.Atan(r1 * Math.Tan(phi));
            if (Math.Abs(phi) >= Math.PI / 2)
            {
                latitude = phi > 0 ? Math.PI / 2 : -Math.PI / 2;
            }
            double r2 = Profile(latitude, m2, n21, n22, n23);
            double s = Math.Sin(latitude), c = Math.Cos(latitude);
            return scale * r2 * Math.Sqrt(r1 * r1 * c * c + s * s);
        }

        public override double Lipschitz()
        {
            return lipschitz;
        }

        public override bool Bounds(out SdfVector lower, out SdfVector upper, out bool grows)
        {
            double extent = 1.02 * outerRadius;
            return SdfExtent.Symmetric(extent, extent, extent, out lower, out upper, out grows);
        }

        public override double Evaluate(SdfVector p)
        {
            double length = p.Length();
            double theta = Math.Atan2(p.y, p.x);
            double phi = length > 0 ? Math.Asin(Math.Max(-1, Math.Min(1, p.z / length))) : 0;
            double r = Radius(theta, phi);
            if (length >= innerRadius)
            {
                return length - r;
            }
            return (length - innerRadius) + (innerRadius - r) * length / innerRadius;
        }

        private readonly double m1, n11, n12, n13, m2, n21, n22, n23, scale, innerRadius, outerRadius, lipschitz;
    }
}
