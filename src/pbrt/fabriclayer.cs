// (not in pbrt-v4) fabriclayer.cs
//
// The shading of one layer of yarns of the fabric of "Realistic Cloth Rendering with a Ray-Wave Hybrid Shading Model" (Yu, Walter,
// Marschner, Weidlich 2025), Section 7.1: for a beam that arrives from a direction w at a point of the layer, the lobes of the
// scattering of the plies that it meets (cases (a), (b) and (c) of the paper), and the double-layer correction of Section 5.4
// (supplemental, section 3).
//
// Spaces: the shading space (z is the normal of the fabric, the yarns lie in the xy plane); the yarn space (Z along the yarn,
// L across it in the plane of the fabric, U the normal); the ply space of Section 4 (z along the ply axis, the beam from the
// direction (0, cos theta_i, sin theta_i)).

using System;
using System.Collections.Generic;

namespace pbrt
{
    // FabricLayerPoint Definition: where the beam meets a layer of yarns
    public sealed class FabricLayerPoint
    {
        public FabricYarn yarn;

        // The direction of the yarn in shading space (unit, in the xy plane)
        public double tangentX, tangentY;

        // The position of the beam across the yarn from its center, in micrometers, along L = z x tangent
        public double offset;

        // The distance between the centers of the yarns of the layer, in micrometers
        public double spacing;

        // The rotation of the plies of the yarn at this point along it, in radians, and a number for each yarn that is beside it
        public double phase;
        public uint seed;

        // The direction (+1 or -1) of the twist of the plies around the yarn
        public int twistDirection = 1;

        // The position along the yarn in micrometers, and the noise functions of its fibers (null: no wave optics noise)
        public double along;
        public FabricNoise noise;

        // The absorption coefficients of the fibers at the wavelengths of the ray
        public double[] sigma = new double[4];
    }

    // PlyContribution Definition: a ply that the beam meets
    public sealed class PlyContribution
    {
        // The frame of the ply in shading space: rows x, y, z (nine numbers)
        public double[] frame;
        public double thetaI, h;
        public LobeSet reflection;
        public LobeSet[] high;
        public double missFraction;

        // The fraction of the beam that the plies above this one let by (the product of their miss fractions), and the height of its top
        public double weight = 1;
        public double height;

        // The fraction of the beam that goes by all the plies of the yarn (nonzero for the lowest ply that the beam meets only): the
        // light that a ply misses goes on to the plies below it, which count it, so only this part leaves the yarn unscattered
        public double exit;

        // The yarn of the layer that the ply is in (-1, 0 or 1 for the one beside the point) and the fraction of the beam that goes by
        // all the plies of that yarn
        public int neighbour;
        public double chainExit = 1;
        public double[][] edge;
        public FabricYarn yarn;

        // The noise functions (null: none), the key of the instance (the ply and the segment of it along the yarn) and the wavelengths of the ray
        public FabricNoise noise;
        public uint noiseKey;
        public double[] wavelengths;
    }

    // FabricLayer Definition
    public static class FabricLayer
    {
        public const int Wavelengths = 4;

        // The plies of the layer that the beam from the direction w (to the light) meets, with their lobes: the plies whose
        // distance across the beam is within R + d_cut and that the plies above them do not cover
        public static void Plies(FabricLayerPoint point, double wx, double wy, double wz, double[] wavelengths, bool diffraction, List<PlyContribution> result)
        {
            FabricYarn yarn = point.yarn;
            PlyModel model = yarn.model;
            YarnSpecification specification = yarn.specification;
            double radius = specification.plyRadius;
            double beamCut = model.beamCut;
            double tx = point.tangentX, ty = point.tangentY;
            // L = z x t
            double lx = -ty, ly = tx;
            double ring = yarn.ring;
            double yarnRadius = yarn.Radius;
            int plyCount = specification.plies;
            for (int neighbour = -1; neighbour <= 1; ++neighbour)
            {
                int firstIndex = result.Count;
                double across = point.offset - neighbour * point.spacing;
                if (Math.Abs(across) >= yarnRadius + beamCut)
                {
                    continue;
                }
                double phase = point.phase + (neighbour == 0 ? 0 : 2 * Math.PI * Unit(point.seed, neighbour));
                double[] cx = new double[plyCount], cy = new double[plyCount];
                for (int a = 0; a < plyCount; ++a)
                {
                    double beta = phase + 2 * Math.PI * a / plyCount;
                    cx[a] = ring * Math.Cos(beta);
                    cy[a] = ring * Math.Sin(beta);
                }
                for (int a = 0; a < plyCount; ++a)
                {
                    double d = across - cx[a];
                    if (Math.Abs(d) >= radius + beamCut)
                    {
                        continue;
                    }
                    // The top of the ply at the point of the beam that is nearest to it
                    double x = Math.Max(cx[a] - radius * 0.999, Math.Min(cx[a] + radius * 0.999, across));
                    double top = cy[a] + Math.Sqrt(radius * radius - (x - cx[a]) * (x - cx[a]));
                    // The axis of the ply: that of the yarn turned by the twist of the plies
                    double beta2 = phase + 2 * Math.PI * a / plyCount;
                    double ca = Math.Cos(yarn.alpha), sa = Math.Sin(yarn.alpha) * point.twistDirection;
                    double tangentL = -Math.Sin(beta2), tangentU = Math.Cos(beta2);
                    double zx = ca * tx + sa * tangentL * lx;
                    double zy = ca * ty + sa * tangentL * ly;
                    double zz = sa * tangentU;
                    double zl = Math.Sqrt(zx * zx + zy * zy + zz * zz);
                    zx /= zl;
                    zy /= zl;
                    zz /= zl;
                    double sinTheta = wx * zx + wy * zy + wz * zz;
                    double yx = wx - sinTheta * zx, yy = wy - sinTheta * zy, yz = wz - sinTheta * zz;
                    double yl = Math.Sqrt(yx * yx + yy * yy + yz * yz);
                    if (yl < 1e-3)
                    {
                        continue;
                    }
                    yx /= yl;
                    yy /= yl;
                    yz /= yl;
                    double xx = yy * zz - yz * zy, xy = yz * zx - yx * zz, xz = yx * zy - yy * zx;
                    double thetaI = Math.Asin(Math.Max(-1, Math.Min(1, sinTheta)));
                    // The position of the beam across the ply: the lateral distance, along the x axis of the ply
                    double h = d * (lx * xx + ly * xy);
                    if (Math.Abs(h) >= radius + beamCut)
                    {
                        continue;
                    }
                    PlyContribution contribution = new PlyContribution();
                    contribution.yarn = yarn;
                    contribution.neighbour = neighbour;
                    contribution.noise = point.noise;
                    contribution.wavelengths = wavelengths;
                    contribution.noiseKey = FabricNoise.Hash(FabricNoise.Hash(point.seed, (uint)(neighbour + 5)), FabricNoise.Hash((uint)a + 1, (uint)(long)Math.Floor(point.along / (2 * radius)) + 1000000u));
                    contribution.frame = new double[] { xx, xy, xz, yx, yy, yz, zx, zy, zz };
                    contribution.height = top;
                    contribution.thetaI = thetaI;
                    contribution.h = h;
                    contribution.reflection = PlyModelEvaluator.Reflection(model, thetaI, h);
                    contribution.high = new LobeSet[Wavelengths];
                    for (int w = 0; w < Wavelengths; ++w)
                    {
                        contribution.high[w] = PlyModelEvaluator.HighOrder(model, thetaI, h, point.sigma[w]);
                    }
                    contribution.missFraction = PlyModelEvaluator.MissFraction(model, thetaI, h);
                    if (diffraction && contribution.missFraction > 1e-4 && Math.Abs(h) > radius - beamCut)
                    {
                        contribution.edge = new double[Wavelengths][];
                        for (int w = 0; w < Wavelengths; ++w)
                        {
                            yarn.edge.Evaluate(wavelengths[w], thetaI, Math.Abs(h), out double mu1, out double mu2);
                            contribution.edge[w] = EdgeDiffraction.Lobe(thetaI, mu1, mu2);
                        }
                    }
                    result.Add(contribution);
                }
                // The plies of the yarn that the beam meets, from the highest: each gets the light that the ones above let by
                result.Sort(firstIndex, result.Count - firstIndex, HeightOrder.Instance);
                double passing = 1;
                for (int i = firstIndex; i < result.Count; ++i)
                {
                    result[i].weight = passing;
                    passing *= result[i].missFraction;
                }
                if (result.Count > firstIndex)
                {
                    result[result.Count - 1].exit = passing;
                    for (int i = firstIndex; i < result.Count; ++i)
                    {
                        result[i].chainExit = passing;
                    }
                }
                for (int i = result.Count - 1; i >= firstIndex; --i)
                {
                    if (result[i].weight < 1e-4)
                    {
                        result.RemoveAt(i);
                    }
                }
            }
            // The yarns beside each other cover different parts of the beam, so what goes by all of them is what is left of the beam after
            // their covers are taken off (and not the product of what each lets by): the light that leaves the layer is shared among the
            // yarns in proportion to what each lets by
            double covered = 0, exitSum = 0;
            int lastNeighbour = int.MinValue;
            foreach (PlyContribution ply in result)
            {
                if (ply.neighbour != lastNeighbour)
                {
                    covered += 1 - ply.chainExit;
                    lastNeighbour = ply.neighbour;
                }
                exitSum += ply.exit;
            }
            if (exitSum > 0)
            {
                double scale = (1 - Math.Min(1, covered)) / exitSum;
                foreach (PlyContribution ply in result)
                {
                    ply.exit *= scale;
                }
            }
        }

        private sealed class HeightOrder : IComparer<PlyContribution>
        {
            public int Compare(PlyContribution a, PlyContribution b)
            {
                return b.height.CompareTo(a.height);
            }

            public static readonly HeightOrder Instance = new HeightOrder();
        }

        // The value of the scattering of the ply to the direction (vx, vy, vz) for the wavelength w: its reflection, its higher-order
        // scattering and the light that the ply does not meet, diffracted around its edge (per steradian)
        public static double Value(PlyContribution ply, int w, double vx, double vy, double vz)
        {
            double[] f = ply.frame;
            double px = vx * f[0] + vy * f[1] + vz * f[2];
            double py = vx * f[3] + vy * f[4] + vz * f[5];
            double pz = vx * f[6] + vy * f[7] + vz * f[8];
            double reflection = ply.reflection.Evaluate(px, py, pz), high = ply.high[w].Evaluate(px, py, pz);
            if (ply.noise != null)
            {
                // The noise of the reflection is queried at the direction of the memory effect and that of the higher order at the outgoing one
                double nanometers = 1000 * ply.wavelengths[w];
                double thetaOut = Math.Asin(Math.Max(-1, Math.Min(1, pz))), phiOut = Math.Atan2(py, px);
                if (reflection > 0)
                {
                    FabricNoise.MemoryEffect(ply.thetaI, px, py, pz, out double thetaMemory, out double phiMemory);
                    reflection *= ply.noise.Reflection(ply.noiseKey, nanometers, thetaMemory, phiMemory);
                }
                if (high > 0)
                {
                    high *= ply.noise.High(ply.noiseKey, nanometers, thetaOut, phiOut);
                }
            }
            double value = reflection + high;
            if (ply.edge != null)
            {
                value += ply.exit / ply.weight * FabricAsg.Evaluate(ply.edge[w], 0, px, py, pz);
            }
            return ply.weight * value;
        }

        // A random number in [0, 1) for the yarn that is beside the one of the point
        public static double Unit(uint seed, int neighbour)
        {
            uint h = seed * 747796405u + (uint)(neighbour + 7) * 2891336453u;
            h = ((h >> (int)((h >> 28) + 4)) ^ h) * 277803737u;
            h = (h >> 22) ^ h;
            return (h & 0xffffff) / (double)0x1000000;
        }
    }
}
