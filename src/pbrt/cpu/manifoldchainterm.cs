// (not in pbrt-v4) manifoldchainterm.cs
//
// The geometric term of a solved chain of specular vertices from the derivatives of its surfaces, in double precision.
//
// The term divides by the determinant of the Jacobian of the constraints. The Jacobian of the solver (ChainJacobian) is made of one-sided
// differences of points traced in single precision; its error is some thousandths of each entry, and an error of the determinant, of either sign,
// makes the mean of 1 / determinant too large: the estimate of a chain was too bright on the average (4.5% over the chains through a glass slab of
// triangles with normals at their corners, far more next to a caustic, where the determinant is small). Here every vertex is its surface to the
// first order (the point p + a dpdu + b dpdv, the unit normal along n + a dndu + b dndv), which is all that the first derivatives of the
// constraints depend on, and the Jacobian is made of central differences of that in double precision. It needs the derivatives of the unit
// normal: the shapes that have them say so (SurfaceInteraction.Shading.differentialsExact). A chain with a vertex on another shape has its
// moved vertices traced back on the surface instead, with central differences of a larger step, in double precision but for the traced points.

using System;

namespace pbrt
{
    public static unsafe partial class ManifoldSolver
    {
        // A vertex to the first order, moved by (a, b) along its two tangents: the point and the two tangents of the constraint (across its normal)
        static void LocalVertex(ManifoldVertex v, double a, double b, out BoundVector p, out BoundVector s, out BoundVector t)
        {
            BoundVector du = new BoundVector(v.dpdu), dv = new BoundVector(v.dpdv);
            p = new BoundVector(v.p) + du * a + dv * b;
            BoundVector n = (new BoundVector(v.n) + new BoundVector(v.dndu) * a + new BoundVector(v.dndv) * b).Normalized();
            // (as Orthonormalize)
            s = du - n * n.Dot(du);
            if (s.Dot(s) < 1e-12)
            {
                s = du;
            }
            s = s.Normalized();
            t = n.Cross(s);
            if (t.Dot(dv) < 0)
            {
                t = t * -1.0;
            }
        }

        // The vertex moved by (a, b) along its two tangents. Without a tracer: its surface to the first order (LocalVertex). With one: the point
        // traced back on the surface (for the shapes whose derivatives are not those of the surface), with the tangents of the constraint that the
        // unmoved vertex has, turned across the normal there (the constraint is then a smooth function of the place, whatever the
        // parameterization of the surface does between the two points)
        static bool MovedVertex(ManifoldTracer tracer, Float time, ManifoldChainVertex vertex, BoundVector baseS, BoundVector baseT, double a, double b,
                                out BoundVector p, out BoundVector s, out BoundVector t)
        {
            if (tracer == null)
            {
                LocalVertex(vertex.v, a, b, out p, out s, out t);
                return true;
            }
            p = new BoundVector(vertex.v.p);
            s = baseS;
            t = baseT;
            Point3f moved = vertex.v.p + (Float)a * vertex.v.dpdu + (Float)b * vertex.v.dpdv;
            Float gap = (Float)(0.5 * (Math.Abs(a) + Math.Abs(b)));
            if (!Reproject(tracer, moved, vertex.v.gn, gap, time, out SurfaceInteraction intr, out BSDF bsdf))
            {
                return false;
            }
            p = new BoundVector(intr.p());
            BoundVector n = new BoundVector(intr.shading.n).Normalized();
            if (n.Dot(new BoundVector(vertex.v.n)) < 0)
            {
                n = n * -1.0;
            }
            s = baseS - n * n.Dot(baseS);
            if (s.Dot(s) < 1e-12)
            {
                return false;
            }
            s = s.Normalized();
            t = n.Cross(s);
            if (t.Dot(baseT) < 0)
            {
                t = t * -1.0;
            }
            return true;
        }

        // The constraint of a vertex (ChainResidual): the two components across the normal of the half vector of its two segments
        static bool LocalResidual(BoundVector pPrev, BoundVector pNext, bool hasDirNext, BoundVector dirNext, BoundVector p, BoundVector s, BoundVector t,
                                  BoundVector gn, double etaVertex, out double cx, out double cy)
        {
            cx = 0;
            cy = 0;
            BoundVector wi = pPrev - p;
            double r0 = wi.Norm();
            if (r0 < 1e-4)
            {
                return false;
            }
            wi = wi * (1 / r0);
            BoundVector wo;
            if (hasDirNext)
            {
                wo = dirNext;
            }
            else
            {
                wo = pNext - p;
                double r1 = wo.Norm();
                if (r1 < 1e-4)
                {
                    return false;
                }
                wo = wo * (1 / r1);
            }
            double eta = etaVertex;
            if (wi.Dot(gn) < 0)
            {
                eta = 1 / eta;
            }
            BoundVector h = wi + wo * eta;
            if (eta != 1)
            {
                h = h * -1.0;
            }
            double l = h.Norm();
            if (l < 1e-5)
            {
                return false;
            }
            h = h * (1 / l);
            cx = s.Dot(h);
            cy = t.Dot(h);
            return true;
        }

        // 2 by 2 matrices as (a11, a12, a21, a22)
        static double[] Multiply2(double[] a, double[] b)
        {
            return new double[] { a[0] * b[0] + a[1] * b[2], a[0] * b[1] + a[1] * b[3], a[2] * b[0] + a[3] * b[2], a[2] * b[1] + a[3] * b[3] };
        }

        static double[] Subtract2(double[] a, double[] b)
        {
            return new double[] { a[0] - b[0], a[1] - b[1], a[2] - b[2], a[3] - b[3] };
        }

        static bool Invert2(double[] a, out double[] inverse)
        {
            double determinant = a[0] * a[3] - a[1] * a[2];
            inverse = null;
            if (determinant == 0 || double.IsNaN(determinant))
            {
                return false;
            }
            double scale = 1 / determinant;
            inverse = new double[] { a[3] * scale, -a[1] * scale, -a[2] * scale, a[0] * scale };
            return true;
        }

        // dw0/dx1 |det(dx_1/dy)|, as ChainGeometricTerm: y is the end of the chain (the point of the light across the direction to it, or the
        // direction of a distant light)
        // `tracer`: null for the chains whose vertices all have the derivatives of their surfaces; otherwise the moved vertices are traced, with a step
        // large enough for the single precision of the traced points (central differences: the error of the step is of its square)
        static bool ChainGeometricTermExact(ManifoldTracer tracer, Float time, Point3f x0p, ManifoldEndpoint ep, ManifoldChainVertex[] chain, int n,
                                            out Float geometricTerm, out string failWhy)
        {
            geometricTerm = 0;
            failWhy = "geo-exact-constraint";
            BoundVector[] points = new BoundVector[n + 2];
            points[0] = new BoundVector(x0p);
            for (int i = 0; i < n; ++i)
            {
                points[i + 1] = new BoundVector(chain[i].v.p);
            }
            points[n + 1] = new BoundVector(ep.pos);
            BoundVector endDirection = new BoundVector(ep.dir);
            BoundVector[] tangentS = new BoundVector[n];
            BoundVector[] tangentT = new BoundVector[n];
            for (int i = 0; i < n; ++i)
            {
                LocalVertex(chain[i].v, 0, 0, out BoundVector p, out tangentS[i], out tangentT[i]);
            }
            // The blocks of the Jacobian: the constraint of the vertex j by the place of the vertices j - 1, j and j + 1
            double[][] previous = new double[n][];
            double[][] current = new double[n][];
            double[][] next = new double[n][];
            for (int i = 0; i < n; ++i)
            {
                previous[i] = new double[4];
                current[i] = new double[4];
                next[i] = new double[4];
            }
            for (int i = 0; i < n; ++i)
            {
                double step = (tracer == null ? 1e-5 : 3e-4) * Math.Max(1e-3, Math.Min((points[i] - points[i + 1]).Norm(), ep.isDir && i == n - 1 ? double.MaxValue : (points[i + 2] - points[i + 1]).Norm()));
                for (int k = 0; k < 2; ++k)
                {
                    if (!MovedVertex(tracer, time, chain[i], tangentS[i], tangentT[i], k == 0 ? step : 0, k == 0 ? 0 : step, out BoundVector pPlus,
                                     out BoundVector sPlus, out BoundVector tPlus) ||
                        !MovedVertex(tracer, time, chain[i], tangentS[i], tangentT[i], k == 0 ? -step : 0, k == 0 ? 0 : -step, out BoundVector pMinus,
                                     out BoundVector sMinus, out BoundVector tMinus))
                    {
                        failWhy = "geo-traced-vertex";
                        return false;
                    }
                    for (int j = i - 1; j <= i + 1; ++j)
                    {
                        if (j < 0 || j >= n)
                        {
                            continue;
                        }
                        bool hasDirNext = ep.isDir && j == n - 1;
                        BoundVector gn = new BoundVector(chain[j].v.gn);
                        double xPlus, yPlus, xMinus, yMinus;
                        bool ok;
                        if (j == i)
                        {
                            ok = LocalResidual(points[j], points[j + 2], hasDirNext, endDirection, pPlus, sPlus, tPlus, gn, chain[j].etaVertex, out xPlus, out yPlus);
                            ok = LocalResidual(points[j], points[j + 2], hasDirNext, endDirection, pMinus, sMinus, tMinus, gn, chain[j].etaVertex, out xMinus,
                                               out yMinus) && ok;
                        }
                        else if (j == i - 1)
                        {
                            // (the moved vertex is the next one of the vertex j)
                            ok = LocalResidual(points[j], pPlus, false, endDirection, points[j + 1], tangentS[j], tangentT[j], gn, chain[j].etaVertex, out xPlus,
                                               out yPlus);
                            ok = LocalResidual(points[j], pMinus, false, endDirection, points[j + 1], tangentS[j], tangentT[j], gn, chain[j].etaVertex, out xMinus,
                                               out yMinus) && ok;
                        }
                        else
                        {
                            ok = LocalResidual(pPlus, points[j + 2], hasDirNext, endDirection, points[j + 1], tangentS[j], tangentT[j], gn, chain[j].etaVertex,
                                               out xPlus, out yPlus);
                            ok = LocalResidual(pMinus, points[j + 2], hasDirNext, endDirection, points[j + 1], tangentS[j], tangentT[j], gn, chain[j].etaVertex,
                                               out xMinus, out yMinus) && ok;
                        }
                        if (!ok)
                        {
                            return false;
                        }
                        double[] block = j == i ? current[j] : j == i - 1 ? next[j] : previous[j];
                        block[k] = (xPlus - xMinus) / (2 * step);
                        block[2 + k] = (yPlus - yMinus) / (2 * step);
                    }
                }
            }
            // The constraint of the last vertex by the end of the chain
            int last = n - 1;
            BoundVector toEnd = ep.isDir ? endDirection : (points[n + 1] - points[n]).Normalized();
            BoundVector other = Math.Abs(toEnd.x) < 0.6 ? new BoundVector(1, 0, 0) : new BoundVector(0, 1, 0);
            BoundVector axisA = toEnd.Cross(other).Normalized();
            BoundVector axisB = toEnd.Cross(axisA);
            double endStep = ep.isDir ? 1e-5 : 1e-5 * Math.Max(1e-3, (points[n + 1] - points[n]).Norm());
            double[] endJacobian = new double[4];
            BoundVector lastNormal = new BoundVector(chain[last].v.gn);
            for (int k = 0; k < 2; ++k)
            {
                BoundVector axis = k == 0 ? axisA : axisB;
                double xPlus, yPlus, xMinus, yMinus;
                bool ok;
                if (ep.isDir)
                {
                    ok = LocalResidual(points[last], points[n + 1], true, (endDirection + axis * endStep).Normalized(), points[n], tangentS[last], tangentT[last],
                                       lastNormal, chain[last].etaVertex, out xPlus, out yPlus);
                    ok = LocalResidual(points[last], points[n + 1], true, (endDirection - axis * endStep).Normalized(), points[n], tangentS[last], tangentT[last],
                                       lastNormal, chain[last].etaVertex, out xMinus, out yMinus) && ok;
                }
                else
                {
                    ok = LocalResidual(points[last], points[n + 1] + axis * endStep, false, endDirection, points[n], tangentS[last], tangentT[last], lastNormal,
                                       chain[last].etaVertex, out xPlus, out yPlus);
                    ok = LocalResidual(points[last], points[n + 1] - axis * endStep, false, endDirection, points[n], tangentS[last], tangentT[last], lastNormal,
                                       chain[last].etaVertex, out xMinus, out yMinus) && ok;
                }
                if (!ok)
                {
                    return false;
                }
                endJacobian[k] = (xPlus - xMinus) / (2 * endStep);
                endJacobian[2 + k] = (yPlus - yMinus) / (2 * endStep);
            }
            // The first block of the last column of the inverse of the Jacobian (the elimination of the blocks, TridiagonalSolveMatrixRhs)
            failWhy = "geo-exact-singular";
            double[][] pivot = new double[n][];
            double[][] factor = new double[n][];
            double[][] right = new double[n][];
            for (int i = 0; i < n; ++i)
            {
                right[i] = new double[4];
            }
            right[last] = new double[] { 1, 0, 0, 1 };
            pivot[0] = current[0];
            for (int i = 1; i < n; ++i)
            {
                if (!Invert2(pivot[i - 1], out double[] inversePrevious))
                {
                    return false;
                }
                factor[i] = Multiply2(previous[i], inversePrevious);
                pivot[i] = Subtract2(current[i], Multiply2(factor[i], next[i - 1]));
                right[i] = Subtract2(right[i], Multiply2(factor[i], right[i - 1]));
            }
            if (!Invert2(pivot[last], out double[] inverseLast))
            {
                return false;
            }
            double[] solution = Multiply2(inverseLast, right[last]);
            for (int i = n - 2; i >= 0; --i)
            {
                if (!Invert2(pivot[i], out double[] inversePivot))
                {
                    return false;
                }
                solution = Multiply2(inversePivot, Subtract2(right[i], Multiply2(next[i], solution)));
            }
            double[] firstByEnd = Multiply2(solution, endJacobian);
            double determinant = firstByEnd[0] * firstByEnd[3] - firstByEnd[1] * firstByEnd[2];
            BoundVector d01 = points[0] - points[1];
            double r01 = d01.Norm();
            failWhy = "r01sq";
            if (r01 * r01 < 1e-6)
            {
                return false;
            }
            double term = Math.Abs(d01.Dot(new BoundVector(chain[0].v.gn))) / (r01 * r01 * r01) * Math.Abs(determinant);
            geometricTerm = (Float)term;
            failWhy = "geo-term";
            return term > 0 && !double.IsNaN(term) && !double.IsInfinity(term) && !Float.IsInfinity(geometricTerm);
        }
    }
}
