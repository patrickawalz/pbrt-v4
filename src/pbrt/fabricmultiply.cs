// (not in pbrt-v4) fabricmultiply.cs
//
// The multi-ply extension of Section 5.3 of "Realistic Cloth Rendering with a Ray-Wave Hybrid Shading Model" (Yu, Walter, Marschner,
// Weidlich 2025) and Section 2 of its supplemental document: for a yarn of P plies lit by a beam (theta_i, h) on the primary ply 0,
//
//   f^multi = f^direct + sum_p f^conv_p + f^resi                                      (equation 9, S.13)
//
//   f^direct = r_0(phi_o) f^single                                                    (equation 10, S.14)
//   f^conv_p = the convolution of f^single of ply 0 and of ply p, weighted by the 2D shadowing between the plies (S.2.1)
//   f^resi   = c f_1(theta_o) f_2(phi_o), a diffuse band that completes the energy by the geometric series (S.15 to S.19)
//
// The tables are computed for the valid rotation configurations of the plies (Figure 9 b) and averaged; the reflection-only and the
// higher-order scattering are kept apart throughout (footnote 1 of the paper). A beam on the edge of the ply that also meets a second
// ply is processed twice, once for each ply as primary, and the two are added (Section 5.3). The result is a PlyScatteringTable of
// the same shape as that of a single ply, fitted again by PlyModelFitter.

using System;
using System.Threading.Tasks;

namespace pbrt
{
    // YarnDescription Definition
    public sealed class YarnDescription
    {
        public int plyCount = 3;

        // The pitch of the twist of the plies around the yarn axis, in micrometers
        public double plyPitch = 3000;

        // The number of rotations of the ply 0 around the yarn that are tried
        public int rotationCount = 24;

        // The width in radians of the Gaussian of the residual band in theta_o (f_1 of equation S.19; the paper does not give it)
        public double residualWidth = 0.4;

        // The radius of the circle of the centers of the plies when they touch their neighbours
        public double RingRadius(double plyRadius)
        {
            return plyCount == 1 ? 0 : plyCount == 2 ? plyRadius : plyRadius / Math.Sin(Math.PI / plyCount);
        }
    }

    // MultiPlyBuilder Definition
    public static class MultiPlyBuilder
    {
        // MultiPlyBuilder Public Methods
        public static PlyScatteringTable Build(PlyModel single, YarnDescription yarn, Action<string> log)
        {
            PlyScatteringTable multi = new PlyScatteringTable(single.incidentCount, single.positionCount, single.sigma, single.thetaBins, single.phiBins, single.thetaMax, single.hMax);
            Grid grid = new Grid(multi);
            double radius = single.plyRadius;
            double ring = yarn.RingRadius(radius);
            double alpha = Math.Atan(2 * Math.PI * ring / yarn.plyPitch);
            Configuration[] configurations = new Configuration[yarn.rotationCount];
            for (int c = 0; c < yarn.rotationCount; ++c)
            {
                configurations[c] = new Configuration(yarn.plyCount, radius, ring, alpha, 2 * Math.PI * (c + 0.5) / yarn.rotationCount, grid);
            }
            int total = single.incidentCount * single.positionCount;
            int done = 0;
            Parallel.For(0, total, new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount }, (int index) =>
            {
                int m = index / single.positionCount, n = index % single.positionCount;
                Slice(single, yarn, multi, grid, configurations, m, n);
                int count = System.Threading.Interlocked.Increment(ref done);
                if (log != null && (count % 5 == 0 || count == total))
                {
                    log("multi-ply slices " + count + " / " + total);
                }
            });
            return multi;
        }

        // MultiPlyBuilder Private Methods
        private static void Slice(PlyModel single, YarnDescription yarn, PlyScatteringTable multi, Grid grid, Configuration[] configurations, int m, int n)
        {
            double thetaI = multi.Incident(m);
            double h = multi.Position(n);
            double[] w = new double[] { 0, Math.Cos(thetaI), Math.Sin(thetaI) };
            int kinds = 1 + single.sigma.Length;
            double[][] sums = new double[kinds][];
            for (int kind = 0; kind < kinds; ++kind)
            {
                sums[kind] = new double[grid.count];
            }
            double missSum = 0;
            int valid = 0;
            foreach (Configuration configuration in configurations)
            {
                if (!configuration.Valid(h, single.beamCut))
                {
                    continue;
                }
                ++valid;
                double lit = 0;
                for (int a = 0; a < yarn.plyCount; ++a)
                {
                    if (!configuration.Illuminated(a, h, single.beamCut))
                    {
                        continue;
                    }
                    if (!configuration.Frame(a, w, out double[] frame))
                    {
                        continue;
                    }
                    double hA = configuration.Lateral(a, h, frame);
                    double thetaA = Math.Asin(Math.Max(-1, Math.Min(1, w[0] * frame[6] + w[1] * frame[7] + w[2] * frame[8])));
                    lit += 1 - PlyModelEvaluator.MissFraction(single, thetaA, hA);
                    // (the reflection-only light that goes on to another ply has entered fibers: its scattering belongs to the higher-order tables)
                    LobeSet reflection = PlyModelEvaluator.Reflection(single, thetaA, hA);
                    for (int k = 0; k < single.sigma.Length; ++k)
                    {
                        Contribution(single, yarn, grid, configuration, a, frame, reflection, k, thetaI, k == 0 ? sums[0] : null, sums[1 + k]);
                        LobeSet high = PlyModelEvaluator.HighOrder(single, thetaA, hA, single.sigma[k]);
                        Contribution(single, yarn, grid, configuration, a, frame, high, k, thetaI, sums[1 + k], sums[1 + k]);
                    }
                }
                missSum += Math.Max(0, 1 - lit);
            }
            if (valid == 0)
            {
                // (no valid rotation: the yarn is as a single ply)
                for (int kind = 0; kind < kinds; ++kind)
                {
                    LobeSet set = kind == 0 ? PlyModelEvaluator.Reflection(single, thetaI, h) : PlyModelEvaluator.HighOrder(single, thetaI, h, single.sigma[kind - 1]);
                    for (int d = 0; d < grid.count; ++d)
                    {
                        sums[kind][d] = set.Evaluate(grid.vx[d], grid.vy[d], grid.vz[d]);
                    }
                }
                valid = 1;
                missSum = PlyModelEvaluator.MissFraction(single, thetaI, h);
            }
            multi.rd[m * multi.positionCount + n] = (float)(missSum / valid);
            for (int d = 0; d < grid.count; ++d)
            {
                multi.refl[multi.ReflIndex(m, n) + d] = (float)(sums[0][d] / valid);
            }
            for (int k = 0; k < single.sigma.Length; ++k)
            {
                int baseIndex = multi.HighIndex(m, n, k);
                for (int d = 0; d < grid.count; ++d)
                {
                    multi.high[baseIndex + d] = (float)(sums[1 + k][d] / valid);
                }
            }
        }

        // The direct, convolved and residual scattering of the beam on the primary ply a, added to sum (in the frame of ply 0)
        private static void Contribution(PlyModel single, YarnDescription yarn, Grid grid, Configuration configuration, int primary, double[] frame, LobeSet lobes, int sigmaIndex, double thetaI, double[] directSum, double[] scatterSum)
        {
            if (lobes.count == 0)
            {
                return;
            }
            int count = grid.count;
            double[] fPrimary = new double[count];
            for (int d = 0; d < count; ++d)
            {
                fPrimary[d] = lobes.Evaluate(grid.vx[d] * frame[0] + grid.vy[d] * frame[1] + grid.vz[d] * frame[2],
                                             grid.vx[d] * frame[3] + grid.vy[d] * frame[4] + grid.vz[d] * frame[5],
                                             grid.vx[d] * frame[6] + grid.vy[d] * frame[7] + grid.vz[d] * frame[8]);
            }
            double s1 = 0;
            for (int d = 0; d < count; ++d)
            {
                double escape = configuration.escape[primary][d % grid.phiBins];
                if (directSum != null)
                {
                    directSum[d] += escape * fPrimary[d];
                }
                s1 += (1 - escape) * fPrimary[d] * grid.solid[d];
            }
            if (s1 <= 1e-12 || yarn.plyCount == 1)
            {
                return;
            }
            // The convolution with each secondary ply (S.2.1): the directions of the grid that carry the energy of the primary ply
            double[] conv = new double[count];
            double s2 = 0;
            double[] fSecondary = new double[count];
            for (int p = 0; p < yarn.plyCount; ++p)
            {
                if (p == primary)
                {
                    continue;
                }
                double maximum = 0;
                for (int a = 0; a < grid.thetaBins; a += 2)
                {
                    for (int b = 0; b < grid.phiBins; b += 2)
                    {
                        int d = a * grid.phiBins + b;
                        maximum = Math.Max(maximum, fPrimary[d] * configuration.hitFraction[primary][p][b] * grid.solid[d]);
                    }
                }
                if (maximum <= 0)
                {
                    continue;
                }
                for (int a = 0; a < grid.thetaBins; a += 2)
                {
                    for (int b = 0; b < grid.phiBins; b += 2)
                    {
                        int d = a * grid.phiBins + b;
                        // (the bins are taken in blocks of 2 x 2)
                        double weight = fPrimary[d] * configuration.hitFraction[primary][p][b] * grid.solid[d] * 4;
                        if (weight < 2e-3 * maximum * 4)
                        {
                            continue;
                        }
                        // The ply p is lit from -omega_m
                        double[] wm = new double[] { -grid.vx[d], -grid.vy[d], -grid.vz[d] };
                        if (!configuration.Frame(p, wm, out double[] frameP))
                        {
                            continue;
                        }
                        double thetaP = Math.Asin(Math.Max(-1, Math.Min(1, wm[0] * frameP[6] + wm[1] * frameP[7] + wm[2] * frameP[8])));
                        double offsetX = configuration.hitOffsetX[primary][p][b], offsetY = configuration.hitOffsetY[primary][p][b];
                        double lateral = Configuration.LateralOf(offsetX, offsetY, frameP);
                        LobeSet secondary = PlyModelEvaluator.Reflection(single, thetaP, lateral);
                        secondary.Append(PlyModelEvaluator.HighOrder(single, thetaP, lateral, single.sigma[sigmaIndex]));
                        if (secondary.count == 0)
                        {
                            continue;
                        }
                        s2 += weight * secondary.Integral();
                        for (int o = 0; o < count; ++o)
                        {
                            double value = secondary.Evaluate(grid.vx[o] * frameP[0] + grid.vy[o] * frameP[1] + grid.vz[o] * frameP[2],
                                                              grid.vx[o] * frameP[3] + grid.vy[o] * frameP[4] + grid.vz[o] * frameP[5],
                                                              grid.vx[o] * frameP[6] + grid.vy[o] * frameP[7] + grid.vz[o] * frameP[8]);
                            if (value > 0)
                            {
                                fSecondary[o] = value;
                            }
                            else
                            {
                                fSecondary[o] = 0;
                            }
                        }
                        // (the unoccluded part: another 2D shadow test from the ply p, S.2.1 step 4)
                        for (int o = 0; o < count; ++o)
                        {
                            conv[o] += weight * fSecondary[o] * configuration.escape[p][o % grid.phiBins];
                        }
                    }
                }
            }
            double s3 = 0;
            for (int d = 0; d < count; ++d)
            {
                scatterSum[d] += conv[d];
                s3 += conv[d] * grid.solid[d];
            }
            // The residual term (S.2.2)
            if (s2 <= 1e-12)
            {
                return;
            }
            double sFarField = s3 / s1, sRescatter = (s2 - s3) / s1;
            double residual = s1 * sFarField / Math.Max(1 - sRescatter, 1e-6) - s3;
            if (residual <= 0)
            {
                return;
            }
            double norm = 0;
            double[] band = new double[count];
            double width = yarn.residualWidth;
            for (int d = 0; d < count; ++d)
            {
                double delta = grid.theta[d] + thetaI;
                band[d] = Math.Exp(-0.5 * delta * delta / (width * width)) / (2 * Math.PI);
                norm += band[d] * grid.solid[d];
            }
            if (norm <= 0)
            {
                return;
            }
            for (int d = 0; d < count; ++d)
            {
                scatterSum[d] += residual / norm * band[d];
            }
        }

        // Grid Definition: the outgoing directions of the table
        internal sealed class Grid
        {
            public Grid(PlyScatteringTable table)
            {
                thetaBins = table.thetaBins;
                phiBins = table.phiBins;
                count = thetaBins * phiBins;
                vx = new double[count];
                vy = new double[count];
                vz = new double[count];
                theta = new double[count];
                phi = new double[count];
                solid = new double[count];
                for (int a = 0; a < thetaBins; ++a)
                {
                    for (int b = 0; b < phiBins; ++b)
                    {
                        int d = a * phiBins + b;
                        theta[d] = table.ThetaOut(a);
                        phi[d] = table.PhiOut(b);
                        vx[d] = Math.Cos(theta[d]) * Math.Cos(phi[d]);
                        vy[d] = Math.Cos(theta[d]) * Math.Sin(phi[d]);
                        vz[d] = Math.Sin(theta[d]);
                        solid[d] = table.BinSolidAngle(a);
                    }
                }
            }

            public int thetaBins, phiBins, count;
            public double[] vx, vy, vz, theta, phi, solid;
        }

        // Configuration Definition: one rotation of the plies of the yarn, as seen in the cross section of the ply 0
        internal sealed class Configuration
        {
            public Configuration(int plyCount, double radius, double ring, double alpha, double psi, Grid grid)
            {
                this.plyCount = plyCount;
                this.radius = radius;
                centerX = new double[plyCount];
                centerY = new double[plyCount];
                axes = new double[plyCount][];
                // The ply 0 is at the origin and the center of the yarn is at (cos psi, sin psi) ring away. The axis of the yarn in the frame of
                // the ply 0 (z_0 = cos(alpha) Z + sin(alpha) T_0)
                double[] ringDirection = new double[] { -Math.Cos(psi), -Math.Sin(psi), 0 };
                double[] t0 = new double[] { Math.Sin(psi), -Math.Cos(psi), 0 };
                double ca = Math.Cos(alpha), sa = Math.Sin(alpha);
                double[] yarnAxis = new double[] { ca * 0 - sa * t0[0], -sa * t0[1], ca };
                double[] yarnX = ringDirection;
                double[] yarnY = new double[] { ca * t0[0], ca * t0[1], sa };
                double[] center = new double[] { -ring * ringDirection[0], -ring * ringDirection[1], 0 };
                // (the center of the yarn is at -ring * (direction from the yarn to the ply 0))
                for (int j = 0; j < plyCount; ++j)
                {
                    double delta = 2 * Math.PI * j / plyCount;
                    double cd = Math.Cos(delta), sd = Math.Sin(delta);
                    double[] u = new double[3], tangent = new double[3];
                    for (int c = 0; c < 3; ++c)
                    {
                        u[c] = cd * yarnX[c] + sd * yarnY[c];
                        tangent[c] = -sd * yarnX[c] + cd * yarnY[c];
                    }
                    centerX[j] = center[0] + ring * u[0];
                    centerY[j] = center[1] + ring * u[1];
                    double[] z = new double[3];
                    for (int c = 0; c < 3; ++c)
                    {
                        z[c] = ca * yarnAxis[c] + sa * tangent[c];
                    }
                    double length = Math.Sqrt(z[0] * z[0] + z[1] * z[1] + z[2] * z[2]);
                    axes[j] = new double[] { z[0] / length, z[1] / length, z[2] / length };
                }
                int phiBins = grid.phiBins;
                escape = new double[plyCount][];
                hitFraction = new double[plyCount][][];
                hitOffsetX = new double[plyCount][][];
                hitOffsetY = new double[plyCount][][];
                const int Rays = 24;
                for (int a = 0; a < plyCount; ++a)
                {
                    escape[a] = new double[phiBins];
                    hitFraction[a] = new double[plyCount][];
                    hitOffsetX[a] = new double[plyCount][];
                    hitOffsetY[a] = new double[plyCount][];
                    for (int p = 0; p < plyCount; ++p)
                    {
                        hitFraction[a][p] = new double[phiBins];
                        hitOffsetX[a][p] = new double[phiBins];
                        hitOffsetY[a][p] = new double[phiBins];
                    }
                    for (int b = 0; b < phiBins; ++b)
                    {
                        double phi = 2 * Math.PI * (b + 0.5) / phiBins;
                        double dx = Math.Cos(phi), dy = Math.Sin(phi), nx = -dy, ny = dx;
                        for (int ray = 0; ray < Rays; ++ray)
                        {
                            // (rays spread evenly across the width of the ply, from the points where they leave it)
                            double s = radius * (-1 + 2 * (ray + 0.5) / Rays);
                            double ox = centerX[a] + s * nx + Math.Sqrt(radius * radius - s * s) * dx;
                            double oy = centerY[a] + s * ny + Math.Sqrt(radius * radius - s * s) * dy;
                            int hit = -1;
                            double nearest = double.MaxValue, hx = 0, hy = 0;
                            for (int p = 0; p < plyCount; ++p)
                            {
                                if (p == a)
                                {
                                    continue;
                                }
                                double qx = ox - centerX[p], qy = oy - centerY[p];
                                double bq = qx * dx + qy * dy;
                                double cq = qx * qx + qy * qy - radius * radius;
                                double disc = bq * bq - cq;
                                if (disc <= 0)
                                {
                                    continue;
                                }
                                double t = -bq - Math.Sqrt(disc);
                                if (t > 1e-9 && t < nearest)
                                {
                                    nearest = t;
                                    hit = p;
                                    hx = ox + t * dx - centerX[p];
                                    hy = oy + t * dy - centerY[p];
                                }
                            }
                            if (hit < 0)
                            {
                                escape[a][b] += 1.0 / Rays;
                            }
                            else
                            {
                                hitFraction[a][hit][b] += 1.0 / Rays;
                                hitOffsetX[a][hit][b] += hx;
                                hitOffsetY[a][hit][b] += hy;
                            }
                        }
                        for (int p = 0; p < plyCount; ++p)
                        {
                            if (hitFraction[a][p][b] > 0)
                            {
                                hitOffsetX[a][p][b] /= hitFraction[a][p][b] * Rays;
                                hitOffsetY[a][p][b] /= hitFraction[a][p][b] * Rays;
                            }
                        }
                    }
                }
            }

            // The top of the ply j at the lateral position x
            private double Top(int j, double x)
            {
                double d = x - centerX[j];
                if (Math.Abs(d) >= radius)
                {
                    return double.NegativeInfinity;
                }
                return centerY[j] + Math.Sqrt(radius * radius - d * d);
            }

            // Whether the beam (position h across the ply 0, cut at beamCut) reaches the ply a, whose top is not covered at the
            // point of the beam that is nearest to it
            public bool Illuminated(int a, double h, double beamCut)
            {
                if (Math.Abs(h - centerX[a]) >= radius + beamCut)
                {
                    return false;
                }
                double x = Math.Max(centerX[a] - radius * 0.999, Math.Min(centerX[a] + radius * 0.999, h));
                double top = Top(a, x);
                for (int j = 0; j < plyCount; ++j)
                {
                    if (j != a && Top(j, x) > top)
                    {
                        return false;
                    }
                }
                return true;
            }

            // A rotation is valid when the ply 0 is not buried under the others (Figure 9 b)
            public bool Valid(double h, double beamCut)
            {
                return Illuminated(0, h, beamCut);
            }

            // The frame (x, y, z rows, nine numbers) of the ply a for the incident direction w (to the light), in ply 0 coordinates: the
            // z axis is that of the ply, y the part of w across it, and x = y cross z
            public bool Frame(int a, double[] w, out double[] frame)
            {
                double[] z = axes[a];
                double s = w[0] * z[0] + w[1] * z[1] + w[2] * z[2];
                double[] y = new double[] { w[0] - s * z[0], w[1] - s * z[1], w[2] - s * z[2] };
                double length = Math.Sqrt(y[0] * y[0] + y[1] * y[1] + y[2] * y[2]);
                frame = null;
                if (length < 1e-3)
                {
                    return false;
                }
                y[0] /= length;
                y[1] /= length;
                y[2] /= length;
                double[] x = new double[] { y[1] * z[2] - y[2] * z[1], y[2] * z[0] - y[0] * z[2], y[0] * z[1] - y[1] * z[0] };
                frame = new double[] { x[0], x[1], x[2], y[0], y[1], y[2], z[0], z[1], z[2] };
                return true;
            }

            // The position across the ply a of the beam at h (its lateral position in the ply 0 frame), in the x axis of its frame
            public double Lateral(int a, double h, double[] frame)
            {
                return LateralOf(h - centerX[a], 0, frame);
            }

            public static double LateralOf(double offsetX, double offsetY, double[] frame)
            {
                double length = Math.Sqrt(frame[0] * frame[0] + frame[1] * frame[1]);
                if (length < 1e-6)
                {
                    return 0;
                }
                return (offsetX * frame[0] + offsetY * frame[1]) / length;
            }

            public int plyCount;
            public double radius;
            public double[] centerX, centerY;
            public double[][] axes;
            public double[][] escape;
            public double[][][] hitFraction, hitOffsetX, hitOffsetY;
        }
    }
}
