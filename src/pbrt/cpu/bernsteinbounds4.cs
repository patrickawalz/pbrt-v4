// (not in pbrt-v4) bernsteinbounds4.cs
//
// The bounds of one specular refraction that hold all the light (RefractionBounder of the authors' refraction_bounder.h, with the polynomials of four
// variables of polynomial4.h): bernsteinbounds.cs has the variant of two variables, which the authors' integrator uses by default and which replaces the
// square root of the refracted direction by a straight line without its error.
//
// Here the error is a variable of its own. Over the range [l, r] of beta in a part of the triangle,
//   for the position:    sqrt(beta) = a1 beta + a0 + xi,                   xi in [-delta, delta]            (the chord raised by half its error)
//   for the derivatives: sqrt(beta) = a1 beta + a0 + xi (beta - l) + zeta,  xi in [-delta, delta], zeta in [0, delta1]
// (in the second the slope a1 + xi is the derivative of the square root, between 1 / (2 sqrt(r)) and 1 / (2 sqrt(l)), and zeta is what the value
// lacks). xi and zeta are written as polynomials of two more variables y and x in [0, 1], and the bounds are those of the Bernstein coefficients
// over all four variables: every square root that the part has is inside them.

using System;
using System.Collections.Generic;

namespace pbrt
{
    // A polynomial of the variables x, y, u, v (BVP_4D<x_Size, y_Size, uv_Size>): parts[i, j] is the coefficient of x^i y^j, a polynomial of u and v
    public sealed class BernsteinPolynomial4 : IBoundPolynomial<BernsteinPolynomial4>
    {
        public readonly int sizeX, sizeY;
        public readonly BernsteinPolynomial[,] parts;

        public BernsteinPolynomial4(int sizeX, int sizeY)
        {
            this.sizeX = sizeX;
            this.sizeY = sizeY;
            parts = new BernsteinPolynomial[sizeX, sizeY];
        }

        public BernsteinPolynomial4(BernsteinPolynomial uv)
        {
            sizeX = 1;
            sizeY = 1;
            parts = new BernsteinPolynomial[1, 1];
            parts[0, 0] = uv;
        }

        public BernsteinPolynomial4(double constant)
            : this(new BernsteinPolynomial(constant))
        {
        }

        // c0 + c1 x and c0 + c1 y
        public static BernsteinPolynomial4 LinearX(double c0, double c1)
        {
            BernsteinPolynomial4 p = new BernsteinPolynomial4(2, 1);
            p.parts[0, 0] = new BernsteinPolynomial(c0);
            p.parts[1, 0] = new BernsteinPolynomial(c1);
            return p;
        }

        public static BernsteinPolynomial4 LinearY(double c0, double c1)
        {
            BernsteinPolynomial4 p = new BernsteinPolynomial4(1, 2);
            p.parts[0, 0] = new BernsteinPolynomial(c0);
            p.parts[0, 1] = new BernsteinPolynomial(c1);
            return p;
        }

        static readonly BernsteinPolynomial zero = new BernsteinPolynomial(0.0);

        BernsteinPolynomial At(int i, int j)
        {
            return i < sizeX && j < sizeY && parts[i, j] != null ? parts[i, j] : zero;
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

        public static BernsteinPolynomial4 operator +(BernsteinPolynomial4 a, BernsteinPolynomial4 b)
        {
            BernsteinPolynomial4 result = new BernsteinPolynomial4(Math.Max(a.sizeX, b.sizeX), Math.Max(a.sizeY, b.sizeY));
            for (int i = 0; i < result.sizeX; ++i)
            {
                for (int j = 0; j < result.sizeY; ++j)
                {
                    result.parts[i, j] = a.At(i, j) + b.At(i, j);
                }
            }
            return result;
        }

        public static BernsteinPolynomial4 operator -(BernsteinPolynomial4 a, BernsteinPolynomial4 b)
        {
            BernsteinPolynomial4 result = new BernsteinPolynomial4(Math.Max(a.sizeX, b.sizeX), Math.Max(a.sizeY, b.sizeY));
            for (int i = 0; i < result.sizeX; ++i)
            {
                for (int j = 0; j < result.sizeY; ++j)
                {
                    result.parts[i, j] = a.At(i, j) - b.At(i, j);
                }
            }
            return result;
        }

        public static BernsteinPolynomial4 operator *(BernsteinPolynomial4 a, BernsteinPolynomial4 b)
        {
            BernsteinPolynomial4 result = new BernsteinPolynomial4(a.sizeX + b.sizeX - 1, a.sizeY + b.sizeY - 1);
            for (int i = 0; i < a.sizeX; ++i)
            {
                for (int j = 0; j < a.sizeY; ++j)
                {
                    if (a.parts[i, j] == null)
                    {
                        continue;
                    }
                    for (int k = 0; k < b.sizeX; ++k)
                    {
                        for (int l = 0; l < b.sizeY; ++l)
                        {
                            if (b.parts[k, l] == null)
                            {
                                continue;
                            }
                            BernsteinPolynomial product = a.parts[i, j] * b.parts[k, l];
                            result.parts[i + k, j + l] = result.parts[i + k, j + l] == null ? product : result.parts[i + k, j + l] + product;
                        }
                    }
                }
            }
            return result;
        }

        public BernsteinPolynomial4 ScalarMul(double other)
        {
            BernsteinPolynomial4 result = new BernsteinPolynomial4(sizeX, sizeY);
            for (int i = 0; i < sizeX; ++i)
            {
                for (int j = 0; j < sizeY; ++j)
                {
                    result.parts[i, j] = At(i, j).ScalarMul(other);
                }
            }
            return result;
        }

        // The derivatives by u and by v
        public BernsteinPolynomial4 Du()
        {
            BernsteinPolynomial4 result = new BernsteinPolynomial4(sizeX, sizeY);
            for (int i = 0; i < sizeX; ++i)
            {
                for (int j = 0; j < sizeY; ++j)
                {
                    result.parts[i, j] = At(i, j).Du();
                }
            }
            return result;
        }

        public BernsteinPolynomial4 Dv()
        {
            BernsteinPolynomial4 result = new BernsteinPolynomial4(sizeX, sizeY);
            for (int i = 0; i < sizeX; ++i)
            {
                for (int j = 0; j < sizeY; ++j)
                {
                    result.parts[i, j] = At(i, j).Dv();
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

        // The coefficients in Bernstein's basis of the sizes given, over the unit box of the four variables (C2B3d of utils.h, for both of x and y)
        double[,,,] ToBernstein(int resultX, int resultY, int resultUv)
        {
            double[,,,] power = new double[resultX, resultY, resultUv, resultUv];
            for (int i = 0; i < sizeX; ++i)
            {
                for (int j = 0; j < sizeY; ++j)
                {
                    double[,] uv = At(i, j).BernsteinCoefficients(resultUv);
                    for (int a = 0; a < resultUv; ++a)
                    {
                        for (int b = 0; b < resultUv; ++b)
                        {
                            power[i, j, a, b] = uv[a, b];
                        }
                    }
                }
            }
            // along x
            double[,,,] alongX = new double[resultX, resultY, resultUv, resultUv];
            for (int i = 0; i < resultX; ++i)
            {
                for (int k = 0; k <= i; ++k)
                {
                    double factor = Binomial(i, k) / Binomial(resultX - 1, k);
                    for (int j = 0; j < resultY; ++j)
                    {
                        for (int a = 0; a < resultUv; ++a)
                        {
                            for (int b = 0; b < resultUv; ++b)
                            {
                                alongX[i, j, a, b] += factor * power[k, j, a, b];
                            }
                        }
                    }
                }
            }
            // along y
            double[,,,] result = new double[resultX, resultY, resultUv, resultUv];
            for (int j = 0; j < resultY; ++j)
            {
                for (int k = 0; k <= j; ++k)
                {
                    double factor = Binomial(j, k) / Binomial(resultY - 1, k);
                    for (int i = 0; i < resultX; ++i)
                    {
                        for (int a = 0; a < resultUv; ++a)
                        {
                            for (int b = 0; b < resultUv; ++b)
                            {
                                result[i, j, a, b] += factor * alongX[i, k, a, b];
                            }
                        }
                    }
                }
            }
            return result;
        }

        public BoundingValue Bound()
        {
            double[,,,] bernstein = ToBernstein(sizeX, sizeY, SizeUv);
            double maxValue = int.MinValue;
            double minValue = int.MaxValue;
            foreach (double c in bernstein)
            {
                if (c > maxValue)
                {
                    maxValue = c;
                }
                if (c < minValue)
                {
                    minValue = c;
                }
            }
            return new BoundingValue(minValue, maxValue);
        }

        public BoundingValue FBound(BernsteinPolynomial4 other)
        {
            int resultX = Math.Max(sizeX, other.sizeX);
            int resultY = Math.Max(sizeY, other.sizeY);
            int resultUv = Math.Max(SizeUv, other.SizeUv);
            double[,,,] bernstein = ToBernstein(resultX, resultY, resultUv);
            double[,,,] otherBernstein = other.ToBernstein(resultX, resultY, resultUv);
            double maxValue = int.MinValue;
            double minValue = int.MaxValue;
            for (int i = 0; i < resultX; ++i)
            {
                for (int j = 0; j < resultY; ++j)
                {
                    for (int a = 0; a < resultUv; ++a)
                    {
                        for (int b = 0; b < resultUv; ++b)
                        {
                            double value = bernstein[i, j, a, b] / otherBernstein[i, j, a, b];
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
            }
            return new BoundingValue(minValue, maxValue);
        }
    }

    // A vector of three such polynomials (BVP3_4D)
    public sealed class BernsteinPolynomial43
    {
        public readonly BernsteinPolynomial4 x, y, z;

        public BernsteinPolynomial43(BernsteinPolynomial4 x, BernsteinPolynomial4 y, BernsteinPolynomial4 z)
        {
            this.x = x;
            this.y = y;
            this.z = z;
        }

        public BernsteinPolynomial43(BernsteinPolynomial3 uv)
        {
            x = new BernsteinPolynomial4(uv.x);
            y = new BernsteinPolynomial4(uv.y);
            z = new BernsteinPolynomial4(uv.z);
        }

        public BernsteinPolynomial4 Dot(BernsteinPolynomial43 other)
        {
            return x * other.x + y * other.y + z * other.z;
        }

        public BernsteinPolynomial43 Cross(BernsteinPolynomial43 other)
        {
            return new BernsteinPolynomial43(y * other.z - z * other.y, z * other.x - x * other.z, x * other.y - y * other.x);
        }

        public static BernsteinPolynomial43 operator *(BernsteinPolynomial43 a, BernsteinPolynomial4 b)
        {
            return new BernsteinPolynomial43(a.x * b, a.y * b, a.z * b);
        }

        public static BernsteinPolynomial43 operator -(BernsteinPolynomial43 a, BernsteinPolynomial43 b)
        {
            return new BernsteinPolynomial43(a.x - b.x, a.y - b.y, a.z - b.z);
        }
    }

    // The bounds of one specular refraction that carry the error of the square root (RefractionBounder of refraction_bounder.h)
    public sealed class RefractionBounder : BernsteinBounder
    {
        // (eta_VAL) sin(refracted) = eta sin(incident)
        readonly double eta;
        // (beta_MIN)
        const double BetaMin = 1e-9;

        public RefractionBounder(BernsteinBoundOptions options, int triangleId, List<BoundEntry>[,] cells, double eta)
            : base(options, triangleId, cells)
        {
            this.eta = eta;
            testsTriangleSide = false;
        }

        protected override void Rational(TriangleSequence sequence, BounderDomain domain, bool approximateDerivative, out BernsteinPolynomial u2p,
                                         out BernsteinPolynomial v2p, out BernsteinPolynomial k2, out BernsteinPolynomial C, out BernsteinPolynomial s0,
                                         out BernsteinPolynomial s1, out BernsteinPolynomial s2)
        {
            // (the rational functions of this bounder are those of four variables, in BoundBfs)
            throw new InvalidOperationException();
        }

        protected override void BoundBfs(TriangleSequence sequence, BounderDomain node)
        {
            double u1m = node.um, u1M = node.uM, v1m = node.vm, v1M = node.vM;
            BoundVector p10Part = sequence.p10 + sequence.p11 * u1m + sequence.p12 * v1m;
            BoundVector p11Part = sequence.p11 * (u1M - u1m);
            BoundVector p12Part = sequence.p12 * (v1M - v1m);
            BoundVector n10Part = sequence.n10 + sequence.n11 * u1m + sequence.n12 * v1m;
            BoundVector n11Part = sequence.n11 * (u1M - u1m);
            BoundVector n12Part = sequence.n12 * (v1M - v1m);

            BernsteinPolynomial u = BernsteinPolynomial.U();
            BernsteinPolynomial v = BernsteinPolynomial.V();
            BernsteinPolynomial3 x1uv = new BernsteinPolynomial3(p10Part) + new BernsteinPolynomial3(p11Part) * u + new BernsteinPolynomial3(p12Part) * v;
            BernsteinPolynomial3 n1uv = new BernsteinPolynomial3(n10Part) + new BernsteinPolynomial3(n11Part) * u + new BernsteinPolynomial3(n12Part) * v;
            BernsteinPolynomial3 d0uv = x1uv - new BernsteinPolynomial3(sequence.pL);
            BernsteinPolynomial43 x1 = new BernsteinPolynomial43(x1uv);
            BernsteinPolynomial43 n1 = new BernsteinPolynomial43(n1uv);
            BernsteinPolynomial43 d0 = new BernsteinPolynomial43(d0uv);
            BernsteinPolynomial43 p11 = new BernsteinPolynomial43(new BernsteinPolynomial3(p11Part));
            BernsteinPolynomial43 p12 = new BernsteinPolynomial43(new BernsteinPolynomial3(p12Part));
            BernsteinPolynomial43 p20 = new BernsteinPolynomial43(new BernsteinPolynomial3(sequence.p20));
            BernsteinPolynomial43 p21 = new BernsteinPolynomial43(new BernsteinPolynomial3(sequence.p21));
            BernsteinPolynomial43 p22 = new BernsteinPolynomial43(new BernsteinPolynomial3(sequence.p22));
            BernsteinPolynomial4 etaPolynomial = new BernsteinPolynomial4(eta);
            BernsteinPolynomial4 minusOne = new BernsteinPolynomial4(-1.0);

            BernsteinPolynomial4 beta = n1.Dot(n1) * d0.Dot(d0) - (n1.Dot(n1) * d0.Dot(d0) - n1.Dot(d0) * n1.Dot(d0)) * etaPolynomial * etaPolynomial;
            BoundingValue betaBound = beta.Bound();

            // The positional stage (get_rational_single_reflection_norm)
            BernsteinPolynomial4 u2p, v2p, k2, s0, s1, s2;
            {
                double l = Math.Max(betaBound.m, 0.0);
                double r = Math.Max(betaBound.M, BetaMin * 0.99);
                if (!(r > l))
                {
                    // (not in the authors' code: a range of no width has no chord)
                    r = l + BetaMin;
                }
                // (compute_line_approx_for_sqrt: the chord, raised by half of its greatest error `delta`)
                double a1n = (Math.Sqrt(r) - Math.Sqrt(l)) / (r - l);
                double a0n = Math.Sqrt(l) - a1n * l;
                double xm = 1.0 / (4.0 * a1n * a1n);
                double delta = 0.5 * (Math.Sqrt(xm) - a1n * xm - a0n);
                a0n += delta;
                BernsteinPolynomial4 xi = BernsteinPolynomial4.LinearY(-delta, 2 * delta);
                BernsteinPolynomial4 sqrtBeta = new BernsteinPolynomial4(a1n) * beta + new BernsteinPolynomial4(a0n) + xi;
                BernsteinPolynomial43 d1 = (d0 * n1.Dot(n1) - n1 * n1.Dot(d0)) * etaPolynomial - n1 * sqrtBeta;
                u2p = d1.Cross(p22).Dot(x1 - p20);
                v2p = (x1 - p20).Cross(p21).Dot(d1);
                k2 = d1.Cross(p22).Dot(p21);
                s0 = n1.Dot(d0) * minusOne;
                s1 = (x1 - p20).Cross(p21).Dot(p22) * k2;
                s2 = p11.Cross(p12).Dot(d0) * p11.Cross(p12).Dot(n1) * minusOne;
            }

            PositionalCheck(node, u2p, v2p, k2, s0, s1, s2, out bool badU, out bool badS, out bool possiblyBadU1, out bool possiblyBadU2,
                            out bool possiblyBadS, out double denominatorMin, out double denominatorMax, out BounderDomain receiverDomain);
            double answer = PositionalAnswer(node, badU, badS, possiblyBadU1, possiblyBadU2, possiblyBadS, denominatorMin, denominatorMax, ref receiverDomain,
                                             out bool left);
            if (left)
            {
                return;
            }

            // The irradiance stage (get_rational_single_reflection_deriv and irradiance_explicit)
            if (answer >= 0)
            {
                double l = Math.Max(betaBound.m, BetaMin * 0.5);
                double r = Math.Max(Math.Max(betaBound.M, BetaMin * 0.99), l);
                // (compute_easy_approx_for_sqrt)
                double a1n = (1 / Math.Sqrt(l) + 1 / Math.Sqrt(r)) / 4;
                double delta = (1 / Math.Sqrt(l) - 1 / Math.Sqrt(r)) / 4;
                double a0n = Math.Sqrt(l) - a1n * l;
                double delta1 = Math.Sqrt(r) - Math.Sqrt(l) - (r - l) / Math.Sqrt(r) / 2;
                BernsteinPolynomial4 xi = BernsteinPolynomial4.LinearY(-delta, 2 * delta);
                BernsteinPolynomial4 zeta = BernsteinPolynomial4.LinearX(0, delta1);
                BernsteinPolynomial4 sqrtBeta = new BernsteinPolynomial4(a1n) * beta + new BernsteinPolynomial4(a0n) + xi * (beta - new BernsteinPolynomial4(l)) + zeta;
                BernsteinPolynomial43 d1 = (d0 * n1.Dot(n1) - n1 * n1.Dot(d0)) * etaPolynomial - n1 * sqrtBeta;
                BernsteinPolynomial4 u2pD = d1.Cross(p22).Dot(x1 - p20);
                BernsteinPolynomial4 v2pD = (x1 - p20).Cross(p21).Dot(d1);
                BernsteinPolynomial4 k2D = d1.Cross(p22).Dot(p21);
                BernsteinPolynomial4 C = d0.Dot(d0);

                double uScale = 1 / (u1M - u1m);
                double vScale = 1 / (v1M - v1m);
                BernsteinPolynomial4 u2pDu = u2pD.Du().ScalarMul(uScale);
                BernsteinPolynomial4 v2pDu = v2pD.Du().ScalarMul(uScale);
                BernsteinPolynomial4 k2Du = k2D.Du().ScalarMul(uScale);
                BernsteinPolynomial4 u2pDv = u2pD.Dv().ScalarMul(vScale);
                BernsteinPolynomial4 v2pDv = v2pD.Dv().ScalarMul(vScale);
                BernsteinPolynomial4 k2Dv = k2D.Dv().ScalarMul(vScale);
                BernsteinPolynomial4 u2u1p = u2pDu * k2D - k2Du * u2pD;
                BernsteinPolynomial4 u2v1p = u2pDv * k2D - k2Dv * u2pD;
                BernsteinPolynomial4 v2u1p = v2pDu * k2D - k2Du * v2pD;
                BernsteinPolynomial4 v2v1p = v2pDv * k2D - k2Dv * v2pD;
                BernsteinPolynomial4 denominator = k2D * k2D;
                BernsteinPolynomial4 fq = u2u1p * v2v1p - u2v1p * v2u1p;
                BernsteinPolynomial4 Jq = fq * C;
                BernsteinPolynomial4 Jp = denominator * denominator;
                answer = IrradianceAnswer(sequence, node, receiverDomain, Jq.Bound(), Jp.FBound(Jq));
            }
            Finish(node, receiverDomain, answer);
        }
    }
}
