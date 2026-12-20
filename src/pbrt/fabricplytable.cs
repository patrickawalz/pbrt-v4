// (not in pbrt-v4) fabricplytable.cs
//
// The tabulated scattering of a ply, from the simulations of Section 4 of "Realistic Cloth Rendering with a Ray-Wave Hybrid
// Shading Model" (Yu, Walter, Marschner, Weidlich 2025): the far field of a Gaussian beam on a twisted ply of fibers, for the
// incident angle theta_i (the angle of the incident direction to the plane across the ply, equation 1), the position h of the beam
// across the ply, and the outgoing direction (theta_o, phi_o) of equation 3. Lengths are in micrometers.
//
//   rd[m, n]            the part of the beam that meets no fiber (r_d of Section 5.1)
//   refl[m, n, a, b]    f^refl, the paths that never enter a fiber
//   high[m, n, k, a, b] f^high_k, all other paths, each weighted by exp(-sigma_k L) for its length L inside the fibers
//
// The values of the last two are the part of the beam for each steradian of the outgoing direction (they sum to one over the sphere
// for a beam that is not absorbed, bar the light that the rough fibers lose to their single scattering).
//
//   theta_i:  incident angle i = 0..M-1:  -thetaMax + 2 thetaMax i / (M - 1)
//   h:        i = 0..N-1: hMax i / (N - 1) (h < 0 is the mirror image: phi_o to pi - phi_o)
//   sigma_k:  the absorption coefficients of the table, in 1/micrometer
//   theta_o:  bin a = 0..NT-1: -pi/2 + pi (a + 0.5) / NT          phi_o: bin b = 0..NP-1: 2 pi (b + 0.5) / NP

using System;
using System.IO;

namespace pbrt
{
    // PlyScatteringTable Definition
    public sealed class PlyScatteringTable
    {
        // PlyScatteringTable Public Methods
        public PlyScatteringTable(int incidentCount, int positionCount, double[] sigma, int thetaBins, int phiBins, double thetaMax, double hMax)
        {
            this.incidentCount = incidentCount;
            this.positionCount = positionCount;
            this.sigma = sigma;
            this.thetaBins = thetaBins;
            this.phiBins = phiBins;
            this.thetaMax = thetaMax;
            this.hMax = hMax;
            rd = new float[incidentCount * positionCount];
            refl = new float[incidentCount * positionCount * thetaBins * phiBins];
            high = new float[incidentCount * positionCount * sigma.Length * thetaBins * phiBins];
        }

        public int AbsorptionCount
        {
            get
            {
                return sigma.Length;
            }
        }

        public double Incident(int m)
        {
            return incidentCount == 1 ? 0 : -thetaMax + 2 * thetaMax * m / (incidentCount - 1);
        }

        public double Position(int n)
        {
            return positionCount == 1 ? 0 : hMax * n / (positionCount - 1);
        }

        public double ThetaOut(int a)
        {
            return -Math.PI / 2 + Math.PI * (a + 0.5) / thetaBins;
        }

        public double PhiOut(int b)
        {
            return 2 * Math.PI * (b + 0.5) / phiBins;
        }

        // The solid angle of the bin of theta_o a: cos(theta) d theta d phi
        public double BinSolidAngle(int a)
        {
            double low = -Math.PI / 2 + Math.PI * a / thetaBins;
            double up = -Math.PI / 2 + Math.PI * (a + 1) / thetaBins;
            return (Math.Sin(up) - Math.Sin(low)) * 2 * Math.PI / phiBins;
        }

        public int ReflIndex(int m, int n)
        {
            return ((m * positionCount) + n) * thetaBins * phiBins;
        }

        public int HighIndex(int m, int n, int k)
        {
            return ((((m * positionCount) + n) * sigma.Length) + k) * thetaBins * phiBins;
        }

        public void Save(string path)
        {
            using (BinaryWriter writer = new BinaryWriter(File.Create(path)))
            {
                writer.Write(0x504c5931);
                writer.Write(incidentCount);
                writer.Write(positionCount);
                writer.Write(sigma.Length);
                writer.Write(thetaBins);
                writer.Write(phiBins);
                writer.Write(thetaMax);
                writer.Write(hMax);
                for (int k = 0; k < sigma.Length; ++k)
                {
                    writer.Write(sigma[k]);
                }
                WriteArray(writer, rd);
                WriteArray(writer, refl);
                WriteArray(writer, high);
            }
        }

        public static PlyScatteringTable Load(string path)
        {
            using (BinaryReader reader = new BinaryReader(File.OpenRead(path)))
            {
                if (reader.ReadInt32() != 0x504c5931)
                {
                    throw new InvalidDataException(path + ": not a ply scattering table.");
                }
                int incidentCount = reader.ReadInt32();
                int positionCount = reader.ReadInt32();
                int absorptionCount = reader.ReadInt32();
                int thetaBins = reader.ReadInt32();
                int phiBins = reader.ReadInt32();
                double thetaMax = reader.ReadDouble();
                double hMax = reader.ReadDouble();
                double[] sigma = new double[absorptionCount];
                for (int k = 0; k < absorptionCount; ++k)
                {
                    sigma[k] = reader.ReadDouble();
                }
                PlyScatteringTable table = new PlyScatteringTable(incidentCount, positionCount, sigma, thetaBins, phiBins, thetaMax, hMax);
                ReadArray(reader, table.rd);
                ReadArray(reader, table.refl);
                ReadArray(reader, table.high);
                return table;
            }
        }

        private static void WriteArray(BinaryWriter writer, float[] values)
        {
            byte[] bytes = new byte[values.Length * sizeof(float)];
            Buffer.BlockCopy(values, 0, bytes, 0, bytes.Length);
            writer.Write(bytes);
        }

        private static void ReadArray(BinaryReader reader, float[] values)
        {
            byte[] bytes = reader.ReadBytes(values.Length * sizeof(float));
            Buffer.BlockCopy(bytes, 0, values, 0, bytes.Length);
        }

        // PlyScatteringTable Public Members
        public readonly int incidentCount, positionCount, thetaBins, phiBins;
        public readonly double[] sigma;
        public readonly double thetaMax, hMax;
        public readonly float[] rd, refl, high;
    }
}
