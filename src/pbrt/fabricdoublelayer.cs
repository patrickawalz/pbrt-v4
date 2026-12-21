// (not in pbrt-v4) fabricdoublelayer.cs
//
// The double-layer scattering of Section 5.4 of "Realistic Cloth Rendering with a Ray-Wave Hybrid Shading Model" (Yu, Walter,
// Marschner, Weidlich 2025) and Section 3 of its supplemental document. A fabric is two layers of yarns, the warps and the wefts.
// For the light that comes from a direction xi_i of the surface, the layer has the factors B_t (xi_i) and F_t (xi_i), the parts
// of the light that go back and forward (the integral of its scattering over the two hemispheres, averaged over the positions of
// the beam across the yarns). The light that goes forward meets the other layer, which gives B_tb = B_b / F_t and F_tb = F_b / F_t.
// With the inter-reflections as a geometric series (equations S.20)
//
//   B_total = B_t + B_tb F_t F_tb / (1 - B_tb^2)         F_total = F_t F_tb / (1 - B_tb^2)
//
// which correct the radiance of a beam that meets yarns in both layers (S.21, S.22). The tables are for the wavelengths of the
// color of the fabric (seven, interpolated) and the directions xi_i of the upper hemisphere.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace pbrt
{
    // FabricLayerTable Definition: B_t and F_t of one layer
    public sealed class FabricLayerTable
    {
        public const int WavelengthCount = 7;
        public const int CosineCount = 12;
        public const int AzimuthCount = 32;
        public const double CosineMinimum = 0.05;

        public FabricLayerTable()
        {
            backward = new double[WavelengthCount * CosineCount * AzimuthCount];
            forward = new double[WavelengthCount * CosineCount * AzimuthCount];
        }

        public static double Wavelength(int l)
        {
            return 0.4 + 0.3 * l / (WavelengthCount - 1);
        }

        public static void Direction(int c, int p, out double x, out double y, out double z)
        {
            z = CosineMinimum + (1 - CosineMinimum) * c / (CosineCount - 1);
            double phi = 2 * Math.PI * p / AzimuthCount;
            double s = Math.Sqrt(Math.Max(0, 1 - z * z));
            x = s * Math.Cos(phi);
            y = s * Math.Sin(phi);
        }

        // The tables at a direction of the upper hemisphere and a wavelength in micrometers
        public static void Lookup(double[] table, double wavelength, double x, double y, double z, out double value)
        {
            double l = Math.Max(0, Math.Min(WavelengthCount - 1, (wavelength - 0.4) / 0.3 * (WavelengthCount - 1)));
            int l0 = Math.Min((int)l, WavelengthCount - 2);
            double fl = l - l0;
            double c = Math.Max(0, Math.Min(CosineCount - 1, (Math.Abs(z) - CosineMinimum) / (1 - CosineMinimum) * (CosineCount - 1)));
            int c0 = Math.Min((int)c, CosineCount - 2);
            double fc = c - c0;
            double phi = Math.Atan2(y, x);
            if (phi < 0)
            {
                phi += 2 * Math.PI;
            }
            double p = phi / (2 * Math.PI) * AzimuthCount;
            int p0 = (int)p % AzimuthCount, p1 = (p0 + 1) % AzimuthCount;
            double fp = p - Math.Floor(p);
            value = 0;
            for (int a = 0; a < 2; ++a)
            {
                for (int b = 0; b < 2; ++b)
                {
                    for (int d = 0; d < 2; ++d)
                    {
                        double weight = (a == 0 ? 1 - fl : fl) * (b == 0 ? 1 - fc : fc) * (d == 0 ? 1 - fp : fp);
                        value += weight * table[((l0 + a) * CosineCount + c0 + b) * AzimuthCount + (d == 0 ? p0 : p1)];
                    }
                }
            }
        }

        public readonly double[] backward, forward;
    }

    // FabricDoubleLayer Definition
    public sealed class FabricDoubleLayer
    {
        // The positions of the beam across the yarn and the rotations of its plies that the factors are averaged over, and the
        // directions that are drawn of each lobe
        private const int PositionCount = 9;
        private const int PhaseCount = 4;
        private const int LobeSamples = 192;

        // FabricDoubleLayer Public Methods
        public FabricDoubleLayer(FabricYarn warp, FabricYarn weft, double[] warpSigma, double[] weftSigma, double warpSpacing, double weftSpacing, Action<string> log)
        {
            // The warps run along y and the wefts along x
            FabricLayerTable warpTable = Layer(warp, 0, 1, warpSigma, warpSpacing, log);
            FabricLayerTable weftTable = Layer(weft, 1, 0, weftSigma, weftSpacing, log);
            warpTop = BuildPair(warp, 0, 1, warpSigma, warpSpacing, warpTable, weftTable);
            weftTop = BuildPair(weft, 1, 0, weftSigma, weftSpacing, weftTable, warpTable);
            this.warpTable = warpTable;
            this.weftTable = weftTable;
        }

        // The factors for a beam from the direction (x, y, z) (z > 0) that meets yarns of both layers: the backward scale B_total / B_t,
        // the forward scale F_total / F_t and F_total, for the top layer of the warps (warpOnTop) or of the wefts
        public void Factors(bool warpOnTop, double wavelength, double x, double y, double z, out double backwardScale, out double forwardScale, out double forwardTotal)
        {
            FabricLayerTable top = warpOnTop ? warpTable : weftTable;
            Pair pair = warpOnTop ? warpTop : weftTop;
            FabricLayerTable.Lookup(top.backward, wavelength, x, y, z, out double bt);
            FabricLayerTable.Lookup(top.forward, wavelength, x, y, z, out double ft);
            FabricLayerTable.Lookup(pair.backwardTotal, wavelength, x, y, z, out double btotal);
            FabricLayerTable.Lookup(pair.forwardTotal, wavelength, x, y, z, out double ftotal);
            backwardScale = bt > 1e-6 ? Math.Max(1, btotal / bt) : 1;
            forwardScale = ft > 1e-6 ? Math.Min(1, ftotal / ft) : 1;
            forwardTotal = ftotal;
        }

        // FabricDoubleLayer Private Methods

        // B_t and F_t of the layer of the yarn along the axis (tx, ty), over the directions of the upper hemisphere
        private static FabricLayerTable Layer(FabricYarn yarn, double tx, double ty, double[] sigma, double spacing, Action<string> log)
        {
            FabricLayerTable table = new FabricLayerTable();
            Parallel.For(0, FabricLayerTable.WavelengthCount * FabricLayerTable.CosineCount, delegate (int index)
            {
                int l = index / FabricLayerTable.CosineCount, c = index % FabricLayerTable.CosineCount;
                for (int p = 0; p < FabricLayerTable.AzimuthCount; ++p)
                {
                    FabricLayerTable.Direction(c, p, out double x, out double y, out double z);
                    Scatter(yarn, tx, ty, sigma, l, spacing, x, y, z, null, out double back, out double forward);
                    int i = (l * FabricLayerTable.CosineCount + c) * FabricLayerTable.AzimuthCount + p;
                    table.backward[i] = back;
                    table.forward[i] = forward;
                }
            });
            return table;
        }

        // B_total and F_total of the pair of layers (the top is the first)
        private static Pair BuildPair(FabricYarn top, double tx, double ty, double[] sigma, double spacing, FabricLayerTable topTable, FabricLayerTable bottomTable)
        {
            Pair pair = new Pair();
            Parallel.For(0, FabricLayerTable.WavelengthCount * FabricLayerTable.CosineCount, delegate (int index)
            {
                int l = index / FabricLayerTable.CosineCount, c = index % FabricLayerTable.CosineCount;
                double wavelength = FabricLayerTable.Wavelength(l);
                for (int p = 0; p < FabricLayerTable.AzimuthCount; ++p)
                {
                    FabricLayerTable.Direction(c, p, out double x, out double y, out double z);
                    // The light that goes forward from the top layer meets the bottom layer from the direction opposite to it
                    double bottomBackward = 0, bottomForward = 0;
                    Scatter(top, tx, ty, sigma, l, spacing, x, y, z, delegate (double vx, double vy, double vz, double energy)
                    {
                        FabricLayerTable.Lookup(bottomTable.backward, wavelength, -vx, -vy, -vz, out double b);
                        FabricLayerTable.Lookup(bottomTable.forward, wavelength, -vx, -vy, -vz, out double f);
                        bottomBackward += energy * b;
                        bottomForward += energy * f;
                    }, out double bt, out double ft);
                    int i = (l * FabricLayerTable.CosineCount + c) * FabricLayerTable.AzimuthCount + p;
                    double btb = ft > 1e-9 ? bottomBackward / ft : 0;
                    double ftb = ft > 1e-9 ? bottomForward / ft : 0;
                    btb = Math.Min(btb, 0.98);
                    pair.backwardTotal[i] = bt + btb * ft * ftb / (1 - btb * btb);
                    pair.forwardTotal[i] = ft * ftb / (1 - btb * btb);
                }
            });
            return pair;
        }

        // The light that a layer sends back and forward, for the beam from (x, y, z): the energies, averaged over the positions of the
        // beam across the yarn and the rotations of the plies; each lobe of the forward light is also given to forwardSample as
        // (direction, energy of the sample) for the light that the other layer scatters
        private delegate void ForwardSample(double vx, double vy, double vz, double energy);

        private static void Scatter(FabricYarn yarn, double tx, double ty, double[] sigma, int wavelengthIndex, double spacing, double x, double y, double z,
                                    ForwardSample forwardSample, out double backward, out double forward)
        {
            double wavelength = FabricLayerTable.Wavelength(wavelengthIndex);
            FabricLayerPoint point = new FabricLayerPoint();
            point.yarn = yarn;
            point.tangentX = tx;
            point.tangentY = ty;
            point.spacing = 1e9;
            for (int w = 0; w < FabricLayer.Wavelengths; ++w)
            {
                point.sigma[w] = sigma[wavelengthIndex];
            }
            double[] wavelengths = new double[] { wavelength, wavelength, wavelength, wavelength };
            double radius = yarn.Radius;
            backward = 0;
            forward = 0;
            List<PlyContribution> plies = new List<PlyContribution>();
            double weight = 1.0 / (PositionCount * PhaseCount);
            for (int j = 0; j < PositionCount; ++j)
            {
                point.offset = -radius + 2 * radius * (j + 0.5) / PositionCount;
                for (int k = 0; k < PhaseCount; ++k)
                {
                    point.phase = 2 * Math.PI * (k + 0.5) / PhaseCount;
                    plies.Clear();
                    FabricLayer.Plies(point, x, y, z, wavelengths, true, plies);
                    foreach (PlyContribution ply in plies)
                    {
                        AccumulateLobes(ply.reflection, ply.frame, ply.weight, weight, forwardSample, ref backward, ref forward);
                        AccumulateLobes(ply.high[0], ply.frame, ply.weight, weight, forwardSample, ref backward, ref forward);
                        if (ply.edge != null)
                        {
                            LobeSet edge = new LobeSet(1);
                            edge.Add(ply.edge[0], 0, 0);
                            AccumulateLobes(edge, ply.frame, ply.exit, weight, forwardSample, ref backward, ref forward);
                        }
                    }
                }
            }
        }

        // The energy of each lobe that goes to the upper hemisphere (back) and the lower (forward), by a stratified set of directions drawn
        // from the lobe
        private static void AccumulateLobes(LobeSet lobes, double[] frame, double scale, double weight, ForwardSample forwardSample, ref double backward, ref double forward)
        {
            for (int l = 0; l < lobes.count; ++l)
            {
                double mu1 = Math.Exp(lobes.q[l * FabricAsg.Parameters + 3]), mu2 = Math.Exp(lobes.q[l * FabricAsg.Parameters + 4]), c = Math.Exp(lobes.q[l * FabricAsg.Parameters + 5]);
                double energy = scale * FabricAsg.Integral(mu1, mu2, c);
                if (!(energy > 1e-9))
                {
                    continue;
                }
                int down = 0;
                double[] vz = new double[LobeSamples];
                for (int s = 0; s < LobeSamples; ++s)
                {
                    // (a stratified sequence: the additive recurrence of the plastic constant)
                    double u1 = (0.5 + s * 0.8191725133961645) % 1, u2 = (0.5 + s * 0.6710436067037893) % 1, u3 = (0.5 + s * 0.5497004779019703) % 1;
                    FabricAsg.Sample(lobes.q, l * FabricAsg.Parameters, u1, u2, u3, out double px, out double py, out double pz);
                    double sx = px * frame[0] + py * frame[3] + pz * frame[6];
                    double sy = px * frame[1] + py * frame[4] + pz * frame[7];
                    double sz = px * frame[2] + py * frame[5] + pz * frame[8];
                    if (sz < 0)
                    {
                        ++down;
                        if (forwardSample != null)
                        {
                            forwardSample(sx, sy, sz, energy * weight / LobeSamples);
                        }
                    }
                }
                double fraction = (double)down / LobeSamples;
                forward += weight * energy * fraction;
                backward += weight * energy * (1 - fraction);
            }
        }

        // The energy that the plies that a beam meets send to the lower hemisphere, for the wavelength w of the ray
        public static double ForwardEnergy(List<PlyContribution> plies, int w)
        {
            double backward = 0, forward = 0;
            foreach (PlyContribution ply in plies)
            {
                AccumulateLobes(ply.reflection, ply.frame, ply.weight, 1, null, ref backward, ref forward);
                AccumulateLobes(ply.high[w], ply.frame, ply.weight, 1, null, ref backward, ref forward);
                if (ply.edge != null)
                {
                    LobeSet edge = new LobeSet(1);
                    edge.Add(ply.edge[w], 0, 0);
                    AccumulateLobes(edge, ply.frame, ply.exit, 1, null, ref backward, ref forward);
                }
            }
            return forward;
        }

        private sealed class Pair
        {
            public double[] backwardTotal = new double[FabricLayerTable.WavelengthCount * FabricLayerTable.CosineCount * FabricLayerTable.AzimuthCount];
            public double[] forwardTotal = new double[FabricLayerTable.WavelengthCount * FabricLayerTable.CosineCount * FabricLayerTable.AzimuthCount];
        }

        private readonly Pair warpTop, weftTop;
        private readonly FabricLayerTable warpTable, weftTable;
    }
}
