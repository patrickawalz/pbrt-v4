// (not in pbrt-v4) cpu/analyticmirror.cs
//
// The exact solutions of the specular constraint of one mirror vertex on a sphere or on a cylinder (Alhazen's problem), for specular manifold sampling.
//
// The reflection of the light from the point A to the point B on a circle of radius R (the sphere in the plane of A, B and its center; the cylinder in the
// plane perpendicular to its axis, with the projections of A and B) holds where the components along the tangent of the unit directions from the point P of
// the circle to A and to B cancel:
//   (P x A) / |P A| + (P x B) / |P B| = 0                                   (x: the cross product of the plane)
// With A = (a, 0), B = (bx, by) and P = R (cos t, sin t) the square of this is the cubic form
//   a^2 sin^2 t (R^2 + |B|^2 - 2 R (bx cos t + by sin t)) = (by cos t - bx sin t)^2 (R^2 + a^2 - 2 R a cos t)
// which is a polynomial of degree 6 in u = tan(t / 2). Its real roots are found by PolynomialRoots (Yuksel 2022) in two charts of u in [-1, 1] (t and t + pi,
// so that no root is at infinity), the roots that the squaring added (the directions to A and to B on the opposite sides of the normal) are dropped, and
// every root is polished by Newton's steps on the residual. For the cylinder the axial coordinate of the point follows from the lengths of the two segments
// in the plane (the axial speed of the light is constant).
//
// Every solution of the connection is then known, each with probability 1: the factor K of the series of walks of SpecularManifoldSampler is 1.

using System;
using System.Collections.Generic;

namespace pbrt
{
    using static pbrt;

    // A sphere or a cylinder of the scene in render space
    public struct AnalyticMirrorShape
    {
        public bool cylinder;
        // The center of the sphere; for the cylinder the point of the axis at the zero of the axial coordinate
        public Point3f center;
        // The unit axis of the cylinder
        public Vector3f axis;
        public Float radius;
        // The range of the axial coordinate of the cylinder, from `center` along `axis`
        public Float zLow, zHigh;
    }

    // A flat object of the scene in render space: a point of its plane and the unit normal
    public struct AnalyticPlane
    {
        public Point3f point;
        public Vector3f normal;
    }

    public static unsafe class AnalyticMirrorRoots
    {
        public const int MaxRoots = 8;

        // The linear form alpha cos t + beta sin t + gamma as a polynomial of u = tan(t / 2), over the common denominator 1 + u^2
        static double[] Linear(double alpha, double beta, double gamma)
        {
            return new double[] { gamma + alpha, 2 * beta, gamma - alpha };
        }

        static double[] Multiply(double[] p, double[] q)
        {
            double[] r = new double[p.Length + q.Length - 1];
            for (int i = 0; i < p.Length; ++i)
            {
                for (int j = 0; j < q.Length; ++j)
                {
                    r[i + j] += p[i] * q[j];
                }
            }
            return r;
        }

        // The residual of the reflection law at the angle t
        static double Residual(double radius, double a, double bx, double by, double t, out double sideA, out double sideB)
        {
            double c = Math.Cos(t);
            double s = Math.Sin(t);
            double px = radius * c;
            double py = radius * s;
            double la = Math.Sqrt((a - px) * (a - px) + py * py);
            double lb = Math.Sqrt((bx - px) * (bx - px) + (by - py) * (by - py));
            sideA = a * c - radius;
            sideB = bx * c + by * s - radius;
            if (la == 0 || lb == 0)
            {
                return double.PositiveInfinity;
            }
            return (-py * a) / la + (px * by - py * bx) / lb;
        }

        static double Wrap(double t)
        {
            double wrapped = t % (2 * Math.PI);
            return wrapped < 0 ? wrapped + 2 * Math.PI : wrapped;
        }

        // The angles of the solutions of the planar problem
        static int PlanarAngles(double radius, double a, double bx, double by, double[] angles)
        {
            double[] candidates = new double[2 * 6 + 2];
            int candidateCount = 0;
            double bb = bx * bx + by * by;
            double* rootBuffer = stackalloc double[8];
            double* coefficients = stackalloc double[8];
            for (int chart = 0; chart < 2; ++chart)
            {
                double sign = chart == 0 ? 1 : -1;
                double[] sine = Linear(0, sign, 0);
                double[] lengthB = Linear(sign * (-2 * radius * bx), sign * (-2 * radius * by), radius * radius + bb);
                double[] lengthA = Linear(sign * (-2 * radius * a), 0, radius * radius + a * a);
                double[] cross = Linear(sign * by, sign * (-bx), 0);
                double[] left = Multiply(Multiply(sine, sine), lengthB);
                double[] right = Multiply(Multiply(cross, cross), lengthA);
                for (int i = 0; i < left.Length; ++i)
                {
                    coefficients[i] = a * a * left[i] - right[i];
                }
                int count = PolynomialRoots.Roots(coefficients, 6, -1.0, 1.0, 1e-13, rootBuffer);
                for (int i = 0; i < count; ++i)
                {
                    candidates[candidateCount++] = 2 * Math.Atan(rootBuffer[i]) + (chart == 0 ? 0 : Math.PI);
                }
            }
            // (the roots of even multiplicity of the squared form are not found by the solver: the axis of the symmetric configurations)
            candidates[candidateCount++] = 0;
            candidates[candidateCount++] = Math.PI;

            int found = 0;
            for (int i = 0; i < candidateCount; ++i)
            {
                double t = candidates[i];
                double sideA;
                double sideB;
                double g = Residual(radius, a, bx, by, t, out sideA, out sideB);
                for (int step = 0; step < 4 && Math.Abs(g) > 1e-12 && !double.IsInfinity(g); ++step)
                {
                    const double h = 1e-6;
                    double gPlus = Residual(radius, a, bx, by, t + h, out double unusedPlusA, out double unusedPlusB);
                    double gMinus = Residual(radius, a, bx, by, t - h, out double unusedMinusA, out double unusedMinusB);
                    double slope = (gPlus - gMinus) / (2 * h);
                    if (!(Math.Abs(slope) > 1e-14))
                    {
                        break;
                    }
                    double next = t - g / slope;
                    double gNext = Residual(radius, a, bx, by, next, out double nextA, out double nextB);
                    if (!(Math.Abs(gNext) < Math.Abs(g)))
                    {
                        break;
                    }
                    t = next;
                    g = gNext;
                    sideA = nextA;
                    sideB = nextB;
                }
                if (double.IsInfinity(g) || Math.Abs(g) > 1e-6 || !(sideA * sideB > 0))
                {
                    continue;
                }
                double wrapped = Wrap(t);
                bool duplicate = false;
                for (int k = 0; k < found; ++k)
                {
                    double difference = Math.Abs(wrapped - angles[k]);
                    if (Math.Min(difference, 2 * Math.PI - difference) < 1e-4)
                    {
                        duplicate = true;
                        break;
                    }
                }
                if (!duplicate && found < MaxRoots)
                {
                    angles[found++] = wrapped;
                }
            }
            return found;
        }

        // The points of the shape where the light from `from` reflects to `to`, with the outward normal there. Zero where the configuration is degenerate (the
        // point on the axis or at the center): the caller then has no exact solutions to offer.
        public static int Solve(AnalyticMirrorShape shape, Point3f from, Point3f to, Point3f[] points, Vector3f[] normals, out bool degenerate)
        {
            degenerate = false;
            double radius = shape.radius;
            double a3x = (double)from.x - shape.center.x;
            double a3y = (double)from.y - shape.center.y;
            double a3z = (double)from.z - shape.center.z;
            double b3x = (double)to.x - shape.center.x;
            double b3y = (double)to.y - shape.center.y;
            double b3z = (double)to.z - shape.center.z;
            double ux = 0;
            double uy = 0;
            double uz = 0;
            double za = 0;
            double zb = 0;
            if (shape.cylinder)
            {
                ux = shape.axis.x;
                uy = shape.axis.y;
                uz = shape.axis.z;
                za = a3x * ux + a3y * uy + a3z * uz;
                zb = b3x * ux + b3y * uy + b3z * uz;
                a3x -= za * ux;
                a3y -= za * uy;
                a3z -= za * uz;
                b3x -= zb * ux;
                b3y -= zb * uy;
                b3z -= zb * uz;
            }
            double a = Math.Sqrt(a3x * a3x + a3y * a3y + a3z * a3z);
            if (a < 1e-9 * radius)
            {
                degenerate = true;
                return 0;
            }
            double e1x = a3x / a;
            double e1y = a3y / a;
            double e1z = a3z / a;
            double bx = b3x * e1x + b3y * e1y + b3z * e1z;
            double wx = b3x - bx * e1x;
            double wy = b3y - bx * e1y;
            double wz = b3z - bx * e1z;
            double by = Math.Sqrt(wx * wx + wy * wy + wz * wz);
            double e2x;
            double e2y;
            double e2z;
            double scale = Math.Sqrt(b3x * b3x + b3y * b3y + b3z * b3z) + radius;
            if (by > 1e-12 * scale)
            {
                e2x = wx / by;
                e2y = wy / by;
                e2z = wz / by;
            }
            else
            {
                by = 0;
                if (shape.cylinder)
                {
                    e2x = uy * e1z - uz * e1y;
                    e2y = uz * e1x - ux * e1z;
                    e2z = ux * e1y - uy * e1x;
                }
                else
                {
                    // any direction perpendicular to e1: the cross product with the axis of the smallest component
                    double ax = Math.Abs(e1x);
                    double ay = Math.Abs(e1y);
                    double az = Math.Abs(e1z);
                    double kx = ax <= ay && ax <= az ? 1 : 0;
                    double ky = kx == 0 && ay <= az ? 1 : 0;
                    double kz = kx == 0 && ky == 0 ? 1 : 0;
                    e2x = e1y * kz - e1z * ky;
                    e2y = e1z * kx - e1x * kz;
                    e2z = e1x * ky - e1y * kx;
                }
                double length = Math.Sqrt(e2x * e2x + e2y * e2y + e2z * e2z);
                e2x /= length;
                e2y /= length;
                e2z /= length;
            }

            double[] angles = new double[MaxRoots];
            int count = PlanarAngles(radius, a, bx, by, angles);
            int kept = 0;
            for (int i = 0; i < count; ++i)
            {
                double c = Math.Cos(angles[i]);
                double s = Math.Sin(angles[i]);
                double nx = c * e1x + s * e2x;
                double ny = c * e1y + s * e2y;
                double nz = c * e1z + s * e2z;
                double px = shape.center.x + radius * nx;
                double py = shape.center.y + radius * ny;
                double pz = shape.center.z + radius * nz;
                if (shape.cylinder)
                {
                    double la = Math.Sqrt((a - radius * c) * (a - radius * c) + (radius * s) * (radius * s));
                    double lb = Math.Sqrt((bx - radius * c) * (bx - radius * c) + (by - radius * s) * (by - radius * s));
                    double z = za + (zb - za) * la / (la + lb);
                    if (z < shape.zLow || z > shape.zHigh)
                    {
                        continue;
                    }
                    px += z * ux;
                    py += z * uy;
                    pz += z * uz;
                }
                points[kept] = new Point3f((Float)px, (Float)py, (Float)pz);
                normals[kept] = new Vector3f((Float)nx, (Float)ny, (Float)nz);
                ++kept;
            }
            return kept;
        }
    }

    // The two refractions of a whole glass sphere between a point and an end (a point or a direction, both outside it). By the symmetry of the sphere the path
    // is in the plane of its center, the start and the end, and the entry point is one angle t on the circle of the cap that the start sees. The miss of the
    // end by the ray that leaves the sphere is a function of t whose zeros are the solutions: the zeros are found by sampling it at 64 angles of the cap, with
    // the bisection of every change of sign and the search of the minimum of its magnitude between samples that dip without changing sign (two zeros that are
    // closer than the samples), and each is then refined by bisection in double precision.
    public static class AnalyticGlassRoots
    {
        public const int MaxRoots = 16;
        const int Samples = 64;

        // refract: the direction d of a ray that goes against the unit normal n (dot(d, n) < 0), the ratio of the indices of the side of the ray over the other
        static bool Refract(double dx, double dy, double nx, double ny, double ratio, out double tx, out double ty)
        {
            double cosI = -(dx * nx + dy * ny);
            double sin2 = ratio * ratio * (1 - cosI * cosI);
            tx = 0;
            ty = 0;
            if (sin2 >= 1)
            {
                return false;
            }
            double cosT = Math.Sqrt(1 - sin2);
            double k = ratio * cosI - cosT;
            tx = ratio * dx + k * nx;
            ty = ratio * dy + k * ny;
            return true;
        }

        // The miss at the entry angle t: the sine of the angle between the leaving ray and the way to the end (valid false where the ray does not enter, is
        // reflected totally inside or leaves away from the end), with the points of the path in the plane
        static double Miss(double t, double radius, double eta, double ax, double endX, double endY, bool directional, out bool valid, out double p1x, out double p1y,
                           out double p2x, out double p2y)
        {
            return MissAt(Math.Cos(t), Math.Sin(t), radius, eta, ax, endX, endY, directional, out valid, out p1x, out p1y, out p2x, out p2y);
        }

        // (the same at the cosine and the sine of the angle)
        static double MissAt(double c, double s, double radius, double eta, double ax, double endX, double endY, bool directional, out bool valid, out double p1x,
                             out double p1y, out double p2x, out double p2y)
        {
            valid = false;
            p2x = 0;
            p2y = 0;
            p1x = radius * c;
            p1y = radius * s;
            double dx = p1x - ax;
            double dy = p1y;
            double length = Math.Sqrt(dx * dx + dy * dy);
            dx /= length;
            dy /= length;
            if (dx * c + dy * s >= 0)
            {
                return 0;
            }
            if (!Refract(dx, dy, c, s, 1 / eta, out double d1x, out double d1y))
            {
                return 0;
            }
            double along = -2 * (p1x * d1x + p1y * d1y);
            p2x = p1x + along * d1x;
            p2y = p1y + along * d1y;
            double n2x = p2x / radius;
            double n2y = p2y / radius;
            if (!Refract(d1x, d1y, -n2x, -n2y, eta, out double d2x, out double d2y))
            {
                return 0;
            }
            double wx = directional ? endX : endX - p2x;
            double wy = directional ? endY : endY - p2y;
            double wl = Math.Sqrt(wx * wx + wy * wy);
            if (!(wl > 0) || d2x * wx + d2y * wy <= 0)
            {
                return 0;
            }
            valid = true;
            return (d2x * wy - d2y * wx) / wl;
        }

        // The entry points and the exit points of the solutions (3D, render space). false where the sphere cannot be solved this way (the start or the end inside
        // it, or the start, the center and the end on a line).
        public static unsafe bool Solve(Point3f center, Float radiusF, Float etaF, Point3f from, Point3f to, bool directional, Vector3f direction, Point3f[] entry,
                                        Point3f[] exit, out int count)
        {
            count = 0;
            double radius = radiusF;
            double eta = etaF;
            double ux = from.x - center.x, uy = from.y - center.y, uz = from.z - center.z;
            double ul = Math.Sqrt(ux * ux + uy * uy + uz * uz);
            if (!(ul > radius * (1 + 1e-6)) || !(eta > 0) || eta == 1)
            {
                return false;
            }
            double e1x = ux / ul, e1y = uy / ul, e1z = uz / ul;
            double wx, wy, wz;
            if (directional)
            {
                wx = direction.x;
                wy = direction.y;
                wz = direction.z;
            }
            else
            {
                wx = to.x - center.x;
                wy = to.y - center.y;
                wz = to.z - center.z;
                if (wx * wx + wy * wy + wz * wz <= radius * radius * (1 + 1e-6))
                {
                    return false;
                }
            }
            double wd = wx * e1x + wy * e1y + wz * e1z;
            double qx = wx - wd * e1x, qy = wy - wd * e1y, qz = wz - wd * e1z;
            double ql = Math.Sqrt(qx * qx + qy * qy + qz * qz);
            double wl = Math.Sqrt(wx * wx + wy * wy + wz * wz);
            if (!(ql > 1e-9 * wl))
            {
                return false;
            }
            double e2x = qx / ql, e2y = qy / ql, e2z = qz / ql;
            double endX = wd, endY = ql;
            double cap = Math.Acos(radius / ul) * (1 - 1e-9);
            double* ts = stackalloc double[Samples + 1];
            double* fs = stackalloc double[Samples + 1];
            bool* ok = stackalloc bool[Samples + 1];
            // (the cosines and the sines of the samples by the rotation of one step)
            double step = 2 * cap / Samples;
            double stepCos = Math.Cos(step);
            double stepSin = Math.Sin(step);
            double sampleCos = Math.Cos(-cap);
            double sampleSin = Math.Sin(-cap);
            for (int i = 0; i <= Samples; ++i)
            {
                ts[i] = -cap + step * i;
                fs[i] = MissAt(sampleCos, sampleSin, radius, eta, ul, endX, endY, directional, out ok[i], out double a, out double b, out double c, out double d);
                double nextCos = sampleCos * stepCos - sampleSin * stepSin;
                sampleSin = sampleSin * stepCos + sampleCos * stepSin;
                sampleCos = nextCos;
            }
            double* roots = stackalloc double[MaxRoots];
            int found = 0;
            for (int i = 0; i < Samples && found < MaxRoots; ++i)
            {
                if (ok[i] && ok[i + 1] && fs[i] * fs[i + 1] <= 0)
                {
                    double lo = ts[i], hi = ts[i + 1];
                    double flo = fs[i];
                    for (int it = 0; it < 80; ++it)
                    {
                        double mid = 0.5 * (lo + hi);
                        double fm = Miss(mid, radius, eta, ul, endX, endY, directional, out bool vm, out double a, out double b, out double c, out double d);
                        if (!vm)
                        {
                            break;
                        }
                        if (fm * flo <= 0)
                        {
                            hi = mid;
                        }
                        else
                        {
                            lo = mid;
                            flo = fm;
                        }
                    }
                    roots[found++] = 0.5 * (lo + hi);
                }
                else if (ok[i] != ok[i + 1])
                {
                    // the end of the angles whose ray goes through: the last of them by bisection, and a zero between it and the sample where the sign changes
                    double inside = ok[i] ? ts[i] : ts[i + 1];
                    double outside = ok[i] ? ts[i + 1] : ts[i];
                    double start = inside;
                    double fStart = ok[i] ? fs[i] : fs[i + 1];
                    double fEdge = fStart;
                    for (int it = 0; it < 60; ++it)
                    {
                        double mid = 0.5 * (inside + outside);
                        double fm = Miss(mid, radius, eta, ul, endX, endY, directional, out bool vm, out double a, out double b, out double c, out double d);
                        if (vm)
                        {
                            inside = mid;
                            fEdge = fm;
                        }
                        else
                        {
                            outside = mid;
                        }
                    }
                    if (fEdge * fStart < 0)
                    {
                        double lo = start, hi = inside;
                        double flo = fStart;
                        for (int it = 0; it < 80; ++it)
                        {
                            double mid = 0.5 * (lo + hi);
                            double fm = Miss(mid, radius, eta, ul, endX, endY, directional, out bool vm, out double a, out double b, out double c, out double d);
                            if (!vm)
                            {
                                break;
                            }
                            if (fm * flo <= 0)
                            {
                                hi = mid;
                            }
                            else
                            {
                                lo = mid;
                                flo = fm;
                            }
                        }
                        roots[found++] = 0.5 * (lo + hi);
                    }
                }
                else if (i > 0 && ok[i - 1] && ok[i] && ok[i + 1] && fs[i - 1] * fs[i] > 0 && fs[i] * fs[i + 1] > 0 &&
                         Math.Abs(fs[i]) <= Math.Abs(fs[i - 1]) && Math.Abs(fs[i]) <= Math.Abs(fs[i + 1]))
                {
                    // a dip of the magnitude between the samples: golden section search of the minimum of |f| in [i - 1, i + 1]
                    double sign = fs[i] > 0 ? 1 : -1;
                    double lo = ts[i - 1], hi = ts[i + 1];
                    const double invPhi = 0.6180339887498949;
                    double x1 = hi - invPhi * (hi - lo), x2 = lo + invPhi * (hi - lo);
                    double g1 = sign * Miss(x1, radius, eta, ul, endX, endY, directional, out bool v1, out double a1, out double b1, out double c1, out double d1);
                    double g2 = sign * Miss(x2, radius, eta, ul, endX, endY, directional, out bool v2, out double a2, out double b2, out double c2, out double d2);
                    if (!v1 || !v2)
                    {
                        continue;
                    }
                    for (int it = 0; it < 70; ++it)
                    {
                        if (g1 < g2)
                        {
                            hi = x2;
                            x2 = x1;
                            g2 = g1;
                            x1 = hi - invPhi * (hi - lo);
                            g1 = sign * Miss(x1, radius, eta, ul, endX, endY, directional, out v1, out a1, out b1, out c1, out d1);
                        }
                        else
                        {
                            lo = x1;
                            x1 = x2;
                            g1 = g2;
                            x2 = lo + invPhi * (hi - lo);
                            g2 = sign * Miss(x2, radius, eta, ul, endX, endY, directional, out v2, out a2, out b2, out c2, out d2);
                        }
                    }
                    double xm = 0.5 * (lo + hi);
                    double gm = sign * Miss(xm, radius, eta, ul, endX, endY, directional, out bool vm2, out double am, out double bm, out double cm, out double dm);
                    if (vm2 && gm < 0)
                    {
                        // two zeros: one on each side of the minimum
                        for (int side = 0; side < 2 && found < MaxRoots; ++side)
                        {
                            double l = side == 0 ? ts[i - 1] : xm;
                            double h = side == 0 ? xm : ts[i + 1];
                            double fl = sign * Miss(l, radius, eta, ul, endX, endY, directional, out bool vl, out double al, out double bl, out double cl, out double dl);
                            for (int it = 0; it < 80; ++it)
                            {
                                double mid = 0.5 * (l + h);
                                double fm = sign * Miss(mid, radius, eta, ul, endX, endY, directional, out bool vv, out double a, out double b, out double c, out double d);
                                if (!vv)
                                {
                                    break;
                                }
                                if (fm * fl <= 0)
                                {
                                    h = mid;
                                }
                                else
                                {
                                    l = mid;
                                    fl = fm;
                                }
                            }
                            roots[found++] = 0.5 * (l + h);
                        }
                    }
                }
            }
            for (int r = 0; r < found; ++r)
            {
                Miss(roots[r], radius, eta, ul, endX, endY, directional, out bool valid, out double p1x, out double p1y, out double p2x, out double p2y);
                if (!valid)
                {
                    continue;
                }
                bool duplicate = false;
                for (int k = 0; k < count && !duplicate; ++k)
                {
                    duplicate = Math.Abs(entry[k].x - (center.x + p1x * e1x + p1y * e2x)) + Math.Abs(entry[k].y - (center.y + p1x * e1y + p1y * e2y)) +
                                Math.Abs(entry[k].z - (center.z + p1x * e1z + p1y * e2z)) < 1e-6 * radius;
                }
                if (duplicate)
                {
                    continue;
                }
                entry[count] = new Point3f((Float)(center.x + p1x * e1x + p1y * e2x), (Float)(center.y + p1x * e1y + p1y * e2y), (Float)(center.z + p1x * e1z + p1y * e2z));
                exit[count] = new Point3f((Float)(center.x + p2x * e1x + p2y * e2x), (Float)(center.y + p2x * e1y + p2y * e2y), (Float)(center.z + p2x * e1z + p2y * e2z));
                ++count;
            }
            return true;
        }
    }
}
