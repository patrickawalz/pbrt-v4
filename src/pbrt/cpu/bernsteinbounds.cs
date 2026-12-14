// (not in pbrt-v4) bernsteinbounds.cs
//
// Bernstein bounds for caustics (Fan, Guo, Wang, Wang, Yan, Guo, "Bernstein Bounds for Caustics", ACM Transactions on Graphics 44(4), SIGGRAPH 2025):
// the port of the precomputation of the authors' code (bound-caustics, mts1/src/utils/mbglints/bounder and distr.h), for one specular reflection.
//
// What it computes. A point light, a triangle of the specular surface with its vertex normals, and a flat receiver given by a corner and two edges (the
// point of the receiver is p20 + u2 p21 + v2 p22, with u2 and v2 in [0, 1]). The light that the triangle reflects reaches the receiver at a position and
// with an irradiance that are rational functions of the point (u1, v1) of the triangle: polynomials over polynomials. In Bernstein's form the least and
// the greatest coefficient of a polynomial bound it over the square of its parameters, and the ratios of the coefficients of two polynomials of the same
// degree bound their quotient where the denominator keeps its sign. So a part of the triangle has a box of the receiver that holds all the light that it
// reflects, and a bound of the irradiance there; where the bound is too loose (the greatest over the least above the ratio `approximationRatio`) the part
// is cut in four. The boxes are written into a grid of the receiver: every cell has the triangles that may light it, each with the bound of its
// irradiance.
//
// What the bounds are for. At a point of the receiver the triangles of its cell are sampled each with a probability in proportion to its bound (at most
// 1), and the specular path through a sampled triangle is found by a solver that has all its solutions; the estimate divides by the probability. A
// triangle that the bounds leave out of a cell is never sampled there, so the estimate is unbiased only as far as the bounds hold all the light.
//
// The names follow the code of the authors (BVP: a polynomial of two variables; u2p, v2p, k2: the numerators and the denominator of the position on the
// receiver; C, s0, s1, s2: the squared distance to the light and the three signs that a valid path has; Jp, Jq: the numerator and the denominator of
// the irradiance), and so do the constants, with the values that the integrator of the authors gives them.

using System;
using System.Collections.Generic;

namespace pbrt
{
    // A vector of three doubles (the bounds are computed in double precision, as in the authors' code)
    public struct BoundVector
    {
        public double x, y, z;

        public BoundVector(double x, double y, double z)
        {
            this.x = x;
            this.y = y;
            this.z = z;
        }

        public BoundVector(Point3f p)
        {
            x = p.x;
            y = p.y;
            z = p.z;
        }

        public BoundVector(Vector3f v)
        {
            x = v.x;
            y = v.y;
            z = v.z;
        }

        public BoundVector(Normal3f n)
        {
            x = n.x;
            y = n.y;
            z = n.z;
        }

        public static BoundVector operator +(BoundVector a, BoundVector b)
        {
            return new BoundVector(a.x + b.x, a.y + b.y, a.z + b.z);
        }

        public static BoundVector operator -(BoundVector a, BoundVector b)
        {
            return new BoundVector(a.x - b.x, a.y - b.y, a.z - b.z);
        }

        public static BoundVector operator *(BoundVector a, double s)
        {
            return new BoundVector(a.x * s, a.y * s, a.z * s);
        }

        public double Dot(BoundVector b)
        {
            return x * b.x + y * b.y + z * b.z;
        }

        public BoundVector Cross(BoundVector b)
        {
            return new BoundVector(y * b.z - z * b.y, z * b.x - x * b.z, x * b.y - y * b.x);
        }

        public double Norm()
        {
            return Math.Sqrt(Dot(this));
        }

        public BoundVector Normalized()
        {
            double length = Norm();
            return new BoundVector(x / length, y / length, z / length);
        }

        public double this[int i]
        {
            get
            {
                return i == 0 ? x : (i == 1 ? y : z);
            }
        }
    }

    // The least and the greatest value of a bound (BoundingVal)
    public struct BoundingValue
    {
        public double m, M;

        public BoundingValue(double m, double M)
        {
            this.m = m;
            this.M = M;
        }
    }

    // A box of the parameters (BounderDomain)
    public struct BounderDomain
    {
        public double um, uM, vm, vM;

        public BounderDomain(double um, double uM, double vm, double vM)
        {
            this.um = um;
            this.uM = uM;
            this.vm = vm;
            this.vM = vM;
        }
    }

    // The light, the triangle of the specular surface (a corner and two edges, and the same of its normals) and the receiver (TriangleSequence)
    public sealed class TriangleSequence
    {
        public BoundVector pL;
        public BoundVector p10, p11, p12;
        public BoundVector n10, n11, n12;
        public BoundVector p20, p21, p22;

        public TriangleSequence(BoundVector pL, BoundVector p10, BoundVector p11, BoundVector p12, BoundVector n10, BoundVector n11, BoundVector n12,
                                BoundVector p20, BoundVector p21, BoundVector p22)
        {
            this.pL = pL;
            this.p10 = p10;
            this.p11 = p11;
            this.p12 = p12;
            this.n10 = n10;
            this.n11 = n11;
            this.n12 = n12;
            this.p20 = p20;
            this.p21 = p21;
            this.p22 = p22;
        }
    }

    // A polynomial that has the bounds of its values and of its quotient with another of its kind over the unit box of its variables
    public interface IBoundPolynomial<T>
    {
        BoundingValue Bound();
        BoundingValue FBound(T other);
    }

    // A polynomial of two variables in the power basis (BVP<Size>): coeffs[i, j] is the coefficient of u^i v^j, and only the terms with i + j < Size are
    // there (the total degree is below Size). The sum of two has the larger size, the product the sum of the sizes less one.
    public sealed class BernsteinPolynomial : IBoundPolynomial<BernsteinPolynomial>
    {
        public readonly int size;
        public readonly double[,] coeffs;

        public BernsteinPolynomial(int size)
        {
            this.size = size;
            coeffs = new double[size, size];
        }

        public BernsteinPolynomial(double constant)
        {
            size = 1;
            coeffs = new double[1, 1];
            coeffs[0, 0] = constant;
        }

        // The variables u and v (the `u` and `v` of polynomial.h)
        public static BernsteinPolynomial U()
        {
            BernsteinPolynomial u = new BernsteinPolynomial(2);
            u.coeffs[1, 0] = 1;
            return u;
        }

        public static BernsteinPolynomial V()
        {
            BernsteinPolynomial v = new BernsteinPolynomial(2);
            v.coeffs[0, 1] = 1;
            return v;
        }

        double At(int i, int j)
        {
            return i < size && j < size ? coeffs[i, j] : 0;
        }

        public static BernsteinPolynomial operator +(BernsteinPolynomial a, BernsteinPolynomial b)
        {
            int resultSize = Math.Max(a.size, b.size);
            BernsteinPolynomial result = new BernsteinPolynomial(resultSize);
            for (int i = 0; i < resultSize; ++i)
            {
                for (int j = 0; i + j < resultSize; ++j)
                {
                    result.coeffs[i, j] = a.At(i, j) + b.At(i, j);
                }
            }
            return result;
        }

        public static BernsteinPolynomial operator -(BernsteinPolynomial a, BernsteinPolynomial b)
        {
            int resultSize = Math.Max(a.size, b.size);
            BernsteinPolynomial result = new BernsteinPolynomial(resultSize);
            for (int i = 0; i < resultSize; ++i)
            {
                for (int j = 0; i + j < resultSize; ++j)
                {
                    result.coeffs[i, j] = a.At(i, j) - b.At(i, j);
                }
            }
            return result;
        }

        public static BernsteinPolynomial operator *(BernsteinPolynomial a, BernsteinPolynomial b)
        {
            BernsteinPolynomial result = new BernsteinPolynomial(a.size + b.size - 1);
            for (int i = 0; i < a.size; ++i)
            {
                for (int k = 0; k < b.size; ++k)
                {
                    for (int j = 0; i + j < a.size; ++j)
                    {
                        double left = a.coeffs[i, j];
                        if (left == 0)
                        {
                            continue;
                        }
                        for (int l = 0; k + l < b.size; ++l)
                        {
                            result.coeffs[i + k, j + l] += left * b.coeffs[k, l];
                        }
                    }
                }
            }
            return result;
        }

        public BernsteinPolynomial ScalarMul(double other)
        {
            BernsteinPolynomial result = new BernsteinPolynomial(size);
            for (int i = 0; i < size; ++i)
            {
                for (int j = 0; i + j < size; ++j)
                {
                    result.coeffs[i, j] = coeffs[i, j] * other;
                }
            }
            return result;
        }

        // The derivatives by u and by v
        public BernsteinPolynomial Du()
        {
            BernsteinPolynomial result = new BernsteinPolynomial(size);
            for (int i = 1; i < size; ++i)
            {
                for (int j = 0; i + j < size; ++j)
                {
                    result.coeffs[i - 1, j] = i * coeffs[i, j];
                }
            }
            return result;
        }

        public BernsteinPolynomial Dv()
        {
            BernsteinPolynomial result = new BernsteinPolynomial(size);
            for (int i = 0; i < size; ++i)
            {
                for (int j = 1; i + j < size; ++j)
                {
                    result.coeffs[i, j - 1] = j * coeffs[i, j];
                }
            }
            return result;
        }

        // The binomial coefficients (initializeFactorial and initializeBinomial of utils.h)
        const int MaxSize = 40;
        static readonly double[,] binomial = MakeBinomial();

        static double[,] MakeBinomial()
        {
            double[,] table = new double[MaxSize, MaxSize];
            for (int n = 0; n < MaxSize; ++n)
            {
                table[n, 0] = 1;
                for (int i = 1; i <= n; ++i)
                {
                    table[n, i] = table[n - 1, i - 1] + (i <= n - 1 ? table[n - 1, i] : 0);
                }
            }
            return table;
        }

        // The coefficients in Bernstein's basis of the degree `resultSize` - 1 in each variable, over the unit square (C2B2d of utils.h: the matrix
        // binomial(i, k) / binomial(resultSize - 1, k) applied to the rows and to the columns)
        double[,] ToBernstein(int resultSize)
        {
            double[,] rows = new double[resultSize, resultSize];
            for (int i = 0; i < resultSize; ++i)
            {
                for (int j = 0; j < resultSize; ++j)
                {
                    double sum = 0;
                    for (int k = 0; k <= i && k + j < resultSize; ++k)
                    {
                        sum += binomial[i, k] / binomial[resultSize - 1, k] * At(k, j);
                    }
                    rows[i, j] = sum;
                }
            }
            double[,] result = new double[resultSize, resultSize];
            for (int i = 0; i < resultSize; ++i)
            {
                for (int j = 0; j < resultSize; ++j)
                {
                    double sum = 0;
                    for (int k = 0; k <= j; ++k)
                    {
                        sum += binomial[j, k] / binomial[resultSize - 1, k] * rows[i, k];
                    }
                    result[i, j] = sum;
                }
            }
            return result;
        }

        public double[,] BernsteinCoefficients(int resultSize)
        {
            return ToBernstein(resultSize);
        }

        // The least and the greatest coefficient in Bernstein's basis: the polynomial lies between them over the unit square
        public BoundingValue Bound()
        {
            double[,] bernstein = ToBernstein(size);
            double maxValue = int.MinValue;
            double minValue = int.MaxValue;
            for (int i = 0; i < size; ++i)
            {
                for (int j = 0; j < size; ++j)
                {
                    if (bernstein[i, j] > maxValue)
                    {
                        maxValue = bernstein[i, j];
                    }
                    if (bernstein[i, j] < minValue)
                    {
                        minValue = bernstein[i, j];
                    }
                }
            }
            return new BoundingValue(minValue, maxValue);
        }

        // The least and the greatest ratio of the coefficients of this polynomial and of `other`, both in Bernstein's basis of the larger size: the
        // quotient lies between them over the unit square where `other` keeps its sign (fbound)
        public BoundingValue FBound(BernsteinPolynomial other)
        {
            int resultSize = Math.Max(size, other.size);
            double[,] bernstein = ToBernstein(resultSize);
            double[,] otherBernstein = other.ToBernstein(resultSize);
            double maxValue = int.MinValue;
            double minValue = int.MaxValue;
            for (int i = 0; i < resultSize; ++i)
            {
                for (int j = 0; j < resultSize; ++j)
                {
                    double value = bernstein[i, j] / otherBernstein[i, j];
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
            return new BoundingValue(minValue, maxValue);
        }

        // The value at a point (not in the authors' code: for the tests)
        public double Evaluate(double u, double v)
        {
            double sum = 0;
            double powerU = 1;
            for (int i = 0; i < size; ++i)
            {
                double powerV = 1;
                for (int j = 0; i + j < size; ++j)
                {
                    sum += coeffs[i, j] * powerU * powerV;
                    powerV *= v;
                }
                powerU *= u;
            }
            return sum;
        }
    }

    // A vector of three polynomials (BVP3<Size>)
    public sealed class BernsteinPolynomial3
    {
        public readonly BernsteinPolynomial x, y, z;

        public BernsteinPolynomial3(BernsteinPolynomial x, BernsteinPolynomial y, BernsteinPolynomial z)
        {
            this.x = x;
            this.y = y;
            this.z = z;
        }

        public BernsteinPolynomial3(BoundVector p)
        {
            x = new BernsteinPolynomial(p.x);
            y = new BernsteinPolynomial(p.y);
            z = new BernsteinPolynomial(p.z);
        }

        public BernsteinPolynomial Dot(BernsteinPolynomial3 other)
        {
            return x * other.x + y * other.y + z * other.z;
        }

        public BernsteinPolynomial3 Cross(BernsteinPolynomial3 other)
        {
            return new BernsteinPolynomial3(y * other.z - z * other.y, z * other.x - x * other.z, x * other.y - y * other.x);
        }

        public static BernsteinPolynomial3 operator *(BernsteinPolynomial3 a, BernsteinPolynomial b)
        {
            return new BernsteinPolynomial3(a.x * b, a.y * b, a.z * b);
        }

        public static BernsteinPolynomial3 operator -(BernsteinPolynomial3 a, BernsteinPolynomial3 b)
        {
            return new BernsteinPolynomial3(a.x - b.x, a.y - b.y, a.z - b.z);
        }

        public static BernsteinPolynomial3 operator +(BernsteinPolynomial3 a, BernsteinPolynomial3 b)
        {
            return new BernsteinPolynomial3(a.x + b.x, a.y + b.y, a.z + b.z);
        }
    }

    // The constants of the bounds, with the values that the integrator of the authors gives them (path_cuts_path.cpp)
    public sealed class BernsteinBoundOptions
    {
        // (AR) the greatest over the least irradiance of a part that is taken as it is
        public double approximationRatio = 10;
        // (Am, AM) the least and the greatest irradiance
        public double irradianceMin = 1e-3;
        public double irradianceMax = 1e5;
        // (INF_AREA_TOL) a part whose box of the receiver is smaller is not cut for its irradiance
        public double infiniteAreaTolerance = 0.01;
        // (u1TOLERATE) how far outside the receiver and the triangle a part may reach before it is cut
        public double tolerance = 1;
        // (U1T) the width of a part that is not cut any further
        public double minimumWidth = 0.001;
        // (res) the cells of the grid of the receiver along each of its edges
        public int resolution = 64;
        // (MAX_SUBDIV)
        public int maximumSubdivision = 9999999;
    }

    // One triangle that may light a cell, with the bound of its irradiance there (the entries of mesh_mem)
    public struct BoundEntry
    {
        public double bound;
        public int triangle;

        public BoundEntry(double bound, int triangle)
        {
            this.bound = bound;
            this.triangle = triangle;
        }
    }

    // The bounds of one triangle, by breadth-first subdivision of its parameters (Bounder of alias.h)
    public abstract class BernsteinBounder
    {
        protected readonly BernsteinBoundOptions options;
        protected readonly int triangleId;
        protected readonly List<BounderDomain> queue = new List<BounderDomain>();
        int queueHead;
        // (mesh_mem of one thread) the entries of the cells: [the index along v2][the index along u2]
        readonly List<BoundEntry>[,] cells;

        protected BernsteinBounder(BernsteinBoundOptions options, int triangleId, List<BoundEntry>[,] cells)
        {
            this.options = options;
            this.triangleId = triangleId;
            this.cells = cells;
        }


        // Whether the sign s2 (the light on the side of the triangle that its interpolated normal says) is tested, and whether the rational functions
        // are made again for the irradiance
        protected bool testsTriangleSide = true;
        protected bool rationalForIrradiance = false;

        // The rational functions of the part `domain` of the triangle, with the parameters of the part brought to the unit square: the position on the
        // receiver is (u2p / k2, v2p / k2), C is the squared distance to the light, and a valid path has s0, s1 and s2 positive
        protected abstract void Rational(TriangleSequence sequence, BounderDomain domain, bool approximateDerivative, out BernsteinPolynomial u2p,
                                         out BernsteinPolynomial v2p, out BernsteinPolynomial k2, out BernsteinPolynomial C, out BernsteinPolynomial s0,
                                         out BernsteinPolynomial s1, out BernsteinPolynomial s2);

        // (positional_check) What the bounds of the position and of the signs say of the part
        protected void PositionalCheck<T>(BounderDomain domain, T u2p, T v2p, T k2, T s0, T s1, T s2, out bool badU, out bool badS, out bool possiblyBadU1, out bool possiblyBadU2,
                             out bool possiblyBadS, out double denominatorMin, out double denominatorMax, out BounderDomain receiverDomain)
            where T : IBoundPolynomial<T>
        {
            BoundingValue u2Bound = u2p.FBound(k2);
            BoundingValue v2Bound = v2p.FBound(k2);
            BoundingValue u2pBound = u2p.Bound();
            BoundingValue v2pBound = v2p.Bound();
            BoundingValue u2qBound = k2.Bound();

            if (u2qBound.m * u2qBound.M < 0 && u2pBound.m * u2pBound.M > 0 && v2pBound.m * v2pBound.M > 0)
            {
                BoundingValue inverseU2 = k2.FBound(u2p);
                BoundingValue inverseV2 = k2.FBound(v2p);

                if (inverseU2.m * inverseU2.M > 0 && inverseV2.m * inverseV2.M > 0)
                {
                    u2Bound.m = 1.0 / inverseU2.M;
                    u2Bound.M = 1.0 / inverseU2.m;
                    v2Bound.m = 1.0 / inverseV2.M;
                    v2Bound.M = 1.0 / inverseV2.m;
                    u2qBound.m = 1.0;
                    u2qBound.M = 1.0;
                }
                else if (inverseU2.M < 1 || inverseV2.M < 1)
                {
                    u2Bound.m = 1e9;
                    u2Bound.M = 1e9;
                    v2Bound.m = 1e9;
                    v2Bound.M = 1e9;
                    u2qBound.m = 1.0;
                    u2qBound.M = 1.0;
                }
            }

            if (u2qBound.m * u2qBound.M < 0)
            {
                BoundingValue inverseU2 = k2.FBound(u2p);
                BoundingValue inverseV2 = k2.FBound(v2p);
                if ((u2pBound.m * u2pBound.M > 0 && inverseU2.M < 1) || ((v2pBound.m * v2pBound.M) > 0 && inverseV2.M < 1))
                {
                    u2Bound.m = 1e9;
                    u2Bound.M = 1e9;
                    v2Bound.m = 1e9;
                    v2Bound.M = 1e9;
                    u2qBound.m = 1.0;
                    u2qBound.M = 1.0;
                }
            }

            BoundingValue s0Bound = s0.Bound();
            BoundingValue s1Bound = s1.Bound();
            BoundingValue s2Bound = s2.Bound();
            double tolerance = options.tolerance;

            possiblyBadU2 = u2qBound.m * u2qBound.M > 0 &&
                            (u2Bound.m < -tolerance || u2Bound.M > 1 + tolerance || v2Bound.M < -tolerance || v2Bound.m > 1 + tolerance);
            badU = u2qBound.m * u2qBound.M > 0 && (u2Bound.M < 0 || u2Bound.m > 1 || v2Bound.M < 0 || v2Bound.m > 1) || domain.um + domain.vm > 1;
            // (the refraction does not test s2)
            badS = s0Bound.M < 0 || s1Bound.M < 0 || (testsTriangleSide && s2Bound.M < 0);
            possiblyBadS = s0Bound.m < 0 || s1Bound.m < 0 || (testsTriangleSide && s2Bound.m < 0);
            possiblyBadU1 = domain.uM + domain.vM > 1 + tolerance;
            denominatorMin = u2qBound.m;
            denominatorMax = u2qBound.M;
            receiverDomain = new BounderDomain(u2Bound.m, u2Bound.M, v2Bound.m, v2Bound.M);
        }

        // (irradiance_explicit) The irradiance over the intensity is Jp / Jq up to the factors that the caller has: Jq is the Jacobian of the position on
        // the receiver by the point of the triangle (its numerator) times the squared distance to the light, Jp the fourth power of the denominator k2
        protected static void IrradianceExplicit(BounderDomain domain, BernsteinPolynomial u2p, BernsteinPolynomial v2p, BernsteinPolynomial k2,
                                              BernsteinPolynomial C, out BernsteinPolynomial Jp, out BernsteinPolynomial Jq)
        {
            double uScale = 1 / (domain.uM - domain.um);
            double vScale = 1 / (domain.vM - domain.vm);

            BernsteinPolynomial u2pDu = u2p.Du().ScalarMul(uScale);
            BernsteinPolynomial v2pDu = v2p.Du().ScalarMul(uScale);
            BernsteinPolynomial k2Du = k2.Du().ScalarMul(uScale);
            BernsteinPolynomial u2pDv = u2p.Dv().ScalarMul(vScale);
            BernsteinPolynomial v2pDv = v2p.Dv().ScalarMul(vScale);
            BernsteinPolynomial k2Dv = k2.Dv().ScalarMul(vScale);

            BernsteinPolynomial u2u1p = u2pDu * k2 - k2Du * u2p;
            BernsteinPolynomial u2v1p = u2pDv * k2 - k2Dv * u2p;
            BernsteinPolynomial v2u1p = v2pDu * k2 - k2Du * v2p;
            BernsteinPolynomial v2v1p = v2pDv * k2 - k2Dv * v2p;

            BernsteinPolynomial denominator = k2 * k2;

            BernsteinPolynomial fq = u2u1p * v2v1p;
            BernsteinPolynomial fq1 = u2v1p * v2u1p;
            fq = fq - fq1;

            Jq = fq * C;
            Jp = denominator * denominator;
        }


        // The part `node` of the triangle: left where it sends no light to the receiver, cut in four where its bounds are too loose, and otherwise
        // written into the cells of its box of the receiver with the bound of its irradiance (bound_bfs)
        protected virtual void BoundBfs(TriangleSequence sequence, BounderDomain node)
        {
            // The positional stage
            Rational(sequence, node, false, out BernsteinPolynomial u2p, out BernsteinPolynomial v2p, out BernsteinPolynomial k2,
                     out BernsteinPolynomial C, out BernsteinPolynomial s0, out BernsteinPolynomial s1, out BernsteinPolynomial s2);

            PositionalCheck(node, u2p, v2p, k2, s0, s1, s2, out bool badU, out bool badS, out bool possiblyBadU1, out bool possiblyBadU2,
                            out bool possiblyBadS, out double denominatorMin, out double denominatorMax, out BounderDomain receiverDomain);

            double answer = PositionalAnswer(node, badU, badS, possiblyBadU1, possiblyBadU2, possiblyBadS, denominatorMin, denominatorMax, ref receiverDomain,
                                             out bool left);
            if (left)
            {
                return;
            }

            // The irradiance stage
            if (answer >= 0)
            {
                if (rationalForIrradiance)
                {
                    // (the refraction: the rational functions again, with the fit of the square root that suits the derivatives)
                    Rational(sequence, node, true, out u2p, out v2p, out k2, out C, out s0, out s1, out s2);
                }
                IrradianceExplicit(node, u2p, v2p, k2, C, out BernsteinPolynomial Jp, out BernsteinPolynomial Jq);
                answer = IrradianceAnswer(sequence, node, receiverDomain, Jq.Bound(), Jp.FBound(Jq));
            }
            Finish(node, receiverDomain, answer);
        }

        // What the positional stage says: the part is left (`left`), must be cut (-1), or goes on to the irradiance (0)
        protected double PositionalAnswer(BounderDomain node, bool badU, bool badS, bool possiblyBadU1, bool possiblyBadU2, bool possiblyBadS,
                                          double denominatorMin, double denominatorMax, ref BounderDomain receiverDomain, out bool left)
        {
            double answer = 0.0;
            double u1m = node.um, u1M = node.uM, v1m = node.vm, v1M = node.vM;
            if ((u1M - u1m) * (v1M - v1m) < 1e-4)
            {
                possiblyBadS = false;
            }
            left = badU || badS;
            if (left)
            {
                return answer;
            }
            if (possiblyBadS || possiblyBadU1 || possiblyBadU2 || denominatorMin * denominatorMax < 0)
            {
                answer = -1;
                if (u1M - u1m < options.minimumWidth)
                {
                    answer = 0;
                    if (denominatorMin * denominatorMax < 0)
                    {
                        receiverDomain.um = 0;
                        receiverDomain.uM = 1;
                        receiverDomain.vm = 0;
                        receiverDomain.vM = 1;
                    }
                }
            }
            return answer;
        }

        // The bound of the irradiance of the part from the bounds of Jq and of Jp / Jq, or -1 where the part must be cut
        protected double IrradianceAnswer(TriangleSequence sequence, BounderDomain node, BounderDomain receiverDomain, BoundingValue irradianceDenominator,
                                          BoundingValue irradiance)
        {
            BoundVector PL = sequence.pL;
            BoundVector P10 = sequence.p10, P11 = sequence.p11, P12 = sequence.p12;
            BoundVector P21 = sequence.p21, P22 = sequence.p22;
            double u1m = node.um, u1M = node.uM;
            double receiverArea = (receiverDomain.uM - receiverDomain.um) * (receiverDomain.vM - receiverDomain.vm);
            PointTriangleDistRange(PL, P10, P11, P12, node, out double rm, out double rM);
            double h = Math.Abs(P11.Cross(P12).Normalized().Dot(P10 - PL));
            double areaRatio = P11.Cross(P12).Norm() / P21.Cross(P22).Norm();
            double fqm = irradianceDenominator.m, fqM = irradianceDenominator.M, fm = irradiance.m, fM = irradiance.M;
            double absoluteMin = Math.Min(Math.Abs(fm), Math.Abs(fM));
            if (fm * fM < 0)
            {
                absoluteMin = 0.0;
            }
            double absoluteMax = Math.Max(Math.Abs(fm), Math.Abs(fM));
            double valueMax = absoluteMax * h / rm * areaRatio;
            double valueMin = absoluteMin * h / rM * areaRatio;
            valueMin = Math.Max(options.irradianceMin, valueMin);
            valueMax = Math.Min(options.irradianceMax, valueMax);

            if (fqm * fqM < 0)
            {
                valueMax = options.irradianceMax;
            }
            bool badApproximation = valueMax / valueMin > options.approximationRatio;
            if (badApproximation && receiverArea > options.infiniteAreaTolerance && queue.Count < options.maximumSubdivision &&
                u1M - u1m >= options.minimumWidth)
            {
                return -1;
            }
            return valueMax;
        }

        // The part is cut in four (a negative answer) or written into the cells
        protected void Finish(BounderDomain node, BounderDomain receiverDomain, double answer)
        {
            double u1m = node.um, u1M = node.uM, v1m = node.vm, v1M = node.vM;
            if (answer < 0)
            {
                double midU1 = (u1m + u1M) * 0.5, midV1 = (v1m + v1M) * 0.5;
                queue.Add(new BounderDomain(u1m, midU1, v1m, midV1));
                queue.Add(new BounderDomain(midU1, u1M, v1m, midV1));
                queue.Add(new BounderDomain(u1m, midU1, midV1, v1M));
                queue.Add(new BounderDomain(midU1, u1M, midV1, v1M));
            }
            else
            {
                Splat(receiverDomain, answer);
            }
        }

        public void ComputeBound3d(TriangleSequence sequence, BounderDomain domain)
        {
            if (domain.uM - domain.um <= 0 || domain.vM - domain.vm <= 0)
            {
                return;
            }
            queue.Add(domain);
            while (queue.Count > queueHead)
            {
                BounderDomain current = queue[queueHead];
                BoundBfs(sequence, current);
                queueHead += 1;
            }
            Flush();
        }

        // The bound `value` of the triangle goes into the cells that the box of the receiver touches
        protected void Splat(BounderDomain domain, double value)
        {
            if (domain.um > 1 || domain.uM < 0 || domain.vm > 1 || domain.vM < 0 || value == 0)
            {
                return;
            }
            int res = options.resolution;
            int a = Math.Max(0, Math.Min(res, (int)(Math.Max(0.0, domain.vm) * res)));
            int b = Math.Max(0, Math.Min(res, (int)(Math.Min(1.0, domain.vM) * res) + 1));
            int c = Math.Max(0, Math.Min(res, (int)(Math.Max(0.0, domain.um) * res)));
            int d = Math.Max(0, Math.Min(res, (int)(Math.Min(1.0, domain.uM) * res) + 1));
            for (int i = a; i < b; ++i)
            {
                for (int j = c; j < d; ++j)
                {
                    // (the greatest bound of the triangle in the cell; the cells get them when the triangle is done, so that the triangles can be
                    // bounded side by side)
                    int index = i * res + j;
                    if (!own.TryGetValue(index, out double known) || known < value)
                    {
                        own[index] = value;
                    }
                }
            }
        }

        // The bounds of this triangle in the cells that it reaches
        readonly Dictionary<int, double> own = new Dictionary<int, double>();

        void Flush()
        {
            int res = options.resolution;
            lock (cells)
            {
                foreach (KeyValuePair<int, double> entry in own)
                {
                    int i = entry.Key / res, j = entry.Key % res;
                    List<BoundEntry> cell = cells[i, j];
                    if (cell == null)
                    {
                        cell = new List<BoundEntry>();
                        cells[i, j] = cell;
                    }
                    cell.Add(new BoundEntry(entry.Value, triangleId));
                }
            }
            own.Clear();
        }

        // The point where the ray from `o` along `d` meets the plane of the corner p0 and the edges p1 and p2, in the parameters of the edges; (-1, -1)
        // where it is outside the triangle (intersect3d of utils.h, without its options)
        protected static void Intersect3d(BoundVector o, BoundVector d, BoundVector p0, BoundVector p1, BoundVector p2, out double u, out double v)
        {
            u = d.Cross(p2).Dot(o - p0);
            v = (o - p0).Cross(p1).Dot(d);
            double k = d.Cross(p2).Dot(p1);
            u /= k;
            v /= k;
            if (u < 0 || v < 0 || u > 1 || v > 1 || u + v > 1)
            {
                u = -1.0;
                v = -1.0;
            }
        }

        // The least and the greatest distance of the light to the part of the triangle (point_triangle_dist_range of utils.h: the corners of the part and
        // the foot of the light on the plane, brought into the part)
        protected static void PointTriangleDistRange(BoundVector pL, BoundVector p10, BoundVector p11, BoundVector p12, BounderDomain domain, out double rm,
                                                     out double rM)
        {
            rm = 1e19;
            rM = 0;
            double u1m = domain.um, u1M = domain.uM, v1m = domain.vm, v1M = domain.vM;
            BoundVector point = p10 + p11 * u1m + p12 * v1m;
            double r = (point - pL).Norm();
            rm = Math.Min(rm, r);
            rM = Math.Max(rM, r);
            point = p10 + p11 * u1m + p12 * v1M;
            r = (point - pL).Norm();
            rm = Math.Min(rm, r);
            rM = Math.Max(rM, r);
            point = p10 + p11 * u1M + p12 * v1m;
            r = (point - pL).Norm();
            rm = Math.Min(rm, r);
            rM = Math.Max(rM, r);
            point = p10 + p11 * u1M + p12 * v1M;
            r = (point - pL).Norm();
            rm = Math.Min(rm, r);
            rM = Math.Max(rM, r);
            Intersect3d(pL, p11.Cross(p12), p10, p11, p12, out double u, out double v);
            if (u != -1.0)
            {
                u = Math.Max(u1m, Math.Min(u1M, u));
                v = Math.Max(v1m, Math.Min(v1M, v));
                point = p10 + p11 * u + p12 * v;
                r = (point - pL).Norm();
                rm = Math.Min(rm, r);
                rM = Math.Max(rM, r);
            }
        }
    }

    // The bounds of one specular reflection (ReflectionBounder of reflection_bounder.h)
    public sealed class ReflectionBounder : BernsteinBounder
    {
        public ReflectionBounder(BernsteinBoundOptions options, int triangleId, List<BoundEntry>[,] cells)
            : base(options, triangleId, cells)
        {
        }

        protected override void Rational(TriangleSequence sequence, BounderDomain domain, bool approximateDerivative, out BernsteinPolynomial u2p,
                                         out BernsteinPolynomial v2p, out BernsteinPolynomial k2, out BernsteinPolynomial C, out BernsteinPolynomial s0,
                                         out BernsteinPolynomial s1, out BernsteinPolynomial s2)
        {
            GetRationalSingleReflection(sequence, domain, out u2p, out v2p, out k2, out C, out s0, out s1, out s2);
        }

        // The rational functions of the part `domain` of the triangle, with the parameters of the part brought to the unit square
        // (get_rational_single_reflection): the position on the receiver is (u2p / k2, v2p / k2), C is the squared distance to the light, and a
        // valid path has s0, s1 and s2 positive (the light in front of the normal, the reflected ray towards the receiver, the two sides of the
        // triangle consistent)
        public static void GetRationalSingleReflection(TriangleSequence sequence, BounderDomain domain, out BernsteinPolynomial u2p, out BernsteinPolynomial v2p,
                                                       out BernsteinPolynomial k2, out BernsteinPolynomial C, out BernsteinPolynomial s0,
                                                       out BernsteinPolynomial s1, out BernsteinPolynomial s2)
        {
            double u1m = domain.um;
            double u1M = domain.uM;
            double v1m = domain.vm;
            double v1M = domain.vM;

            BoundVector p10Part = sequence.p10 + sequence.p11 * u1m + sequence.p12 * v1m;
            BoundVector p11Part = sequence.p11 * (u1M - u1m);
            BoundVector p12Part = sequence.p12 * (v1M - v1m);
            BoundVector n10Part = sequence.n10 + sequence.n11 * u1m + sequence.n12 * v1m;
            BoundVector n11Part = sequence.n11 * (u1M - u1m);
            BoundVector n12Part = sequence.n12 * (v1M - v1m);

            BernsteinPolynomial u = BernsteinPolynomial.U();
            BernsteinPolynomial v = BernsteinPolynomial.V();
            BernsteinPolynomial3 pL = new BernsteinPolynomial3(sequence.pL);
            BernsteinPolynomial3 p10 = new BernsteinPolynomial3(p10Part);
            BernsteinPolynomial3 p11 = new BernsteinPolynomial3(p11Part);
            BernsteinPolynomial3 p12 = new BernsteinPolynomial3(p12Part);
            BernsteinPolynomial3 n10 = new BernsteinPolynomial3(n10Part);
            BernsteinPolynomial3 n11 = new BernsteinPolynomial3(n11Part);
            BernsteinPolynomial3 n12 = new BernsteinPolynomial3(n12Part);
            BernsteinPolynomial3 p20 = new BernsteinPolynomial3(sequence.p20);
            BernsteinPolynomial3 p21 = new BernsteinPolynomial3(sequence.p21);
            BernsteinPolynomial3 p22 = new BernsteinPolynomial3(sequence.p22);

            BernsteinPolynomial3 x1 = p10 + p11 * u + p12 * v;
            BernsteinPolynomial3 n1 = n10 + n11 * u + n12 * v;
            BernsteinPolynomial3 d0 = x1 - pL;
            // (the reflected direction, times the squared length of the normal)
            BernsteinPolynomial3 d1 = d0 * n1.Dot(n1) - n1 * n1.Dot(d0) - n1 * n1.Dot(d0);

            u2p = d1.Cross(p22).Dot(x1 - p20);
            v2p = (x1 - p20).Cross(p21).Dot(d1);
            k2 = d1.Cross(p22).Dot(p21);
            C = d0.Dot(d0);

            BernsteinPolynomial minusOne = new BernsteinPolynomial(-1.0);
            s0 = n1.Dot(d0) * minusOne;
            s1 = (x1 - p20).Cross(p21).Dot(p22) * k2;
            s2 = p11.Cross(p12).Dot(d0) * p11.Cross(p12).Dot(n1) * minusOne;
        }

    }

    // The bounds of one specular refraction (RefractionBounder2d of refraction_bounder_2d.h, the one that the authors' integrator uses by default). The
    // refracted direction has a square root (of `beta`, the squared cosine of the refracted ray times the squared lengths); it is replaced by a straight
    // line fitted over the range of beta of the part, so that the direction is a polynomial. The fit has an error that this variant does not carry into
    // the bounds: they are those of the fitted direction, which nears the true one as the parts get small.
    public sealed class RefractionBounder2d : BernsteinBounder
    {
        // (eta_VAL) the relative index of the refraction as the light enters: sin(refracted) = eta sin(incident)
        readonly double eta;
        // (beta_MIN)
        const double BetaMin = 1e-9;

        public RefractionBounder2d(BernsteinBoundOptions options, int triangleId, List<BoundEntry>[,] cells, double eta)
            : base(options, triangleId, cells)
        {
            this.eta = eta;
            testsTriangleSide = false;
            rationalForIrradiance = true;
        }

        // (compute_easy_approx_for_sqrt) The line a x + b for the square root over [l, r] that the derivatives use
        static void EasyApproximationForSqrt(double l, double r, out double a, out double b)
        {
            a = (1 / Math.Sqrt(l) + 1 / Math.Sqrt(r)) / 4;
            double mid = l;
            b = Math.Sqrt(mid) - a * mid;
        }

        // (compute_line_approx_for_sqrt) The line a x + b for the square root over [l, r]: the chord, raised by half of its greatest error
        static void LineApproximationForSqrt(double l, double r, out double a, out double b)
        {
            a = Math.Sqrt(r) - Math.Sqrt(l);
            a /= (r - l);
            b = Math.Sqrt(l) - a * l;
            double xm = 1.0 / (4.0 * a * a);
            double delta = 0.5 * (Math.Sqrt(xm) - a * xm - b);
            b += delta;
        }

        protected override void Rational(TriangleSequence sequence, BounderDomain domain, bool approximateDerivative, out BernsteinPolynomial u2p,
                                         out BernsteinPolynomial v2p, out BernsteinPolynomial k2, out BernsteinPolynomial C, out BernsteinPolynomial s0,
                                         out BernsteinPolynomial s1, out BernsteinPolynomial s2)
        {
            double u1m = domain.um;
            double u1M = domain.uM;
            double v1m = domain.vm;
            double v1M = domain.vM;

            BoundVector p10Part = sequence.p10 + sequence.p11 * u1m + sequence.p12 * v1m;
            BoundVector p11Part = sequence.p11 * (u1M - u1m);
            BoundVector p12Part = sequence.p12 * (v1M - v1m);
            BoundVector n10Part = sequence.n10 + sequence.n11 * u1m + sequence.n12 * v1m;
            BoundVector n11Part = sequence.n11 * (u1M - u1m);
            BoundVector n12Part = sequence.n12 * (v1M - v1m);

            BernsteinPolynomial u = BernsteinPolynomial.U();
            BernsteinPolynomial v = BernsteinPolynomial.V();
            BernsteinPolynomial3 pL = new BernsteinPolynomial3(sequence.pL);
            BernsteinPolynomial3 p10 = new BernsteinPolynomial3(p10Part);
            BernsteinPolynomial3 p11 = new BernsteinPolynomial3(p11Part);
            BernsteinPolynomial3 p12 = new BernsteinPolynomial3(p12Part);
            BernsteinPolynomial3 n10 = new BernsteinPolynomial3(n10Part);
            BernsteinPolynomial3 n11 = new BernsteinPolynomial3(n11Part);
            BernsteinPolynomial3 n12 = new BernsteinPolynomial3(n12Part);
            BernsteinPolynomial3 p20 = new BernsteinPolynomial3(sequence.p20);
            BernsteinPolynomial3 p21 = new BernsteinPolynomial3(sequence.p21);
            BernsteinPolynomial3 p22 = new BernsteinPolynomial3(sequence.p22);
            BernsteinPolynomial etaPolynomial = new BernsteinPolynomial(eta);

            BernsteinPolynomial3 x1 = p10 + p11 * u + p12 * v;
            BernsteinPolynomial3 n1 = n10 + n11 * u + n12 * v;
            BernsteinPolynomial3 d0 = x1 - pL;
            BernsteinPolynomial beta = n1.Dot(n1) * d0.Dot(d0) - (n1.Dot(n1) * d0.Dot(d0) - n1.Dot(d0) * n1.Dot(d0)) * etaPolynomial * etaPolynomial;
            BoundingValue betaBound = beta.Bound();
            betaBound.m = Math.Max(betaBound.m, approximateDerivative ? BetaMin * 0.5 : 0);
            betaBound.M = Math.Max(betaBound.M, BetaMin * 0.99);
            double a1n, a0n;
            if (approximateDerivative)
            {
                EasyApproximationForSqrt(betaBound.m, betaBound.M, out a1n, out a0n);
            }
            else
            {
                LineApproximationForSqrt(betaBound.m, betaBound.M, out a1n, out a0n);
            }
            BernsteinPolynomial a1 = new BernsteinPolynomial(a1n);
            BernsteinPolynomial a0 = new BernsteinPolynomial(a0n);
            BernsteinPolynomial sqrtBeta = a1 * beta + a0;
            BernsteinPolynomial3 d1 = (d0 * n1.Dot(n1) - n1 * n1.Dot(d0)) * etaPolynomial - n1 * sqrtBeta;

            u2p = d1.Cross(p22).Dot(x1 - p20);
            v2p = (x1 - p20).Cross(p21).Dot(d1);
            k2 = d1.Cross(p22).Dot(p21);
            C = d0.Dot(d0);

            BernsteinPolynomial minusOne = new BernsteinPolynomial(-1.0);
            s0 = n1.Dot(d0) * minusOne;
            s1 = (x1 - p20).Cross(p21).Dot(p22) * k2;
            s2 = p11.Cross(p12).Dot(d0) * p11.Cross(p12).Dot(n1) * minusOne;
        }
    }

    // The sampling of the triangles of one cell (BoundedSampler of distr.h): the triangle i is taken with the probability min(1, a_i / slope), the
    // slope being the least for which the variance of the estimate stays below a target. The probabilities are packed into bins of a sum of at most 1,
    // and one random number per bin takes at most one of its triangles.
    public sealed class BoundedSampler
    {
        // (a, s, id of the authors' code: the bounds in rising order, their running sums, the triangles)
        float[] bounds;
        float[] prefix;
        int[] ids;
        // (b: the bins, each the running sums of its probabilities from 0; bt: the sum of each bin)
        readonly List<float[]> bins = new List<float[]>();
        readonly List<float> binTotals = new List<float>();
        public float slope;

        public int Count
        {
            get
            {
                return ids == null ? 0 : ids.Length;
            }
        }

        public void Init(List<float> h, List<int> triangles)
        {
            List<KeyValuePair<float, int>> sorted = new List<KeyValuePair<float, int>>();
            for (int i = 0; i < h.Count; ++i)
            {
                if (h[i] > 0)
                {
                    sorted.Add(new KeyValuePair<float, int>(h[i], i));
                }
            }
            sorted.Sort((KeyValuePair<float, int> left, KeyValuePair<float, int> right) =>
            {
                int byBound = left.Key.CompareTo(right.Key);
                return byBound != 0 ? byBound : left.Value.CompareTo(right.Value);
            });
            int n = sorted.Count;
            if (n == 0)
            {
                return;
            }
            bounds = new float[n];
            ids = new int[n];
            prefix = new float[n];
            for (int i = 0; i < n; ++i)
            {
                bounds[i] = sorted[i].Key;
                ids[i] = triangles[sorted[i].Value];
            }
            prefix[0] = bounds[0];
            for (int i = 1; i < n; ++i)
            {
                prefix[i] = prefix[i - 1] + bounds[i];
            }
        }

        // (determine_slope) The slope for an expected number of samples
        float DetermineSlope(float expectedSamples)
        {
            int n = bounds.Length;
            int l = 0, r = n;
            while (l < r)
            {
                int m = (l + r) / 2;
                if (1.0f * prefix[m] / (bounds[m] + 1e-9) < expectedSamples + m - n + 1)
                {
                    r = m;
                }
                else
                {
                    l = m + 1;
                }
            }
            if (l == 0)
            {
                return 1e-9f;
            }
            if (l == n)
            {
                return (float)((prefix[l - 1] + 1e-9) / expectedSamples);
            }
            return (float)((prefix[l - 1] + 1e-9) / (expectedSamples + l - n));
        }

        // (deterine_slope_var) The greatest slope whose variance is not above `expectedVariance` (by bisection)
        float DetermineSlopeVariance(float expectedVariance, bool useMaximumVariance)
        {
            int n = bounds.Length;
            float l = 0, r = 1e9f;
            while (r - l > 1e-5)
            {
                float mid = (l + r) / 2;
                float variance = 0;
                for (int i = 0; i < n; ++i)
                {
                    float p = Math.Min(1.0f, bounds[i] / mid);
                    if (useMaximumVariance)
                    {
                        variance += (float)(bounds[i] * bounds[i] * Math.Max(p < 1 ? 1.0 : 0.0, (1.0 / p - 1) * (1.0 / p - 1)));
                    }
                    else
                    {
                        variance += (float)(bounds[i] * bounds[i] * (1.0 / p - 1));
                    }
                }
                if (variance > expectedVariance)
                {
                    r = mid;
                }
                else
                {
                    l = mid;
                }
            }
            return l;
        }

        // (prepare_p) The probabilities, from the target of the variance (or a forced slope 1 / gamma, or a forced number of samples), packed into bins
        public void PrepareP(float expectedVariance, float forceGamma, int forceSample, bool useMaximumVariance)
        {
            if (bounds == null || bounds.Length == 0)
            {
                return;
            }
            if (forceGamma > 0)
            {
                slope = 1.0f / forceGamma;
            }
            else if (forceSample == 0)
            {
                slope = DetermineSlopeVariance(expectedVariance, useMaximumVariance);
            }
            else
            {
                slope = DetermineSlope(forceSample);
            }
            float[] p = new float[bounds.Length];
            for (int i = 0; i < bounds.Length; ++i)
            {
                p[i] = Math.Min(1.0f, Math.Max(1e-15f, bounds[i] / slope));
            }
            BinPacking(p);
            bounds = null;
            prefix = null;
        }

        void BinPacking(float[] p)
        {
            List<float> current = new List<float>();
            float sum = 0;
            for (int i = 0; i < p.Length; ++i)
            {
                if (sum + p[i] <= 1)
                {
                    sum += p[i];
                    current.Add(p[i]);
                }
                else
                {
                    CloseBin(current, sum);
                    current = new List<float>();
                    sum = 0;
                    --i;
                }
            }
            if (current.Count > 0)
            {
                CloseBin(current, sum);
            }
        }

        void CloseBin(List<float> probabilities, float sum)
        {
            binTotals.Add(sum);
            float[] starts = new float[probabilities.Count];
            float running = 0;
            for (int j = 0; j < probabilities.Count; ++j)
            {
                starts[j] = running;
                running += probabilities[j];
            }
            bins.Add(starts);
        }

        // (sample) The triangles taken, each with its probability
        public void Sample(Func<float> random, List<KeyValuePair<int, float>> result)
        {
            int count = 0;
            for (int i = 0; i < bins.Count; ++i)
            {
                float[] x = bins[i];
                float r = random();
                if (r < binTotals[i])
                {
                    // (the last start that is below r: lower_bound less one)
                    int z = LowerBound(x, r) - 1;
                    if (z < 0)
                    {
                        z = 0;
                    }
                    int position = z + count;
                    float pdf = z + 1 == x.Length ? binTotals[i] - x[x.Length - 1] : x[z + 1] - x[z];
                    result.Add(new KeyValuePair<int, float>(ids[position], pdf));
                }
                count += x.Length;
            }
        }

        static int LowerBound(float[] x, float value)
        {
            int low = 0, high = x.Length;
            while (low < high)
            {
                int middle = (low + high) / 2;
                if (x[middle] < value)
                {
                    low = middle + 1;
                }
                else
                {
                    high = middle;
                }
            }
            return low;
        }

        // The probability with which the triangle is taken (not in the authors' code: for the tests and for the weights of the other strategies); 0 where
        // the cell does not have it
        public float Probability(int triangle)
        {
            int count = 0;
            for (int i = 0; i < bins.Count; ++i)
            {
                float[] x = bins[i];
                for (int z = 0; z < x.Length; ++z)
                {
                    if (ids[count + z] == triangle)
                    {
                        return z + 1 == x.Length ? binTotals[i] - x[x.Length - 1] : x[z + 1] - x[z];
                    }
                }
                count += x.Length;
            }
            return 0;
        }
    }

    // The bounds of a mesh for one light and one receiver, and the samplers of the cells (run_bounder of bounder.h and SpecularDistribution of distr.h)
    public sealed class SpecularDistribution
    {
        public readonly BernsteinBoundOptions options;
        // (g_distr_min, g_distr_max, g_spec_var, g_force_gamma, g_force_sample, g_use_max_var)
        public float distributionMin = 1e-2f;
        public float distributionMax = 1e+2f;
        public float specularVariance = 1e-2f;
        public float forceGamma = 0;
        public int forceSample = 0;
        public bool useMaximumVariance = true;
        // The entries of the cells before the samplers are made: [the index along v2][the index along u2]
        public List<BoundEntry>[,] cells;
        BoundedSampler[,] samplers;

        public SpecularDistribution(BernsteinBoundOptions options)
        {
            this.options = options;
        }

        // The bounds of the reflection of the light at `light` off every triangle (the corners `positions` and the normals `normals`, three per
        // triangle) onto the receiver of the corner `receiverOrigin` and the edges `receiverU` and `receiverV`
        public void BoundReflection(BoundVector light, BoundVector[] positions, BoundVector[] normals, BoundVector receiverOrigin, BoundVector receiverU,
                                    BoundVector receiverV)
        {
            int res = options.resolution;
            cells = new List<BoundEntry>[res, res];
            BounderDomain whole = new BounderDomain(0.0, 1.0, 0.0, 1.0);
            int triangles = positions.Length / 3;
            System.Threading.Tasks.Parallel.For(0, triangles, (int k) =>
            {
                BoundVector p10 = positions[3 * k], p11 = positions[3 * k + 1] - positions[3 * k], p12 = positions[3 * k + 2] - positions[3 * k];
                BoundVector n10 = normals[3 * k], n11 = normals[3 * k + 1] - normals[3 * k], n12 = normals[3 * k + 2] - normals[3 * k];
                TriangleSequence sequence = new TriangleSequence(light, p10, p11, p12, n10, n11, n12, receiverOrigin, receiverU, receiverV);
                ReflectionBounder bounder = new ReflectionBounder(options, k, cells);
                bounder.ComputeBound3d(sequence, whole);
            });
        }

        // The same for the refraction into a medium of the relative index `eta` (sin(refracted) = eta sin(incident): 1 / 1.5 for light that enters glass)
        // `twoVariables`: the authors' default variant, without the error of the square root (RefractionBounder2d); otherwise the variant that carries it
        // and holds all the light (RefractionBounder, bernsteinbounds4.cs)
        public void BoundRefraction(BoundVector light, BoundVector[] positions, BoundVector[] normals, BoundVector receiverOrigin, BoundVector receiverU,
                                    BoundVector receiverV, double eta, bool twoVariables)
        {
            int res = options.resolution;
            cells = new List<BoundEntry>[res, res];
            BounderDomain whole = new BounderDomain(0.0, 1.0, 0.0, 1.0);
            int triangles = positions.Length / 3;
            System.Threading.Tasks.Parallel.For(0, triangles, (int k) =>
            {
                BoundVector p10 = positions[3 * k], p11 = positions[3 * k + 1] - positions[3 * k], p12 = positions[3 * k + 2] - positions[3 * k];
                BoundVector n10 = normals[3 * k], n11 = normals[3 * k + 1] - normals[3 * k], n12 = normals[3 * k + 2] - normals[3 * k];
                TriangleSequence sequence = new TriangleSequence(light, p10, p11, p12, n10, n11, n12, receiverOrigin, receiverU, receiverV);
                BernsteinBounder bounder = twoVariables ? new RefractionBounder2d(options, k, cells, eta) : new RefractionBounder(options, k, cells, eta);
                bounder.ComputeBound3d(sequence, whole);
            });
        }

        // The samplers of the cells from their entries (the end of SpecularDistribution::load)
        public void Prepare()
        {
            int res = options.resolution;
            samplers = new BoundedSampler[res, res];
            for (int i = 0; i < res; ++i)
            {
                for (int j = 0; j < res; ++j)
                {
                    BoundedSampler sampler = new BoundedSampler();
                    samplers[i, j] = sampler;
                    List<BoundEntry> cell = cells[i, j];
                    if (cell == null)
                    {
                        continue;
                    }
                    List<float> a = new List<float>(cell.Count);
                    List<int> triangles = new List<int>(cell.Count);
                    for (int n = 0; n < cell.Count; ++n)
                    {
                        a.Add((float)Math.Max(distributionMin, Math.Min(distributionMax, cell[n].bound * 1.0)));
                        triangles.Add(cell[n].triangle);
                    }
                    sampler.Init(a, triangles);
                    sampler.PrepareP(specularVariance, forceGamma, forceSample, useMaximumVariance);
                }
            }
        }

        // The sampler of the cell of the point (u, v) of the receiver
        public BoundedSampler SamplerAt(float u, float v)
        {
            int res = options.resolution;
            int i = Math.Min(res - 1, Math.Max(0, (int)(v * res)));
            int j = Math.Min(res - 1, Math.Max(0, (int)(u * res)));
            return samplers[i, j];
        }

        // (SpecularDistribution::sample) The triangles taken at the point (u, v) of the receiver, each with its probability
        public void Sample(float u, float v, Func<float> random, List<KeyValuePair<int, float>> result)
        {
            SamplerAt(u, v).Sample(random, result);
        }
    }
}
