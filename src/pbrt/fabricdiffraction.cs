// (not in pbrt-v4) fabricdiffraction.cs
//
// The diffraction of Section 6.1 of "Realistic Cloth Rendering with a Ray-Wave Hybrid Shading Model" (Yu, Walter, Marschner,
// Weidlich 2025) and Section 4 of its supplemental document: the far field of a Gaussian beam through a rectangular aperture
// A = (x_w, x_e, y_s, y_n) of the plane that is perpendicular to the z axis (Kirchhoff, equations 11 and 12)
//
//   I (A, lambda, xi_i; xi_o) = 1 / (4 lambda^2) (|xi_i.z| + |xi_o.z|)^2 |K (A, f_x, f_y)|^2
//   K (A, f_x, f_y)          = int_{x_w}^{x_e} int_{y_s}^{y_n} exp (-(x^2 + y^2) / w_0^2) exp (-2 pi i (f_x x + f_y y)) dy dx
//   f_x = (xi_i.x + xi_o.x) / lambda       f_y = (xi_i.y + xi_o.y) / lambda
//
// K is a product of two integrals, one for each axis. Two models are built on it:
//   weave-gap diffraction (equations 13 to 16): K is tabulated for the apertures x_w = -x_e, y_s = -y_n, with x_e, y_n up to d_cut,
//   and the position of the beam in the aperture only changes the saturation of the colors (a correction heuristic)
//   ply-edge diffraction (equations 17 and 18): the aperture A = (R - h, d_cut, -d_cut, d_cut) of a beam that extends beyond the
//   edge of a ply, whose pattern is approximated by one ASG lobe whose bandwidths mu_1 and mu_2 are tabulated for (lambda, theta_i, h)

using System;
using System.IO;

namespace pbrt
{
    // BeamIntegral Definition: the integral over one axis of the Gaussian of the beam times a plane wave
    public static class BeamIntegral
    {
        // int_{low}^{high} exp (-x^2 / w0^2) exp (-2 pi i f x) dx, by Gauss-Legendre panels short enough for the oscillations
        public static void Evaluate(double low, double high, double frequency, double waist, out double real, out double imaginary)
        {
            real = 0;
            imaginary = 0;
            if (high <= low)
            {
                return;
            }
            int panels = Math.Max(1, (int)Math.Ceiling((high - low) * Math.Max(1, Math.Abs(frequency)) / 1.5));
            panels = Math.Min(panels, 4096);
            double width = (high - low) / panels;
            for (int panel = 0; panel < panels; ++panel)
            {
                double center = low + (panel + 0.5) * width;
                for (int i = 0; i < Nodes.Length; ++i)
                {
                    double x = center + 0.5 * width * Nodes[i];
                    double weight = 0.5 * width * Weights[i] * Math.Exp(-x * x / (waist * waist));
                    double phase = -2 * Math.PI * frequency * x;
                    real += weight * Math.Cos(phase);
                    imaginary += weight * Math.Sin(phase);
                }
            }
        }

        // The power of the beam through the interval: int exp (-x^2 / w0^2) dx
        public static double Power(double low, double high, double waist)
        {
            return 0.5 * Math.Sqrt(Math.PI) * waist * (FabricAsg.Erf(high / waist) - FabricAsg.Erf(low / waist));
        }

        private static readonly double[] Nodes = new double[] { -0.9602898564975363, -0.7966664774136267, -0.5255324099163290, -0.1834346424956498,
                                                                 0.1834346424956498, 0.5255324099163290, 0.7966664774136267, 0.9602898564975363 };
        private static readonly double[] Weights = new double[] { 0.1012285362903763, 0.2223810344533745, 0.3137066458778873, 0.3626837833783620,
                                                                   0.3626837833783620, 0.3137066458778873, 0.2223810344533745, 0.1012285362903763 };
    }

    // GapDiffraction Definition: the table of the weave-gap diffraction
    public sealed class GapDiffraction
    {
        public const int ApertureCount = 24;

        public GapDiffraction(double waist, double beamCut)
        {
            this.waist = waist;
            this.beamCut = beamCut;
            // (the table of a symmetric aperture [-a, a]: K(a, f) is real and even in f)
            frequencyStep = 0.004;
            frequencyCount = (int)(2.0 / 0.38 / frequencyStep) + 2;
            table = new float[ApertureCount * frequencyCount];
            cdf = new double[ApertureCount * frequencyCount];
            for (int i = 0; i < ApertureCount; ++i)
            {
                double a = Half(i);
                for (int j = 0; j < frequencyCount; ++j)
                {
                    BeamIntegral.Evaluate(-a, a, j * frequencyStep, waist, out double real, out double imaginary);
                    table[i * frequencyCount + j] = (float)real;
                }
                double sum = 0;
                for (int j = 0; j < frequencyCount; ++j)
                {
                    sum += (double)table[i * frequencyCount + j] * table[i * frequencyCount + j];
                    cdf[i * frequencyCount + j] = sum;
                }
                rowSum[i] = sum;
                for (int j = 0; j < frequencyCount; ++j)
                {
                    cdf[i * frequencyCount + j] /= sum;
                }
            }
        }

        // The density (per unit frequency, over both signs) of the frequency f of the pattern of the aperture row i
        private double RowDensity(int i, double frequency)
        {
            double position = Math.Abs(frequency) / frequencyStep;
            if (position >= frequencyCount - 1)
            {
                return 0;
            }
            // (constant over the bin of the node j, the mass that SampleAxis gives to it)
            int j = (int)position;
            double k = table[i * frequencyCount + j];
            // (the density is the square of the table over the sum of the squares, over the step and both signs)
            return 0.5 * k * k / (rowSum[i] * frequencyStep);
        }

        // The density and the sample of the frequency of the pattern across one axis for the half size of the aperture, as a mixture
        // of the two rows of the table around it
        public double AxisDensity(double half, double frequency)
        {
            RowMix(half, out int i0, out int i1, out double t);
            return (1 - t) * RowDensity(i0, frequency) + t * RowDensity(i1, frequency);
        }

        public double SampleAxis(double half, double u1, double u2)
        {
            RowMix(half, out int i0, out int i1, out double t);
            int row = u1 < 1 - t ? i0 : i1;
            u1 = u1 < 1 - t ? u1 / (1 - t) : (u1 - (1 - t)) / t;
            // (the sign by the first random number, the magnitude by the cumulative sum)
            double sign = u1 < 0.5 ? -1 : 1;
            double target = u2;
            int lo = 0, hi = frequencyCount - 1;
            while (lo < hi)
            {
                int mid = (lo + hi) / 2;
                if (cdf[row * frequencyCount + mid] < target)
                {
                    lo = mid + 1;
                }
                else
                {
                    hi = mid;
                }
            }
            // (uniform in the bin, by the rest of the first random number)
            double jitter = u1 < 0.5 ? 2 * u1 : 2 * u1 - 1;
            return sign * (lo + Math.Min(0.999999, jitter)) * frequencyStep;
        }

        private void RowMix(double half, out int i0, out int i1, out double t)
        {
            double aperture = Math.Max(0, Math.Min(ApertureCount - 1, half / beamCut * ApertureCount - 1));
            i0 = (int)Math.Floor(aperture);
            i1 = Math.Min(i0 + 1, ApertureCount - 1);
            t = aperture - i0;
        }

        // The half size of the aperture i of the table
        public double Half(int i)
        {
            return beamCut * (i + 1) / ApertureCount;
        }

        // K of the symmetric aperture of half sizes ax, ay (up to the beam cut) at the frequencies (fx, fy)
        public double K(double ax, double ay, double fx, double fy)
        {
            return Axis(ax, fx) * Axis(ay, fy);
        }

        public double Axis(double half, double frequency)
        {
            double aperture = Math.Max(0, Math.Min(ApertureCount - 1, half / beamCut * ApertureCount - 1));
            int i0 = (int)Math.Floor(aperture);
            int i1 = Math.Min(i0 + 1, ApertureCount - 1);
            double t = aperture - i0;
            double position = Math.Abs(frequency) / frequencyStep;
            if (position >= frequencyCount - 1)
            {
                return 0;
            }
            int j0 = (int)position;
            double u = position - j0;
            double v0 = (1 - u) * table[i0 * frequencyCount + j0] + u * table[i0 * frequencyCount + j0 + 1];
            double v1 = (1 - u) * table[i1 * frequencyCount + j0] + u * table[i1 * frequencyCount + j0 + 1];
            return (1 - t) * v0 + t * v1;
        }

        // f^gap of equation 15, per steradian of the outgoing direction (in the aperture frame: z is the normal, pointing to the light
        // side; the incident direction xi_i has z > 0 and the transmitted xi_o has z < 0). The half sizes are those of the symmetric
        // aperture that has the size of the actual one.
        public double Evaluate(double ax, double ay, double wavelength, double[] xi, double[] xo)
        {
            double fx = (xi[0] + xo[0]) / wavelength, fy = (xi[1] + xo[1]) / wavelength;
            double k = K(ax, ay, fx, fy);
            double sum = (Math.Abs(xi[2]) + Math.Abs(xo[2])) / wavelength;
            double power = Power(ax, ay);
            return sum * sum * k * k / (4 * power * Math.Abs(xi[2])) * Normalization;
        }

        // The power of the beam through the symmetric aperture (equation 16). The paper integrates the field e^{-r^2/w0^2}; the power
        // is that of the intensity |U_0|^2 = e^{-2 r^2/w0^2}, which is what the far field integrates to (Parseval), so that the pattern
        // carries exactly the power that goes through the aperture
        public double Power(double ax, double ay)
        {
            double intensityWaist = waist / Math.Sqrt(2);
            return BeamIntegral.Power(-ax, ax, intensityWaist) * BeamIntegral.Power(-ay, ay, intensityWaist);
        }

        // The intensity of equation 11 is per unit of the integrated beam: the constant that makes the pattern of the full beam (the
        // aperture of the beam cut) integrate to the power that passes, measured by Calibrate
        public double Normalization = 1;

        // Calibrate: the integral of f^gap over the forward hemisphere of the full aperture at normal incidence must be one; the
        // constant of the model is set here
        public void Calibrate(double wavelength)
        {
            Normalization = 1;
            double integral = Integral(beamCut, beamCut, wavelength, new double[] { 0, 0, 1 }, false);
            Normalization = 1 / integral;
        }

        // The integral of f^gap over the outgoing directions of the lower hemisphere (the measure is the solid angle when projected is
        // false and the projected solid angle when it is true)
        public double Integral(double ax, double ay, double wavelength, double[] xi, bool projected = false)
        {
            // (the grid is on (xi_o.x, xi_o.y), centered on the direction that goes on, over the extent of the pattern)
            double extent = Math.Min(2, 40 * wavelength / (2 * Math.PI * Math.Min(Math.Min(ax, ay), waist)) + 0.05);
            int count = 800;
            double step = 2 * extent / count;
            double sum = 0;
            for (int i = 0; i < count; ++i)
            {
                double x = -xi[0] - extent + (i + 0.5) * step;
                for (int j = 0; j < count; ++j)
                {
                    double y = -xi[1] - extent + (j + 0.5) * step;
                    double z2 = 1 - x * x - y * y;
                    if (z2 <= 1e-6)
                    {
                        continue;
                    }
                    double z = Math.Sqrt(z2);
                    double[] xo = new double[] { x, y, -z };
                    sum += Evaluate(ax, ay, wavelength, xi, xo) * (projected ? 1 : 1 / z) * step * step;
                }
            }
            return sum;
        }

        public readonly double waist, beamCut;
        public readonly double frequencyStep;
        public readonly int frequencyCount;
        private readonly float[] table;
        private readonly double[] cdf;
        private readonly double[] rowSum = new double[ApertureCount];
    }

    // EdgeDiffraction Definition: the bandwidths of the lobe of ply-edge diffraction
    public sealed class EdgeDiffraction
    {
        public const int WavelengthCount = 7;
        public const double WavelengthMinimum = 0.4, WavelengthMaximum = 0.7;

        public EdgeDiffraction(double plyRadius, double waist, double beamCut, int incidentCount, double thetaMax, int positionCount)
        {
            this.plyRadius = plyRadius;
            this.waist = waist;
            this.beamCut = beamCut;
            this.incidentCount = incidentCount;
            this.thetaMax = thetaMax;
            this.positionCount = positionCount;
            mu1 = new double[WavelengthCount * incidentCount * positionCount];
            mu2 = new double[WavelengthCount * incidentCount * positionCount];
            for (int l = 0; l < WavelengthCount; ++l)
            {
                double wavelength = Wavelength(l);
                for (int m = 0; m < incidentCount; ++m)
                {
                    double theta = Incident(m);
                    for (int n = 0; n < positionCount; ++n)
                    {
                        double h = Position(n);
                        // The aperture of equation 17: A = (R - h, d_cut, -d_cut, d_cut)
                        double xw = Math.Max(-beamCut, Math.Min(beamCut * 0.999, plyRadius - h));
                        // a is the coordinate across the ply (the aperture x axis) and b that of the meridian of the lobe (the y axis of the
                        // aperture is along the axis of the ply, and fy = (sin theta_i + sin theta_o) / lambda, about b cos theta_i / lambda)
                        int index = (l * incidentCount + m) * positionCount + n;
                        mu1[index] = Fit(xw, beamCut, wavelength, 1.0);
                        mu2[index] = Fit(-beamCut, beamCut, wavelength, Math.Cos(theta));
                    }
                }
            }
        }

        public double Wavelength(int l)
        {
            return WavelengthMinimum + (WavelengthMaximum - WavelengthMinimum) * l / (WavelengthCount - 1);
        }

        public double Incident(int m)
        {
            return incidentCount == 1 ? 0 : -thetaMax + 2 * thetaMax * m / (incidentCount - 1);
        }

        // The positions are those of the beams that extend past the edge of the ply: h from R - d_cut to R + d_cut
        public double Position(int n)
        {
            return plyRadius - beamCut + 2 * beamCut * n / (positionCount - 1);
        }

        // The bandwidths mu_1 and mu_2 at (lambda, theta_i, h): trilinear
        public void Evaluate(double wavelength, double thetaI, double h, out double bandwidth1, out double bandwidth2)
        {
            double l = Math.Max(0, Math.Min(WavelengthCount - 1, (wavelength - WavelengthMinimum) / (WavelengthMaximum - WavelengthMinimum) * (WavelengthCount - 1)));
            double m = Math.Max(0, Math.Min(incidentCount - 1, (thetaI + thetaMax) / (2 * thetaMax) * (incidentCount - 1)));
            double n = Math.Max(0, Math.Min(positionCount - 1, (h - (plyRadius - beamCut)) / (2 * beamCut) * (positionCount - 1)));
            bandwidth1 = Interpolate(mu1, l, m, n);
            bandwidth2 = Interpolate(mu2, l, m, n);
        }

        private double Interpolate(double[] data, double l, double m, double n)
        {
            int l0 = Math.Min((int)l, WavelengthCount - 2), m0 = Math.Min((int)m, Math.Max(0, incidentCount - 2)), n0 = Math.Min((int)n, positionCount - 2);
            double fl = l - l0, fm = incidentCount == 1 ? 0 : m - m0, fn = n - n0;
            int m1 = Math.Min(m0 + 1, incidentCount - 1);
            double sum = 0;
            for (int a = 0; a < 2; ++a)
            {
                for (int b = 0; b < 2; ++b)
                {
                    for (int c = 0; c < 2; ++c)
                    {
                        double weight = (a == 0 ? 1 - fl : fl) * (b == 0 ? 1 - fm : fm) * (c == 0 ? 1 - fn : fn);
                        // (the bandwidths vary over orders of magnitude: they are mixed as logarithms)
                        sum += weight * Math.Log(data[((l0 + a) * incidentCount + (b == 0 ? m0 : m1)) * positionCount + n0 + c]);
                    }
                }
            }
            return Math.Exp(sum);
        }

        // The ASG lobe of equation 18 for the beam (theta_i): the axis is the direction of the beam that goes on (-theta_i, 3 pi / 2),
        // normalized to integrate to one
        public static double[] Lobe(double thetaI, double bandwidth1, double bandwidth2)
        {
            double[] q = new double[FabricAsg.Parameters];
            q[0] = -thetaI;
            q[1] = 1.5 * Math.PI;
            q[2] = 0;
            q[3] = Math.Log(bandwidth1);
            q[4] = Math.Log(bandwidth2);
            q[5] = -Math.Log(FabricAsg.Integral(bandwidth1, bandwidth2, 1));
            return q;
        }

        // The least-squares fit of exp (-mu a^2) to the profile |K (f)|^2 of an axis, normalized to one at the peak, with f = a scale / lambda
        private double Fit(double low, double high, double wavelength, double scale)
        {
            // (the extent of the pattern: where the profile has fallen to 1% of its peak, or the whole sphere)
            double peak;
            BeamIntegral.Evaluate(low, high, 0, waist, out double r0, out double i0);
            peak = r0 * r0 + i0 * i0;
            int count = 400;
            double[] a = new double[count];
            double[] profile = new double[count];
            double range = 0.02;
            while (range < 1.0)
            {
                BeamIntegral.Evaluate(low, high, range * scale / wavelength, waist, out double r, out double i);
                if ((r * r + i * i) / peak < 0.01)
                {
                    break;
                }
                range *= 1.25;
            }
            range = Math.Min(1.0, range * 2);
            for (int k = 0; k < count; ++k)
            {
                a[k] = range * (k + 0.5) / count;
                BeamIntegral.Evaluate(low, high, a[k] * scale / wavelength, waist, out double r, out double i);
                profile[k] = (r * r + i * i) / peak;
            }
            // golden section on log mu
            double lo = Math.Log(1), hi = Math.Log(1e7);
            double phi = 0.5 * (Math.Sqrt(5) - 1);
            double x1 = hi - phi * (hi - lo), x2 = lo + phi * (hi - lo);
            double f1 = Error(profile, a, Math.Exp(x1)), f2 = Error(profile, a, Math.Exp(x2));
            for (int iteration = 0; iteration < 60; ++iteration)
            {
                if (f1 < f2)
                {
                    hi = x2;
                    x2 = x1;
                    f2 = f1;
                    x1 = hi - phi * (hi - lo);
                    f1 = Error(profile, a, Math.Exp(x1));
                }
                else
                {
                    lo = x1;
                    x1 = x2;
                    f1 = f2;
                    x2 = lo + phi * (hi - lo);
                    f2 = Error(profile, a, Math.Exp(x2));
                }
            }
            return Math.Exp(0.5 * (lo + hi));
        }

        private static double Error(double[] profile, double[] a, double mu)
        {
            double sum = 0;
            for (int k = 0; k < a.Length; ++k)
            {
                double d = profile[k] - Math.Exp(-mu * a[k] * a[k]);
                sum += d * d;
            }
            return sum;
        }

        public void Save(BinaryWriter writer)
        {
            writer.Write(plyRadius);
            writer.Write(waist);
            writer.Write(beamCut);
            writer.Write(incidentCount);
            writer.Write(thetaMax);
            writer.Write(positionCount);
            for (int i = 0; i < mu1.Length; ++i)
            {
                writer.Write(mu1[i]);
                writer.Write(mu2[i]);
            }
        }

        public static EdgeDiffraction Load(BinaryReader reader)
        {
            double plyRadius = reader.ReadDouble(), waist = reader.ReadDouble(), beamCut = reader.ReadDouble();
            int incidentCount = reader.ReadInt32();
            double thetaMax = reader.ReadDouble();
            int positionCount = reader.ReadInt32();
            EdgeDiffraction edge = new EdgeDiffraction(plyRadius, waist, beamCut, incidentCount, thetaMax, positionCount, false);
            for (int i = 0; i < edge.mu1.Length; ++i)
            {
                edge.mu1[i] = reader.ReadDouble();
                edge.mu2[i] = reader.ReadDouble();
            }
            return edge;
        }

        private EdgeDiffraction(double plyRadius, double waist, double beamCut, int incidentCount, double thetaMax, int positionCount, bool compute)
        {
            this.plyRadius = plyRadius;
            this.waist = waist;
            this.beamCut = beamCut;
            this.incidentCount = incidentCount;
            this.thetaMax = thetaMax;
            this.positionCount = positionCount;
            mu1 = new double[WavelengthCount * incidentCount * positionCount];
            mu2 = new double[WavelengthCount * incidentCount * positionCount];
        }

        public readonly double plyRadius, waist, beamCut, thetaMax;
        public readonly int incidentCount, positionCount;
        private readonly double[] mu1, mu2;
    }
}
