// (not in pbrt-v4) bernsteinbounds6.cs
//
// The Bernstein bounds for caustics of two specular refractions (the light enters an object through one triangle and leaves it through another): the
// port of the positional stage of the authors' Python code (bound-caustics, batch/formula.py batch_get_rational_double_refract_1 and _2 with the
// method "primal", batch/bounder.py batch_positional_check and the kernels 1 to 3, batch/transform.py batch_reduce_all), as the released code runs it
// (SKIP_IRRADIANCE: every pair of triangles that may light a cell is written into it with the value 1).
//
// The polynomials have four more variables than u and v, each in [0, 1], for the errors of what is replaced: the square root of each refraction by a
// straight line, and a polynomial of a high degree by one of a low degree. The reduction of the degree (ReduceAll) fits the low polynomial to the
// Bernstein coefficients and takes the greatest difference of the coefficients, at the same degree, as the error: a polynomial lies within the
// range of its Bernstein coefficients, so the error holds over the whole box. An estimate that samples the pairs of a cell is unbiased as far as
// the cells hold every pair that sends light there: that rests on this stage alone. The value of a pair in a cell (its irradiance there) only
// decides how often it is sampled.

using System;
using System.Collections.Generic;

namespace pbrt
{
    // A polynomial of four variables in [0, 1] (the axes 0 to 3 of the authors' six dimensions) and of u and v: parts[i0, i1, i2, i3] is the coefficient of
    // the powers i0 to i3 of the four, a polynomial of u and v
    public sealed class BernsteinPolynomial6 : IBoundPolynomial<BernsteinPolynomial6>
    {
        public readonly int[] sizes;
        readonly BernsteinPolynomial[] parts;
        static readonly BernsteinPolynomial zero = new BernsteinPolynomial(0.0);

        public BernsteinPolynomial6(int size0, int size1, int size2, int size3)
        {
            sizes = new int[] { size0, size1, size2, size3 };
            parts = new BernsteinPolynomial[size0 * size1 * size2 * size3];
        }

        public BernsteinPolynomial6(BernsteinPolynomial uv)
            : this(1, 1, 1, 1)
        {
            parts[0] = uv;
        }

        public BernsteinPolynomial6(double constant)
            : this(new BernsteinPolynomial(constant))
        {
        }

        // c0 + c1 t, t the variable of the axis `axis`
        public static BernsteinPolynomial6 Linear(int axis, double c0, double c1)
        {
            int[] s = new int[] { 1, 1, 1, 1 };
            s[axis] = 2;
            BernsteinPolynomial6 p = new BernsteinPolynomial6(s[0], s[1], s[2], s[3]);
            p.parts[0] = new BernsteinPolynomial(c0);
            p.parts[p.parts.Length - 1] = new BernsteinPolynomial(c1);
            return p;
        }

        int Index(int i0, int i1, int i2, int i3)
        {
            return ((i0 * sizes[1] + i1) * sizes[2] + i2) * sizes[3] + i3;
        }

        BernsteinPolynomial At(int i0, int i1, int i2, int i3)
        {
            if (i0 >= sizes[0] || i1 >= sizes[1] || i2 >= sizes[2] || i3 >= sizes[3])
            {
                return zero;
            }
            BernsteinPolynomial part = parts[Index(i0, i1, i2, i3)];
            return part != null ? part : zero;
        }

        public int SizeUv
        {
            get
            {
                int size = 1;
                foreach (BernsteinPolynomial part in parts)
                {
                    if (part != null)
                    {
                        size = Math.Max(size, part.size);
                    }
                }
                return size;
            }
        }

        static BernsteinPolynomial6 Combine(BernsteinPolynomial6 a, BernsteinPolynomial6 b, bool subtract)
        {
            BernsteinPolynomial6 result = new BernsteinPolynomial6(Math.Max(a.sizes[0], b.sizes[0]), Math.Max(a.sizes[1], b.sizes[1]),
                                                                   Math.Max(a.sizes[2], b.sizes[2]), Math.Max(a.sizes[3], b.sizes[3]));
            for (int i0 = 0; i0 < result.sizes[0]; ++i0)
            {
                for (int i1 = 0; i1 < result.sizes[1]; ++i1)
                {
                    for (int i2 = 0; i2 < result.sizes[2]; ++i2)
                    {
                        for (int i3 = 0; i3 < result.sizes[3]; ++i3)
                        {
                            BernsteinPolynomial left = a.At(i0, i1, i2, i3);
                            BernsteinPolynomial right = b.At(i0, i1, i2, i3);
                            result.parts[result.Index(i0, i1, i2, i3)] = subtract ? left - right : left + right;
                        }
                    }
                }
            }
            return result;
        }

        public static BernsteinPolynomial6 operator +(BernsteinPolynomial6 a, BernsteinPolynomial6 b)
        {
            return Combine(a, b, false);
        }

        public static BernsteinPolynomial6 operator -(BernsteinPolynomial6 a, BernsteinPolynomial6 b)
        {
            return Combine(a, b, true);
        }

        public static BernsteinPolynomial6 operator *(BernsteinPolynomial6 a, BernsteinPolynomial6 b)
        {
            BernsteinPolynomial6 result = new BernsteinPolynomial6(a.sizes[0] + b.sizes[0] - 1, a.sizes[1] + b.sizes[1] - 1, a.sizes[2] + b.sizes[2] - 1,
                                                                   a.sizes[3] + b.sizes[3] - 1);
            for (int i0 = 0; i0 < a.sizes[0]; ++i0)
            {
                for (int i1 = 0; i1 < a.sizes[1]; ++i1)
                {
                    for (int i2 = 0; i2 < a.sizes[2]; ++i2)
                    {
                        for (int i3 = 0; i3 < a.sizes[3]; ++i3)
                        {
                            BernsteinPolynomial left = a.parts[a.Index(i0, i1, i2, i3)];
                            if (left == null)
                            {
                                continue;
                            }
                            for (int j0 = 0; j0 < b.sizes[0]; ++j0)
                            {
                                for (int j1 = 0; j1 < b.sizes[1]; ++j1)
                                {
                                    for (int j2 = 0; j2 < b.sizes[2]; ++j2)
                                    {
                                        for (int j3 = 0; j3 < b.sizes[3]; ++j3)
                                        {
                                            BernsteinPolynomial right = b.parts[b.Index(j0, j1, j2, j3)];
                                            if (right == null)
                                            {
                                                continue;
                                            }
                                            int index = result.Index(i0 + j0, i1 + j1, i2 + j2, i3 + j3);
                                            BernsteinPolynomial product = left * right;
                                            result.parts[index] = result.parts[index] == null ? product : result.parts[index] + product;
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
            }
            return result;
        }

        static double Binomial(int n, int k)
        {
            double value = 1;
            for (int i = 1; i <= k; ++i)
            {
                value = value * (n - k + i) / i;
            }
            return value;
        }

        // The coefficients in Bernstein's basis of the sizes given, over the unit box of the six variables: [the four axes, flat][u][v]
        double[][,] ToBernstein(int[] resultSizes, int resultUv)
        {
            int count = resultSizes[0] * resultSizes[1] * resultSizes[2] * resultSizes[3];
            double[][,] grid = new double[count][,];
            int[] strides = new int[] { resultSizes[1] * resultSizes[2] * resultSizes[3], resultSizes[2] * resultSizes[3], resultSizes[3], 1 };
            for (int i0 = 0; i0 < resultSizes[0]; ++i0)
            {
                for (int i1 = 0; i1 < resultSizes[1]; ++i1)
                {
                    for (int i2 = 0; i2 < resultSizes[2]; ++i2)
                    {
                        for (int i3 = 0; i3 < resultSizes[3]; ++i3)
                        {
                            grid[i0 * strides[0] + i1 * strides[1] + i2 * strides[2] + i3] = At(i0, i1, i2, i3).BernsteinCoefficients(resultUv);
                        }
                    }
                }
            }
            // each of the four axes in turn: b_i = sum over k <= i of binomial(i, k) / binomial(n, k) a_k
            for (int axis = 0; axis < 4; ++axis)
            {
                int n = resultSizes[axis];
                if (n == 1)
                {
                    continue;
                }
                double[][,] next = new double[count][,];
                for (int flat = 0; flat < count; ++flat)
                {
                    int i = flat / strides[axis] % n;
                    double[,] sum = new double[resultUv, resultUv];
                    for (int k = 0; k <= i; ++k)
                    {
                        double factor = Binomial(i, k) / Binomial(n - 1, k);
                        double[,] source = grid[flat + (k - i) * strides[axis]];
                        for (int a = 0; a < resultUv; ++a)
                        {
                            for (int b = 0; b < resultUv; ++b)
                            {
                                sum[a, b] += factor * source[a, b];
                            }
                        }
                    }
                    next[flat] = sum;
                }
                grid = next;
            }
            return grid;
        }

        public BoundingValue Bound()
        {
            double[][,] bernstein = ToBernstein(sizes, SizeUv);
            double maxValue = double.MinValue;
            double minValue = double.MaxValue;
            foreach (double[,] cell in bernstein)
            {
                foreach (double c in cell)
                {
                    maxValue = Math.Max(maxValue, c);
                    minValue = Math.Min(minValue, c);
                }
            }
            return new BoundingValue(minValue, maxValue);
        }

        public BoundingValue FBound(BernsteinPolynomial6 other)
        {
            int[] resultSizes = new int[] { Math.Max(sizes[0], other.sizes[0]), Math.Max(sizes[1], other.sizes[1]), Math.Max(sizes[2], other.sizes[2]),
                                            Math.Max(sizes[3], other.sizes[3]) };
            int resultUv = Math.Max(SizeUv, other.SizeUv);
            double[][,] bernstein = ToBernstein(resultSizes, resultUv);
            double[][,] otherBernstein = other.ToBernstein(resultSizes, resultUv);
            double maxValue = double.MinValue;
            double minValue = double.MaxValue;
            for (int flat = 0; flat < bernstein.Length; ++flat)
            {
                for (int a = 0; a < resultUv; ++a)
                {
                    for (int b = 0; b < resultUv; ++b)
                    {
                        double value = bernstein[flat][a, b] / otherBernstein[flat][a, b];
                        if (value > maxValue)
                        {
                            maxValue = value;
                        }
                        if (value < minValue)
                        {
                            minValue = value;
                        }
                    }
                }
            }
            return new BoundingValue(minValue, maxValue);
        }

        // (batch_reduce_all of transform.py) The polynomial of the degree 1 in each of u and v that fits the Bernstein coefficients (their mean over the
        // four axes, at the points i / (n - 1) of the square) in the least squares, plus and minus the greatest difference between its coefficients
        // of the degree of the input and those of the input: the error is the variable of the axis `axis`, and the result has no other
        public BernsteinPolynomial6 ReduceAll(int axis)
        {
            int n = SizeUv;
            double[][,] full = ToBernstein(sizes, n);
            double[,] mean = new double[n, n];
            foreach (double[,] cell in full)
            {
                for (int a = 0; a < n; ++a)
                {
                    for (int b = 0; b < n; ++b)
                    {
                        mean[a, b] += cell[a, b] / full.Length;
                    }
                }
            }
            // The fit c0 + c1 v + c2 u + c3 u v at the points (a / (n - 1), b / (n - 1)): the normal equations of four unknowns
            double[,] normal = new double[4, 5];
            for (int a = 0; a < n; ++a)
            {
                for (int b = 0; b < n; ++b)
                {
                    double x = n > 1 ? a / (double)(n - 1) : 0;
                    double y = n > 1 ? b / (double)(n - 1) : 0;
                    double[] row = new double[] { 1, y, x, x * y };
                    for (int r = 0; r < 4; ++r)
                    {
                        for (int c = 0; c < 4; ++c)
                        {
                            normal[r, c] += row[r] * row[c];
                        }
                        normal[r, 4] += row[r] * mean[a, b];
                    }
                }
            }
            double[] fit = SolveNormal(normal, n > 1 ? 4 : 1);
            // (a polynomial of this class has the terms of a total degree below its size: u v is of the size 3)
            BernsteinPolynomial lowFull = new BernsteinPolynomial(3);
            lowFull.coeffs[0, 0] = fit[0];
            lowFull.coeffs[0, 1] = fit[1];
            lowFull.coeffs[1, 0] = fit[2];
            lowFull.coeffs[1, 1] = fit[3];
            double[,] elevated = lowFull.BernsteinCoefficients(Math.Max(n, 3));
            double[][,] compare = n >= 3 ? full : ToBernstein(sizes, 3);
            double maxError = 0;
            foreach (double[,] cell in compare)
            {
                for (int a = 0; a < elevated.GetLength(0); ++a)
                {
                    for (int b = 0; b < elevated.GetLength(1); ++b)
                    {
                        maxError = Math.Max(maxError, Math.Abs(cell[a, b] - elevated[a, b]));
                    }
                }
            }
            // fit - error + 2 error t
            BernsteinPolynomial6 result = new BernsteinPolynomial6(lowFull) + Linear(axis, -maxError, 2 * maxError);
            return result;
        }

        // The solution of the normal equations (Gauss's elimination with pivots); `unknowns` of them, the rest are 0
        static double[] SolveNormal(double[,] m, int unknowns)
        {
            double[] solution = new double[4];
            for (int column = 0; column < unknowns; ++column)
            {
                int pivot = column;
                for (int r = column + 1; r < unknowns; ++r)
                {
                    if (Math.Abs(m[r, column]) > Math.Abs(m[pivot, column]))
                    {
                        pivot = r;
                    }
                }
                if (Math.Abs(m[pivot, column]) < 1e-300)
                {
                    continue;
                }
                for (int c = 0; c < 5; ++c)
                {
                    double swap = m[column, c];
                    m[column, c] = m[pivot, c];
                    m[pivot, c] = swap;
                }
                for (int r = 0; r < unknowns; ++r)
                {
                    if (r == column)
                    {
                        continue;
                    }
                    double factor = m[r, column] / m[column, column];
                    for (int c = column; c < 5; ++c)
                    {
                        m[r, c] -= factor * m[column, c];
                    }
                }
            }
            for (int r = 0; r < unknowns; ++r)
            {
                solution[r] = Math.Abs(m[r, r]) < 1e-300 ? 0 : m[r, 4] / m[r, r];
            }
            return solution;
        }
    }

    // A vector of three such polynomials
    public sealed class BernsteinPolynomial63
    {
        public readonly BernsteinPolynomial6 x, y, z;

        public BernsteinPolynomial63(BernsteinPolynomial6 x, BernsteinPolynomial6 y, BernsteinPolynomial6 z)
        {
            this.x = x;
            this.y = y;
            this.z = z;
        }

        public BernsteinPolynomial63(BernsteinPolynomial3 uv)
        {
            x = new BernsteinPolynomial6(uv.x);
            y = new BernsteinPolynomial6(uv.y);
            z = new BernsteinPolynomial6(uv.z);
        }

        public BernsteinPolynomial63(BoundVector constant)
            : this(new BernsteinPolynomial3(constant))
        {
        }

        public BernsteinPolynomial6 Dot(BernsteinPolynomial63 other)
        {
            return x * other.x + y * other.y + z * other.z;
        }

        public BernsteinPolynomial63 Cross(BernsteinPolynomial63 other)
        {
            return new BernsteinPolynomial63(y * other.z - z * other.y, z * other.x - x * other.z, x * other.y - y * other.x);
        }

        public static BernsteinPolynomial63 operator *(BernsteinPolynomial63 a, BernsteinPolynomial6 b)
        {
            return new BernsteinPolynomial63(a.x * b, a.y * b, a.z * b);
        }

        public static BernsteinPolynomial63 operator -(BernsteinPolynomial63 a, BernsteinPolynomial63 b)
        {
            return new BernsteinPolynomial63(a.x - b.x, a.y - b.y, a.z - b.z);
        }

        public static BernsteinPolynomial63 operator +(BernsteinPolynomial63 a, BernsteinPolynomial63 b)
        {
            return new BernsteinPolynomial63(a.x + b.x, a.y + b.y, a.z + b.z);
        }
    }

    // The two triangles of a double refraction, the light and the receiver (the sixteen vectors of the authors' triangle data)
    public sealed class TrianglePairSequence
    {
        public BoundVector pL;
        public BoundVector p10, p11, p12, n10, n11, n12;
        public BoundVector p20, p21, p22, n20, n21, n22;
        public BoundVector p30, p31, p32;
    }

    // A pair of triangles that may light a cell
    public struct PairEntry
    {
        public double bound;
        public int first, second;

        public PairEntry(double bound, int first, int second)
        {
            this.bound = bound;
            this.first = first;
            this.second = second;
        }
    }

    // The positional bounds of one pair of triangles (the kernels 1 to 3 of the authors' Bounder, without their batches)
    public sealed class DoubleRefractionBounder
    {
        readonly BernsteinBoundOptions options;
        // (eta_VAL) sin(refracted) = eta sin(incident) at the first triangle; 1 / eta at the second
        readonly double eta;
        const double BetaMin = 1e-9;
        readonly List<BounderDomain> queue = new List<BounderDomain>();
        // The cells of the receiver that the pair reaches
        public readonly HashSet<int> cells = new HashSet<int>();
        // (the parts of the first triangle that were looked at: the cost of the pair)
        public int nodes;

        public DoubleRefractionBounder(BernsteinBoundOptions options, double eta)
        {
            this.options = options;
            this.eta = eta;
        }

        // (compute_line_approx_for_sqrt) The chord of the square root over [l, r], raised by half of its greatest error `delta`
        static void LineForSqrt(double l, double r, out double a1, out double a0, out double delta)
        {
            if (!(r > l))
            {
                r = l + BetaMin;
            }
            a1 = (Math.Sqrt(r) - Math.Sqrt(l)) / (r - l);
            a0 = Math.Sqrt(l) - a1 * l;
            double xm = 1.0 / (4.0 * a1 * a1);
            delta = 0.5 * (Math.Sqrt(xm) - a1 * xm - a0);
            a0 += delta;
        }

        public void Compute(TrianglePairSequence sequence)
        {
            queue.Add(new BounderDomain(0.0, 1.0, 0.0, 1.0));
            for (int head = 0; head < queue.Count; ++head)
            {
                ++nodes;
                Node(sequence, queue[head]);
            }
        }

        void Subdivide(BounderDomain node)
        {
            double midU = (node.um + node.uM) * 0.5, midV = (node.vm + node.vM) * 0.5;
            queue.Add(new BounderDomain(node.um, midU, node.vm, midV));
            queue.Add(new BounderDomain(midU, node.uM, node.vm, midV));
            queue.Add(new BounderDomain(node.um, midU, midV, node.vM));
            queue.Add(new BounderDomain(midU, node.uM, midV, node.vM));
        }

        void Node(TrianglePairSequence sequence, BounderDomain node)
        {
            double u1m = node.um, u1M = node.uM, v1m = node.vm, v1M = node.vM;
            // ---- the first refraction (batch_get_rational_double_refract_1, "primal") ----
            BoundVector p10Part = sequence.p10 + sequence.p11 * u1m + sequence.p12 * v1m;
            BoundVector p11Part = sequence.p11 * (u1M - u1m);
            BoundVector p12Part = sequence.p12 * (v1M - v1m);
            BoundVector n10Part = sequence.n10 + sequence.n11 * u1m + sequence.n12 * v1m;
            BoundVector n11Part = sequence.n11 * (u1M - u1m);
            BoundVector n12Part = sequence.n12 * (v1M - v1m);
            BernsteinPolynomial u = BernsteinPolynomial.U();
            BernsteinPolynomial v = BernsteinPolynomial.V();
            BernsteinPolynomial63 x1 = new BernsteinPolynomial63(new BernsteinPolynomial3(p10Part) + new BernsteinPolynomial3(p11Part) * u +
                                                                 new BernsteinPolynomial3(p12Part) * v);
            BernsteinPolynomial63 n1 = new BernsteinPolynomial63(new BernsteinPolynomial3(n10Part) + new BernsteinPolynomial3(n11Part) * u +
                                                                 new BernsteinPolynomial3(n12Part) * v);
            BernsteinPolynomial63 d0 = x1 - new BernsteinPolynomial63(sequence.pL);
            BernsteinPolynomial63 p20 = new BernsteinPolynomial63(sequence.p20);
            BernsteinPolynomial63 p21 = new BernsteinPolynomial63(sequence.p21);
            BernsteinPolynomial63 p22 = new BernsteinPolynomial63(sequence.p22);
            BernsteinPolynomial63 n20 = new BernsteinPolynomial63(sequence.n20);
            BernsteinPolynomial63 n21 = new BernsteinPolynomial63(sequence.n21);
            BernsteinPolynomial63 n22 = new BernsteinPolynomial63(sequence.n22);
            BernsteinPolynomial63 p30 = new BernsteinPolynomial63(sequence.p30);
            BernsteinPolynomial63 p31 = new BernsteinPolynomial63(sequence.p31);
            BernsteinPolynomial63 p32 = new BernsteinPolynomial63(sequence.p32);
            BernsteinPolynomial6 etaPolynomial = new BernsteinPolynomial6(eta);
            BernsteinPolynomial6 minusOne = new BernsteinPolynomial6(-1.0);

            BernsteinPolynomial6 n1n1 = n1.Dot(n1);
            BernsteinPolynomial6 n1d0 = n1.Dot(d0);
            BernsteinPolynomial6 d0d0 = d0.Dot(d0);
            // (the light is behind the whole part of the first triangle: s0 of the positional check, looked at before the rest is made)
            if ((n1d0 * minusOne).Bound().M < 0)
            {
                return;
            }
            BernsteinPolynomial6 beta = n1n1 * d0d0 - (n1n1 * d0d0 - n1d0 * n1d0) * etaPolynomial * etaPolynomial;
            // (the degree of beta is reduced, its error on the axis 3; the error of the line of the square root is added on the same axis: the two
            // enter the square root as one sum)
            beta = beta.ReduceAll(3);
            BoundingValue betaBound = beta.Bound();
            double l = Math.Max(betaBound.m, 0.0);
            double r = Math.Max(betaBound.M, BetaMin * 0.99);
            LineForSqrt(l, r, out double a1n, out double a0n, out double delta);
            BernsteinPolynomial6 sqrtBeta = new BernsteinPolynomial6(a1n) * beta + new BernsteinPolynomial6(a0n) + BernsteinPolynomial6.Linear(3, -delta, 2 * delta);
            BernsteinPolynomial63 d1 = (d0 * n1n1 - n1 * n1d0) * etaPolynomial - n1 * sqrtBeta;

            BernsteinPolynomial6 u2p = d1.Cross(p22).Dot(x1 - p20);
            BernsteinPolynomial6 v2p = (x1 - p20).Cross(p21).Dot(d1);
            BernsteinPolynomial6 k2 = d1.Cross(p22).Dot(p21);
            BoundingValue k2Bound = k2.Bound();
            BoundingValue u2First = u2p.FBound(k2);
            BoundingValue v2First = v2p.FBound(k2);
            // (kernel_1) the light of the part does not meet the second triangle
            if ((u2First.m > 1 || u2First.M < 0 || v2First.m > 1 || v2First.M < 0 || u2First.m + v2First.m > 1) && k2Bound.m * k2Bound.M > 0)
            {
                return;
            }
            // (the light that does not enter the first triangle from the front of its normal, or is reflected totally there)
            if (betaBound.M < BetaMin)
            {
                return;
            }

            // ---- the second refraction (batch_get_rational_double_refract_2, "primal") ----
            BernsteinPolynomial6 k2Original = k2;
            if (k2Bound.m * k2Bound.M > 0 && k2Bound.m < 0)
            {
                k2 = k2 * minusOne;
                u2p = u2p * minusOne;
                v2p = v2p * minusOne;
            }
            // (the point and the normal of the second triangle, times k2: the divisions are left to the end)
            BernsteinPolynomial63 x2 = p20 * k2 + p21 * u2p + p22 * v2p;
            BernsteinPolynomial63 n2 = (n20 * k2 + n21 * u2p + n22 * v2p) * minusOne;
            BernsteinPolynomial6 eta2 = new BernsteinPolynomial6(1.0 / eta);
            BernsteinPolynomial6 n2n2 = n2.Dot(n2);
            BernsteinPolynomial6 n2d1 = n2.Dot(d1);
            BernsteinPolynomial6 d1d1 = d1.Dot(d1);
            BernsteinPolynomial6 beta2 = n2n2 * d1d1 - (n2n2 * d1d1 - n2d1 * n2d1) * eta2 * eta2;
            beta2 = beta2.ReduceAll(2);
            BoundingValue beta2Bound = beta2.Bound();
            // (kernel_2) the light is reflected totally at the second triangle
            if (beta2Bound.M < BetaMin)
            {
                return;
            }
            double l2 = Math.Max(beta2Bound.m, 0.0);
            double r2 = Math.Max(beta2Bound.M, BetaMin * 0.99);
            LineForSqrt(l2, r2, out double b1n, out double b0n, out double delta2);
            BernsteinPolynomial6 sqrtBeta2 = new BernsteinPolynomial6(b1n) * beta2 + new BernsteinPolynomial6(b0n) + BernsteinPolynomial6.Linear(2, -delta2, 2 * delta2);
            BernsteinPolynomial63 d2 = (d1 * n2n2 - n2 * n2d1) * eta2 - n2 * sqrtBeta2;
            BernsteinPolynomial63 fromReceiver = x2 - p30 * k2;
            BernsteinPolynomial6 u3p = d2.Cross(p32).Dot(fromReceiver);
            BernsteinPolynomial6 v3p = fromReceiver.Cross(p31).Dot(d2);
            BernsteinPolynomial6 k3 = d2.Cross(p32).Dot(p31) * k2;
            BernsteinPolynomial6 s0 = n1d0 * minusOne;
            BernsteinPolynomial6 s1 = (x1 - p20).Cross(p21).Dot(p22) * k2Original;
            BernsteinPolynomial6 s2 = n2d1 * minusOne * k2;
            BernsteinPolynomial6 s3 = fromReceiver.Cross(p31).Dot(p32) * k3;

            // ---- (batch_positional_check and kernel_3) ----
            BoundingValue u2 = u2p.FBound(k2), v2 = v2p.FBound(k2);
            BoundingValue u2pBound = u2p.Bound(), v2pBound = v2p.Bound(), u2q = k2.Bound();
            BoundingValue uD = u3p.FBound(k3), vD = v3p.FBound(k3);
            BoundingValue uDp = u3p.Bound(), vDp = v3p.Bound(), uDq = k3.Bound();
            BoundingValue inverseUD = k3.FBound(u3p), inverseVD = k3.FBound(v3p);
            BoundingValue inverseU2 = k2.FBound(u2p), inverseV2 = k2.FBound(v2p);
            if (uDq.m * uDq.M < 0 && uDp.m * uDp.M > 0 && vDp.m * vDp.M > 0)
            {
                if (inverseUD.m * inverseUD.M > 0 && inverseVD.m * inverseVD.M > 0)
                {
                    uD = new BoundingValue(1.0 / inverseUD.M, 1.0 / inverseUD.m);
                    vD = new BoundingValue(1.0 / inverseVD.M, 1.0 / inverseVD.m);
                    uDq = new BoundingValue(1.0, 1.0);
                }
                else if (inverseUD.M < 1 || inverseVD.M < 1)
                {
                    uD = new BoundingValue(1e9, 1e9);
                    vD = new BoundingValue(1e9, 1e9);
                    uDq = new BoundingValue(1.0, 1.0);
                }
            }
            if (u2q.m * u2q.M < 0 && u2pBound.m * u2pBound.M > 0 && v2pBound.m * v2pBound.M > 0)
            {
                if (inverseU2.m * inverseU2.M > 0 && inverseV2.m * inverseV2.M > 0)
                {
                    u2 = new BoundingValue(1.0 / inverseU2.M, 1.0 / inverseU2.m);
                    v2 = new BoundingValue(1.0 / inverseV2.M, 1.0 / inverseV2.m);
                    u2q = new BoundingValue(1.0, 1.0);
                }
                else if (inverseU2.M < 1 || inverseV2.M < 1)
                {
                    u2 = new BoundingValue(1e9, 1e9);
                    v2 = new BoundingValue(1e9, 1e9);
                    u2q = new BoundingValue(1.0, 1.0);
                }
            }
            if (uDq.m * uDq.M < 0)
            {
                if ((uDp.m * uDp.M > 0 && inverseUD.M < 1) || (vDp.m * vDp.M > 0 && inverseVD.M < 1))
                {
                    uD = new BoundingValue(1e9, 1e9);
                    vD = new BoundingValue(1e9, 1e9);
                    uDq = new BoundingValue(1.0, 1.0);
                }
            }
            if (u2q.m * u2q.M < 0)
            {
                if ((u2pBound.m * u2pBound.M > 0 && inverseU2.M < 1) || (v2pBound.m * v2pBound.M > 0 && inverseV2.M < 1))
                {
                    u2 = new BoundingValue(1e9, 1e9);
                    v2 = new BoundingValue(1e9, 1e9);
                    u2q = new BoundingValue(1.0, 1.0);
                }
            }
            BoundingValue s0Bound = s0.Bound(), s1Bound = s1.Bound(), s2Bound = s2.Bound(), s3Bound = s3.Bound();
            double tolerance = options.tolerance;
            bool badU2 = u2q.m * u2q.M > 0 && (u2.M < 0 || u2.m > 1 || v2.M < 0 || v2.m > 1 || u2.m + v2.m > 1);
            bool possiblyBadU2 = u2q.m * u2q.M < 0 ||
                                 (u2.m < -tolerance || u2.M > 1 + tolerance || v2.M < -tolerance || v2.m > 1 + tolerance || u2.m + v2.m > 1 + tolerance);
            bool badU = (uDq.m * uDq.M > 0 && (uD.M < 0 || uD.m > 1 || vD.M < 0 || vD.m > 1)) || u1m + v1m > 1;
            badU = badU || badU2;
            bool badS = s0Bound.M < 0 || s1Bound.M < 0 || s2Bound.M < 0 || s3Bound.M < 0;
            bool possiblyBadS = s0Bound.m < 0 || s1Bound.m < 0 || s2Bound.m < 0 || s3Bound.m < 0;
            bool possiblyBadU1 = u1M + v1M > 1 + tolerance;
            if ((u1M - u1m) * (v1M - v1m) < 1e-4)
            {
                possiblyBadS = false;
            }
            if (badS || badU)
            {
                return;
            }
            bool splat = true;
            if (possiblyBadS || possiblyBadU1 || possiblyBadU2 || uDq.m * uDq.M < 0)
            {
                splat = false;
                if (u1M - u1m < options.minimumWidth)
                {
                    splat = true;
                    if (uDq.m * uDq.M < 0)
                    {
                        uD = new BoundingValue(0, 1);
                        vD = new BoundingValue(0, 1);
                    }
                }
            }
            if (!splat)
            {
                Subdivide(node);
                return;
            }
            // (SKIP_IRRADIANCE) a part whose box of the receiver is large is cut again, down to the least width
            double receiverArea = (uD.M - uD.m) * (vD.M - vD.m);
            if (receiverArea > options.infiniteAreaTolerance && u1M - u1m >= options.minimumWidth)
            {
                Subdivide(node);
                return;
            }
            if (uD.m > 1 || uD.M < 0 || vD.m > 1 || vD.M < 0)
            {
                return;
            }
            int res = options.resolution;
            int a = Math.Max(0, Math.Min(res, (int)(Math.Max(0.0, vD.m) * res)));
            int b = Math.Max(0, Math.Min(res, (int)(Math.Min(1.0, vD.M) * res) + 1));
            int c = Math.Max(0, Math.Min(res, (int)(Math.Max(0.0, uD.m) * res)));
            int d = Math.Max(0, Math.Min(res, (int)(Math.Min(1.0, uD.M) * res) + 1));
            for (int i = a; i < b; ++i)
            {
                for (int j = c; j < d; ++j)
                {
                    cells.Add(i * res + j);
                }
            }
        }
    }
}
