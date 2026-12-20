// (not in pbrt-v4) fabricyarn.cs
//
// A yarn of the fabric of "Realistic Cloth Rendering with a Ray-Wave Hybrid Shading Model" (Yu, Walter, Marschner, Weidlich 2025),
// with everything that its shading needs, baked from the description of its fibers: the ply simulation (Section 4), the ASG fits
// (Section 5.2), the multi-ply tables (5.3), the edge-diffraction bandwidths (6.1) and the absorption of the color (supplemental,
// section 6). Baking takes minutes; the result is kept in a file named by a hash of the description.

using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace pbrt
{
    // YarnSpecification Definition
    public sealed class YarnSpecification
    {
        // The ply
        public int plies = 1;
        public double plyRadius = 22;
        public int fibers = 30;
        public double fiberRadius = 5;
        public double fiberPitch = 1000;
        public double eta = 1.54;
        public double fiberRoughness = 0;
        public FiberCrossSection crossSection = FiberCrossSection.Circle;
        public double ellipseAspect = 0.7;

        // The pitch of the twist of the plies around the yarn
        public double plyPitch = 3000;

        // The simulation and the fit
        public int incidentCount = 9;
        public int positionCount = 9;
        public int thetaBins = 90;
        public int phiBins = 180;
        public double thetaMaxDegrees = 80;
        public int instances = 32;
        public int raysPerInstance = 2000;
        public int fitIterations = 300;
        public int rotationCount = 24;
        public double[] sigma = new double[] { 0, 0.004, 0.008, 0.016, 0.032, 0.064, 0.13, 0.26, 0.5, 1.0 };

        public string Key()
        {
            StringBuilder text = new StringBuilder();
            text.Append("v1;");
            text.Append(plies).Append(';').Append(plyRadius).Append(';').Append(fibers).Append(';').Append(fiberRadius).Append(';').Append(fiberPitch).Append(';');
            text.Append(eta).Append(';').Append(fiberRoughness).Append(';').Append((int)crossSection).Append(';').Append(ellipseAspect).Append(';').Append(plyPitch).Append(';');
            text.Append(incidentCount).Append(';').Append(positionCount).Append(';').Append(thetaBins).Append(';').Append(phiBins).Append(';').Append(thetaMaxDegrees).Append(';');
            text.Append(instances).Append(';').Append(raysPerInstance).Append(';').Append(fitIterations).Append(';').Append(rotationCount).Append(';');
            for (int k = 0; k < sigma.Length; ++k)
            {
                text.Append(sigma[k]).Append(',');
            }
            byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString()));
            StringBuilder name = new StringBuilder();
            for (int i = 0; i < 8; ++i)
            {
                name.Append(hash[i].ToString("x2"));
            }
            return name.ToString();
        }
    }

    // FabricYarn Definition
    public sealed class FabricYarn
    {
        public const double BeamWaist = 10;

        public FabricYarn(YarnSpecification specification, PlyModel model, EdgeDiffraction edge, double absorptionA, double absorptionB)
        {
            this.specification = specification;
            this.model = model;
            this.edge = edge;
            this.absorptionA = absorptionA;
            this.absorptionB = absorptionB;
            yarn = new YarnDescription();
            yarn.plyCount = specification.plies;
            yarn.plyPitch = specification.plyPitch;
            yarn.rotationCount = specification.rotationCount;
            ring = yarn.RingRadius(specification.plyRadius);
            alpha = specification.plies == 1 ? 0 : Math.Atan(2 * Math.PI * ring / specification.plyPitch);
        }

        // The radius of the yarn: that of the circle around its plies
        public double Radius
        {
            get
            {
                return specification.plyRadius + ring;
            }
        }

        // The absorption coefficient of the fibers for the albedo c of the color at a wavelength (equation S.42, sigma = log (c^(1/a) / b)),
        // with c relative to the albedo of the white yarn: the energy that a ply scatters when its fibers do not absorb is A = b^a, less
        // than one (the rest is carried forward), so the colors c up to 1 would be out of the range of the fit of the absorption; with c
        // taken as the fraction of that albedo, c = 1 is the non-absorbing fiber and sigma = log (c) / a
        public double Absorption(double albedo)
        {
            double c = Math.Max(1e-4, Math.Min(1.0, albedo));
            return Math.Max(0, Math.Log(c) / absorptionA);
        }

        // Bake: the whole of the model of a yarn from its description; the file of the cache directory is used when it has one
        public static FabricYarn Bake(YarnSpecification specification, string cacheDirectory, Action<string> log)
        {
            string path = null;
            if (!string.IsNullOrEmpty(cacheDirectory))
            {
                Directory.CreateDirectory(cacheDirectory);
                path = Path.Combine(cacheDirectory, "yarn_" + specification.Key() + ".fabricyarn");
                if (File.Exists(path))
                {
                    return Load(specification, path);
                }
            }
            PlyDescription ply = new PlyDescription();
            ply.plyRadius = specification.plyRadius;
            ply.fiberCount = specification.fibers;
            ply.fiberRadius = specification.fiberRadius;
            ply.fiberPitch = specification.fiberPitch;
            ply.eta = specification.eta;
            ply.fiberRoughness = specification.fiberRoughness;
            ply.crossSection = specification.crossSection;
            ply.ellipseAspect = specification.ellipseAspect;
            ply.beamWaist = BeamWaist;
            PlySimulationSettings settings = new PlySimulationSettings();
            settings.incidentCount = specification.incidentCount;
            settings.positionCount = specification.positionCount;
            settings.thetaBins = specification.thetaBins;
            settings.phiBins = specification.phiBins;
            settings.thetaMaxDegrees = specification.thetaMaxDegrees;
            settings.sigma = specification.sigma;
            settings.instances = specification.instances;
            settings.raysPerInstance = specification.raysPerInstance;
            if (log != null)
            {
                log("yarn: simulating the ply");
            }
            PlyScatteringTable table = PlySimulator.Run(ply, settings, log);
            if (log != null)
            {
                log("yarn: fitting the ply");
            }
            PlyModel single = PlyModelFitter.Fit(table, ply.plyRadius, ply.BeamCut, specification.fitIterations, log);
            PlyModel model = single;
            PlyScatteringTable absorbed = table;
            if (specification.plies > 1)
            {
                if (log != null)
                {
                    log("yarn: building the multi-ply tables");
                }
                YarnDescription description = new YarnDescription();
                description.plyCount = specification.plies;
                description.plyPitch = specification.plyPitch;
                description.rotationCount = specification.rotationCount;
                absorbed = MultiPlyBuilder.Build(single, description, log);
                if (log != null)
                {
                    log("yarn: fitting the yarn");
                }
                model = PlyModelFitter.Fit(absorbed, ply.plyRadius, ply.BeamCut, specification.fitIterations, log);
            }
            EdgeDiffraction edge = new EdgeDiffraction(ply.plyRadius, ply.beamWaist, ply.BeamCut, specification.incidentCount, settings.thetaMaxDegrees * Math.PI / 180, specification.positionCount);
            FitAbsorption(absorbed, ply.plyRadius, out double a, out double b);
            if (log != null)
            {
                log("yarn: absorption a " + a + " b " + b);
            }
            FabricYarn result = new FabricYarn(specification, model, edge, a, b);
            if (path != null)
            {
                result.Save(path);
            }
            return result;
        }

        // The fit of the energy that a ply scatters when it is lit at theta_i = 0 by a wide beam, E(sigma) = A exp (a sigma), by least
        // squares on its logarithm; its inverse is equation S.42 with b = A^(1/a)
        private static void FitAbsorption(PlyScatteringTable table, double plyRadius, out double a, out double b)
        {
            int m = table.incidentCount / 2;
            int count = table.sigma.Length;
            double[] energy = new double[count];
            for (int k = 0; k < count; ++k)
            {
                double sum = 0, weight = 0;
                for (int n = 0; n < table.positionCount; ++n)
                {
                    double h = table.Position(n);
                    if (h > plyRadius)
                    {
                        continue;
                    }
                    PlySimulator.Energy(table, m, n, k, out double miss, out double refl, out double high);
                    // (a wide beam: the hit parts of the positions across the ply, weighted by the width of the ply that each covers)
                    double w = (n == 0 || h + table.hMax / (table.positionCount - 1) > plyRadius) ? 0.5 : 1;
                    sum += w * (refl + high);
                    weight += w * (1 - miss);
                }
                energy[k] = weight > 0 ? sum / weight : 0;
            }
            double floor = 0;
            double sx = 0, sy = 0, sxx = 0, sxy = 0;
            int used = 0;
            for (int k = 0; k < count; ++k)
            {
                double value = energy[k] - floor;
                if (value <= 1e-6 || table.sigma[k] > 0.5)
                {
                    continue;
                }
                double x = table.sigma[k], y = Math.Log(value);
                sx += x;
                sy += y;
                sxx += x * x;
                sxy += x * y;
                ++used;
            }
            if (used < 2)
            {
                a = -4;
                b = 1;
                return;
            }
            double slope = (used * sxy - sx * sy) / (used * sxx - sx * sx);
            double intercept = (sy - slope * sx) / used;
            a = Math.Min(-0.05, slope);
            // E(sigma) = (c / A) with c the albedo: the scale A is that of the energy at sigma = 0 (the albedo of a ply that does not absorb)
            b = Math.Exp(intercept / a);
        }

        public void Save(string path)
        {
            using (BinaryWriter writer = new BinaryWriter(File.Create(path)))
            {
                writer.Write(0x59524e31);
                writer.Write(absorptionA);
                writer.Write(absorptionB);
                string modelPath = path + ".model";
                model.Save(modelPath);
                edge.Save(writer);
            }
        }

        public static FabricYarn Load(YarnSpecification specification, string path)
        {
            using (BinaryReader reader = new BinaryReader(File.OpenRead(path)))
            {
                if (reader.ReadInt32() != 0x59524e31)
                {
                    throw new InvalidDataException(path + ": not a yarn.");
                }
                double a = reader.ReadDouble(), b = reader.ReadDouble();
                PlyModel model = PlyModel.Load(path + ".model");
                EdgeDiffraction edge = EdgeDiffraction.Load(reader);
                return new FabricYarn(specification, model, edge, a, b);
            }
        }

        public readonly YarnSpecification specification;
        public readonly PlyModel model;
        public readonly EdgeDiffraction edge;
        public readonly double absorptionA, absorptionB;
        public readonly YarnDescription yarn;
        public readonly double ring, alpha;
    }
}
