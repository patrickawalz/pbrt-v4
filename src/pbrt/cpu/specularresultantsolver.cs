// (not in pbrt-v4) specularresultantsolver.cs
//
// The solver of the specular paths of one vertex through a triangle as the authors of the Bernstein bounds for caustics have it (bound-caustics,
// mts1/src/utils/mbglints/resultant.h and resultant_*.h, the chain types 1 and 2 with the method of the mask 0; from "Specular Polynomials", Fan, Guo,
// Wang, Yan, Guo, SIGGRAPH 2024): the two polynomials of the path in the parameters (u, v) of the triangle, the Bezout matrix of the two as polynomials
// of u (its entries are polynomials of v), its determinant (the resultant, a polynomial of v alone, whose products are cut off above the degree
// `cutoffResultant`: 12 in the authors' integrator), the roots of the resultant, and for each root the roots in u of the second polynomial.
//
// It is here beside the solver by subdivision (speculartrianglesolver.cs) to compare the two: the same test of the law of the reflection or of the
// refraction is applied to what it finds. What differs from the authors' code: the determinant is expanded along the first row for every size (theirs
// has closed forms up to 5 x 5, the same polynomial up to the order of the products), and the roots of a polynomial are found by the method of their
// root finder (the roots of the derivative cut the interval into parts where the polynomial is monotone; a part with a change of sign has one
// root, found by bisection and Newton's steps) in an implementation of its own.

using System;
using System.Collections.Generic;

namespace pbrt
{
    public static class SpecularResultantSolver
    {
        // (N_DEGREE, N_POLY of resultant_common.h)
        const int MatrixSize = 7;
        const int PolynomialSize = 37;

        // The two polynomials of the authors' code: Czy (the law) and Cxz (the plane, the sum of the components of the double cross product)
        static void Constraints(BoundVector xD, BoundVector xL, BoundVector p0, BoundVector e1, BoundVector e2, BoundVector n0, BoundVector m1, BoundVector m2,
                                double eta, out BernsteinPolynomial Czy, out BernsteinPolynomial Cxz)
        {
            BernsteinPolynomial u = BernsteinPolynomial.U();
            BernsteinPolynomial v = BernsteinPolynomial.V();
            BernsteinPolynomial3 x1 = new BernsteinPolynomial3(p0) + new BernsteinPolynomial3(e1) * u + new BernsteinPolynomial3(e2) * v;
            BernsteinPolynomial3 n1hat = new BernsteinPolynomial3(n0) + new BernsteinPolynomial3(m1) * u + new BernsteinPolynomial3(m2) * v;
            BernsteinPolynomial3 d0 = x1 - new BernsteinPolynomial3(xD);
            BernsteinPolynomial3 d1 = new BernsteinPolynomial3(xL) - x1;
            if (eta == 0)
            {
                BernsteinPolynomial3 t1hat2 = n1hat.Cross(new BernsteinPolynomial3(e2));
                Czy = d0.Dot(n1hat) * d1.Dot(t1hat2) + d0.Dot(t1hat2) * d1.Dot(n1hat);
            }
            else
            {
                // (the authors' eta is the index of the side of xD over that of the light: 1 over the eta of SpecularTriangleSolver)
                double etaReference = 1 / eta;
                BernsteinPolynomial3 c0 = d0.Cross(n1hat);
                BernsteinPolynomial3 c1 = d1.Cross(n1hat);
                Czy = c0.x * c0.x * d1.Dot(d1) * new BernsteinPolynomial(etaReference * etaReference) - c1.x * c1.x * d0.Dot(d0);
            }
            BernsteinPolynomial3 s = new BernsteinPolynomial3(xL - xD);
            BernsteinPolynomial3 cop = d0.Cross(s).Cross(n1hat.Cross(s));
            Cxz = cop.x + cop.y + cop.z;
        }

        // (divideByMax of resultant_bvp.h: by the greatest coefficient times 1e-6)
        static void DivideByMax(double[,] coefficients)
        {
            double maxValue = coefficients[0, 0];
            foreach (double c in coefficients)
            {
                if (c > maxValue)
                {
                    maxValue = c;
                }
            }
            if (!(maxValue > 0))
            {
                // (no positive coefficient: the greatest magnitude, so that the scale is the same in every case)
                foreach (double c in coefficients)
                {
                    maxValue = Math.Max(maxValue, Math.Abs(c));
                }
            }
            maxValue *= 1e-6;
            if (maxValue != 0)
            {
                for (int i = 0; i < MatrixSize; ++i)
                {
                    for (int j = 0; j < MatrixSize; ++j)
                    {
                        coefficients[i, j] /= maxValue;
                    }
                }
            }
        }

        static double[,] Square(BernsteinPolynomial polynomial)
        {
            double[,] coefficients = new double[MatrixSize, MatrixSize];
            for (int i = 0; i < Math.Min(MatrixSize, polynomial.size); ++i)
            {
                for (int j = 0; j < Math.Min(MatrixSize, polynomial.size); ++j)
                {
                    coefficients[i, j] = polynomial.coeffs[i, j];
                }
            }
            return coefficients;
        }

        // The product of two polynomials of one variable, cut off above the degree `cutoff` (operator* of resultant_uvp.h)
        static double[] Multiply(double[] a, double[] b, int cutoff)
        {
            double[] result = new double[Math.Min(PolynomialSize, a.Length + b.Length - 1)];
            for (int i = 0; i < a.Length; ++i)
            {
                for (int j = 0; j < b.Length; ++j)
                {
                    if (i + j > cutoff || i + j >= PolynomialSize)
                    {
                        break;
                    }
                    result[i + j] += a[i] * b[j];
                }
            }
            return result;
        }

        static double[] Add(double[] a, double[] b, double sign)
        {
            double[] result = new double[Math.Max(a.Length, b.Length)];
            for (int i = 0; i < a.Length; ++i)
            {
                result[i] = a[i];
            }
            for (int i = 0; i < b.Length; ++i)
            {
                result[i] += sign * b[i];
            }
            return result;
        }

        static bool IsZero(double[] a)
        {
            for (int i = 0; i < a.Length; ++i)
            {
                if (a[i] != 0)
                {
                    return false;
                }
            }
            return true;
        }

        // (bezout_matrix of resultant_det.h) a[i] and b[i] are the coefficients of u^i, polynomials of v
        static double[][][] BezoutMatrix(double[][] a, double[][] b, int cutoff)
        {
            int n = a.Length - 1;
            double[][][] f = new double[n][][];
            for (int i = 0; i < n; ++i)
            {
                f[i] = new double[n][];
                for (int j = 0; j < n; ++j)
                {
                    f[i][j] = new double[] { 0 };
                }
            }
            for (int i = 0; i < n; ++i)
            {
                for (int j = i; j < n; ++j)
                {
                    f[i][j] = Add(Multiply(a[i], b[j + 1], cutoff), Multiply(b[i], a[j + 1], cutoff), -1);
                }
            }
            for (int i = 1; i < n - 1; ++i)
            {
                for (int j = i; j < n - 1; ++j)
                {
                    f[i][j] = Add(f[i][j], f[i - 1][j + 1], 1);
                }
            }
            for (int i = 0; i < n; ++i)
            {
                for (int j = 0; j < i; ++j)
                {
                    f[i][j] = f[j][i];
                }
            }
            int m = -1;
            for (int i = 0; i < n; ++i)
            {
                for (int j = 0; j <= i; ++j)
                {
                    if (!IsZero(f[i][j]))
                    {
                        m = Math.Max(m, Math.Max(i, j));
                    }
                }
            }
            for (int k = m + 1; k < n; ++k)
            {
                f[k][k] = new double[] { 1 };
            }
            double sum = 0;
            for (int i = 0; i < n; ++i)
            {
                for (int j = 0; j < n; ++j)
                {
                    for (int k = 0; k < f[i][j].Length; ++k)
                    {
                        sum += Math.Abs(f[i][j][k]);
                    }
                }
            }
            sum /= 1e10;
            if (sum != 0)
            {
                for (int i = 0; i < n; ++i)
                {
                    for (int j = i; j < n; ++j)
                    {
                        double[] scaled = new double[f[i][j].Length];
                        for (int k = 0; k < scaled.Length; ++k)
                        {
                            scaled[k] = f[i][j][k] / sum;
                        }
                        f[i][j] = scaled;
                        f[j][i] = scaled;
                    }
                }
            }
            return f;
        }

        // (determinant of resultant_det.h) by the first row
        static double[] Determinant(double[][][] matrix, int cutoff)
        {
            int n = matrix.Length;
            if (n == 1)
            {
                return matrix[0][0];
            }
            if (n == 2)
            {
                return Add(Multiply(matrix[0][0], matrix[1][1], cutoff), Multiply(matrix[0][1], matrix[1][0], cutoff), -1);
            }
            double[] determinant = new double[] { 0 };
            double sign = 1;
            for (int i = 0; i < n; ++i)
            {
                double[][][] minor = new double[n - 1][][];
                for (int r = 1; r < n; ++r)
                {
                    minor[r - 1] = new double[n - 1][];
                    int column = 0;
                    for (int c = 0; c < n; ++c)
                    {
                        if (c != i)
                        {
                            minor[r - 1][column++] = matrix[r][c];
                        }
                    }
                }
                if (!IsZero(matrix[0][i]))
                {
                    determinant = Add(determinant, Multiply(matrix[0][i], Determinant(minor, cutoff), cutoff), sign);
                }
                sign = -sign;
            }
            return determinant;
        }

        static double Evaluate(double[] coefficients, int degree, double x)
        {
            double value = coefficients[degree];
            for (int i = degree - 1; i >= 0; --i)
            {
                value = value * x + coefficients[i];
            }
            return value;
        }

        // The roots of the polynomial of the degree `degree` in [xMin, xMax], in rising order (the method of cy::Polynomial::Roots: between two roots
        // of the derivative the polynomial is monotone, and has a root where its sign changes)
        public static void Roots(double[] coefficients, int degree, double xMin, double xMax, double xError, List<double> roots)
        {
            while (degree > 0 && coefficients[degree] == 0)
            {
                --degree;
            }
            if (degree == 0)
            {
                return;
            }
            if (degree == 1)
            {
                double root = -coefficients[0] / coefficients[1];
                if (root >= xMin && root <= xMax)
                {
                    roots.Add(root);
                }
                return;
            }
            double[] derivative = new double[degree];
            for (int i = 1; i <= degree; ++i)
            {
                derivative[i - 1] = i * coefficients[i];
            }
            List<double> critical = new List<double>();
            Roots(derivative, degree - 1, xMin, xMax, xError, critical);
            double left = xMin;
            double leftValue = Evaluate(coefficients, degree, left);
            for (int k = 0; k <= critical.Count; ++k)
            {
                double right = k < critical.Count ? critical[k] : xMax;
                double rightValue = Evaluate(coefficients, degree, right);
                if (leftValue == 0)
                {
                    if (roots.Count == 0 || roots[roots.Count - 1] != left)
                    {
                        roots.Add(left);
                    }
                }
                else if (rightValue != 0 && (leftValue < 0) != (rightValue < 0))
                {
                    double low = left, high = right;
                    bool lowNegative = leftValue < 0;
                    double x = 0.5 * (low + high);
                    for (int iteration = 0; iteration < 200 && high - low > 2 * xError; ++iteration)
                    {
                        double value = Evaluate(coefficients, degree, x);
                        if (value == 0)
                        {
                            break;
                        }
                        if ((value < 0) == lowNegative)
                        {
                            low = x;
                        }
                        else
                        {
                            high = x;
                        }
                        double slope = Evaluate(derivative, degree - 1, x);
                        double step = slope != 0 ? x - value / slope : double.NaN;
                        x = step > low && step < high ? step : 0.5 * (low + high);
                    }
                    roots.Add(x);
                }
                left = right;
                leftValue = rightValue;
            }
            if (leftValue == 0 && (roots.Count == 0 || roots[roots.Count - 1] != left))
            {
                roots.Add(left);
            }
        }

        // The points (u, v) of the triangle through which the light of xL reaches xD, as SpecularTriangleSolver.Solve gives them; `cutoffResultant` is
        // the degree above which the products of the resultant are cut off (12 in the authors' integrator, 36 for none)
        public static void Solve(BoundVector xD, BoundVector xL, BoundVector p0, BoundVector e1, BoundVector e2, BoundVector n0, BoundVector m1, BoundVector m2,
                                 double eta, int cutoffResultant, List<double> roots)
        {
            Solve(xD, xL, p0, e1, e2, n0, m1, m2, eta, cutoffResultant, false, roots);
        }

        // (`ownPolynomials`: the two polynomials of SpecularTriangleSolver in the place of the authors': the plane as the one number (d0 x s) . n, which
        // does not vanish where the components of s sum to zero, and for the refraction the squared sines whole, not their first component)
        public static void Solve(BoundVector xD, BoundVector xL, BoundVector p0, BoundVector e1, BoundVector e2, BoundVector n0, BoundVector m1, BoundVector m2,
                                 double eta, int cutoffResultant, bool ownPolynomials, List<double> roots)
        {
            BernsteinPolynomial CzyPolynomial, CxzPolynomial;
            if (ownPolynomials)
            {
                SpecularTriangleSolver.Constraints(xD, xL, p0, e1, e2, n0, m1, m2, eta, out CxzPolynomial, out CzyPolynomial);
            }
            else
            {
                Constraints(xD, xL, p0, e1, e2, n0, m1, m2, eta, out CzyPolynomial, out CxzPolynomial);
            }
            double[,] Czy = Square(CzyPolynomial);
            double[,] Cxz = Square(CxzPolynomial);
            DivideByMax(Czy);
            DivideByMax(Cxz);
            // (toUnivariatePolynomials: the coefficient of u^i is a polynomial of v of the size n - i)
            double[][] a = new double[MatrixSize][];
            double[][] b = new double[MatrixSize][];
            for (int i = 0; i < MatrixSize; ++i)
            {
                a[i] = new double[MatrixSize - i];
                b[i] = new double[MatrixSize - i];
                for (int j = 0; j < MatrixSize - i; ++j)
                {
                    a[i][j] = Czy[i, j];
                    b[i][j] = Cxz[i, j];
                }
            }
            double[][][] bezout = BezoutMatrix(a, b, cutoffResultant);
            double[] resultant = Determinant(bezout, cutoffResultant);
            double[] padded = new double[PolynomialSize];
            Array.Copy(resultant, padded, Math.Min(resultant.Length, PolynomialSize));
            List<double> rootsV = new List<double>();
            Roots(padded, PolynomialSize - 1, -0.01, 1.01, 1e-9, rootsV);

            const double tolerance = 0.0001;
            int first = roots.Count;
            List<double> rootsU = new List<double>();
            double[] inU = new double[MatrixSize];
            for (int i = 0; i < rootsV.Count; ++i)
            {
                double gamma = rootsV[i];
                // (evaluateAtV: the polynomial of u at v = gamma)
                for (int k = 0; k < MatrixSize; ++k)
                {
                    double power = 1;
                    double sum = 0;
                    for (int j = 0; j < MatrixSize; ++j)
                    {
                        sum += Cxz[k, j] * power;
                        power *= gamma;
                    }
                    inU[k] = sum;
                }
                rootsU.Clear();
                Roots(inU, MatrixSize - 1, -0.01, 1.01, 1e-9, rootsU);
                for (int j = 0; j < rootsU.Count; ++j)
                {
                    double beta = rootsU[j];
                    if (beta < -tolerance || beta > 1 + tolerance || beta + gamma > 1 + tolerance)
                    {
                        continue;
                    }
                    SpecularTriangleSolver.Refine(xD, xL, p0, e1, e2, n0, m1, m2, eta, beta, gamma, roots, first);
                }
            }
        }
    }
}
