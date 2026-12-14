// (not in pbrt-v4) speculartrianglesolver.cs
//
// All the specular paths of one vertex between two points through one triangle with interpolated normals: the solver that the Bernstein bounds for
// caustics (bernsteinbounds.cs) need for a triangle that they sampled.
//
// The two equations are those of the authors' code (bound-caustics, mts1/src/utils/mbglints/resultant.h, the chain types 1 and 2; from "Specular
// Polynomials", Fan, Guo, Wang, Yan, Guo, SIGGRAPH 2024): with x the point of the triangle and n its interpolated normal (both linear in the
// parameters u and v of the triangle), d0 = x - xD and d1 = xL - x,
//   the plane:       (d0 x s) . n = 0 with s = xL - xD         (the normal lies in the plane of the two segments)
//   the reflection:  (d0 . n)(d1 . t) + (d0 . t)(d1 . n) = 0   (the angles to the normal are equal; t = n x e2 is a tangent)
//   the refraction:  |d0 x n|^2 |d1|^2 - eta^2 |d1 x n|^2 |d0|^2 = 0   (Snell's law for the squared sines)
// They are polynomials of u and v, of the degrees 2, 4 and 6.
//
// How they are solved is not the authors' way (a resultant that eliminates one variable, cut off at a degree, and the roots of the polynomial that is
// left): the two polynomials are brought to Bernstein's form over the unit square and the square is cut in halves; a part where the coefficients of
// either polynomial all have one sign has no root and is left, as is a part outside the triangle; a part that is small enough gives the start of
// Newton's iteration. No term is cut off, and every root of the triangle is found, up to the double roots at the fold of a caustic (a set of
// measure zero). The equations have roots that are no paths (the squares lose the signs): every root is tested against the law of the reflection
// or of the refraction itself.

using System;
using System.Collections.Generic;

namespace pbrt
{
    public static class SpecularTriangleSolver
    {
        // The width of a part of the unit square that is given to Newton's iteration, and the greatest number of parts that are looked at
        const double LeafWidth = 1.0 / 512;
        const int MaximumParts = 65536;

        // The two polynomials of the reflection (`eta` = 0) or of the refraction between xD and xL through the triangle of the corner p0, the edges e1
        // and e2, and the normals n0, n0 + m1, n0 + m2 at its corners
        public static void Constraints(BoundVector xD, BoundVector xL, BoundVector p0, BoundVector e1, BoundVector e2, BoundVector n0, BoundVector m1,
                                       BoundVector m2, double eta, out BernsteinPolynomial plane, out BernsteinPolynomial law)
        {
            BernsteinPolynomial u = BernsteinPolynomial.U();
            BernsteinPolynomial v = BernsteinPolynomial.V();
            BernsteinPolynomial3 x1 = new BernsteinPolynomial3(p0) + new BernsteinPolynomial3(e1) * u + new BernsteinPolynomial3(e2) * v;
            BernsteinPolynomial3 n1 = new BernsteinPolynomial3(n0) + new BernsteinPolynomial3(m1) * u + new BernsteinPolynomial3(m2) * v;
            BernsteinPolynomial3 d0 = x1 - new BernsteinPolynomial3(xD);
            BernsteinPolynomial3 d1 = new BernsteinPolynomial3(xL) - x1;
            BernsteinPolynomial3 s = new BernsteinPolynomial3(xL - xD);
            plane = d0.Cross(s).Dot(n1);
            if (eta == 0)
            {
                BernsteinPolynomial3 tangent = n1.Cross(new BernsteinPolynomial3(e2));
                law = d0.Dot(n1) * d1.Dot(tangent) + d0.Dot(tangent) * d1.Dot(n1);
            }
            else
            {
                BernsteinPolynomial3 c0 = d0.Cross(n1);
                BernsteinPolynomial3 c1 = d1.Cross(n1);
                // (d0 is the refracted side and d1 the side of the light: sin(refracted) = eta sin(incident))
                law = c0.Dot(c0) * d1.Dot(d1) - c1.Dot(c1) * d0.Dot(d0) * new BernsteinPolynomial(eta * eta);
            }
        }

        // The direction in which the light that comes to the point along `d0` (from the light to the point) leaves the surface of the normal `n` (not
        // of unit length): reflected (`eta` = 0), or refracted into a medium of the relative index `eta` (sin(refracted) = eta sin(incident)). False
        // where the light comes from behind the normal or is reflected totally.
        public static bool Leaving(BoundVector d0, BoundVector n, double eta, out BoundVector d1)
        {
            d1 = default;
            double nd = n.Dot(d0);
            if (nd >= 0)
            {
                return false;
            }
            double nn = n.Dot(n);
            if (eta == 0)
            {
                d1 = d0 * nn - n * (2 * nd);
                return true;
            }
            double beta = nn * d0.Dot(d0) - (nn * d0.Dot(d0) - nd * nd) * eta * eta;
            if (beta <= 0)
            {
                return false;
            }
            d1 = (d0 * nn - n * nd) * eta - n * Math.Sqrt(beta);
            return true;
        }

        // All the points (u, v) of the triangle through which the light of xL reaches xD by one reflection (`eta` = 0) or one refraction (the light
        // enters a medium of the relative index `eta`, as Leaving has it), added to `roots` as pairs. The normal of the triangle is the one that the
        // light comes to from the front.
        public static void Solve(BoundVector xD, BoundVector xL, BoundVector p0, BoundVector e1, BoundVector e2, BoundVector n0, BoundVector m1, BoundVector m2,
                                 double eta, List<double> roots)
        {
            Constraints(xD, xL, p0, e1, e2, n0, m1, m2, eta, out BernsteinPolynomial plane, out BernsteinPolynomial law);
            int planeDegree = plane.size - 1;
            int lawDegree = law.size - 1;
            double[,] planeBernstein = plane.BernsteinCoefficients(plane.size);
            double[,] lawBernstein = law.BernsteinCoefficients(law.size);
            Normalise(planeBernstein);
            Normalise(lawBernstein);
            BernsteinPolynomial planeDu = plane.Du(), planeDv = plane.Dv(), lawDu = law.Du(), lawDv = law.Dv();

            Stack<Part> stack = new Stack<Part>();
            stack.Push(new Part(planeBernstein, lawBernstein, 0, 1, 0, 1));
            int looked = 0;
            int first = roots.Count;
            while (stack.Count > 0)
            {
                if (looked >= MaximumParts)
                {
                    System.Threading.Interlocked.Increment(ref capReached);
                    ManifoldStats.Count("bernstein-solver-cap");
                    break;
                }
                Part part = stack.Pop();
                ++looked;
                if (part.um + part.vm > 1 + 1e-9)
                {
                    continue;
                }
                if (OneSign(part.plane, planeDegree) || OneSign(part.law, lawDegree))
                {
                    continue;
                }
                double width = Math.Max(part.uM - part.um, part.vM - part.vm);
                if (width <= LeafWidth)
                {
                    // (from the middle and from the corners: two roots of one part are found from different starts)
                    for (int start = 0; start < 5; ++start)
                    {
                        double startU = start == 0 ? 0.5 * (part.um + part.uM) : ((start & 1) == 0 ? part.um : part.uM);
                        double startV = start == 0 ? 0.5 * (part.vm + part.vM) : (start <= 2 ? part.vm : part.vM);
                        Newton(plane, law, planeDu, planeDv, lawDu, lawDv, part, startU, startV, xD, xL, p0, e1, e2, n0, m1, m2, eta, roots, first);
                    }
                    continue;
                }
                // the longer side is cut in two (de Casteljau at the middle)
                if (part.uM - part.um >= part.vM - part.vm)
                {
                    double middle = 0.5 * (part.um + part.uM);
                    SplitU(part.plane, planeDegree, out double[,] planeLow, out double[,] planeHigh);
                    SplitU(part.law, lawDegree, out double[,] lawLow, out double[,] lawHigh);
                    stack.Push(new Part(planeLow, lawLow, part.um, middle, part.vm, part.vM));
                    stack.Push(new Part(planeHigh, lawHigh, middle, part.uM, part.vm, part.vM));
                }
                else
                {
                    double middle = 0.5 * (part.vm + part.vM);
                    SplitV(part.plane, planeDegree, out double[,] planeLow, out double[,] planeHigh);
                    SplitV(part.law, lawDegree, out double[,] lawLow, out double[,] lawHigh);
                    stack.Push(new Part(planeLow, lawLow, part.um, part.uM, part.vm, middle));
                    stack.Push(new Part(planeHigh, lawHigh, part.um, part.uM, middle, part.vM));
                }
            }
        }

        // A point (u, v) near a solution, from another solver: Newton's iteration from it, and the same tests as the solutions of Solve (in the triangle,
        // a path by the law itself, not found before among roots[first..])
        public static void Refine(BoundVector xD, BoundVector xL, BoundVector p0, BoundVector e1, BoundVector e2, BoundVector n0, BoundVector m1, BoundVector m2,
                                  double eta, double u, double v, List<double> roots, int first)
        {
            Constraints(xD, xL, p0, e1, e2, n0, m1, m2, eta, out BernsteinPolynomial plane, out BernsteinPolynomial law);
            Part near = new Part(null, null, u - 0.02, u + 0.02, v - 0.02, v + 0.02);
            Newton(plane, law, plane.Du(), plane.Dv(), law.Du(), law.Dv(), near, u, v, xD, xL, p0, e1, e2, n0, m1, m2, eta, roots, first);
        }

        // The number of calls of Solve that stopped at the greatest number of parts (their triangles may have roots that were not found)
        public static long capReached;

        sealed class Part
        {
            public readonly double[,] plane, law;
            public readonly double um, uM, vm, vM;

            public Part(double[,] plane, double[,] law, double um, double uM, double vm, double vM)
            {
                this.plane = plane;
                this.law = law;
                this.um = um;
                this.uM = uM;
                this.vm = vm;
                this.vM = vM;
            }
        }

        static void Normalise(double[,] coefficients)
        {
            double largest = 0;
            foreach (double c in coefficients)
            {
                largest = Math.Max(largest, Math.Abs(c));
            }
            if (largest > 0)
            {
                int rows = coefficients.GetLength(0), columns = coefficients.GetLength(1);
                for (int i = 0; i < rows; ++i)
                {
                    for (int j = 0; j < columns; ++j)
                    {
                        coefficients[i, j] /= largest;
                    }
                }
            }
        }

        // Whether the coefficients all have one sign, away from zero by more than the rounding: the polynomial has no root in the part
        static bool OneSign(double[,] coefficients, int degree)
        {
            double least = double.MaxValue, greatest = double.MinValue, largest = 0;
            for (int i = 0; i <= degree; ++i)
            {
                for (int j = 0; j <= degree; ++j)
                {
                    double c = coefficients[i, j];
                    least = Math.Min(least, c);
                    greatest = Math.Max(greatest, c);
                    largest = Math.Max(largest, Math.Abs(c));
                }
            }
            double margin = 1e-12 * largest + 1e-300;
            return least > margin || greatest < -margin;
        }

        static void SplitU(double[,] coefficients, int degree, out double[,] low, out double[,] high)
        {
            low = new double[degree + 1, degree + 1];
            high = new double[degree + 1, degree + 1];
            double[] column = new double[degree + 1];
            for (int j = 0; j <= degree; ++j)
            {
                for (int i = 0; i <= degree; ++i)
                {
                    column[i] = coefficients[i, j];
                }
                for (int k = 0; k <= degree; ++k)
                {
                    low[k, j] = column[0];
                    high[degree - k, j] = column[degree - k];
                    for (int i = 0; i < degree - k; ++i)
                    {
                        column[i] = 0.5 * (column[i] + column[i + 1]);
                    }
                }
            }
        }

        static void SplitV(double[,] coefficients, int degree, out double[,] low, out double[,] high)
        {
            low = new double[degree + 1, degree + 1];
            high = new double[degree + 1, degree + 1];
            double[] row = new double[degree + 1];
            for (int i = 0; i <= degree; ++i)
            {
                for (int j = 0; j <= degree; ++j)
                {
                    row[j] = coefficients[i, j];
                }
                for (int k = 0; k <= degree; ++k)
                {
                    low[i, k] = row[0];
                    high[i, degree - k] = row[degree - k];
                    for (int j = 0; j < degree - k; ++j)
                    {
                        row[j] = 0.5 * (row[j] + row[j + 1]);
                    }
                }
            }
        }

        // Newton's iteration from a point of the part; the root is kept where it lies in the triangle and near the part, is a path by the law itself,
        // and was not found before
        static void Newton(BernsteinPolynomial plane, BernsteinPolynomial law, BernsteinPolynomial planeDu, BernsteinPolynomial planeDv,
                           BernsteinPolynomial lawDu, BernsteinPolynomial lawDv, Part part, double u, double v, BoundVector xD, BoundVector xL, BoundVector p0, BoundVector e1,
                           BoundVector e2, BoundVector n0, BoundVector m1, BoundVector m2, double eta, List<double> roots, int first)
        {
            double reach = 2 * Math.Max(part.uM - part.um, part.vM - part.vm);
            bool converged = false;
            for (int iteration = 0; iteration < 30; ++iteration)
            {
                double f = plane.Evaluate(u, v);
                double g = law.Evaluate(u, v);
                double fu = planeDu.Evaluate(u, v), fv = planeDv.Evaluate(u, v);
                double gu = lawDu.Evaluate(u, v), gv = lawDv.Evaluate(u, v);
                double determinant = fu * gv - fv * gu;
                if (determinant == 0 || double.IsNaN(determinant))
                {
                    return;
                }
                double du = (f * gv - fv * g) / determinant;
                double dv = (fu * g - f * gu) / determinant;
                u -= du;
                v -= dv;
                if (Math.Abs(u - 0.5 * (part.um + part.uM)) > reach || Math.Abs(v - 0.5 * (part.vm + part.vM)) > reach)
                {
                    return;
                }
                if (Math.Abs(du) + Math.Abs(dv) < 1e-12)
                {
                    converged = true;
                    break;
                }
            }
            if (!converged)
            {
                return;
            }
            const double edge = 1e-9;
            if (u < -edge || v < -edge || u + v > 1 + edge)
            {
                return;
            }
            for (int k = first; k + 1 < roots.Count; k += 2)
            {
                if (Math.Abs(roots[k] - u) + Math.Abs(roots[k + 1] - v) < 1e-7)
                {
                    return;
                }
            }
            // the law itself: the light of xL leaves the point towards xD
            BoundVector x = p0 + e1 * u + e2 * v;
            BoundVector n = n0 + m1 * u + m2 * v;
            if (!Leaving(x - xL, n, eta, out BoundVector leaving))
            {
                return;
            }
            BoundVector toD = xD - x;
            double lengths = leaving.Norm() * toD.Norm();
            if (!(lengths > 0) || leaving.Dot(toD) <= 0 || leaving.Cross(toD).Norm() > 1e-6 * lengths)
            {
                return;
            }
            roots.Add(u);
            roots.Add(v);
        }
    }
}
