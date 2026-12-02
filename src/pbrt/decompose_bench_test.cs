// Rotation extraction for the decomposition of animated transforms: pbrt-v4's polar iteration (Transform.Decompose) against the
// closed form of Horn / Liu and Theobald (the quaternion with the largest eigenvalue of a symmetric 4x4 matrix), the iteration of
// Mueller et al. 2016 ("A Robust Method to Extract the Rotational Part of Deformations"), the polar iteration on 3x3 matrices
// with and without Higham's scaling, and the Gram-Schmidt of LuxCore / Imath. Accuracy against a double precision polar factor,
// time per decomposition.

using System;
using System.Diagnostics;
using testing;

namespace pbrt
{
    public static unsafe class DecomposeBenchTests
    {
        // A rotation as a quaternion in double precision (w, x, y, z)
        private struct Quat
        {
            public double w, x, y, z;

            public Quat(double w, double x, double y, double z)
            {
                this.w = w;
                this.x = x;
                this.y = y;
                this.z = z;
            }
        }

        // ------------------------------------------------------------------------------------------
        // Small helpers on row major 3x3 matrices (double[9])

        private static void QuatToMatrix(Quat q, double[] r)
        {
            double n = q.w * q.w + q.x * q.x + q.y * q.y + q.z * q.z;
            double s = n > 0 ? 1 / n : 0;
            double xx = q.x * q.x * s, yy = q.y * q.y * s, zz = q.z * q.z * s;
            double xy = q.x * q.y * s, xz = q.x * q.z * s, yz = q.y * q.z * s;
            double wx = q.w * q.x * s, wy = q.w * q.y * s, wz = q.w * q.z * s;
            r[0] = 1 - 2 * (yy + zz);
            r[1] = 2 * (xy - wz);
            r[2] = 2 * (xz + wy);
            r[3] = 2 * (xy + wz);
            r[4] = 1 - 2 * (xx + zz);
            r[5] = 2 * (yz - wx);
            r[6] = 2 * (xz - wy);
            r[7] = 2 * (yz + wx);
            r[8] = 1 - 2 * (xx + yy);
        }

        private static Quat MatrixToQuat(double[] r)
        {
            double trace = r[0] + r[4] + r[8];
            Quat q;
            if (trace > 0)
            {
                double s = Math.Sqrt(trace + 1) * 2;
                q = new Quat(0.25 * s, (r[7] - r[5]) / s, (r[2] - r[6]) / s, (r[3] - r[1]) / s);
            }
            else if (r[0] > r[4] && r[0] > r[8])
            {
                double s = Math.Sqrt(1 + r[0] - r[4] - r[8]) * 2;
                q = new Quat((r[7] - r[5]) / s, 0.25 * s, (r[1] + r[3]) / s, (r[2] + r[6]) / s);
            }
            else if (r[4] > r[8])
            {
                double s = Math.Sqrt(1 + r[4] - r[0] - r[8]) * 2;
                q = new Quat((r[2] - r[6]) / s, (r[1] + r[3]) / s, 0.25 * s, (r[5] + r[7]) / s);
            }
            else
            {
                double s = Math.Sqrt(1 + r[8] - r[0] - r[4]) * 2;
                q = new Quat((r[3] - r[1]) / s, (r[2] + r[6]) / s, (r[5] + r[7]) / s, 0.25 * s);
            }
            double length = Math.Sqrt(q.w * q.w + q.x * q.x + q.y * q.y + q.z * q.z);
            return new Quat(q.w / length, q.x / length, q.y / length, q.z / length);
        }

        // The cofactor matrix of m (the inverse transposed is the cofactor matrix over the determinant), returns the determinant
        private static double Cofactors(double[] m, double[] c)
        {
            c[0] = m[4] * m[8] - m[5] * m[7];
            c[1] = m[5] * m[6] - m[3] * m[8];
            c[2] = m[3] * m[7] - m[4] * m[6];
            c[3] = m[2] * m[7] - m[1] * m[8];
            c[4] = m[0] * m[8] - m[2] * m[6];
            c[5] = m[1] * m[6] - m[0] * m[7];
            c[6] = m[1] * m[5] - m[2] * m[4];
            c[7] = m[2] * m[3] - m[0] * m[5];
            c[8] = m[0] * m[4] - m[1] * m[3];
            return m[0] * c[0] + m[1] * c[1] + m[2] * c[2];
        }

        private static double NormOne(double[] m)
        {
            double a = Math.Abs(m[0]) + Math.Abs(m[3]) + Math.Abs(m[6]);
            double b = Math.Abs(m[1]) + Math.Abs(m[4]) + Math.Abs(m[7]);
            double c = Math.Abs(m[2]) + Math.Abs(m[5]) + Math.Abs(m[8]);
            return Math.Max(a, Math.Max(b, c));
        }

        private static double NormInf(double[] m)
        {
            double a = Math.Abs(m[0]) + Math.Abs(m[1]) + Math.Abs(m[2]);
            double b = Math.Abs(m[3]) + Math.Abs(m[4]) + Math.Abs(m[5]);
            double c = Math.Abs(m[6]) + Math.Abs(m[7]) + Math.Abs(m[8]);
            return Math.Max(a, Math.Max(b, c));
        }

        // ------------------------------------------------------------------------------------------
        // The methods. Each takes the 3x3 matrix m (row major) and returns the rotation as a quaternion.

        public static long iterationsTotal;
        public static int iterationsMax;
        public static int notConverged;

        private static void Count(int iterations, bool converged)
        {
            iterationsTotal += iterations;
            if (iterations > iterationsMax)
                iterationsMax = iterations;
            if (!converged)
                ++notConverged;
        }

        // The polar iteration R <- (R + R^-T) / 2 on a 3x3 matrix, with the stopping rule of pbrt-v4 (largest absolute row sum of
        // the change below tolerance, 100 iterations at most), optionally with the scaling of Higham: R <- (g R + R^-T / g) / 2,
        // g = (|R^-1|_1 |R^-1|_inf / (|R|_1 |R|_inf))^(1/4) until the change is small
        private static Quat Higham(double[] m, bool scaled, double tolerance)
        {
            double[] r = new double[9];
            double[] c = new double[9];
            double[] next = new double[9];
            Array.Copy(m, r, 9);
            int count = 0;
            double norm;
            bool scaling = scaled;
            do
            {
                double det = Cofactors(r, c);
                if (det == 0)
                    break;
                double gamma = 1;
                if (scaling)
                {
                    double inverseNorms = NormOne(c) * NormInf(c) / (det * det);
                    gamma = Math.Pow(inverseNorms / (NormOne(r) * NormInf(r)), 0.25);
                }
                double a = gamma / 2;
                double b = 1 / (2 * gamma * det);
                for (int i = 0; i < 9; ++i)
                    next[i] = a * r[i] + b * c[i];
                norm = 0;
                for (int i = 0; i < 3; ++i)
                    norm = Math.Max(norm, Math.Abs(r[3 * i] - next[3 * i]) + Math.Abs(r[3 * i + 1] - next[3 * i + 1]) +
                                          Math.Abs(r[3 * i + 2] - next[3 * i + 2]));
                Array.Copy(next, r, 9);
                if (norm < 1e-2)
                    scaling = false;
            } while (++count < 100 && norm > tolerance);
            Count(count, count < 100);
            return MatrixToQuat(r);
        }

        // Horn's closed form (also Liu and Theobald's characteristic polynomial): the rotation that maximises trace(R^T M) is the
        // eigenvector of the largest eigenvalue of the symmetric 4x4 matrix N built from M. The eigenvalue is a root of
        // x^4 + c2 x^2 + c1 x + c0 (Newton from above: the polynomial is convex there), the eigenvector a column of the cofactor
        // matrix of N - x I.
        private static Quat Horn(double[] m)
        {
            double sxx = m[0], sxy = m[3], sxz = m[6], syx = m[1], syy = m[4], syz = m[7], szx = m[2], szy = m[5], szz = m[8];
            double[] n = new double[16];
            n[0] = sxx + syy + szz;
            n[1] = syz - szy;
            n[2] = szx - sxz;
            n[3] = sxy - syx;
            n[5] = sxx - syy - szz;
            n[6] = sxy + syx;
            n[7] = szx + sxz;
            n[10] = -sxx + syy - szz;
            n[11] = syz + szy;
            n[15] = -sxx - syy + szz;
            n[4] = n[1];
            n[8] = n[2];
            n[9] = n[6];
            n[12] = n[3];
            n[13] = n[7];
            n[14] = n[11];

            double sumSquares = sxx * sxx + sxy * sxy + sxz * sxz + syx * syx + syy * syy + syz * syz + szx * szx + szy * szy + szz * szz;
            if (!(sumSquares > 0))
                return new Quat(1, 0, 0, 0);
            double detS = sxx * (syy * szz - syz * szy) - sxy * (syx * szz - syz * szx) + sxz * (syx * szy - syy * szx);
            double c2 = -2 * sumSquares;
            double c1 = -8 * detS;
            double c0 = Det4(n);

            double x = Math.Sqrt(3 * sumSquares);
            int iterations = 0;
            bool converged = false;
            for (; iterations < 50; ++iterations)
            {
                double x2 = x * x;
                double f = x2 * x2 + c2 * x2 + c1 * x + c0;
                double df = 4 * x2 * x + 2 * c2 * x + c1;
                if (df == 0)
                {
                    converged = true;
                    break;
                }
                double delta = f / df;
                x -= delta;
                if (Math.Abs(delta) < 1e-12 * x)
                {
                    converged = true;
                    ++iterations;
                    break;
                }
            }
            Count(iterations, converged);

            // The eigenvector: a row of the cofactor matrix of A = N - x I with the largest norm
            double[] a = new double[16];
            Array.Copy(n, a, 16);
            a[0] -= x;
            a[5] -= x;
            a[10] -= x;
            a[15] -= x;
            double bestNorm = -1;
            double[] best = new double[4];
            double[] row = new double[4];
            for (int i = 0; i < 4; ++i)
            {
                double norm = 0;
                for (int j = 0; j < 4; ++j)
                {
                    row[j] = Cofactor4(a, i, j);
                    norm += row[j] * row[j];
                }
                if (norm > bestNorm)
                {
                    bestNorm = norm;
                    Array.Copy(row, best, 4);
                }
                // The first row that is not tiny relative to the scale is good
                if (norm > 1e-6 * Math.Pow(sumSquares, 3))
                    break;
            }
            double length = Math.Sqrt(bestNorm);
            if (!(length > 0))
                return new Quat(1, 0, 0, 0);
            return new Quat(best[0] / length, best[1] / length, best[2] / length, best[3] / length);
        }

        private static double Det3(double a, double b, double c, double d, double e, double f, double g, double h, double i)
        {
            return a * (e * i - f * h) - b * (d * i - f * g) + c * (d * h - e * g);
        }

        private static double Cofactor4(double[] a, int row, int column)
        {
            double[] s = new double[9];
            int k = 0;
            for (int i = 0; i < 4; ++i)
            {
                if (i == row)
                    continue;
                for (int j = 0; j < 4; ++j)
                {
                    if (j == column)
                        continue;
                    s[k++] = a[4 * i + j];
                }
            }
            double d = Det3(s[0], s[1], s[2], s[3], s[4], s[5], s[6], s[7], s[8]);
            return ((row + column) & 1) == 0 ? d : -d;
        }

        private static double Det4(double[] a)
        {
            double d = 0;
            for (int j = 0; j < 4; ++j)
                d += a[j] * Cofactor4(a, 0, j);
            return d;
        }

        // The iteration of Mueller, Bender, Chentanez and Macklin (2016): from the rotation q, the vector
        // omega = sum(r_i x a_i) / (|sum(r_i . a_i)| + eps) (r_i, a_i the columns of R and M) is the rotation that moves q towards
        // the maximum of trace(R^T M); q <- exp(omega) q until omega is small.
        private static Quat Mueller(double[] m, Quat start, double tolerance)
        {
            double scale = Math.Sqrt(m[0] * m[0] + m[1] * m[1] + m[2] * m[2] + m[3] * m[3] + m[4] * m[4] + m[5] * m[5] +
                                     m[6] * m[6] + m[7] * m[7] + m[8] * m[8]);
            double[] r = new double[9];
            Quat q = start;
            int count = 0;
            bool converged = false;
            for (; count < 100; ++count)
            {
                QuatToMatrix(q, r);
                double ox = 0, oy = 0, oz = 0, dot = 0;
                for (int j = 0; j < 3; ++j)
                {
                    double rx = r[j], ry = r[3 + j], rz = r[6 + j];
                    double ax = m[j], ay = m[3 + j], az = m[6 + j];
                    ox += ry * az - rz * ay;
                    oy += rz * ax - rx * az;
                    oz += rx * ay - ry * ax;
                    dot += rx * ax + ry * ay + rz * az;
                }
                double inverse = 1 / (Math.Abs(dot) + 1e-9 * scale + 1e-300);
                ox *= inverse;
                oy *= inverse;
                oz *= inverse;
                double w = Math.Sqrt(ox * ox + oy * oy + oz * oz);
                if (w < tolerance)
                {
                    converged = true;
                    break;
                }
                double s = Math.Sin(w / 2) / w;
                double dw = Math.Cos(w / 2), dx = ox * s, dy = oy * s, dz = oz * s;
                // q = dq * q
                Quat n = new Quat(dw * q.w - dx * q.x - dy * q.y - dz * q.z,
                                  dw * q.x + dx * q.w + dy * q.z - dz * q.y,
                                  dw * q.y - dx * q.z + dy * q.w + dz * q.x,
                                  dw * q.z + dx * q.y - dy * q.x + dz * q.w);
                double length = Math.Sqrt(n.w * n.w + n.x * n.x + n.y * n.y + n.z * n.z);
                q = new Quat(n.w / length, n.x / length, n.y / length, n.z / length);
            }
            Count(count, converged);
            return q;
        }

        // Gram-Schmidt on the columns of M (the rotation of an orthonormalised M, without shear), the start of the iteration
        private static Quat GramSchmidt(double[] m)
        {
            double a0x = m[0], a0y = m[3], a0z = m[6];
            double a1x = m[1], a1y = m[4], a1z = m[7];
            double l0 = Math.Sqrt(a0x * a0x + a0y * a0y + a0z * a0z);
            if (!(l0 > 0))
                return new Quat(1, 0, 0, 0);
            a0x /= l0;
            a0y /= l0;
            a0z /= l0;
            double d = a1x * a0x + a1y * a0y + a1z * a0z;
            a1x -= d * a0x;
            a1y -= d * a0y;
            a1z -= d * a0z;
            double l1 = Math.Sqrt(a1x * a1x + a1y * a1y + a1z * a1z);
            if (!(l1 > 0))
                return new Quat(1, 0, 0, 0);
            a1x /= l1;
            a1y /= l1;
            a1z /= l1;
            double a2x = a0y * a1z - a0z * a1y, a2y = a0z * a1x - a0x * a1z, a2z = a0x * a1y - a0y * a1x;
            double[] r = { a0x, a1x, a2x, a0y, a1y, a2y, a0z, a1z, a2z };
            return MatrixToQuat(r);
        }

        // pbrt-v4: its Transform.Decompose (the polar iteration on the 4x4 matrix, in Float), copied here, then the quaternion of the
        // rotation as the old animated transforms took it
        private static Quat Pbrt(SquareMatrix4 matrix)
        {
            SquareMatrix4 M = matrix;
            for (int i = 0; i < 3; ++i)
                M[i][3] = M[3][i] = 0f;
            M[3][3] = 1f;
            SquareMatrix4 R = M;
            Float norm;
            int count = 0;
            do
            {
                SquareMatrix4 Rit = InvertOrExit(Transpose(R));
                SquareMatrix4 Rnext = (R + Rit) / 2;
                norm = 0;
                for (int i = 0; i < 3; ++i)
                {
                    Float n = std.abs(R[i][0] - Rnext[i][0]) + std.abs(R[i][1] - Rnext[i][1]) + std.abs(R[i][2] - Rnext[i][2]);
                    norm = std.max(norm, n);
                }
                R = Rnext;
            } while (++count < 100 && norm > .0001);
            Quaternion q = (Quaternion)new Transform(R);
            return new Quat(q.w, q.v.x, q.v.y, q.v.z);
        }

        // The Transform.Decompose of today (Horn's closed form in double for the rotation, the rest in Float)
        private static Quat Today(Transform transform)
        {
            Vector3f t = new Vector3f();
            Quaternion q = new Quaternion();
            SquareMatrix4 s = new SquareMatrix4();
            transform.Decompose(&t, &q, &s);
            return new Quat(q.w, q.v.x, q.v.y, q.v.z);
        }

        // ------------------------------------------------------------------------------------------
        // Test matrices

        private static double Gaussian(Random random)
        {
            double u = 1 - random.NextDouble();
            double v = random.NextDouble();
            return Math.Sqrt(-2 * Math.Log(u)) * Math.Cos(2 * Math.PI * v);
        }

        private static Quat RandomRotation(Random random)
        {
            double w = Gaussian(random), x = Gaussian(random), y = Gaussian(random), z = Gaussian(random);
            double length = Math.Sqrt(w * w + x * x + y * y + z * z);
            return new Quat(w / length, x / length, y / length, z / length);
        }

        private static Quat RandomRotation(Random random, Quat around, double angle)
        {
            double x = Gaussian(random), y = Gaussian(random), z = Gaussian(random);
            double length = Math.Sqrt(x * x + y * y + z * z);
            double s = Math.Sin(angle / 2) / length;
            Quat d = new Quat(Math.Cos(angle / 2), x * s, y * s, z * s);
            Quat q = new Quat(d.w * around.w - d.x * around.x - d.y * around.y - d.z * around.z,
                              d.w * around.x + d.x * around.w + d.y * around.z - d.z * around.y,
                              d.w * around.y - d.x * around.z + d.y * around.w + d.z * around.x,
                              d.w * around.z + d.x * around.y - d.y * around.x + d.z * around.w);
            double l = Math.Sqrt(q.w * q.w + q.x * q.x + q.y * q.y + q.z * q.z);
            return new Quat(q.w / l, q.x / l, q.y / l, q.z / l);
        }

        private static void Multiply(double[] a, double[] b, double[] c)
        {
            for (int i = 0; i < 3; ++i)
                for (int j = 0; j < 3; ++j)
                    c[3 * i + j] = a[3 * i] * b[j] + a[3 * i + 1] * b[3 + j] + a[3 * i + 2] * b[6 + j];
        }

        // M = R * (V diag(s) V^T): a rotation and a symmetric positive definite matrix (scale along random axes: scale and shear)
        private static double[] RandomMatrix(Random random, Quat rotation, double minScale, double maxScale, bool reflect,
                                             bool identityStretch)
        {
            double[] r = new double[9], v = new double[9], d = new double[9], vd = new double[9], vt = new double[9];
            double[] p = new double[9], m = new double[9];
            QuatToMatrix(rotation, r);
            if (identityStretch)
            {
                for (int i = 0; i < 9; ++i)
                    p[i] = (i % 4) == 0 ? 1 : 0;
            }
            else
            {
                QuatToMatrix(RandomRotation(random), v);
                for (int i = 0; i < 3; ++i)
                {
                    double t = random.NextDouble();
                    d[4 * i] = minScale * Math.Pow(maxScale / minScale, t);
                }
                Multiply(v, d, vd);
                for (int i = 0; i < 3; ++i)
                    for (int j = 0; j < 3; ++j)
                        vt[3 * i + j] = v[3 * j + i];
                Multiply(vd, vt, p);
            }
            Multiply(r, p, m);
            if (reflect)
            {
                m[2] = -m[2];
                m[5] = -m[5];
                m[8] = -m[8];
            }
            // To the precision of Float: this is the matrix that is decomposed, the truth is its polar factor
            for (int i = 0; i < 9; ++i)
                m[i] = (double)(Float)m[i];
            return m;
        }

        private static SquareMatrix4 ToMatrix4(double[] m, Random random)
        {
            return new SquareMatrix4((Float)m[0], (Float)m[1], (Float)m[2], (Float)(random.NextDouble() * 4 - 2),
                                     (Float)m[3], (Float)m[4], (Float)m[5], (Float)(random.NextDouble() * 4 - 2),
                                     (Float)m[6], (Float)m[7], (Float)m[8], (Float)(random.NextDouble() * 4 - 2),
                                     0, 0, 0, 1);
        }

        // ------------------------------------------------------------------------------------------
        // Measures

        private static double AngleBetween(Quat a, Quat b)
        {
            // The rotation a * conj(b)
            double w = a.w * b.w + a.x * b.x + a.y * b.y + a.z * b.z;
            double x = -a.w * b.x + a.x * b.w - a.y * b.z + a.z * b.y;
            double y = -a.w * b.y + a.x * b.z + a.y * b.w - a.z * b.x;
            double z = -a.w * b.z - a.x * b.y + a.y * b.x + a.z * b.w;
            return 2 * Math.Atan2(Math.Sqrt(x * x + y * y + z * z), Math.Abs(w));
        }

        // The asymmetry of S = R^T M relative to M (zero at the polar factor), and trace(R^T M) / |M|_F
        private static void Quality(double[] m, Quat q, out double asymmetry, out double trace)
        {
            double[] r = new double[9];
            QuatToMatrix(q, r);
            double[] s = new double[9];
            for (int i = 0; i < 3; ++i)
                for (int j = 0; j < 3; ++j)
                    s[3 * i + j] = r[i] * m[j] + r[3 + i] * m[3 + j] + r[6 + i] * m[6 + j];
            double scale = 0;
            for (int i = 0; i < 9; ++i)
                scale += m[i] * m[i];
            scale = Math.Sqrt(scale);
            asymmetry = Math.Max(Math.Abs(s[1] - s[3]), Math.Max(Math.Abs(s[2] - s[6]), Math.Abs(s[5] - s[7]))) / scale;
            trace = (s[0] + s[4] + s[8]) / scale;
        }

        private sealed class Method
        {
            public string name;
            public Func<int, Quat> run;
            public double[] angleErrors;
            public double[] asymmetries;
            public double timeMs;
            public double meanIterations;
            public int maxIterations;
            public int failed;
        }

        private static string Percentile(double[] values, double p)
        {
            double[] sorted = (double[])values.Clone();
            Array.Sort(sorted);
            return sorted[Math.Min(sorted.Length - 1, (int)(p * sorted.Length))].ToString("E1");
        }

        private static void RunSet(string title, double[][] matrices, SquareMatrix4[] matrices4, Transform[] transforms,
                                   Quat[] truth, Quat[] previous, bool reflected, Quat[] reference)
        {
            int n = matrices.Length;
            Console.WriteLine($"[DECOMP] --- {title}: {n} matrices");
            Method[] methods;
            if (previous != null)
            {
                methods = new Method[]
                {
                    new Method { name = "pbrt-v4 (Float, 4x4 polar, copy)", run = (int i) => Pbrt(matrices4[i]) },
                    new Method { name = "Transform.Decompose of today (Horn)", run = (int i) => Today(transforms[i]) },
                    new Method { name = "Horn/QCP closed form", run = (int i) => Horn(matrices[i]) },
                    new Method { name = "Mueller cold start (identity)", run = (int i) => Mueller(matrices[i], new Quat(1, 0, 0, 0), 1e-7) },
                    new Method { name = "Mueller warm start (previous key)", run = (int i) => Mueller(matrices[i], previous[i], 1e-7) },
                    new Method { name = "Gram-Schmidt + Mueller", run = (int i) => Mueller(matrices[i], GramSchmidt(matrices[i]), 1e-7) },
                };
            }
            else
            {
                methods = new Method[]
                {
                    new Method { name = "pbrt-v4 (Float, 4x4 polar, copy)", run = (int i) => Pbrt(matrices4[i]) },
                    new Method { name = "Transform.Decompose of today (Horn)", run = (int i) => Today(transforms[i]) },
                    new Method { name = "polar 3x3 double, pbrt stop 1e-4", run = (int i) => Higham(matrices[i], false, 1e-4) },
                    new Method { name = "polar 3x3 double, scaled, stop 1e-4", run = (int i) => Higham(matrices[i], true, 1e-4) },
                    new Method { name = "Horn/QCP closed form", run = (int i) => Horn(matrices[i]) },
                    new Method { name = "Mueller cold start (identity)", run = (int i) => Mueller(matrices[i], new Quat(1, 0, 0, 0), 1e-7) },
                    new Method { name = "Gram-Schmidt + Mueller", run = (int i) => Mueller(matrices[i], GramSchmidt(matrices[i]), 1e-7) },
                    new Method { name = "Gram-Schmidt only (LuxCore/Imath)", run = (int i) => GramSchmidt(matrices[i]) },
                };
            }

            foreach (Method method in methods)
            {
                if (reflected && method.name.StartsWith("pbrt"))
                    continue;
                method.angleErrors = new double[n];
                method.asymmetries = new double[n];
                // Accuracy
                iterationsTotal = 0;
                iterationsMax = 0;
                notConverged = 0;
                for (int i = 0; i < n; ++i)
                {
                    Quat q = method.run(i);
                    method.angleErrors[i] = AngleBetween(q, truth[i]);
                    double trace;
                    Quality(matrices[i], q, out method.asymmetries[i], out trace);
                }
                method.meanIterations = (double)iterationsTotal / n;
                method.maxIterations = iterationsMax;
                method.failed = notConverged;
                // Time: best of 3, after the compiler has had its time to optimise the method
                double best = double.MaxValue;
                double sink = 0;
                for (int warm = 0; warm < 5; ++warm)
                    for (int i = 0; i < n; ++i)
                        sink += method.run(i).w;
                System.Threading.Thread.Sleep(300);
                for (int rep = 0; rep < 3; ++rep)
                {
                    Stopwatch sw = Stopwatch.StartNew();
                    for (int i = 0; i < n; ++i)
                        sink += method.run(i).w;
                    best = Math.Min(best, sw.Elapsed.TotalMilliseconds);
                }
                if (double.IsNaN(sink))
                    Console.WriteLine("nan");
                method.timeMs = best * 1e6 / n / 1.0;
                Console.WriteLine($"[DECOMP] {method.name,-40} {method.timeMs / 1e3,8:F2} us each  angle error median {Percentile(method.angleErrors, 0.5)} " +
                                  $"p99 {Percentile(method.angleErrors, 0.99)} max {Percentile(method.angleErrors, 1.0)}  asymmetry median " +
                                  $"{Percentile(method.asymmetries, 0.5)} max {Percentile(method.asymmetries, 1.0)}  iterations mean {method.meanIterations:F1} " +
                                  $"max {method.maxIterations}  not converged {method.failed}");
            }
        }

        private static void Prepare(double[][] matrices, out SquareMatrix4[] matrices4, out Transform[] transforms, out Quat[] truth)
        {
            Random random = new Random(5);
            int n = matrices.Length;
            matrices4 = new SquareMatrix4[n];
            transforms = new Transform[n];
            truth = new Quat[n];
            for (int i = 0; i < n; ++i)
            {
                matrices4[i] = ToMatrix4(matrices[i], random);
                transforms[i] = new Transform(matrices4[i]);
                truth[i] = Higham(matrices[i], true, 1e-15);
            }
        }

        [TEST("DecomposeBench", "RotationsWithZeroQuaternionComponents")]
        public static void RotationsWithZeroQuaternionComponents()
        {
            // Half turns about the axes have w = 0 and two zero components, so the first rows of the cofactor matrix are zero and
            // the eigenvector comes from a later row: every row of CofactorRow is used here
            Vector3f[] axes =
            {
                new Vector3f(1, 0, 0), new Vector3f(0, 1, 0), new Vector3f(0, 0, 1),
                new Vector3f(1, 1, 0), new Vector3f(0, 1, 1), new Vector3f(1, 0, 1), new Vector3f(1, 1, 1),
            };
            foreach (Vector3f axis in axes)
            {
                foreach (Float degrees in new Float[] { 180f, 90f, -90f, 0f, 179.99f })
                {
                    Transform key = Translate(new Vector3f(1, 2, 3)) * Rotate(degrees, Normalize(axis)) * Scale(1f, 2f, 0.5f);
                    Vector3f t = new Vector3f();
                    Quaternion q = new Quaternion();
                    SquareMatrix4 s = new SquareMatrix4();
                    key.Decompose(&t, &q, &s);
                    Transform rebuilt = Translate(t) * new Transform(q) * new Transform(s);
                    Float worst = 0;
                    for (int i = 0; i < 4; ++i)
                        for (int j = 0; j < 4; ++j)
                            worst = std.max(worst, std.abs(rebuilt.GetMatrix()[i][j] - key.GetMatrix()[i][j]));
                    Console.WriteLine($"[DECOMP] {degrees} degrees about ({axis.x}, {axis.y}, {axis.z}): q = ({q.w}, {q.v.x}, {q.v.y}, {q.v.z}), " +
                                      $"worst entry of Translate(T) R S minus the key {worst}");
                    EXPECT_LT(worst, 1e-5f);
                }
            }
        }

        [TEST("DecomposeBench", "RotationExtractionAgainstPbrt")]
        public static void RotationExtractionAgainstPbrt()
        {
            int n = 50000;
            // (name, minimum scale, maximum scale, pure rotations)
            (string, double, double, bool)[] sets =
            {
                ("rotation and uniform scale 1 (typical keys)", 1, 1, true),
                ("scales 0.5 to 2 (condition number at most 4)", 0.5, 2, false),
                ("scales 0.1 to 10 (condition number at most 100)", 0.1, 10, false),
                ("scales 1e-3 to 1e3 (condition number up to 1e6)", 1e-3, 1e3, false),
            };
            foreach ((string, double, double, bool) set in sets)
            {
                Random random = new Random(1);
                double[][] matrices = new double[n][];
                for (int i = 0; i < n; ++i)
                    matrices[i] = RandomMatrix(random, RandomRotation(random), set.Item2, set.Item3, false, set.Item4);
                SquareMatrix4[] matrices4;
                Transform[] transforms;
                Quat[] truth;
                Prepare(matrices, out matrices4, out transforms, out truth);
                RunSet(set.Item1, matrices, matrices4, transforms, truth, null, false, null);
            }
        }

        [TEST("DecomposeBench", "KeySequencesWarmStart")]
        public static void KeySequencesWarmStart()
        {
            // Consecutive keys of an animation: the rotation turns by 0.05 radians from key to key, the scales change slowly
            int n = 50000;
            Random random = new Random(3);
            double[][] matrices = new double[n][];
            Quat[] previous = new Quat[n];
            Quat q = RandomRotation(random);
            for (int i = 0; i < n; ++i)
            {
                previous[i] = q;
                q = RandomRotation(random, q, 0.05);
                matrices[i] = RandomMatrix(new Random(i), q, 0.8, 1.25, false, false);
            }
            SquareMatrix4[] matrices4;
            Transform[] transforms;
            Quat[] truth;
            Prepare(matrices, out matrices4, out transforms, out truth);
            RunSet("key sequence, 0.05 radians between keys, scales 0.8 to 1.25", matrices, matrices4, transforms, truth, previous,
                   false, null);
        }

        [TEST("DecomposeBench", "ReflectionsAndSingularMatrices")]
        public static void ReflectionsAndSingularMatrices()
        {
            int n = 20000;
            // Reflections (determinant < 0): the nearest rotation. pbrt-v4 keeps the reflection in R, so it is not in this list.
            Random random = new Random(9);
            double[][] matrices = new double[n][];
            for (int i = 0; i < n; ++i)
                matrices[i] = RandomMatrix(random, RandomRotation(random), 0.5, 2, true, false);
            Quat[] truth = new Quat[n];
            for (int i = 0; i < n; ++i)
                truth[i] = Horn(matrices[i]);
            SquareMatrix4[] reflected4;
            Transform[] reflectedTransforms;
            Quat[] ignored;
            Prepare(matrices, out reflected4, out reflectedTransforms, out ignored);
            RunSet("reflections (one axis flipped), reference = Horn", matrices, reflected4, reflectedTransforms, truth, null, true, null);

            // Singular matrices: one or two scales are zero. pbrt-v4 calls InvertOrExit on them and ends the program.
            double[][] singular = new double[n][];
            for (int i = 0; i < n; ++i)
            {
                double[] m = RandomMatrix(random, RandomRotation(random), 0.5, 2, false, false);
                // Rank 2: remove the part along a random direction
                double[] dir = { Gaussian(random), Gaussian(random), Gaussian(random) };
                double length = Math.Sqrt(dir[0] * dir[0] + dir[1] * dir[1] + dir[2] * dir[2]);
                for (int k = 0; k < 3; ++k)
                    dir[k] /= length;
                for (int r = 0; r < 3; ++r)
                {
                    double dot = m[3 * r] * dir[0] + m[3 * r + 1] * dir[1] + m[3 * r + 2] * dir[2];
                    for (int c = 0; c < 3; ++c)
                        m[3 * r + c] -= dot * dir[c];
                }
                singular[i] = m;
            }
            Quat[] truthSingular = new Quat[n];
            for (int i = 0; i < n; ++i)
                truthSingular[i] = Horn(singular[i]);
            iterationsTotal = 0;
            iterationsMax = 0;
            notConverged = 0;
            int finiteHorn = 0, finiteMueller = 0;
            double worstAsymmetryHorn = 0, worstAsymmetryMueller = 0, worstDisagreement = 0;
            for (int i = 0; i < n; ++i)
            {
                Quat a = Horn(singular[i]);
                Quat b = Mueller(singular[i], GramSchmidt(singular[i]), 1e-7);
                double asymmetry, trace;
                if (!double.IsNaN(a.w + a.x + a.y + a.z))
                {
                    ++finiteHorn;
                    Quality(singular[i], a, out asymmetry, out trace);
                    worstAsymmetryHorn = Math.Max(worstAsymmetryHorn, asymmetry);
                }
                if (!double.IsNaN(b.w + b.x + b.y + b.z))
                {
                    ++finiteMueller;
                    Quality(singular[i], b, out asymmetry, out trace);
                    worstAsymmetryMueller = Math.Max(worstAsymmetryMueller, asymmetry);
                }
                worstDisagreement = Math.Max(worstDisagreement, AngleBetween(a, b));
            }
            Console.WriteLine($"[DECOMP] --- singular (rank 2): {n} matrices. Horn: {finiteHorn} finite, worst asymmetry {worstAsymmetryHorn:E1}; " +
                              $"Gram-Schmidt + Mueller: {finiteMueller} finite, worst asymmetry {worstAsymmetryMueller:E1}; worst angle between them " +
                              $"{worstDisagreement:E1}");
            EXPECT_EQ(n, finiteHorn);
            EXPECT_EQ(n, finiteMueller);
        }
    }
}
