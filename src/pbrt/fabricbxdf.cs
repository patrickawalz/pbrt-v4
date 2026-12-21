// (not in pbrt-v4) fabricbxdf.cs
//
// The BxDF of a point of the fabric of "Realistic Cloth Rendering with a Ray-Wave Hybrid Shading Model" (Yu, Walter, Marschner,
// Weidlich 2025), Section 7.1. At a shading point the beam from the direction wi meets
//   (a), (b): a ply of the layer of the yarns that is first: the scattering of the ply (single or multi-ply) at the beam (theta_i, h),
//             and for a beam that extends past the edge of the ply, the ply-edge diffraction
//   (c):      no ply: the weave-gap diffraction of the aperture that the yarns around the point leave open; the plies of the yarns
//             beside it that the beam reaches (within R + d_cut) are added
// and if both layers of yarns are met, the double-layer correction of Section 5.4.
//
// The value is the part of the beam for each steradian of wo, over cos theta_o (the BSDF of a surface that the beam lights). The
// directions are sampled from the lobes of the scattering of the beam from wo (the reciprocal of the scattering to wo), mixed with
// the uniform sphere for the support, and f is always that of the beam from wi.

using System;
using System.Collections.Generic;

namespace pbrt
{
    // FabricGapPoint Definition: the distances from the point to the edges of the yarns around it, in micrometers
    public sealed class FabricGapPoint
    {
        public double leftX = 1e9, rightX = 1e9, lowY = 1e9, highY = 1e9;
    }

    // FabricBxDF Definition
    public sealed unsafe class FabricBxDF : BxDF
    {
        // The weight of the uniform sphere in the density of the samples
        private const double UniformWeight = 0.1;

        // The part of the forward light that the double layer scatters diffusely (s of equation S.22; the paper does not give it)
        public const double DiffuseBlend = 0.5;

        // The loss of saturation of a gap pattern for the beam at the edge of its aperture (the paper has a heuristic and no formula)
        public const double SaturationLoss = 0.6;

        // FabricBxDF Public Methods
        public FabricBxDF(FabricLayerPoint top, FabricLayerPoint bottom, bool warpOnTop, FabricGapPoint gap, double[] wavelengths, FabricDoubleLayer doubleLayer,
                          GapDiffraction gapTable, bool diffraction)
        {
            this.top = top;
            this.bottom = bottom;
            this.warpOnTop = warpOnTop;
            this.gap = gap;
            this.wavelengths = wavelengths;
            this.doubleLayer = doubleLayer;
            this.gapTable = gapTable;
            this.diffraction = diffraction;
        }

        public static string Name()
        {
            return "FabricBxDF";
        }

        public override string ToString()
        {
            return "[ FabricBxDF ]";
        }

        public override void Regularize()
        {
        }

        public override BxDFFlags Flags()
        {
            BxDFFlags flags = BxDFFlags.GlossyReflection | BxDFFlags.GlossyTransmission;
            if (!diffraction)
            {
                flags |= BxDFFlags.SpecularTransmission;
            }
            return flags;
        }

        public override SampledSpectrum f(Vector3f wo, Vector3f wi, TransportMode mode)
        {
            SampledSpectrum result = new SampledSpectrum(0f);
            if (wo.z == 0 || wi.z == 0)
            {
                return result;
            }
            // The beam comes from the side of the camera (wo for the radiance of a camera path, wi for the importance of a light path),
            // so that the density of the lobes of Sample_f is that of this value and all the strategies of a bidirectional path agree
            Vector3f beam = mode == TransportMode.Radiance ? wo : wi;
            Vector3f scattered = mode == TransportMode.Radiance ? wi : wo;
            Evaluation evaluation = Prepare(beam);
            double flip = evaluation.flip;
            double[] w = evaluation.w;
            double[] v = new double[] { scattered.x, scattered.y, scattered.z * flip };
            List<PlyContribution> plies = evaluation.plies;
            bool both = evaluation.both, gapCase = evaluation.gapCase;
            double cosine = Math.Abs(scattered.z);
            if (gapCase)
            {
                if (!diffraction || v[2] >= 0)
                {
                    return result;
                }
                double[] values = Gap(w, v);
                for (int k = 0; k < FabricLayer.Wavelengths; ++k)
                {
                    result[k] = (float)(values[k] / cosine);
                }
                return result;
            }
            for (int k = 0; k < FabricLayer.Wavelengths; ++k)
            {
                double value = 0;
                foreach (PlyContribution ply in plies)
                {
                    value += FabricLayer.Value(ply, k, v[0], v[1], v[2]);
                }
                if (both)
                {
                    value = DoubleLayer(k, w, v[2], value, flip > 0 ? warpOnTop : !warpOnTop, evaluation);
                }
                result[k] = (float)(value / cosine);
            }
            return result;
        }

        public override Float PDF(Vector3f wo, Vector3f wi, TransportMode mode, BxDFReflTransFlags sampleFlags)
        {
            if (wo.z == 0 || wi.z == 0)
            {
                return 0;
            }
            if (!Allowed(wo, wi, sampleFlags))
            {
                return 0;
            }
            // (the density of wi is that of the lobes of the beam from wo)
            Evaluation evaluation = Prepare(wo);
            double[] w = evaluation.w;
            double[] v = new double[] { wi.x, wi.y, wi.z * evaluation.flip };
            return (Float)Density(evaluation.Components(this), w, v);
        }

        public override pstd.optional<BSDFSample> Sample_f(Vector3f wo, Float uc, Point2f u, TransportMode mode, BxDFReflTransFlags sampleFlags)
        {
            if (wo.z == 0)
            {
                return default;
            }
            Evaluation evaluation = Prepare(wo);
            double flip = evaluation.flip;
            double[] w = evaluation.w;
            List<Component> components = evaluation.Components(this);
            double sum = 0;
            foreach (Component component in components)
            {
                sum += component.weight;
            }
            // The weights of the components are those of the energy of the lobes, normalized to (1 - UniformWeight)
            double pick = uc;
            Component chosen = null;
            double local = 0;
            RNG rng = new RNG(pbrt.Hash(pbrt.GetOptions().seed, wo), pbrt.Hash(uc, u));
            if (pick < UniformWeight || sum <= 0)
            {
                chosen = null;
            }
            else
            {
                double target = (pick - UniformWeight) / (1 - UniformWeight) * sum;
                double running = 0;
                foreach (Component component in components)
                {
                    if (target < running + component.weight)
                    {
                        chosen = component;
                        local = (target - running) / component.weight;
                        break;
                    }
                    running += component.weight;
                }
                if (chosen == null)
                {
                    chosen = components[components.Count - 1];
                    local = 0.5;
                }
            }
            double[] direction = new double[3];
            if (chosen == null)
            {
                // The uniform sphere
                double z = 1 - 2 * u[0], r = Math.Sqrt(Math.Max(0, 1 - z * z)), phi = 2 * Math.PI * u[1];
                direction[0] = r * Math.Cos(phi);
                direction[1] = r * Math.Sin(phi);
                direction[2] = z;
            }
            else if (chosen.kind == ComponentKind.Delta)
            {
                // The light goes on straight through
                Vector3f wiDelta = new Vector3f(-wo.x, -wo.y, -wo.z);
                Float pdfDelta = (Float)(chosen.weight / sum * (1 - UniformWeight));
                SampledSpectrum fDelta = new SampledSpectrum(0f);
                for (int k = 0; k < FabricLayer.Wavelengths; ++k)
                {
                    fDelta[k] = (float)(chosen.delta * DeltaFactor(k, w) / Math.Abs(wo.z));
                }
                if (!Allowed(wo, wiDelta, sampleFlags))
                {
                    return default;
                }
                return new BSDFSample(fDelta, wiDelta, pdfDelta, BxDFFlags.SpecularTransmission);
            }
            else if (chosen.kind == ComponentKind.Gap)
            {
                if (!SampleGap(w, rng, out direction))
                {
                    return default;
                }
            }
            else
            {
                FabricAsg.Sample(chosen.lobe, 0, u[0], u[1], Math.Min(0.999999, Math.Max(0.000001, local)), out double px, out double py, out double pz);
                double[] f = chosen.frame;
                direction[0] = px * f[0] + py * f[3] + pz * f[6];
                direction[1] = px * f[1] + py * f[4] + pz * f[7];
                direction[2] = px * f[2] + py * f[5] + pz * f[8];
            }
            Vector3f wi = new Vector3f((Float)direction[0], (Float)direction[1], (Float)(direction[2] * flip));
            if (wi.z == 0 || !Allowed(wo, wi, sampleFlags))
            {
                return default;
            }
            SampledSpectrum value = f(wo, wi, mode);
            Float pdf = PDF(wo, wi, mode, BxDFReflTransFlags.All);
            if (!(pdf > 0))
            {
                return default;
            }
            BxDFFlags flags = pbrt.SameHemisphere(wo, wi) ? BxDFFlags.GlossyReflection : BxDFFlags.GlossyTransmission;
            return new BSDFSample(value, wi, pdf, flags);
        }

        // FabricBxDF Private Methods

        // The plies that the beam from a direction meets, kept for the next calls with the same direction (f, PDF and Sample_f of a
        // path vertex all use the beam of wo)
        private sealed class Evaluation
        {
            public double x, y, z;
            public double flip;
            public double[] w;
            public List<PlyContribution> plies = new List<PlyContribution>();
            public bool both, gapCase;
            public double secondPass = 1;
            public double[] forwardEnergy = new double[FabricLayer.Wavelengths] { -1, -1, -1, -1 };
            private List<Component> components;

            public List<Component> Components(FabricBxDF owner)
            {
                if (components == null)
                {
                    components = owner.Components(plies, gapCase, w, secondPass);
                }
                return components;
            }
        }

        private Evaluation cached;

        private Evaluation Prepare(Vector3f beam)
        {
            if (cached != null && cached.x == beam.x && cached.y == beam.y && cached.z == beam.z)
            {
                return cached;
            }
            Evaluation evaluation = new Evaluation();
            evaluation.x = beam.x;
            evaluation.y = beam.y;
            evaluation.z = beam.z;
            Setup(beam, out FabricLayerPoint first, out FabricLayerPoint second, out double flip);
            evaluation.flip = flip;
            evaluation.w = new double[] { beam.x, beam.y, beam.z * flip };
            Layers(first, second, evaluation.w, evaluation.plies, out evaluation.both, out evaluation.gapCase, out evaluation.secondPass);
            cached = evaluation;
            return evaluation;
        }

        private static bool Allowed(Vector3f wo, Vector3f wi, BxDFReflTransFlags sampleFlags)
        {
            bool reflection = pbrt.SameHemisphere(wo, wi);
            return reflection ? (sampleFlags & BxDFReflTransFlags.Reflection) != 0 : (sampleFlags & BxDFReflTransFlags.Transmission) != 0;
        }

        // The layers in the order of the light from direction w: the first is the top for light from above and the bottom for light
        // from below, in which case the z coordinates are turned over (flip)
        private void Setup(Vector3f w, out FabricLayerPoint first, out FabricLayerPoint second, out double flip)
        {
            if (w.z >= 0)
            {
                first = top;
                second = bottom;
                flip = 1;
            }
            else
            {
                first = bottom;
                second = top;
                flip = -1;
            }
        }

        // The plies of the first layer that the beam meets (or those of the second when the first has none); both says that both layers
        // are met, and gapCase that there is no ply
        private void Layers(FabricLayerPoint first, FabricLayerPoint second, double[] w, List<PlyContribution> plies, out bool both, out bool gapCase, out double secondPass)
        {
            both = false;
            secondPass = 1;
            gapCase = false;
            if (first != null)
            {
                FabricLayer.Plies(first, w[0], w[1], w[2], wavelengths, diffraction, plies);
            }
            if (plies.Count > 0)
            {
                if (second != null)
                {
                    List<PlyContribution> other = new List<PlyContribution>();
                    FabricLayer.Plies(second, w[0], w[1], w[2], wavelengths, false, other);
                    both = other.Count > 0;
                    // The part of the beam that goes straight by the plies of the second layer: what the yarns of that layer cover
                    // (each one for its plies) is not let by
                    double covered = 0;
                    int lastNeighbour = int.MinValue;
                    foreach (PlyContribution ply in other)
                    {
                        if (ply.neighbour != lastNeighbour)
                        {
                            covered += 1 - ply.chainExit;
                            lastNeighbour = ply.neighbour;
                        }
                    }
                    secondPass = 1 - Math.Min(1, covered);
                    // (the light that the first layer lets by, straight or bent at the edges of its plies, meets the second)
                    foreach (PlyContribution ply in plies)
                    {
                        ply.exit *= secondPass;
                    }
                }
                return;
            }
            if (second != null)
            {
                FabricLayer.Plies(second, w[0], w[1], w[2], wavelengths, diffraction, plies);
            }
            gapCase = plies.Count == 0;
        }

        // The double-layer correction of equations S.21 and S.22 of the value of the wavelength k to the direction with the z coordinate vz
        private double DoubleLayer(int k, double[] w, double vz, double value, bool firstIsWarp, Evaluation evaluation)
        {
            if (doubleLayer == null)
            {
                return value;
            }
            doubleLayer.Factors(firstIsWarp, wavelengths[k], w[0], w[1], w[2], out double backward, out double forward, out double forwardTotal);
            if (vz > 0)
            {
                return value * backward;
            }
            // The diffuse part is the share of the energy that the beam itself sends forward (scaled like its lobes), so a beam that
            // the yarn covers a little scatters a little
            if (evaluation.forwardEnergy[k] < 0)
            {
                evaluation.forwardEnergy[k] = FabricDoubleLayer.ForwardEnergy(evaluation.plies, k);
            }
            return (1 - DiffuseBlend) * forward * value + DiffuseBlend * forward * evaluation.forwardEnergy[k] * (-vz) / Math.PI;
        }

        private double DeltaFactor(int k, double[] w)
        {
            return 1;
        }

        // The pattern of the weave-gap diffraction of the wavelengths of the ray for the beam from w to v (v.z < 0)
        private double[] Gap(double[] w, double[] v)
        {
            double[] values = new double[FabricLayer.Wavelengths];
            if (v[2] >= 0 || gap == null)
            {
                return values;
            }
            ApertureOf(out double ax, out double ay, out double saturation);
            double mean = 0;
            for (int k = 0; k < FabricLayer.Wavelengths; ++k)
            {
                values[k] = gapTable.Evaluate(ax, ay, wavelengths[k], w, v);
                mean += values[k] / FabricLayer.Wavelengths;
            }
            for (int k = 0; k < FabricLayer.Wavelengths; ++k)
            {
                values[k] = mean + saturation * (values[k] - mean);
            }
            return values;
        }

        // The half sizes of the symmetric aperture that has the size of the one around the point, and the saturation of the color of its
        // pattern, which falls as the beam center goes to its edge (the supplemental document, 4.2)
        private void ApertureOf(out double ax, out double ay, out double saturation)
        {
            double beamCut = gapTable.beamCut;
            double left = Math.Min(gap.leftX, beamCut), right = Math.Min(gap.rightX, beamCut);
            double low = Math.Min(gap.lowY, beamCut), high = Math.Min(gap.highY, beamCut);
            ax = Math.Max(0.5, 0.5 * (left + right));
            ay = Math.Max(0.5, 0.5 * (low + high));
            double offsetX = Math.Abs(right - left) * 0.5 / ax, offsetY = Math.Abs(high - low) * 0.5 / ay;
            saturation = 1 - SaturationLoss * Math.Max(offsetX, offsetY);
        }

        // The density of the directions of the pattern of the gap at v for the beam from w: the mean over the wavelengths of the density
        // of the frequencies of each, as the density per steradian
        private double GapDensity(double[] w, double[] v)
        {
            if (v[2] >= 0 || gap == null)
            {
                return 0;
            }
            ApertureOf(out double ax, out double ay, out double saturation);
            double density = 0;
            for (int k = 0; k < FabricLayer.Wavelengths; ++k)
            {
                double fx = (w[0] + v[0]) / wavelengths[k], fy = (w[1] + v[1]) / wavelengths[k];
                density += gapTable.AxisDensity(ax, fx) * gapTable.AxisDensity(ay, fy) * Math.Abs(v[2]) / (wavelengths[k] * wavelengths[k]) / FabricLayer.Wavelengths;
            }
            return density;
        }

        private bool SampleGap(double[] w, RNG rng, out double[] direction)
        {
            direction = new double[3];
            if (gap == null)
            {
                return false;
            }
            ApertureOf(out double ax, out double ay, out double saturation);
            int k = Math.Min(FabricLayer.Wavelengths - 1, (int)(rng.Uniform<Float>() * FabricLayer.Wavelengths));
            double fx = gapTable.SampleAxis(ax, rng.Uniform<Float>(), rng.Uniform<Float>());
            double fy = gapTable.SampleAxis(ay, rng.Uniform<Float>(), rng.Uniform<Float>());
            double x = wavelengths[k] * fx - w[0], y = wavelengths[k] * fy - w[1];
            double z2 = 1 - x * x - y * y;
            if (z2 <= 1e-6)
            {
                return false;
            }
            direction[0] = x;
            direction[1] = y;
            direction[2] = -Math.Sqrt(z2);
            return true;
        }

        // The components of the density of the samples, with the energy of each as its weight (hero wavelength: the first of the ray)
        private List<Component> Components(List<PlyContribution> plies, bool gapCase, double[] w, double secondPass)
        {
            List<Component> components = new List<Component>();
            if (gapCase)
            {
                Component gapComponent = new Component();
                gapComponent.weight = 1;
                if (diffraction)
                {
                    gapComponent.kind = ComponentKind.Gap;
                }
                else
                {
                    gapComponent.kind = ComponentKind.Delta;
                    gapComponent.delta = 1;
                }
                components.Add(gapComponent);
                return components;
            }
            double deltaWeight = 0;
            foreach (PlyContribution ply in plies)
            {
                AddLobes(components, ply.reflection, ply, ply.weight);
                AddLobes(components, ply.high[0], ply, ply.weight);
                if (ply.edge != null)
                {
                    LobeSet edge = new LobeSet(1);
                    edge.Add(ply.edge[0], 0, 0);
                    AddLobes(components, edge, ply, ply.exit);
                }
                else if (!diffraction)
                {
                    deltaWeight += ply.exit;
                }
            }
            if (deltaWeight > 1e-4)
            {
                Component delta = new Component();
                delta.kind = ComponentKind.Delta;
                delta.weight = deltaWeight;
                delta.delta = deltaWeight;
                components.Add(delta);
            }
            double sum = 0;
            foreach (Component component in components)
            {
                sum += component.weight;
            }
            if (sum > 0)
            {
                foreach (Component component in components)
                {
                    component.weight /= sum;
                }
            }
            return components;
        }

        private static void AddLobes(List<Component> components, LobeSet lobes, PlyContribution ply, double scale)
        {
            for (int l = 0; l < lobes.count; ++l)
            {
                Component component = new Component();
                component.kind = ComponentKind.Lobe;
                component.lobe = new double[FabricAsg.Parameters];
                Array.Copy(lobes.q, l * FabricAsg.Parameters, component.lobe, 0, FabricAsg.Parameters);
                double mu1 = Math.Exp(component.lobe[3]), mu2 = Math.Exp(component.lobe[4]), c = Math.Exp(component.lobe[5]);
                component.integral = FabricAsg.Integral(mu1, mu2, c);
                component.weight = scale * component.integral;
                component.frame = ply.frame;
                if (component.weight > 1e-9)
                {
                    components.Add(component);
                }
            }
        }

        // The density per steradian of the direction v for the beam from w
        private double Density(List<Component> components, double[] w, double[] v)
        {
            double density = UniformWeight / (4 * Math.PI);
            foreach (Component component in components)
            {
                double p = 0;
                if (component.kind == ComponentKind.Lobe)
                {
                    double[] f = component.frame;
                    double px = v[0] * f[0] + v[1] * f[1] + v[2] * f[2];
                    double py = v[0] * f[3] + v[1] * f[4] + v[2] * f[5];
                    double pz = v[0] * f[6] + v[1] * f[7] + v[2] * f[8];
                    p = FabricAsg.Evaluate(component.lobe, 0, px, py, pz) / component.integral;
                }
                else if (component.kind == ComponentKind.Gap)
                {
                    p = GapDensity(w, v);
                }
                density += (1 - UniformWeight) * component.weight * p;
            }
            return density;
        }

        private enum ComponentKind
        {
            Lobe,
            Gap,
            Delta
        }

        private sealed class Component
        {
            public ComponentKind kind;
            public double weight;
            public double[] lobe;
            public double[] frame;
            public double integral;
            public double delta;
        }

        // FabricBxDF Private Members
        private readonly FabricLayerPoint top, bottom;
        private readonly bool warpOnTop, diffraction;
        private readonly FabricGapPoint gap;
        private readonly double[] wavelengths;
        private readonly FabricDoubleLayer doubleLayer;
        private readonly GapDiffraction gapTable;
    }
}
