// (not in pbrt-v4) fabricasg.cs
//
// The anisotropic spherical Gaussian (ASG, Xu et al. 2013) of the ply model of "Realistic Cloth Rendering with a Ray-Wave Hybrid
// Shading Model" (equations 4 and S.1 to S.2), the quasi-Newton minimization that fits it, and the sampling of its lobe.
//
//   G(v) = c max(v.z, 0) exp(-mu1 (v.x)^2 - mu2 (v.y)^2)
//
// with the frame [x, y, z] of three angles (theta_z, phi_z, phi_xy): z = (cos t cos p, cos t sin p, sin t), x0 = (-sin p, cos p, 0),
// y0 = (-sin t cos p, -sin t sin p, cos t), x = cos(phi_xy) x0 - sin(phi_xy) y0, y = sin(phi_xy) x0 + cos(phi_xy) y0.
//
// A lobe is six numbers q = (theta_z, phi_z, phi_xy, log mu1, log mu2, log c); the logarithms keep the bandwidths and the amplitude
// positive for the fit without bounds (the paper uses L-BFGS-B with bounds; the minimum is that of the same problem).

using System;

namespace pbrt
{
    // FabricAsg Definition
    public static class FabricAsg
    {
        public const int Parameters = 6;

        // The frame of a lobe
        public static void Frame(double[] q, int offset, out double[] x, out double[] y, out double[] z)
        {
            double t = q[offset], p = q[offset + 1], psi = q[offset + 2];
            double ct = Math.Cos(t), st = Math.Sin(t), cp = Math.Cos(p), sp = Math.Sin(p);
            z = new double[] { ct * cp, ct * sp, st };
            double[] x0 = new double[] { -sp, cp, 0 };
            double[] y0 = new double[] { -st * cp, -st * sp, ct };
            double cs = Math.Cos(psi), sn = Math.Sin(psi);
            x = new double[] { cs * x0[0] - sn * y0[0], cs * x0[1] - sn * y0[1], cs * x0[2] - sn * y0[2] };
            y = new double[] { sn * x0[0] + cs * y0[0], sn * x0[1] + cs * y0[1], sn * x0[2] + cs * y0[2] };
        }

        public static double Evaluate(double[] q, int offset, double vx, double vy, double vz)
        {
            Frame(q, offset, out double[] x, out double[] y, out double[] z);
            double s = vx * z[0] + vy * z[1] + vz * z[2];
            if (s <= 0)
            {
                return 0;
            }
            double a = vx * x[0] + vy * x[1] + vz * x[2];
            double b = vx * y[0] + vy * y[1] + vz * y[2];
            return Math.Exp(q[offset + 5]) * s * Math.Exp(-Math.Exp(q[offset + 3]) * a * a - Math.Exp(q[offset + 4]) * b * b);
        }

        // The integral of the lobe over the sphere: the amplitude times the integral of the Gaussian over the unit disk of the plane
        // of the lobe (the measure of the solid angle is da db / s, which cancels the factor v.z)
        public static double Integral(double mu1, double mu2, double c)
        {
            // int_{-1}^{1} exp(-mu1 a^2) sqrt(pi / mu2) erf(sqrt(mu2 (1 - a^2))) da by the Gauss-Legendre rule of 32 points
            // (the range of a is cut where exp(-mu1 a^2) has fallen below e^-49, so that the rule has nodes inside a narrow lobe)
            double extent = Math.Min(1, 7 / Math.Sqrt(mu1));
            double sum = 0;
            for (int i = 0; i < GaussPoints; ++i)
            {
                double a = extent * GaussNodes[i];
                sum += extent * GaussWeights[i] * Math.Exp(-mu1 * a * a) * Math.Sqrt(Math.PI / mu2) * Erf(Math.Sqrt(mu2 * (1 - a * a)));
            }
            return c * sum;
        }

        // The sample of the lobe: (a, b) of the Gaussian of the lobe truncated to the unit disk (its density on the sphere is G / integral)
        public static void Sample(double[] q, int offset, double u1, double u2, double u3, out double vx, out double vy, out double vz)
        {
            Frame(q, offset, out double[] x, out double[] y, out double[] z);
            double mu1 = Math.Exp(q[offset + 3]), mu2 = Math.Exp(q[offset + 4]);
            double a = 0, b = 0;
            // (rejection of the points beyond the disk; the lobes that are so wide that most are rejected fall back to a uniform direction)
            for (int attempt = 0; attempt < 16; ++attempt)
            {
                double r = Math.Sqrt(-2 * Math.Log(Math.Max(u1, 1e-12)));
                a = r * Math.Cos(2 * Math.PI * u2) / Math.Sqrt(2 * mu1);
                b = r * Math.Sin(2 * Math.PI * u2) / Math.Sqrt(2 * mu2);
                if (a * a + b * b < 1)
                {
                    break;
                }
                u1 = Hash01(u1 + 0.6180339887 * (attempt + 1));
                u2 = Hash01(u2 + 0.7548776662 * (attempt + 1));
                a = 2;
            }
            if (a * a + b * b >= 1)
            {
                double zz = 2 * u3 - 1, rr = Math.Sqrt(Math.Max(0, 1 - zz * zz)), ph = 2 * Math.PI * u2;
                a = rr * Math.Cos(ph) * 0.5;
                b = rr * Math.Sin(ph) * 0.5;
            }
            double c = Math.Sqrt(Math.Max(0, 1 - a * a - b * b));
            vx = a * x[0] + b * y[0] + c * z[0];
            vy = a * x[1] + b * y[1] + c * z[1];
            vz = a * x[2] + b * y[2] + c * z[2];
        }

        private static double Hash01(double v)
        {
            double s = Math.Sin(v * 12.9898) * 43758.5453;
            return s - Math.Floor(s);
        }

        // The error function (Abramowitz and Stegun 7.1.26 refined by a series for small arguments)
        public static double Erf(double x)
        {
            double sign = x < 0 ? -1 : 1;
            x = Math.Abs(x);
            if (x < 2.5)
            {
                // the Taylor series
                double term = x, sum = x, x2 = x * x;
                for (int n = 1; n < 60; ++n)
                {
                    term *= -x2 / n;
                    double add = term / (2 * n + 1);
                    sum += add;
                    if (Math.Abs(add) < 1e-16)
                    {
                        break;
                    }
                }
                return sign * 2 / Math.Sqrt(Math.PI) * sum;
            }
            // the continued fraction of erfc
            double f = 0;
            for (int k = 40; k >= 1; --k)
            {
                f = k / 2.0 / (x + f);
            }
            double erfc = Math.Exp(-x * x) / Math.Sqrt(Math.PI) / (x + f);
            return sign * (1 - erfc);
        }

        private const int GaussPoints = 32;
        private static readonly double[] GaussNodes = new double[GaussPoints];
        private static readonly double[] GaussWeights = new double[GaussPoints];

        static FabricAsg()
        {
            // The nodes and weights of the Gauss-Legendre rule on [-1, 1] by Newton's method on the Legendre polynomial
            int n = GaussPoints;
            for (int i = 0; i < n; ++i)
            {
                double z = Math.Cos(Math.PI * (i + 0.75) / (n + 0.5));
                double pp = 1;
                for (int iteration = 0; iteration < 100; ++iteration)
                {
                    double p1 = 1, p2 = 0;
                    for (int j = 0; j < n; ++j)
                    {
                        double p3 = p2;
                        p2 = p1;
                        p1 = ((2 * j + 1) * z * p2 - j * p3) / (j + 1);
                    }
                    pp = n * (z * p1 - p2) / (z * z - 1);
                    double z1 = z;
                    z = z1 - p1 / pp;
                    if (Math.Abs(z - z1) < 1e-15)
                    {
                        break;
                    }
                }
                GaussNodes[i] = z;
                GaussWeights[i] = 2 / ((1 - z * z) * pp * pp);
            }
        }
    }

    // Lbfgs Definition: the minimization without bounds by the limited-memory quasi-Newton method
    public static class Lbfgs
    {
        public delegate double Objective(double[] x, double[] gradient);

        public static double Minimize(Objective objective, double[] x, int maxIterations, int memory, double tolerance)
        {
            int n = x.Length;
            double[] g = new double[n];
            double f = objective(x, g);
            double[][] s = new double[memory][], y = new double[memory][];
            double[] rho = new double[memory];
            int stored = 0, head = 0;
            double[] direction = new double[n], previousX = new double[n], previousG = new double[n], alpha = new double[memory];
            for (int iteration = 0; iteration < maxIterations; ++iteration)
            {
                double gradientNorm = 0;
                for (int i = 0; i < n; ++i)
                {
                    gradientNorm = Math.Max(gradientNorm, Math.Abs(g[i]));
                }
                if (gradientNorm < tolerance)
                {
                    break;
                }
                // The two-loop recursion
                for (int i = 0; i < n; ++i)
                {
                    direction[i] = -g[i];
                }
                for (int k = 0; k < stored; ++k)
                {
                    int index = (head - 1 - k + memory) % memory;
                    alpha[index] = rho[index] * Dot(s[index], direction);
                    for (int i = 0; i < n; ++i)
                    {
                        direction[i] -= alpha[index] * y[index][i];
                    }
                }
                if (stored > 0)
                {
                    int last = (head - 1 + memory) % memory;
                    double gamma = Dot(s[last], y[last]) / Dot(y[last], y[last]);
                    for (int i = 0; i < n; ++i)
                    {
                        direction[i] *= gamma;
                    }
                }
                else
                {
                    double scale = 1 / Math.Max(1e-12, Math.Sqrt(Dot(g, g)));
                    for (int i = 0; i < n; ++i)
                    {
                        direction[i] *= Math.Min(1.0, scale);
                    }
                }
                for (int k = stored - 1; k >= 0; --k)
                {
                    int index = (head - 1 - k + memory) % memory;
                    double beta = rho[index] * Dot(y[index], direction);
                    for (int i = 0; i < n; ++i)
                    {
                        direction[i] += s[index][i] * (alpha[index] - beta);
                    }
                }
                double slope = Dot(g, direction);
                if (slope >= 0)
                {
                    for (int i = 0; i < n; ++i)
                    {
                        direction[i] = -g[i];
                    }
                    slope = -Dot(g, g);
                    stored = 0;
                }
                // The backtracking line search (the condition of sufficient decrease)
                Array.Copy(x, previousX, n);
                Array.Copy(g, previousG, n);
                double step = 1;
                double fNew = f;
                bool accepted = false;
                for (int trial = 0; trial < 30; ++trial)
                {
                    for (int i = 0; i < n; ++i)
                    {
                        x[i] = previousX[i] + step * direction[i];
                    }
                    fNew = objective(x, g);
                    if (!double.IsNaN(fNew) && fNew <= f + 1e-4 * step * slope)
                    {
                        accepted = true;
                        break;
                    }
                    step *= 0.5;
                }
                if (!accepted)
                {
                    Array.Copy(previousX, x, n);
                    Array.Copy(previousG, g, n);
                    if (stored == 0)
                    {
                        break;
                    }
                    stored = 0;
                    continue;
                }
                double relative = (f - fNew) / Math.Max(1e-30, Math.Abs(f));
                f = fNew;
                double[] ds = new double[n], dy = new double[n];
                for (int i = 0; i < n; ++i)
                {
                    ds[i] = x[i] - previousX[i];
                    dy[i] = g[i] - previousG[i];
                }
                double sy = Dot(ds, dy);
                if (sy > 1e-14)
                {
                    s[head] = ds;
                    y[head] = dy;
                    rho[head] = 1 / sy;
                    head = (head + 1) % memory;
                    stored = Math.Min(stored + 1, memory);
                }
                if (relative < 1e-9 && iteration > 20)
                {
                    break;
                }
            }
            return f;
        }

        private static double Dot(double[] a, double[] b)
        {
            double sum = 0;
            for (int i = 0; i < a.Length; ++i)
            {
                sum += a[i] * b[i];
            }
            return sum;
        }
    }
}
