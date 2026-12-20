// (not in pbrt-v4) fabricplyeval.cs
//
// The evaluation of the fitted ply model (PlyModel) at any incident angle, position and absorption: the lobes of the reflection and of
// the higher-order scattering for the condition (equations S.6 to S.12 of the supplemental document of "Realistic Cloth Rendering with
// a Ray-Wave Hybrid Shading Model"), and the rotation of lobes to another frame (the plies of a yarn have each their own).

using System;

namespace pbrt
{
    // LobeSet Definition: the lobes of one scattering function, in six parameters each (FabricAsg)
    public sealed class LobeSet
    {
        public LobeSet(int capacity)
        {
            q = new double[capacity * FabricAsg.Parameters];
            count = 0;
        }

        public void Add(double[] lobe, int offset, double logScale)
        {
            Array.Copy(lobe, offset, q, count * FabricAsg.Parameters, FabricAsg.Parameters);
            q[count * FabricAsg.Parameters + 5] += logScale;
            // A lobe is never narrower than the divergence of the Gaussian beam (the angle lambda / (pi w0) of its far field, whose
            // intensity is exp(-2 angle^2 / angle0^2)): the sharpness is bounded and the amplitude lowered with the square root of the
            // sharpness, which keeps the energy of the lobe
            for (int axis = 3; axis <= 4; ++axis)
            {
                double excess = q[count * FabricAsg.Parameters + axis] - MaximumLogSharpness;
                if (excess > 0)
                {
                    q[count * FabricAsg.Parameters + axis] = MaximumLogSharpness;
                    q[count * FabricAsg.Parameters + 5] -= 0.5 * excess;
                }
            }
            ++count;
        }

        public double Evaluate(double vx, double vy, double vz)
        {
            if (prepared != count)
            {
                Prepare();
            }
            double sum = 0;
            for (int l = 0; l < count; ++l)
            {
                int o = l * 9;
                double s = vx * frames[o + 6] + vy * frames[o + 7] + vz * frames[o + 8];
                if (s <= 0)
                {
                    continue;
                }
                double a = vx * frames[o] + vy * frames[o + 1] + vz * frames[o + 2];
                double b = vx * frames[o + 3] + vy * frames[o + 4] + vz * frames[o + 5];
                sum += amplitudes[l] * s * Math.Exp(-bandwidthX[l] * a * a - bandwidthY[l] * b * b);
            }
            return sum;
        }

        // The frames and the exponentials of the parameters of the lobes, kept for the many evaluations of a set
        private void Prepare()
        {
            frames = new double[count * 9];
            amplitudes = new double[count];
            bandwidthX = new double[count];
            bandwidthY = new double[count];
            for (int l = 0; l < count; ++l)
            {
                FabricAsg.Frame(q, l * FabricAsg.Parameters, out double[] x, out double[] y, out double[] z);
                Array.Copy(x, 0, frames, l * 9, 3);
                Array.Copy(y, 0, frames, l * 9 + 3, 3);
                Array.Copy(z, 0, frames, l * 9 + 6, 3);
                bandwidthX[l] = Math.Exp(q[l * FabricAsg.Parameters + 3]);
                bandwidthY[l] = Math.Exp(q[l * FabricAsg.Parameters + 4]);
                amplitudes[l] = Math.Exp(q[l * FabricAsg.Parameters + 5]);
            }
            prepared = count;
        }

        public void Invalidate()
        {
            prepared = -1;
        }

        private double[] frames, amplitudes, bandwidthX, bandwidthY;
        private int prepared = -1;

        public void Append(LobeSet other)
        {
            double[] merged = new double[(count + other.count) * FabricAsg.Parameters];
            Array.Copy(q, merged, count * FabricAsg.Parameters);
            Array.Copy(other.q, 0, merged, count * FabricAsg.Parameters, other.count * FabricAsg.Parameters);
            q = merged;
            count += other.count;
            prepared = -1;
        }

        public double Integral()
        {
            double sum = 0;
            for (int l = 0; l < count; ++l)
            {
                sum += FabricAsg.Integral(Math.Exp(q[l * FabricAsg.Parameters + 3]), Math.Exp(q[l * FabricAsg.Parameters + 4]), Math.Exp(q[l * FabricAsg.Parameters + 5]));
            }
            return sum;
        }

        // ln(2 / angle0^2) for the angle0 = 0.55 / (pi 10) of the beam of the waist 10 micrometers and the wavelength 0.55 micrometers
        public static readonly double MaximumLogSharpness = Math.Log(2 / Math.Pow(0.55 / (Math.PI * 10), 2));

        public double[] q;
        public int count;
    }

    // PlyModelEvaluator Definition
    public static class PlyModelEvaluator
    {
        // The position of a condition in the table: the block, and the fraction of it (the corners of the block are at 0 and 1)
        private static void Locate(double value, double lowest, double highest, int count, int blocks, out int block, out double fraction, out double index)
        {
            index = (value - lowest) / (highest - lowest) * (count - 1);
            index = Math.Max(0, Math.Min(count - 1, index));
            block = Math.Min((int)(index / 2), blocks - 1);
            fraction = (index - 2 * block) / 2;
        }

        // The lobe of the reflection of the beam (theta_i, h): the parameters of the four conditions around it, mixed bilinearly
        public static LobeSet Reflection(PlyModel model, double thetaI, double h, bool mirrored = false)
        {
            LobeSet set = new LobeSet(1);
            double position = Math.Abs(h);
            if (position > model.hMax)
            {
                return set;
            }
            Locate(thetaI, -model.thetaMax, model.thetaMax, model.incidentCount, model.blocksTheta, out int mb, out double r, out double indexTheta);
            Locate(position, 0, model.hMax, model.positionCount, model.blocksPosition, out int nb, out double s, out double indexPosition);
            int m0 = (int)Math.Floor(indexTheta), n0 = (int)Math.Floor(indexPosition);
            int m1 = Math.Min(m0 + 1, model.incidentCount - 1), n1 = Math.Min(n0 + 1, model.positionCount - 1);
            double fm = indexTheta - m0, fn = indexPosition - n0;
            double[] q = new double[FabricAsg.Parameters];
            double[] weights = new double[] { (1 - fm) * (1 - fn), (1 - fm) * fn, fm * (1 - fn), fm * fn };
            int[] ms = new int[] { m0, m0, m1, m1 }, ns = new int[] { n0, n1, n0, n1 };
            for (int c = 0; c < 4; ++c)
            {
                int offset = (ms[c] * model.positionCount + ns[c]) * FabricAsg.Parameters;
                for (int p = 0; p < FabricAsg.Parameters; ++p)
                {
                    q[p] += weights[c] * (p == 5 ? Math.Exp(model.refl[offset + p]) : model.refl[offset + p]);
                }
            }
            q[5] = Math.Log(Math.Max(q[5], 1e-300));
            // (the lobes of conditions without reflection are at the floor of the logarithm and their weight is lost in the mix: fine)
            set.Add(q, 0, 0);
            if ((h < 0) != mirrored)
            {
                Mirror(set);
            }
            return set;
        }

        // The lobes of the higher-order scattering of the beam (theta_i, h) for the absorption sigma
        public static LobeSet HighOrder(PlyModel model, double thetaI, double h, double sigma, bool mirrored = false)
        {
            LobeSet set = new LobeSet(PlyModel.LobeCount);
            double position = Math.Abs(h);
            if (position > model.hMax)
            {
                return set;
            }
            Locate(thetaI, -model.thetaMax, model.thetaMax, model.incidentCount, model.blocksTheta, out int mb, out double r, out double indexTheta);
            Locate(position, 0, model.hMax, model.positionCount, model.blocksPosition, out int nb, out double s, out double indexPosition);
            // The interpolation in the absorption (equations S.10 and S.11)
            int k = 0;
            double t = 0;
            if (sigma >= model.sigma[model.sigma.Length - 1])
            {
                k = model.sigma.Length - 1;
            }
            else
            {
                while (k + 1 < model.sigma.Length - 1 && sigma >= model.sigma[k + 1])
                {
                    ++k;
                }
                t = Math.Max(0, (sigma - model.sigma[k]) / (model.sigma[k + 1] - model.sigma[k]));
            }
            double[] q = new double[FabricAsg.Parameters];
            double[] weights = new double[] { (1 - r) * (1 - s), (1 - r) * s, r * (1 - s), r * s };
            for (int l = 0; l < PlyModel.LobeCount; ++l)
            {
                Array.Clear(q, 0, q.Length);
                for (int c = 0; c < 4; ++c)
                {
                    int offset = model.HighIndex(mb, nb, l, c);
                    for (int p = 0; p < FabricAsg.Parameters; ++p)
                    {
                        q[p] += weights[c] * model.high[offset + p];
                    }
                }
                int scaleIndex = model.ScaleIndex(mb, nb, l);
                double scale = (1 - t) * model.scale[scaleIndex + k] + (k + 1 < model.sigma.Length ? t * model.scale[scaleIndex + k + 1] : 0);
                if (scale <= 1e-12)
                {
                    continue;
                }
                set.Add(q, 0, Math.Log(scale));
            }
            if ((h < 0) != mirrored)
            {
                Mirror(set);
            }
            return set;
        }

        // The lobes of the higher-order scattering with no absorption (all of them, whatever their scale), with the block of the condition
        // whose scales s_{l,k} (ScaleIndex) the absorption sigma_k of the table has
        public static LobeSet HighOrderBase(PlyModel model, double thetaI, double h, out int blockTheta, out int blockPosition, bool mirrored = false)
        {
            LobeSet set = new LobeSet(PlyModel.LobeCount);
            double position = Math.Abs(h);
            Locate(thetaI, -model.thetaMax, model.thetaMax, model.incidentCount, model.blocksTheta, out blockTheta, out double r, out double indexTheta);
            Locate(Math.Min(position, model.hMax), 0, model.hMax, model.positionCount, model.blocksPosition, out blockPosition, out double s, out double indexPosition);
            if (position > model.hMax)
            {
                return set;
            }
            double[] q = new double[FabricAsg.Parameters];
            double[] weights = new double[] { (1 - r) * (1 - s), (1 - r) * s, r * (1 - s), r * s };
            for (int l = 0; l < PlyModel.LobeCount; ++l)
            {
                Array.Clear(q, 0, q.Length);
                for (int c = 0; c < 4; ++c)
                {
                    int offset = model.HighIndex(blockTheta, blockPosition, l, c);
                    for (int p = 0; p < FabricAsg.Parameters; ++p)
                    {
                        q[p] += weights[c] * model.high[offset + p];
                    }
                }
                set.Add(q, 0, 0);
            }
            if ((h < 0) != mirrored)
            {
                Mirror(set);
            }
            return set;
        }

        // The part of the beam that meets no fiber (r_d), mixed bilinearly from the four conditions around it
        public static double MissFraction(PlyModel model, double thetaI, double h)
        {
            double position = Math.Abs(h);
            if (position >= model.hMax)
            {
                return 1;
            }
            double indexTheta = Math.Max(0, Math.Min(model.incidentCount - 1, (thetaI + model.thetaMax) / (2 * model.thetaMax) * (model.incidentCount - 1)));
            double indexPosition = Math.Max(0, Math.Min(model.positionCount - 1, position / model.hMax * (model.positionCount - 1)));
            int m0 = (int)Math.Floor(indexTheta), n0 = (int)Math.Floor(indexPosition);
            int m1 = Math.Min(m0 + 1, model.incidentCount - 1), n1 = Math.Min(n0 + 1, model.positionCount - 1);
            double fm = indexTheta - m0, fn = indexPosition - n0;
            return (1 - fm) * (1 - fn) * model.rd[m0 * model.positionCount + n0] + (1 - fm) * fn * model.rd[m0 * model.positionCount + n1] +
                   fm * (1 - fn) * model.rd[m1 * model.positionCount + n0] + fm * fn * model.rd[m1 * model.positionCount + n1];
        }

        // The mirror image across the plane x = 0 of the lobes (negative positions of the beam: phi_o to pi - phi_o)
        public static void Mirror(LobeSet set)
        {
            for (int l = 0; l < set.count; ++l)
            {
                double[] x, y, z;
                FabricAsg.Frame(set.q, l * FabricAsg.Parameters, out x, out y, out z);
                x[0] = -x[0];
                y[0] = -y[0];
                z[0] = -z[0];
                FromAxes(x, y, z, set.q, l * FabricAsg.Parameters);
            }
            set.Invalidate();
        }

        // The lobes in another frame: each axis is turned by the matrix m (row-major 3 x 3, a rotation: the lobe of a direction v of the
        // new frame is the lobe of m^T v in the old one)
        public static LobeSet Rotate(LobeSet set, double[] m)
        {
            LobeSet result = new LobeSet(set.count);
            result.count = set.count;
            Array.Copy(set.q, result.q, set.count * FabricAsg.Parameters);
            for (int l = 0; l < set.count; ++l)
            {
                FabricAsg.Frame(set.q, l * FabricAsg.Parameters, out double[] x, out double[] y, out double[] z);
                FromAxes(Apply(m, x), Apply(m, y), Apply(m, z), result.q, l * FabricAsg.Parameters);
            }
            return result;
        }

        public static double[] Apply(double[] m, double[] v)
        {
            return new double[] { m[0] * v[0] + m[1] * v[1] + m[2] * v[2], m[3] * v[0] + m[4] * v[1] + m[5] * v[2], m[6] * v[0] + m[7] * v[1] + m[8] * v[2] };
        }

        // The angles (theta_z, phi_z, phi_xy) of the frame of three axes (equation S.2 inverted); the bandwidths and the amplitude stay
        public static void FromAxes(double[] x, double[] y, double[] z, double[] q, int offset)
        {
            double theta = Math.Asin(Math.Max(-1, Math.Min(1, z[2])));
            double phi = Math.Atan2(z[1], z[0]);
            double ct = Math.Cos(theta), st = Math.Sin(theta), cp = Math.Cos(phi), sp = Math.Sin(phi);
            double[] x0 = new double[] { -sp, cp, 0 };
            double[] y0 = new double[] { -st * cp, -st * sp, ct };
            // (a frame that is not right-handed is that of a mirror image: the lobe is even in x and in y, so the sign of x is free)
            double[] cross = new double[] { x[1] * y[2] - x[2] * y[1], x[2] * y[0] - x[0] * y[2], x[0] * y[1] - x[1] * y[0] };
            double handed = cross[0] * z[0] + cross[1] * z[1] + cross[2] * z[2];
            double sign = handed < 0 ? -1 : 1;
            double cs = sign * (x[0] * x0[0] + x[1] * x0[1] + x[2] * x0[2]);
            double sn = -sign * (x[0] * y0[0] + x[1] * y0[1] + x[2] * y0[2]);
            q[offset] = theta;
            q[offset + 1] = phi;
            q[offset + 2] = Math.Atan2(sn, cs);
        }
    }
}
