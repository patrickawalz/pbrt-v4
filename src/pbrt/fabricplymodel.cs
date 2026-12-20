// (not in pbrt-v4) fabricplymodel.cs
//
// The single-ply scattering model of Section 5 of "Realistic Cloth Rendering with a Ray-Wave Hybrid Shading Model" (Yu, Walter,
// Marschner, Weidlich 2025): the tables of the simulation (PlyScatteringTable) fitted by anisotropic spherical Gaussians.
//
//   f^refl (theta_i, h; wo)      one ASG lobe for each simulated (theta_i, h) (equation 5)
//   f^high_0 (theta_i, h; wo)    L = 8 lobes for each fitting block of 3 x 3 simulated conditions, the parameters of the nine slices
//                                the bilinear averages of those of the four corners (equations 6, 7, S.3 to S.8)
//   f^high_k (theta_i, h; wo)    the lobes of f^high_0 scaled down by s_{l,k} for the absorption sigma_k (equation S.9), fitted by
//                                least squares and interpolated linearly in sigma (equations S.10 to S.12)
//
// The paper fits with L-BFGS-B; the loss is not stated, and here it is the sum of the squared differences over the bins of the
// outgoing directions weighted by their solid angle.

using System;
using System.IO;
using System.Threading.Tasks;

namespace pbrt
{
    // PlyModel Definition
    public sealed class PlyModel
    {
        public const int LobeCount = 8;

        // PlyModel Public Methods
        public PlyModel(int incidentCount, int positionCount, double[] sigma, double thetaMax, double hMax, double plyRadius, double beamCut, int thetaBins, int phiBins)
        {
            this.thetaBins = thetaBins;
            this.phiBins = phiBins;
            this.incidentCount = incidentCount;
            this.positionCount = positionCount;
            this.sigma = sigma;
            this.thetaMax = thetaMax;
            this.hMax = hMax;
            this.plyRadius = plyRadius;
            this.beamCut = beamCut;
            blocksTheta = (incidentCount - 1) / 2;
            blocksPosition = (positionCount - 1) / 2;
            rd = new double[incidentCount * positionCount];
            refl = new double[incidentCount * positionCount * FabricAsg.Parameters];
            // [block theta][block position][lobe][corner][parameter]
            high = new double[blocksTheta * blocksPosition * LobeCount * 4 * FabricAsg.Parameters];
            scale = new double[blocksTheta * blocksPosition * LobeCount * sigma.Length];
        }

        public int HighIndex(int mb, int nb, int lobe, int corner)
        {
            return ((((mb * blocksPosition) + nb) * LobeCount + lobe) * 4 + corner) * FabricAsg.Parameters;
        }

        public int ScaleIndex(int mb, int nb, int lobe)
        {
            return (((mb * blocksPosition) + nb) * LobeCount + lobe) * sigma.Length;
        }

        public void Save(string path)
        {
            using (BinaryWriter writer = new BinaryWriter(File.Create(path)))
            {
                writer.Write(0x504c4d31);
                writer.Write(incidentCount);
                writer.Write(positionCount);
                writer.Write(sigma.Length);
                writer.Write(thetaMax);
                writer.Write(hMax);
                writer.Write(plyRadius);
                writer.Write(beamCut);
                writer.Write(thetaBins);
                writer.Write(phiBins);
                for (int k = 0; k < sigma.Length; ++k)
                {
                    writer.Write(sigma[k]);
                }
                foreach (double[] array in new double[][] { rd, refl, high, scale })
                {
                    for (int i = 0; i < array.Length; ++i)
                    {
                        writer.Write(array[i]);
                    }
                }
            }
        }

        public static PlyModel Load(string path)
        {
            using (BinaryReader reader = new BinaryReader(File.OpenRead(path)))
            {
                if (reader.ReadInt32() != 0x504c4d31)
                {
                    throw new InvalidDataException(path + ": not a ply model.");
                }
                int incidentCount = reader.ReadInt32(), positionCount = reader.ReadInt32(), sigmaCount = reader.ReadInt32();
                double thetaMax = reader.ReadDouble(), hMax = reader.ReadDouble(), plyRadius = reader.ReadDouble(), beamCut = reader.ReadDouble();
                int thetaBins = reader.ReadInt32(), phiBins = reader.ReadInt32();
                double[] sigma = new double[sigmaCount];
                for (int k = 0; k < sigmaCount; ++k)
                {
                    sigma[k] = reader.ReadDouble();
                }
                PlyModel model = new PlyModel(incidentCount, positionCount, sigma, thetaMax, hMax, plyRadius, beamCut, thetaBins, phiBins);
                foreach (double[] array in new double[][] { model.rd, model.refl, model.high, model.scale })
                {
                    for (int i = 0; i < array.Length; ++i)
                    {
                        array[i] = reader.ReadDouble();
                    }
                }
                return model;
            }
        }

        // PlyModel Public Members
        public readonly int incidentCount, positionCount, blocksTheta, blocksPosition, thetaBins, phiBins;
        public readonly double[] sigma;
        public readonly double thetaMax, hMax, plyRadius, beamCut;
        public readonly double[] rd, refl, high, scale;
    }

    // PlyModelFitter Definition
    public static class PlyModelFitter
    {
        // The weight of the energy of a fit against the plain least squares
        private const double EnergyWeight = 20;

        // PlyModelFitter Public Methods
        public static PlyModel Fit(PlyScatteringTable table, double plyRadius, double beamCut, int iterations, Action<string> log)
        {
            if (table.incidentCount % 2 == 0 || table.positionCount % 2 == 0 || table.incidentCount < 3 || table.positionCount < 3)
            {
                throw new ArgumentException("The simulated conditions are an odd number of incident angles and of positions, at least three of each.");
            }
            PlyModel model = new PlyModel(table.incidentCount, table.positionCount, table.sigma, table.thetaMax, table.hMax, plyRadius, beamCut, table.thetaBins, table.phiBins);
            Directions directions = new Directions(table);
            for (int i = 0; i < model.rd.Length; ++i)
            {
                model.rd[i] = table.rd[i];
            }
            // The reflection: one lobe for each condition, started from the fit of the one before it
            double[] previous = null;
            double worstRefl = 0;
            for (int m = 0; m < table.incidentCount; ++m)
            {
                for (int n = 0; n < table.positionCount; ++n)
                {
                    float[] slice = new float[directions.count];
                    Array.Copy(table.refl, table.ReflIndex(m, n), slice, 0, directions.count);
                    double[] q;
                    double total = directions.Integral(slice);
                    if (total < 1e-6)
                    {
                        q = new double[] { 0, 0, 0, 0, 0, Math.Log(1e-12) };
                    }
                    else
                    {
                        Lbfgs.Objective objective = delegate (double[] x, double[] g)
                        {
                            return SliceObjective(directions, slice, x, g, 1);
                        };
                        // Two starts, the greedy lobe of the peak and the fit of the position before; the better is kept
                        double[] best = null;
                        double bestError = double.MaxValue;
                        for (int attempt = 0; attempt < (previous != null && n > 0 ? 2 : 1); ++attempt)
                        {
                            double[] candidate = attempt == 0 ? InitLobes(directions, slice, 1) : (double[])previous.Clone();
                            double candidateError = Lbfgs.Minimize(objective, candidate, iterations, 8, 1e-12);
                            if (!double.IsNaN(candidateError) && candidateError < bestError)
                            {
                                bestError = candidateError;
                                best = candidate;
                            }
                        }
                        q = best != null ? best : InitLobes(directions, slice, 1);
                        // The amplitude is set so that the lobe has exactly the energy of the slice
                        double lobeEnergy = FabricAsg.Integral(Math.Exp(q[3]), Math.Exp(q[4]), Math.Exp(q[5]));
                        if (lobeEnergy > 0 && !double.IsInfinity(lobeEnergy))
                        {
                            q[5] += Math.Log(total / lobeEnergy);
                        }
                        previous = (double[])q.Clone();
                    }
                    Array.Copy(q, 0, model.refl, (m * table.positionCount + n) * FabricAsg.Parameters, FabricAsg.Parameters);
                    if (total >= 1e-6)
                    {
                        double[] g0 = new double[FabricAsg.Parameters];
                        double error = SliceObjective(directions, slice, q, g0, 1);
                        worstRefl = Math.Max(worstRefl, Math.Sqrt(error / Math.Max(1e-30, directions.SquareIntegral(slice))));
                    }
                }
                previous = null;
            }
            if (log != null)
            {
                log(string.Format("reflection lobes fitted: worst relative error {0:F3}", worstRefl));
            }
            // The higher-order scattering: the blocks of 3 x 3 conditions
            Parallel.For(0, model.blocksTheta * model.blocksPosition, delegate (int block)
            {
                int mb = block / model.blocksPosition, nb = block % model.blocksPosition;
                FitBlock(table, directions, model, mb, nb, iterations, log);
            });
            return model;
        }

        // The largest relative difference between the gradient of the objective of a slice and its finite differences (a test)
        public static double CheckGradient(PlyScatteringTable table, int m, int n)
        {
            Directions directions = new Directions(table);
            float[] slice = new float[directions.count];
            Array.Copy(table.high, table.HighIndex(m, n, 0), slice, 0, directions.count);
            double[] q = InitLobes(directions, slice, 2);
            for (int i = 0; i < q.Length; ++i)
            {
                q[i] += 0.01 * Math.Sin(7 * i + 1);
            }
            double[] g = new double[q.Length], dummy = new double[q.Length];
            SliceObjective(directions, slice, q, g, 2);
            double worst = 0;
            for (int i = 0; i < q.Length; ++i)
            {
                double h = 1e-6;
                double[] qp = (double[])q.Clone(), qm = (double[])q.Clone();
                qp[i] += h;
                qm[i] -= h;
                double numeric = (SliceObjective(directions, slice, qp, dummy, 2) - SliceObjective(directions, slice, qm, dummy, 2)) / (2 * h);
                worst = Math.Max(worst, Math.Abs(numeric - g[i]) / Math.Max(1e-9, Math.Abs(numeric) + Math.Abs(g[i])));
            }
            return worst;
        }

        // PlyModelFitter Private Methods
        private static void FitBlock(PlyScatteringTable table, Directions directions, PlyModel model, int mb, int nb, int iterations, Action<string> log)
        {
            int lobes = PlyModel.LobeCount;
            float[][] slices = new float[9][];
            for (int a = 0; a < 3; ++a)
            {
                for (int b = 0; b < 3; ++b)
                {
                    slices[a * 3 + b] = new float[directions.count];
                    Array.Copy(table.high, table.HighIndex(2 * mb + a, 2 * nb + b, 0), slices[a * 3 + b], 0, directions.count);
                }
            }
            // The corners 00, 02, 20, 22 (the first index is theta_i, the second is h): each started from its own slice, the lobes in the
            // order of those of the first corner
            double[][] corners = new double[4][];
            int[] cornerSlice = new int[] { 0, 2, 6, 8 };
            for (int c = 0; c < 4; ++c)
            {
                corners[c] = InitLobes(directions, slices[cornerSlice[c]], lobes);
                if (c > 0)
                {
                    corners[c] = MatchOrder(corners[0], corners[c], lobes);
                }
            }
            double[] q = new double[lobes * 4 * FabricAsg.Parameters];
            for (int l = 0; l < lobes; ++l)
            {
                for (int c = 0; c < 4; ++c)
                {
                    Array.Copy(corners[c], l * FabricAsg.Parameters, q, (l * 4 + c) * FabricAsg.Parameters, FabricAsg.Parameters);
                }
            }
            Lbfgs.Objective objective = delegate (double[] x, double[] g)
            {
                return BlockObjective(directions, slices, x, g, lobes);
            };
            double error = Lbfgs.Minimize(objective, q, iterations, 12, 1e-13);
            // The amplitudes of the block are scaled so that the energy of the nine fitted slices equals that of the data (the energy of
            // the scattering of the table is conserved: a fit cannot make light, whatever the error of its shape)
            {
                double dataEnergy = 0, fittedEnergy = 0, self = 0, dot = 0, selfData = 0;
                for (int a = 0; a < 3; ++a)
                {
                    for (int b = 0; b < 3; ++b)
                    {
                        double[] fitted = new double[directions.count];
                        for (int l = 0; l < lobes; ++l)
                        {
                            directions.AddLobe(SliceLobe(q, l, a / 2.0, b / 2.0), 0, fitted, 1);
                        }
                        float[] data = slices[a * 3 + b];
                        for (int d = 0; d < directions.count; ++d)
                        {
                            dataEnergy += directions.solid[d] * data[d];
                            fittedEnergy += directions.solid[d] * fitted[d];
                            dot += directions.solid[d] * fitted[d] * data[d];
                            self += directions.solid[d] * fitted[d] * fitted[d];
                            selfData += directions.solid[d] * (double)data[d] * data[d];
                        }
                    }
                }
                if (fittedEnergy > 0 && dataEnergy > 0)
                {
                    double factor = dataEnergy / fittedEnergy;
                    for (int l = 0; l < lobes * 4; ++l)
                    {
                        q[l * FabricAsg.Parameters + 5] += Math.Log(factor);
                    }
                    error = selfData - 2 * factor * dot + factor * factor * self;
                }
            }
            double reference = 0;
            for (int s = 0; s < 9; ++s)
            {
                reference += directions.SquareIntegral(slices[s]);
            }
            for (int l = 0; l < lobes; ++l)
            {
                for (int c = 0; c < 4; ++c)
                {
                    Array.Copy(q, (l * 4 + c) * FabricAsg.Parameters, model.high, model.HighIndex(mb, nb, l, c), FabricAsg.Parameters);
                }
            }
            // The scale-downs for the absorption
            int sigmaCount = table.sigma.Length;
            double[][] lobeValues = new double[9 * lobes][];
            for (int a = 0; a < 3; ++a)
            {
                for (int b = 0; b < 3; ++b)
                {
                    for (int l = 0; l < lobes; ++l)
                    {
                        double[] qs = SliceLobe(q, l, a / 2.0, b / 2.0);
                        double[] values = new double[directions.count];
                        directions.AddLobe(qs, 0, values, 1);
                        lobeValues[(a * 3 + b) * lobes + l] = values;
                    }
                }
            }
            for (int k = 0; k < sigmaCount; ++k)
            {
                double[] s = new double[lobes];
                if (k == 0)
                {
                    for (int l = 0; l < lobes; ++l)
                    {
                        s[l] = 1;
                    }
                }
                else
                {
                    double[,] normal = new double[lobes, lobes];
                    double[] rhs = new double[lobes];
                    for (int slice = 0; slice < 9; ++slice)
                    {
                        float[] data = new float[directions.count];
                        Array.Copy(table.high, table.HighIndex(2 * mb + slice / 3, 2 * nb + slice % 3, k), data, 0, directions.count);
                        for (int i = 0; i < lobes; ++i)
                        {
                            double[] gi = lobeValues[slice * lobes + i];
                            for (int j = i; j < lobes; ++j)
                            {
                                double[] gj = lobeValues[slice * lobes + j];
                                double sum = 0;
                                for (int d = 0; d < directions.count; ++d)
                                {
                                    sum += directions.solid[d] * gi[d] * gj[d];
                                }
                                normal[i, j] += sum;
                                if (j != i)
                                {
                                    normal[j, i] += sum;
                                }
                            }
                            double right = 0;
                            for (int d = 0; d < directions.count; ++d)
                            {
                                right += directions.solid[d] * gi[d] * data[d];
                            }
                            rhs[i] += right;
                        }
                    }
                    s = NonNegativeLeastSquares(normal, rhs, lobes);
                }
                for (int l = 0; l < lobes; ++l)
                {
                    model.scale[model.ScaleIndex(mb, nb, l) + k] = s[l];
                }
            }
            if (log != null)
            {
                log(string.Format("block ({0}, {1}) fitted: relative error {2:F3}", mb, nb, Math.Sqrt(error / Math.Max(1e-30, reference))));
            }
        }

        // The parameters of the lobe l of the slice (r, s) of a block, the bilinear mix of the corners (equation S.7)
        public static double[] SliceLobe(double[] q, int lobe, double r, double s)
        {
            double[] result = new double[FabricAsg.Parameters];
            double[] weights = new double[] { (1 - r) * (1 - s), (1 - r) * s, r * (1 - s), r * s };
            for (int c = 0; c < 4; ++c)
            {
                for (int p = 0; p < FabricAsg.Parameters; ++p)
                {
                    result[p] += weights[c] * q[(lobe * 4 + c) * FabricAsg.Parameters + p];
                }
            }
            return result;
        }

        private static double BlockObjective(Directions directions, float[][] slices, double[] q, double[] gradient, int lobes)
        {
            Array.Clear(gradient, 0, gradient.Length);
            double error = 0;
            double[] residual = new double[directions.count];
            double[] lobeGradient = new double[FabricAsg.Parameters], energyGradient = new double[FabricAsg.Parameters];
            for (int a = 0; a < 3; ++a)
            {
                for (int b = 0; b < 3; ++b)
                {
                    double r = a / 2.0, s = b / 2.0;
                    double[] weights = new double[] { (1 - r) * (1 - s), (1 - r) * s, r * (1 - s), r * s };
                    float[] data = slices[a * 3 + b];
                    for (int d = 0; d < directions.count; ++d)
                    {
                        residual[d] = -data[d];
                    }
                    double[][] lobeParameters = new double[lobes][];
                    for (int l = 0; l < lobes; ++l)
                    {
                        lobeParameters[l] = SliceLobe(q, l, r, s);
                        directions.AddLobe(lobeParameters[l], 0, residual, 1);
                    }
                    double fitted = 0, target = directions.Integral(data), power = directions.SquareIntegral(data);
                    for (int d = 0; d < directions.count; ++d)
                    {
                        error += directions.solid[d] * residual[d] * residual[d];
                        fitted += directions.solid[d] * (residual[d] + data[d]);
                    }
                    // (the energy of the fit is that of the data: a term that the plain least squares of noisy data does not hold)
                    double lambda = EnergyWeight * power / Math.Max(target * target, 1e-30);
                    double excess = fitted - target;
                    error += lambda * excess * excess;
                    for (int l = 0; l < lobes; ++l)
                    {
                        directions.LobeGradient(lobeParameters[l], residual, lobeGradient);
                        directions.LobeGradient(lobeParameters[l], directions.half, energyGradient);
                        for (int c = 0; c < 4; ++c)
                        {
                            for (int p = 0; p < FabricAsg.Parameters; ++p)
                            {
                                gradient[(l * 4 + c) * FabricAsg.Parameters + p] += weights[c] * (lobeGradient[p] + 2 * lambda * excess * energyGradient[p]);
                            }
                        }
                    }
                }
            }
            return error;
        }

        private static double SliceObjective(Directions directions, float[] data, double[] q, double[] gradient, int lobes, double energyWeight = EnergyWeight)
        {
            Array.Clear(gradient, 0, gradient.Length);
            double[] residual = new double[directions.count];
            for (int d = 0; d < directions.count; ++d)
            {
                residual[d] = -data[d];
            }
            for (int l = 0; l < lobes; ++l)
            {
                directions.AddLobe(q, l * FabricAsg.Parameters, residual, 1);
            }
            double error = 0, fitted = 0, target = directions.Integral(data), power = directions.SquareIntegral(data);
            for (int d = 0; d < directions.count; ++d)
            {
                error += directions.solid[d] * residual[d] * residual[d];
                fitted += directions.solid[d] * (residual[d] + data[d]);
            }
            double lambda = energyWeight * power / Math.Max(target * target, 1e-30);
            double excess = fitted - target;
            error += lambda * excess * excess;
            double[] lobeGradient = new double[FabricAsg.Parameters], energyGradient = new double[FabricAsg.Parameters];
            for (int l = 0; l < lobes; ++l)
            {
                double[] one = new double[FabricAsg.Parameters];
                Array.Copy(q, l * FabricAsg.Parameters, one, 0, FabricAsg.Parameters);
                directions.LobeGradient(one, residual, lobeGradient);
                directions.LobeGradient(one, directions.half, energyGradient);
                for (int p = 0; p < FabricAsg.Parameters; ++p)
                {
                    gradient[l * FabricAsg.Parameters + p] += lobeGradient[p] + 2 * lambda * excess * energyGradient[p];
                }
            }
            return error;
        }

        // The lobes from the peaks of the data, the greedy start of the fit: the lobe at the largest remaining value, the widths from the
        // second moments of the data around it, subtracted from what remains
        private static double[] InitLobes(Directions directions, float[] data, int lobes)
        {
            double[] residual = new double[directions.count];
            for (int d = 0; d < directions.count; ++d)
            {
                residual[d] = data[d];
            }
            double[] q = new double[lobes * FabricAsg.Parameters];
            double binSize = Math.PI / directions.thetaBins;
            for (int l = 0; l < lobes; ++l)
            {
                int peak = 0;
                for (int d = 1; d < directions.count; ++d)
                {
                    if (residual[d] > residual[peak])
                    {
                        peak = d;
                    }
                }
                double value = Math.Max(residual[peak], 1e-9);
                double theta = directions.theta[peak], phi = directions.phi[peak];
                double ct = Math.Cos(theta), st = Math.Sin(theta), cp = Math.Cos(phi), sp = Math.Sin(phi);
                double[] z = new double[] { ct * cp, ct * sp, st };
                double[] east = new double[] { -sp, cp, 0 };
                double[] north = new double[] { -st * cp, -st * sp, ct };
                double sumWeight = 0, sumA = 0, sumB = 0;
                for (int d = 0; d < directions.count; ++d)
                {
                    double dot = directions.vx[d] * z[0] + directions.vy[d] * z[1] + directions.vz[d] * z[2];
                    if (dot < 0.7 || residual[d] <= 0)
                    {
                        continue;
                    }
                    double a = directions.vx[d] * east[0] + directions.vy[d] * east[1] + directions.vz[d] * east[2];
                    double b = directions.vx[d] * north[0] + directions.vy[d] * north[1] + directions.vz[d] * north[2];
                    double w = residual[d] * directions.solid[d];
                    sumWeight += w;
                    sumA += w * a * a;
                    sumB += w * b * b;
                }
                double minimum = 0.6 * binSize;
                double sigmaA = Math.Max(minimum, Math.Sqrt(sumA / Math.Max(sumWeight, 1e-30)));
                double sigmaB = Math.Max(minimum, Math.Sqrt(sumB / Math.Max(sumWeight, 1e-30)));
                q[l * FabricAsg.Parameters] = theta;
                q[l * FabricAsg.Parameters + 1] = phi;
                q[l * FabricAsg.Parameters + 2] = 0;
                q[l * FabricAsg.Parameters + 3] = Math.Log(1 / (2 * sigmaA * sigmaA));
                q[l * FabricAsg.Parameters + 4] = Math.Log(1 / (2 * sigmaB * sigmaB));
                q[l * FabricAsg.Parameters + 5] = Math.Log(value);
                directions.AddLobe(q, l * FabricAsg.Parameters, residual, -1);
            }
            return q;
        }

        // The lobes of `other` in the order of the lobes of `reference` (each to the nearest of those left)
        private static double[] MatchOrder(double[] reference, double[] other, int lobes)
        {
            double[] result = new double[other.Length];
            bool[] used = new bool[lobes], filled = new bool[lobes];
            double[,] distance = new double[lobes, lobes];
            for (int i = 0; i < lobes; ++i)
            {
                for (int j = 0; j < lobes; ++j)
                {
                    double[] zi = FabricAsgZ(reference, i), zj = FabricAsgZ(other, j);
                    double dot = zi[0] * zj[0] + zi[1] * zj[1] + zi[2] * zj[2];
                    distance[i, j] = Math.Acos(Math.Max(-1, Math.Min(1, dot)));
                }
            }
            for (int round = 0; round < lobes; ++round)
            {
                double best = double.MaxValue;
                int bi = 0, bj = 0;
                for (int i = 0; i < lobes; ++i)
                {
                    for (int j = 0; j < lobes; ++j)
                    {
                        if (!filled[i] && !used[j] && distance[i, j] < best)
                        {
                            best = distance[i, j];
                            bi = i;
                            bj = j;
                        }
                    }
                }
                filled[bi] = true;
                used[bj] = true;
                Array.Copy(other, bj * FabricAsg.Parameters, result, bi * FabricAsg.Parameters, FabricAsg.Parameters);
            }
            return result;
        }

        private static double[] FabricAsgZ(double[] q, int lobe)
        {
            FabricAsg.Frame(q, lobe * FabricAsg.Parameters, out double[] x, out double[] y, out double[] z);
            return z;
        }

        // The least squares with the constraint of non-negative unknowns, by the coordinate descent on the normal equations
        private static double[] NonNegativeLeastSquares(double[,] normal, double[] rhs, int n)
        {
            double[] s = new double[n];
            for (int i = 0; i < n; ++i)
            {
                s[i] = normal[i, i] > 0 ? Math.Max(0, rhs[i] / normal[i, i]) : 0;
            }
            for (int sweep = 0; sweep < 400; ++sweep)
            {
                double change = 0;
                for (int i = 0; i < n; ++i)
                {
                    if (normal[i, i] <= 1e-30)
                    {
                        continue;
                    }
                    double sum = rhs[i];
                    for (int j = 0; j < n; ++j)
                    {
                        if (j != i)
                        {
                            sum -= normal[i, j] * s[j];
                        }
                    }
                    double value = Math.Max(0, sum / normal[i, i]);
                    change = Math.Max(change, Math.Abs(value - s[i]));
                    s[i] = value;
                }
                if (change < 1e-10)
                {
                    break;
                }
            }
            return s;
        }

        // Directions Definition: the bins of the outgoing directions, shared by all the fits
        internal sealed class Directions
        {
            public Directions(PlyScatteringTable table)
            {
                thetaBins = table.thetaBins;
                count = table.thetaBins * table.phiBins;
                vx = new double[count];
                vy = new double[count];
                vz = new double[count];
                theta = new double[count];
                phi = new double[count];
                solid = new double[count];
                half = new double[count];
                for (int a = 0; a < table.thetaBins; ++a)
                {
                    for (int b = 0; b < table.phiBins; ++b)
                    {
                        int i = a * table.phiBins + b;
                        theta[i] = table.ThetaOut(a);
                        phi[i] = table.PhiOut(b);
                        vx[i] = Math.Cos(theta[i]) * Math.Cos(phi[i]);
                        vy[i] = Math.Cos(theta[i]) * Math.Sin(phi[i]);
                        vz[i] = Math.Sin(theta[i]);
                        solid[i] = table.BinSolidAngle(a);
                        half[i] = 0.5;
                    }
                }
            }

            public double Integral(float[] data)
            {
                double sum = 0;
                for (int d = 0; d < count; ++d)
                {
                    sum += data[d] * solid[d];
                }
                return sum;
            }

            public double SquareIntegral(float[] data)
            {
                double sum = 0;
                for (int d = 0; d < count; ++d)
                {
                    sum += data[d] * (double)data[d] * solid[d];
                }
                return sum;
            }

            // target += sign * G(q) over the bins
            public void AddLobe(double[] q, int offset, double[] target, double sign)
            {
                FabricAsg.Frame(q, offset, out double[] x, out double[] y, out double[] z);
                double mu1 = Math.Exp(q[offset + 3]), mu2 = Math.Exp(q[offset + 4]), c = sign * Math.Exp(q[offset + 5]);
                for (int d = 0; d < count; ++d)
                {
                    double s = vx[d] * z[0] + vy[d] * z[1] + vz[d] * z[2];
                    if (s <= 0)
                    {
                        continue;
                    }
                    double a = vx[d] * x[0] + vy[d] * x[1] + vz[d] * x[2];
                    double b = vx[d] * y[0] + vy[d] * y[1] + vz[d] * y[2];
                    target[d] += c * s * Math.Exp(-mu1 * a * a - mu2 * b * b);
                }
            }

            // The gradient of sum_d solid_d residual_d^2 with respect to the six parameters of the lobe (the lobe is part of the residual)
            public void LobeGradient(double[] q, double[] residual, double[] gradient)
            {
                Array.Clear(gradient, 0, FabricAsg.Parameters);
                double t = q[0], p = q[1], psi = q[2];
                double ct = Math.Cos(t), st = Math.Sin(t), cp = Math.Cos(p), sp = Math.Sin(p), cs = Math.Cos(psi), sn = Math.Sin(psi);
                double[] z = new double[] { ct * cp, ct * sp, st };
                double[] x0 = new double[] { -sp, cp, 0 };
                double[] y0 = new double[] { -st * cp, -st * sp, ct };
                double[] x = new double[3], y = new double[3];
                for (int i = 0; i < 3; ++i)
                {
                    x[i] = cs * x0[i] - sn * y0[i];
                    y[i] = sn * x0[i] + cs * y0[i];
                }
                // The derivatives of the frame
                double[] dzdt = y0;
                double[] dzdp = new double[] { ct * x0[0], ct * x0[1], ct * x0[2] };
                double[] dx0dp = new double[] { -cp, -sp, 0 };
                double[] dy0dp = new double[] { st * sp, -st * cp, 0 };
                double[] dy0dt = new double[] { -z[0], -z[1], -z[2] };
                double[] dxdt = new double[3], dydt = new double[3], dxdp = new double[3], dydp = new double[3], dxdpsi = new double[3], dydpsi = new double[3];
                for (int i = 0; i < 3; ++i)
                {
                    dxdt[i] = -sn * dy0dt[i];
                    dydt[i] = cs * dy0dt[i];
                    dxdp[i] = cs * dx0dp[i] - sn * dy0dp[i];
                    dydp[i] = sn * dx0dp[i] + cs * dy0dp[i];
                    dxdpsi[i] = -y[i];
                    dydpsi[i] = x[i];
                }
                double mu1 = Math.Exp(q[3]), mu2 = Math.Exp(q[4]), c = Math.Exp(q[5]);
                double gt = 0, gp = 0, gpsi = 0, gmu1 = 0, gmu2 = 0, gc = 0;
                for (int d = 0; d < count; ++d)
                {
                    double s = vx[d] * z[0] + vy[d] * z[1] + vz[d] * z[2];
                    if (s <= 0)
                    {
                        continue;
                    }
                    double a = vx[d] * x[0] + vy[d] * x[1] + vz[d] * x[2];
                    double b = vx[d] * y[0] + vy[d] * y[1] + vz[d] * y[2];
                    double value = c * s * Math.Exp(-mu1 * a * a - mu2 * b * b);
                    double w = 2 * solid[d] * residual[d];
                    double dotDzdt = vx[d] * dzdt[0] + vy[d] * dzdt[1] + vz[d] * dzdt[2];
                    double dotDzdp = vx[d] * dzdp[0] + vy[d] * dzdp[1] + vz[d] * dzdp[2];
                    double dadt = vx[d] * dxdt[0] + vy[d] * dxdt[1] + vz[d] * dxdt[2];
                    double dadp = vx[d] * dxdp[0] + vy[d] * dxdp[1] + vz[d] * dxdp[2];
                    double dadpsi = vx[d] * dxdpsi[0] + vy[d] * dxdpsi[1] + vz[d] * dxdpsi[2];
                    double dbdt = vx[d] * dydt[0] + vy[d] * dydt[1] + vz[d] * dydt[2];
                    double dbdp = vx[d] * dydp[0] + vy[d] * dydp[1] + vz[d] * dydp[2];
                    double dbdpsi = vx[d] * dydpsi[0] + vy[d] * dydpsi[1] + vz[d] * dydpsi[2];
                    gt += w * value * (dotDzdt / s - 2 * mu1 * a * dadt - 2 * mu2 * b * dbdt);
                    gp += w * value * (dotDzdp / s - 2 * mu1 * a * dadp - 2 * mu2 * b * dbdp);
                    gpsi += w * value * (-2 * mu1 * a * dadpsi - 2 * mu2 * b * dbdpsi);
                    gmu1 += w * value * (-mu1 * a * a);
                    gmu2 += w * value * (-mu2 * b * b);
                    gc += w * value;
                }
                gradient[0] = gt;
                gradient[1] = gp;
                gradient[2] = gpsi;
                gradient[3] = gmu1;
                gradient[4] = gmu2;
                gradient[5] = gc;
            }

            public readonly int thetaBins, count;
            public readonly double[] vx, vy, vz, theta, phi, solid, half;
        }
    }
}
