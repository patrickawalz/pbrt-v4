// (not in pbrt-v4) specularpairsolver.cs
//
// All the paths of two refractions from a light at a position to a point through a pair of triangles (into the glass through the first, out of it
// through the second), each triangle with its normals interpolated between its corners: the solver of the pairs that the bounds of two refractions
// (bernsteinbounds6.cs) leave for a point.
//
// The unknowns are the parameters (u1, v1) of the point of the first triangle: the light traced forward from there gives the point (u2, v2) of the
// second triangle and the direction d2 it leaves in, and the path is a solution where the line from that point along d2 goes through the point xD.
// The square of (u1, v1) is halved again and again; a part is left where the intervals of the forward trace over it show that it holds no solution (the
// light misses the second triangle, is reflected totally, or the line cannot go through xD). The interval of a sum, product, quotient or square root
// holds every value of the expression, so no part with a solution is left. A part of the least width starts Newton's method on the forward trace
// itself, and a root is kept where the trace at the root is a path to xD.

using System;
using System.Collections.Generic;

namespace pbrt
{
    public static class SpecularPairSolver
    {
        // (the parts that were dropped because the list was full: solutions may be lost there, the count is in the statistics)
        public static long capReached;
        // (the parts that all the solves looked at: the cost, for the test)
        public static long partsLooked;
        const int MaximumParts = 20000;
        const double LeafWidth = 1.0 / 512;

        struct Interval
        {
            public double lo, hi;

            public Interval(double lo, double hi)
            {
                this.lo = lo;
                this.hi = hi;
            }

            public bool HasZero
            {
                get
                {
                    return lo <= 0 && hi >= 0;
                }
            }

            public static Interval operator +(Interval a, Interval b)
            {
                return new Interval(a.lo + b.lo, a.hi + b.hi);
            }

            public static Interval operator -(Interval a, Interval b)
            {
                return new Interval(a.lo - b.hi, a.hi - b.lo);
            }

            public static Interval operator *(Interval a, Interval b)
            {
                double p0 = a.lo * b.lo, p1 = a.lo * b.hi, p2 = a.hi * b.lo, p3 = a.hi * b.hi;
                return new Interval(Math.Min(Math.Min(p0, p1), Math.Min(p2, p3)), Math.Max(Math.Max(p0, p1), Math.Max(p2, p3)));
            }

            public static Interval operator *(Interval a, double s)
            {
                return s >= 0 ? new Interval(a.lo * s, a.hi * s) : new Interval(a.hi * s, a.lo * s);
            }

            // (the divisor does not hold 0)
            public static Interval operator /(Interval a, Interval b)
            {
                return a * new Interval(1 / b.hi, 1 / b.lo);
            }

            public Interval Square()
            {
                double l = lo * lo, h = hi * hi;
                if (HasZero)
                {
                    return new Interval(0, Math.Max(l, h));
                }
                return new Interval(Math.Min(l, h), Math.Max(l, h));
            }

            // (the rounding of the operations before: a relative margin, and an absolute one against the scale given)
            public Interval Widen(double scale)
            {
                double margin = 1e-12 * (Math.Abs(lo) + Math.Abs(hi)) + 1e-13 * scale;
                return new Interval(lo - margin, hi + margin);
            }
        }

        // The half widths of the part that is traced (the centre of a Dual is the value at the centre of the part)
        [ThreadStatic]
        static double halfU;
        [ThreadStatic]
        static double halfV;
        // (a square root whose derivative has no bound over the part went into the values: they are the intervals of the operations alone from there)
        [ThreadStatic]
        static bool unbounded;

        // A value over a part of the square of (u1, v1): the interval `v` of its values there, the value `c` at the centre of the part (an interval for
        // the rounding) and the intervals of its two derivatives over the part. By the mean value theorem the values are within
        // c + du [-halfU, halfU] + dv [-halfV, halfV] as well as within the interval of the operation: `v` is what both have in common, which loses
        // far less to the repeated variables than the intervals alone.
        struct Dual
        {
            public Interval v, c, du, dv;

            public Dual(Interval natural, Interval c, Interval du, Interval dv)
            {
                this.c = c;
                this.du = du;
                this.dv = dv;
                Interval mean = c + du * new Interval(-halfU, halfU) + dv * new Interval(-halfV, halfV);
                double margin = 1e-13 * (Math.Abs(mean.lo) + Math.Abs(mean.hi));
                double lo = Math.Max(natural.lo, mean.lo - margin);
                double hi = Math.Min(natural.hi, mean.hi + margin);
                v = !unbounded && lo <= hi ? new Interval(lo, hi) : natural;
            }

            public static Dual Constant(double value)
            {
                Dual result = new Dual();
                result.v = new Interval(value, value);
                result.c = result.v;
                return result;
            }

            // (a value with no bound of its derivatives: its interval alone, and `unbounded` for what is made of it)
            public static Dual ValueOnly(Interval value)
            {
                unbounded = true;
                Dual result = new Dual();
                result.v = value;
                result.c = value;
                return result;
            }

            public static Dual operator +(Dual a, Dual b)
            {
                return new Dual(a.v + b.v, a.c + b.c, a.du + b.du, a.dv + b.dv);
            }

            public static Dual operator -(Dual a, Dual b)
            {
                return new Dual(a.v - b.v, a.c - b.c, a.du - b.du, a.dv - b.dv);
            }

            public static Dual operator *(Dual a, Dual b)
            {
                return new Dual(a.v * b.v, a.c * b.c, a.du * b.v + a.v * b.du, a.dv * b.v + a.v * b.dv);
            }

            public static Dual operator *(Dual a, double s)
            {
                Dual result = new Dual();
                result.v = a.v * s;
                result.c = a.c * s;
                result.du = a.du * s;
                result.dv = a.dv * s;
                return result;
            }

            // (the divisor does not hold 0)
            public static Dual operator /(Dual a, Dual b)
            {
                Interval one = new Interval(1, 1);
                Interval reciprocal = one / b.v;
                Interval minusSquare = reciprocal.Square() * -1.0;
                Dual inverse = new Dual(reciprocal, one / b.c, b.du * minusSquare, b.dv * minusSquare);
                return a * inverse;
            }

            public Dual Square()
            {
                Interval twice = v * 2.0;
                return new Dual(v.Square(), c.Square(), du * twice, dv * twice);
            }

            // (the interval of the values, with the margin for the rounding of a quantity of the order of 1)
            public Interval Widen1()
            {
                return v.Widen(1);
            }

            // (the values are above 0)
            public Dual Sqrt()
            {
                Interval root = new Interval(Math.Sqrt(v.lo), Math.Sqrt(v.hi));
                Interval half = new Interval(0.5, 0.5) / root;
                return new Dual(root, new Interval(Math.Sqrt(Math.Max(c.lo, 0)), Math.Sqrt(Math.Max(c.hi, 0))), du * half, dv * half);
            }
        }

        struct DualVector
        {
            public Dual x, y, z;

            public DualVector(Dual x, Dual y, Dual z)
            {
                this.x = x;
                this.y = y;
                this.z = z;
            }

            // origin + e1 s + e2 t
            public static DualVector Linear(BoundVector origin, BoundVector e1, BoundVector e2, Dual s, Dual t)
            {
                return new DualVector(Dual.Constant(origin.x) + s * e1.x + t * e2.x, Dual.Constant(origin.y) + s * e1.y + t * e2.y,
                                      Dual.Constant(origin.z) + s * e1.z + t * e2.z);
            }

            public static DualVector From(BoundVector v)
            {
                return new DualVector(Dual.Constant(v.x), Dual.Constant(v.y), Dual.Constant(v.z));
            }

            public static DualVector operator -(DualVector a, DualVector b)
            {
                return new DualVector(a.x - b.x, a.y - b.y, a.z - b.z);
            }

            public static DualVector operator +(DualVector a, DualVector b)
            {
                return new DualVector(a.x + b.x, a.y + b.y, a.z + b.z);
            }

            public static DualVector operator *(DualVector a, Dual s)
            {
                return new DualVector(a.x * s, a.y * s, a.z * s);
            }

            public static DualVector operator *(DualVector a, double s)
            {
                return new DualVector(a.x * s, a.y * s, a.z * s);
            }

            public Dual Dot(DualVector b)
            {
                return x * b.x + y * b.y + z * b.z;
            }

            public Dual Dot(BoundVector b)
            {
                return x * b.x + y * b.y + z * b.z;
            }

            public Dual SquaredNorm()
            {
                return x.Square() + y.Square() + z.Square();
            }

            public DualVector Cross(DualVector b)
            {
                return new DualVector(y * b.z - z * b.y, z * b.x - x * b.z, x * b.y - y * b.x);
            }
        }

        // The light traced forward from the point (u1, v1) of the first triangle: the point x2 = (u2, v2) of the plane of the second triangle and the
        // direction d2 after it. False where there is no such light (the light is behind the first triangle, a total reflection, the plane is behind).
        // `eta`: sin(refracted) = eta sin(incident) at the first triangle, and 1 / eta at the second. The normals of both triangles point out of the
        // glass.
        public static bool Forward(TrianglePairSequence q, double eta, double u1, double v1, out double u2, out double v2, out BoundVector x1, out BoundVector x2,
                                   out BoundVector d2)
        {
            u2 = 0;
            v2 = 0;
            x2 = new BoundVector(0, 0, 0);
            d2 = new BoundVector(0, 0, 0);
            x1 = q.p10 + q.p11 * u1 + q.p12 * v1;
            BoundVector n1 = q.n10 + q.n11 * u1 + q.n12 * v1;
            BoundVector d0 = x1 - q.pL;
            double nd = n1.Dot(d0);
            if (nd >= 0)
            {
                return false;
            }
            double nn = n1.Dot(n1);
            double dd = d0.Dot(d0);
            double beta = nn * dd - (nn * dd - nd * nd) * eta * eta;
            if (beta <= 0)
            {
                return false;
            }
            BoundVector d1 = (d0 * nn - n1 * nd) * eta - n1 * Math.Sqrt(beta);
            d1 = d1 * (1 / d1.Norm());
            BoundVector face = q.p21.Cross(q.p22);
            double along = face.Dot(d1);
            if (along == 0)
            {
                return false;
            }
            double t = face.Dot(q.p20 - x1) / along;
            if (t <= 0)
            {
                return false;
            }
            x2 = x1 + d1 * t;
            BoundVector local = x2 - q.p20;
            double area = face.Dot(face);
            u2 = local.Cross(q.p22).Dot(face) / area;
            v2 = q.p21.Cross(local).Dot(face) / area;
            BoundVector n2 = (q.n20 + q.n21 * u2 + q.n22 * v2) * -1.0;
            double nd2 = n2.Dot(d1);
            if (nd2 >= 0)
            {
                return false;
            }
            double eta2 = 1 / eta;
            double mm = n2.Dot(n2);
            double beta2 = mm - (mm - nd2 * nd2) * eta2 * eta2;
            if (beta2 <= 0)
            {
                return false;
            }
            d2 = (d1 * mm - n2 * nd2) * eta2 - n2 * Math.Sqrt(beta2);
            d2 = d2 * (1 / d2.Norm());
            return true;
        }

        // One refraction of the direction d at a surface whose normal n is against it (n . d < 0), sin(refracted) = eta sin(incident); false at a total
        // reflection or where the normal is not against the direction
        static bool RefractAt(BoundVector d, BoundVector n, double eta, out BoundVector refracted)
        {
            refracted = d;
            double nd = n.Dot(d);
            if (nd >= 0)
            {
                return false;
            }
            double nn = n.Dot(n);
            double dd = d.Dot(d);
            double beta = nn * dd - (nn * dd - nd * nd) * eta * eta;
            if (beta <= 0)
            {
                return false;
            }
            refracted = (d * nn - n * nd) * eta - n * Math.Sqrt(beta);
            refracted = refracted * (1 / refracted.Norm());
            return true;
        }

        // The path traced from the point xD through the point (u2, v2) of the second triangle (into the glass there) and out of the glass through the
        // plane of the first triangle: where the line that leaves meets the plane through the light across `across`, in the two axes of that plane
        static bool FromPoint(TrianglePairSequence q, double eta, BoundVector xD, double u2, double v2, BoundVector across, BoundVector axisA, BoundVector axisB,
                              out double a, out double b)
        {
            a = 0;
            b = 0;
            BoundVector x2 = q.p20 + q.p21 * u2 + q.p22 * v2;
            BoundVector n2 = q.n20 + q.n21 * u2 + q.n22 * v2;
            if (!RefractAt(x2 - xD, n2, eta, out BoundVector inside))
            {
                return false;
            }
            BoundVector face = q.p11.Cross(q.p12);
            double along = face.Dot(inside);
            if (along == 0)
            {
                return false;
            }
            double t = face.Dot(q.p10 - x2) / along;
            if (t <= 0)
            {
                return false;
            }
            BoundVector x1 = x2 + inside * t;
            BoundVector local = x1 - q.p10;
            double area = face.Dot(face);
            double u1 = local.Cross(q.p12).Dot(face) / area;
            double v1 = q.p11.Cross(local).Dot(face) / area;
            BoundVector n1 = (q.n10 + q.n11 * u1 + q.n12 * v1) * -1.0;
            if (!RefractAt(inside, n1, 1 / eta, out BoundVector leaving))
            {
                return false;
            }
            double toPlane = across.Dot(leaving);
            if (toPlane == 0)
            {
                return false;
            }
            BoundVector hit = x1 + leaving * (across.Dot(q.pL - x1) / toPlane) - q.pL;
            a = hit.Dot(axisA);
            b = hit.Dot(axisB);
            return true;
        }

        // The geometric term of a solved path of the pair: the solid angle at the point xD of the directions whose paths reach a small area at the
        // light, over that area (taken across the direction that the path reaches the light in). The paths are those traced from xD, the ones that
        // the estimate of the radiance at xD sums over: with normals interpolated between the corners the paths traced from the light do not
        // have the same term. (u2, v2): the solution's point of the second triangle. 0 where the term cannot be made.
        public static double GeometricTerm(TrianglePairSequence q, double eta, BoundVector xD, double u1, double v1, double u2, double v2)
        {
            BoundVector x1 = q.p10 + q.p11 * u1 + q.p12 * v1;
            BoundVector x2 = q.p20 + q.p21 * u2 + q.p22 * v2;
            BoundVector across = (q.pL - x1).Normalized();
            BoundVector other = Math.Abs(across.x) < 0.6 ? new BoundVector(1, 0, 0) : new BoundVector(0, 1, 0);
            BoundVector axisA = across.Cross(other).Normalized();
            BoundVector axisB = across.Cross(axisA);
            double h = 1e-6;
            if (!FromPoint(q, eta, xD, u2 + h, v2, across, axisA, axisB, out double aU1, out double bU1) ||
                !FromPoint(q, eta, xD, u2 - h, v2, across, axisA, axisB, out double aU0, out double bU0) ||
                !FromPoint(q, eta, xD, u2, v2 + h, across, axisA, axisB, out double aV1, out double bV1) ||
                !FromPoint(q, eta, xD, u2, v2 - h, across, axisA, axisB, out double aV0, out double bV0))
            {
                return 0;
            }
            double determinant = ((aU1 - aU0) * (bV1 - bV0) - (aV1 - aV0) * (bU1 - bU0)) / (4 * h * h);
            BoundVector toPoint = xD - x2;
            double distance = toPoint.Norm();
            BoundVector face = q.p21.Cross(q.p22);
            // (the solid angle at xD of the part du2 dv2 of the triangle)
            double solidAngle = Math.Abs(face.Dot(toPoint)) / (distance * distance * distance);
            return determinant != 0 ? solidAngle / Math.Abs(determinant) : 0;
        }

        struct Part
        {
            public double um, uM, vm, vM;

            public Part(double um, double uM, double vm, double vM)
            {
                this.um = um;
                this.uM = uM;
                this.vm = vm;
                this.vM = vM;
            }
        }

        // The forward trace over the box (u, v) of the first triangle, as intervals with their derivatives, up to the light that leaves the second
        // triangle: its point x2 there and its direction d2 (not normalised). 0: the box has no such light; 1: it may, and the trace did not get
        // there; 2: x2 and d2 hold all of it
        static int TraceThrough(TrianglePairSequence q, double eta, Interval uBox, Interval vBox, out DualVector x2, out DualVector d2)
        {
            x2 = DualVector.From(q.p20);
            d2 = x2;
            Interval zero = new Interval(0, 0);
            Interval one = new Interval(1, 1);
            double midU = 0.5 * (uBox.lo + uBox.hi), midV = 0.5 * (vBox.lo + vBox.hi);
            halfU = (uBox.hi - midU) * (1 + 1e-12);
            halfV = (vBox.hi - midV) * (1 + 1e-12);
            unbounded = false;
            Dual u = new Dual(uBox, new Interval(midU, midU), one, zero);
            Dual v = new Dual(vBox, new Interval(midV, midV), zero, one);
            DualVector x1 = DualVector.Linear(q.p10, q.p11, q.p12, u, v);
            DualVector n1 = DualVector.Linear(q.n10, q.n11, q.n12, u, v);
            DualVector d0 = x1 - DualVector.From(q.pL);
            Dual nd = n1.Dot(d0);
            if (nd.v.Widen(0).lo >= 0)
            {
                return 0;
            }
            Dual nn = n1.SquaredNorm();
            Dual dd = d0.SquaredNorm();
            Dual beta = nn * dd * (1 - eta * eta) + nd.Square() * (eta * eta);
            if (beta.v.Widen(0).hi <= 0)
            {
                return 0;
            }
            // (where the interval of the square root's argument reaches 0 its derivative has no bound: the values go on alone)
            Dual root = beta.v.lo > 0 ? beta.Sqrt() : Dual.ValueOnly(new Interval(0, Math.Sqrt(beta.v.hi)));
            DualVector d1 = (d0 * nn - n1 * nd) * eta - n1 * root;
            BoundVector face = q.p21.Cross(q.p22);
            Dual along = d1.Dot(face);
            if (along.v.Widen(0).HasZero)
            {
                return 1;
            }
            Dual t = (DualVector.From(q.p20) - x1).Dot(face) / along;
            if (t.v.Widen(0).hi <= 0)
            {
                return 0;
            }
            x2 = x1 + d1 * t;
            DualVector local = x2 - DualVector.From(q.p20);
            double area = face.Dot(face);
            Dual u2 = local.Dot(q.p22.Cross(face) * (1 / area));
            Dual v2 = local.Dot(face.Cross(q.p21) * (1 / area));
            Interval u2Value = u2.v.Widen(1), v2Value = v2.v.Widen(1);
            if (u2Value.hi < 0 || v2Value.hi < 0 || u2Value.lo > 1 || v2Value.lo > 1 || u2Value.lo + v2Value.lo > 1)
            {
                return 0;
            }
            DualVector n2 = DualVector.Linear(q.n20, q.n21, q.n22, u2, v2) * -1.0;
            Dual nd2 = n2.Dot(d1);
            if (nd2.v.Widen(0).lo >= 0)
            {
                return 0;
            }
            double eta2 = 1 / eta;
            Dual mm = n2.SquaredNorm();
            Dual beta2 = mm * d1.SquaredNorm() * (1 - eta2 * eta2) + nd2.Square() * (eta2 * eta2);
            if (beta2.v.Widen(0).hi <= 0)
            {
                return 0;
            }
            Dual root2 = beta2.v.lo > 0 ? beta2.Sqrt() : Dual.ValueOnly(new Interval(0, Math.Sqrt(beta2.v.hi)));
            d2 = (d1 * mm - n2 * nd2) * eta2 - n2 * root2;
            return 2;
        }


        // 0: the box holds no solution; 1: it may, and the trace did not get to the residuals; 2: `residualA` and `residualB` are the two components
        // of (xD - x2) x d2 (0 at a solution)
        static int Trace(TrianglePairSequence q, double eta, BoundVector xD, BoundVector axisA, BoundVector axisB, Interval uBox, Interval vBox,
                         out Dual residualA, out Dual residualB)
        {
            residualA = Dual.Constant(0);
            residualB = Dual.Constant(0);
            int verdict = TraceThrough(q, eta, uBox, vBox, out DualVector x2, out DualVector d2);
            if (verdict != 2)
            {
                return verdict;
            }
            DualVector toPoint = DualVector.From(xD) - x2;
            if (toPoint.Dot(d2).v.Widen(0).hi < 0)
            {
                return 0;
            }
            DualVector cross = toPoint.Cross(d2);
            residualA = cross.Dot(axisA);
            residualB = cross.Dot(axisB);
            return 2;
        }

        // The light of the part (um..uM, vm..vM) of the first triangle after its refraction: the intervals of its points (beam[0..5]: the least and the
        // greatest x, y and z) and of its directions, not normalised (beam[6..11]). False where the part has no refracted light.
        public static bool Beam(TrianglePairSequence q, double eta, double um, double uM, double vm, double vM, double[] beam)
        {
            Interval zero = new Interval(0, 0);
            Interval one = new Interval(1, 1);
            double midU = 0.5 * (um + uM), midV = 0.5 * (vm + vM);
            halfU = (uM - midU) * (1 + 1e-12);
            halfV = (vM - midV) * (1 + 1e-12);
            unbounded = false;
            Dual u = new Dual(new Interval(um, uM), new Interval(midU, midU), one, zero);
            Dual v = new Dual(new Interval(vm, vM), new Interval(midV, midV), zero, one);
            DualVector x1 = DualVector.Linear(q.p10, q.p11, q.p12, u, v);
            DualVector n1 = DualVector.Linear(q.n10, q.n11, q.n12, u, v);
            DualVector d0 = x1 - DualVector.From(q.pL);
            Dual nd = n1.Dot(d0);
            if (nd.v.Widen(0).lo >= 0)
            {
                return false;
            }
            Dual nn = n1.SquaredNorm();
            Dual dd = d0.SquaredNorm();
            Dual beta = nn * dd * (1 - eta * eta) + nd.Square() * (eta * eta);
            if (beta.v.Widen(0).hi <= 0)
            {
                return false;
            }
            Dual root = beta.v.lo > 0 ? beta.Sqrt() : Dual.ValueOnly(new Interval(0, Math.Sqrt(beta.v.hi)));
            DualVector d1 = (d0 * nn - n1 * nd) * eta - n1 * root;
            Interval[] values = new Interval[] { x1.x.v, x1.y.v, x1.z.v, d1.x.v.Widen(0), d1.y.v.Widen(0), d1.z.v.Widen(0) };
            for (int k = 0; k < 3; ++k)
            {
                beam[2 * k] = values[k].lo;
                beam[2 * k + 1] = values[k].hi;
                beam[6 + 2 * k] = values[3 + k].lo;
                beam[6 + 2 * k + 1] = values[3 + k].hi;
            }
            return true;
        }

        // Whether a line of the beam (a point of its box of points, a direction of its box of directions, a distance above 0 along it) can reach the box
        // (box[0..5]: the least and the greatest x, y and z). The three axes are taken apart, so the answer is yes for every beam that does reach it.
        public static bool BeamReaches(double[] beam, double[] box)
        {
            double tLow = 0, tHigh = double.PositiveInfinity;
            for (int k = 0; k < 3; ++k)
            {
                // t d is in [a, b] for a direction d of [dl, dh]
                double a = box[2 * k] - beam[2 * k + 1];
                double b = box[2 * k + 1] - beam[2 * k];
                double dl = beam[6 + 2 * k], dh = beam[6 + 2 * k + 1];
                if (a <= 0 && b >= 0)
                {
                    if (dl > 0)
                    {
                        tHigh = Math.Min(tHigh, b / dl);
                    }
                    else if (dh < 0)
                    {
                        tHigh = Math.Min(tHigh, a / dh);
                    }
                }
                else if (a > 0)
                {
                    if (dh <= 0)
                    {
                        return false;
                    }
                    tLow = Math.Max(tLow, a / dh);
                    if (dl > 0)
                    {
                        tHigh = Math.Min(tHigh, b / dl);
                    }
                }
                else
                {
                    if (dl >= 0)
                    {
                        return false;
                    }
                    tLow = Math.Max(tLow, b / dl);
                    if (dh < 0)
                    {
                        tHigh = Math.Min(tHigh, a / dh);
                    }
                }
            }
            return tLow <= tHigh * (1 + 1e-9) + 1e-12;
        }

        // The cells of the receiver (the parallelogram p30, p31, p32 of the pair, `resolution` cells along each edge; the cell of the row i along
        // p32 and the column j along p31 is i * resolution + j) that the light of the pair can reach: the first triangle is halved until the
        // light of a part is within a few cells, or the part is `minimumWidth` wide. The intervals of the forward trace hold all the light of a
        // part, so no cell that the pair lights is left out; a part whose trace cannot be bounded at the least width takes the whole receiver.
        // (The bounds of bernsteinbounds6.cs, the paper's, do the same with polynomials: they are tighter for a part and far slower.)
        public static void BoundCells(TrianglePairSequence q, double eta, int resolution, double minimumWidth, HashSet<int> cells)
        {
            BoundVector floor = q.p31.Cross(q.p32);
            double floorArea = floor.Dot(floor);
            BoundVector uAxis = q.p32.Cross(floor) * (1 / floorArea);
            BoundVector vAxis = floor.Cross(q.p31) * (1 / floorArea);
            List<Part> parts = new List<Part>();
            parts.Add(new Part(0, 1, 0, 1));
            for (int head = 0; head < parts.Count; ++head)
            {
                Part part = parts[head];
                if (part.um + part.vm > 1)
                {
                    continue;
                }
                int verdict = TraceThrough(q, eta, new Interval(part.um, part.uM), new Interval(part.vm, part.vM), out DualVector x2, out DualVector d2);
                if (verdict == 0)
                {
                    continue;
                }
                // (a part whose light cannot be bounded is halved further before it takes the whole receiver)
                bool least = part.uM - part.um <= (verdict == 2 ? minimumWidth : minimumWidth / 16) || parts.Count > 200000;
                Interval uD = new Interval(0, 1), vD = new Interval(0, 1);
                bool bounded = false;
                if (verdict == 2)
                {
                    Dual along = d2.Dot(floor);
                    if (!along.v.Widen(0).HasZero)
                    {
                        Dual t = (DualVector.From(q.p30) - x2).Dot(floor) / along;
                        if (t.v.Widen(0).hi <= 0)
                        {
                            continue;
                        }
                        DualVector hit = x2 + d2 * t - DualVector.From(q.p30);
                        uD = hit.Dot(uAxis).Widen1();
                        vD = hit.Dot(vAxis).Widen1();
                        bounded = true;
                    }
                }
                if (bounded && (uD.hi < 0 || uD.lo > 1 || vD.hi < 0 || vD.lo > 1))
                {
                    continue;
                }
                bool small = bounded && (uD.hi - uD.lo) * resolution <= 2 && (vD.hi - vD.lo) * resolution <= 2;
                if (!bounded && part.uM - part.um > minimumWidth / 16 && parts.Count <= 200000)
                {
                    least = false;
                }
                if (!small && !least)
                {
                    double midU = 0.5 * (part.um + part.uM), midV = 0.5 * (part.vm + part.vM);
                    parts.Add(new Part(part.um, midU, part.vm, midV));
                    parts.Add(new Part(midU, part.uM, part.vm, midV));
                    parts.Add(new Part(part.um, midU, midV, part.vM));
                    parts.Add(new Part(midU, part.uM, midV, part.vM));
                    continue;
                }
                int rowLow = Math.Max(0, Math.Min(resolution - 1, (int)Math.Floor(Math.Max(0.0, vD.lo) * resolution)));
                int rowHigh = Math.Max(0, Math.Min(resolution - 1, (int)Math.Floor(Math.Min(1.0, vD.hi) * resolution)));
                int columnLow = Math.Max(0, Math.Min(resolution - 1, (int)Math.Floor(Math.Max(0.0, uD.lo) * resolution)));
                int columnHigh = Math.Max(0, Math.Min(resolution - 1, (int)Math.Floor(Math.Min(1.0, uD.hi) * resolution)));
                for (int i = rowLow; i <= rowHigh; ++i)
                {
                    for (int j = columnLow; j <= columnHigh; ++j)
                    {
                        cells.Add(i * resolution + j);
                    }
                }
            }
        }

        // 0: the part holds no solution; 1: it may; 2: it may, and it holds one at the most (no matrix within the intervals of the derivatives of the
        // two residuals is singular, so two points of the part do not have the same residuals)
        static int Test(TrianglePairSequence q, double eta, BoundVector xD, BoundVector axisA, BoundVector axisB, double scale, Part part)
        {
            if (part.um + part.vm > 1)
            {
                return 0;
            }
            int verdict = Trace(q, eta, xD, axisA, axisB, new Interval(part.um, part.uM), new Interval(part.vm, part.vM), out Dual a, out Dual b);
            if (verdict < 2)
            {
                return verdict;
            }
            if (!a.v.Widen(0).HasZero || !b.v.Widen(0).HasZero)
            {
                return 0;
            }
            if (unbounded)
            {
                return 1;
            }
            Interval determinant = (a.du * b.dv - a.dv * b.du).Widen(0);
            if (determinant.HasZero)
            {
                return 1;
            }
            // Newton's step from the centre with the intervals of the derivatives: every solution of the part is in
            // centre - J^-1 F(centre), over all the matrices J within the intervals. Where that misses the part, the part has none.
            Interval one = new Interval(1, 1);
            Interval inverse = one / determinant;
            Interval stepU = ((b.dv * a.c - a.dv * b.c) * inverse).Widen(0);
            Interval stepV = ((a.du * b.c - b.du * a.c) * inverse).Widen(0);
            double midU = 0.5 * (part.um + part.uM), midV = 0.5 * (part.vm + part.vM);
            if (midU - stepU.lo < part.um || midU - stepU.hi > part.uM || midV - stepV.lo < part.vm || midV - stepV.hi > part.vM)
            {
                return 0;
            }
            return 2;
        }

        static bool Residual(TrianglePairSequence q, double eta, BoundVector xD, BoundVector axisA, BoundVector axisB, double u1, double v1, out double a,
                             out double b)
        {
            a = 0;
            b = 0;
            if (!Forward(q, eta, u1, v1, out double u2, out double v2, out BoundVector x1, out BoundVector x2, out BoundVector d2))
            {
                return false;
            }
            BoundVector cross = (xD - x2).Cross(d2);
            a = cross.Dot(axisA);
            b = cross.Dot(axisB);
            return true;
        }

        // Newton's method on the forward trace from (u, v); the root goes to the list where it is a path to xD through both triangles and is not there yet
        // (true where the method came to a point, (rootU, rootV), whether or not that is a path of the pair)
        static bool Newton(TrianglePairSequence q, double eta, BoundVector xD, BoundVector axisA, BoundVector axisB, double scale, double u, double v,
                           double um, double uM, double vm, double vM, List<double> roots, out double rootU, out double rootV)
        {
            rootU = u;
            rootV = v;
            bool converged = false;
            double width = Math.Max(uM - um, vM - vm);
            for (int iteration = 0; iteration < 24; ++iteration)
            {
                if (!Residual(q, eta, xD, axisA, axisB, u, v, out double a, out double b))
                {
                    return false;
                }
                double h = 1e-6;
                if (!Residual(q, eta, xD, axisA, axisB, u + h, v, out double aU1, out double bU1) ||
                    !Residual(q, eta, xD, axisA, axisB, u - h, v, out double aU0, out double bU0) ||
                    !Residual(q, eta, xD, axisA, axisB, u, v + h, out double aV1, out double bV1) ||
                    !Residual(q, eta, xD, axisA, axisB, u, v - h, out double aV0, out double bV0))
                {
                    return false;
                }
                double j00 = (aU1 - aU0) / (2 * h), j01 = (aV1 - aV0) / (2 * h), j10 = (bU1 - bU0) / (2 * h), j11 = (bV1 - bV0) / (2 * h);
                double determinant = j00 * j11 - j01 * j10;
                if (determinant == 0 || double.IsNaN(determinant))
                {
                    return false;
                }
                double du = (a * j11 - b * j01) / determinant;
                double dv = (b * j00 - a * j10) / determinant;
                u -= du;
                v -= dv;
                // (the root of a part is in it or next to it)
                if (u < um - 4 * width || u > uM + 4 * width || v < vm - 4 * width || v > vM + 4 * width)
                {
                    return false;
                }
                if (Math.Abs(du) + Math.Abs(dv) < 1e-13)
                {
                    converged = true;
                    break;
                }
            }
            if (!converged)
            {
                return false;
            }
            rootU = u;
            rootV = v;
            const double Edge = 1e-9;
            if (u < -Edge || v < -Edge || u + v > 1 + Edge)
            {
                return true;
            }
            if (!Forward(q, eta, u, v, out double u2, out double v2, out BoundVector x1, out BoundVector x2, out BoundVector d2))
            {
                return true;
            }
            if (u2 < -Edge || v2 < -Edge || u2 + v2 > 1 + Edge)
            {
                return true;
            }
            BoundVector toPoint = xD - x2;
            double distance = toPoint.Norm();
            if (toPoint.Dot(d2) <= 0 || toPoint.Cross(d2).Norm() > 1e-7 * (distance + scale))
            {
                return true;
            }
            for (int r = 0; r + 3 < roots.Count; r += 4)
            {
                if (Math.Abs(roots[r] - u) + Math.Abs(roots[r + 1] - v) < 1e-7)
                {
                    return false;
                }
            }
            roots.Add(u);
            roots.Add(v);
            roots.Add(u2);
            roots.Add(v2);
            return true;
        }

        // The solutions go to `roots`, four numbers each: (u1, v1) of the first triangle and (u2, v2) of the second
        public static void Solve(TrianglePairSequence q, double eta, BoundVector xD, List<double> roots)
        {
            BoundVector centre = q.p20 + (q.p21 + q.p22) * (1.0 / 3);
            BoundVector toPoint = xD - centre;
            double scale = Math.Max(Math.Max(q.p11.Norm(), q.p12.Norm()), Math.Max(q.p21.Norm(), q.p22.Norm()));
            // (two axes across the line from the second triangle to the point; where the point is at the triangle, across the triangle's normal)
            BoundVector w = toPoint.Norm() > scale ? toPoint.Normalized() : q.p21.Cross(q.p22).Normalized();
            BoundVector other = Math.Abs(w.x) < 0.6 ? new BoundVector(1, 0, 0) : new BoundVector(0, 1, 0);
            BoundVector axisA = w.Cross(other).Normalized();
            BoundVector axisB = w.Cross(axisA);
            List<Part> parts = new List<Part>();
            parts.Add(new Part(0, 1, 0, 1));
            for (int head = 0; head < parts.Count; ++head)
            {
                Part part = parts[head];
                System.Threading.Interlocked.Increment(ref partsLooked);
                int verdict = Test(q, eta, xD, axisA, axisB, scale, part);
                if (verdict == 0)
                {
                    continue;
                }
                double midU = 0.5 * (part.um + part.uM), midV = 0.5 * (part.vm + part.vM);
                double rootU, rootV;
                // (a part with one solution at the most: where the method finds it inside the part there is nothing left to look for in it)
                if (verdict == 2 && Newton(q, eta, xD, axisA, axisB, scale, midU, midV, part.um, part.uM, part.vm, part.vM, roots, out rootU, out rootV) &&
                    rootU >= part.um && rootU <= part.uM && rootV >= part.vm && rootV <= part.vM)
                {
                    continue;
                }
                if (part.uM - part.um <= LeafWidth)
                {
                    Newton(q, eta, xD, axisA, axisB, scale, midU, midV, part.um, part.uM, part.vm, part.vM, roots, out rootU, out rootV);
                    Newton(q, eta, xD, axisA, axisB, scale, part.um, part.vm, part.um, part.uM, part.vm, part.vM, roots, out rootU, out rootV);
                    Newton(q, eta, xD, axisA, axisB, scale, part.uM, part.vm, part.um, part.uM, part.vm, part.vM, roots, out rootU, out rootV);
                    Newton(q, eta, xD, axisA, axisB, scale, part.um, part.vM, part.um, part.uM, part.vm, part.vM, roots, out rootU, out rootV);
                    Newton(q, eta, xD, axisA, axisB, scale, part.uM, part.vM, part.um, part.uM, part.vm, part.vM, roots, out rootU, out rootV);
                    continue;
                }
                if (parts.Count + 4 > MaximumParts)
                {
                    System.Threading.Interlocked.Increment(ref capReached);
                    Newton(q, eta, xD, axisA, axisB, scale, midU, midV, part.um, part.uM, part.vm, part.vM, roots, out rootU, out rootV);
                    continue;
                }
                parts.Add(new Part(part.um, midU, part.vm, midV));
                parts.Add(new Part(midU, part.uM, part.vm, midV));
                parts.Add(new Part(part.um, midU, midV, part.vM));
                parts.Add(new Part(midU, part.uM, midV, part.vM));
            }
        }

    }
}
