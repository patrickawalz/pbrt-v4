// (not in pbrt-v4) fabric_test.cs

using System;
using System.Collections.Generic;
using testing;

namespace pbrt
{
    public static class FabricTests
    {
        static ParsedParameter Number(string name, Float value)
        {
            ParsedParameter p = new ParsedParameter(new FileLoc());
            p.type = "float";
            p.name = name;
            p.AddFloat(value);
            return p;
        }

        static ParsedParameter Integer(string name, int value)
        {
            ParsedParameter p = new ParsedParameter(new FileLoc());
            p.type = "integer";
            p.name = name;
            p.AddInt(value);
            return p;
        }

        static ParsedParameter Text(string name, string value)
        {
            ParsedParameter p = new ParsedParameter(new FileLoc());
            p.type = "string";
            p.name = name;
            p.AddString(value);
            return p;
        }

        static ParsedParameter Switch(string name, bool value)
        {
            ParsedParameter p = new ParsedParameter(new FileLoc());
            p.type = "bool";
            p.name = name;
            p.AddBool(value);
            return p;
        }

        static ParsedParameter White(string name)
        {
            ParsedParameter p = new ParsedParameter(new FileLoc());
            p.type = "rgb";
            p.name = name;
            p.AddFloat(1);
            p.AddFloat(1);
            p.AddFloat(1);
            return p;
        }

        // A white fabric without absorption scatters all the light that it gets: the reflected part, the transmitted part with the
        // light that goes straight through, and so the total (found with the density of Sample_f, which includes the delta part) is
        // at most 1
        [TEST("Fabric", "FurnaceEnergy")]
        public static void FurnaceEnergy()
        {
            if (Environment.GetEnvironmentVariable("PBRT_FABRIC_FURNACE") == null)
            {
                return;
            }
            foreach (string weaveName in new string[] { "twill" })
            {
                foreach (bool diffraction in new bool[] { false, true })
                {
                    List<ParsedParameter> list = new List<ParsedParameter>();
                    list.Add(Text("weave", weaveName));
                    list.Add(Integer("over", 2));
                    list.Add(Integer("under", 1));
                    list.Add(Number("yarncount", 44));
                    list.Add(Text("quality", "draft"));
                    list.Add(White("reflectance"));
                    list.Add(Text("cache", "/tmp/fabriccache"));
                    list.Add(Switch("diffraction", diffraction));
                    list.Add(Switch("noise", false));
                    list.Add(Integer("plies", 3));
                    list.Add(Number("plyradius", 27.5f));
                    list.Add(Integer("fibers", 22));
                    list.Add(Number("fiberradius", 5));
                    list.Add(Number("fiberpitch", 1800));
                    list.Add(Number("eta", 1.53f));
                    TextureParameterDictionary d = new TextureParameterDictionary(new ParameterDictionary(list, RGBColorSpace.sRGB), new NamedTextures());
                    FabricMaterial material = FabricMaterial.Create(d, new FileLoc(), new Allocator());
                    foreach (double zenith in new double[] { 0, 40, 70 })
                    {
                        Vector3f wo = new Vector3f((Float)Math.Sin(zenith * Math.PI / 180), 0, (Float)Math.Cos(zenith * Math.PI / 180));
                        RNG rng = new RNG(5, 9);
                        double reflected = 0, transmitted = 0, total = 0;
                        int positions = 60, perPosition = 3000;
                        for (int p = 0; p < positions; ++p)
                        {
                            SurfaceInteraction si = new SurfaceInteraction();
                            si.shading.dpdv = new Vector3f(0, 1, 0);
                            MaterialEvalContext ctx = new MaterialEvalContext();
                            ctx.si = si;
                            ctx.uv = new Point2f(rng.Uniform<Float>() * 0.9f + 0.05f, rng.Uniform<Float>() * 0.9f + 0.05f);
                            ctx.n = new Normal3f(0, 0, 1);
                            ctx.ns = new Normal3f(0, 0, 1);
                            ctx.dpdus = new Vector3f(1, 0, 0);
                            SampledWavelengths lambda = SampledWavelengths.SampleVisible(0.37f);
                            BSDF bsdf = material.GetBSDF(new UniversalTextureEvaluator(), ctx, ref lambda, new ScratchBuffer());
                            for (int s = 0; s < perPosition; ++s)
                            {
                                double z = 1 - 2 * rng.Uniform<Float>(), r = Math.Sqrt(Math.Max(0, 1 - z * z)), phi = 2 * Math.PI * rng.Uniform<Float>();
                                Vector3f wi = new Vector3f((Float)(r * Math.Cos(phi)), (Float)(r * Math.Sin(phi)), (Float)z);
                                SampledSpectrum f = bsdf.f(wo, wi, TransportMode.Radiance);
                                double value = f.Average() * Math.Abs(wi.z) * 4 * Math.PI;
                                if (wi.z > 0)
                                {
                                    reflected += value;
                                }
                                else
                                {
                                    transmitted += value;
                                }
                                pstd.optional<BSDFSample> sample = bsdf.Sample_f(wo, rng.Uniform<Float>(), new Point2f(rng.Uniform<Float>(), rng.Uniform<Float>()), TransportMode.Radiance, BxDFReflTransFlags.All);
                                if (sample)
                                {
                                    total += sample.value().f.Average() * Math.Abs(sample.value().wi.z) / sample.value().pdf;
                                }
                            }
                        }
                        double count = positions * perPosition;
                        Console.WriteLine("FURNACE " + weaveName + " diffraction " + diffraction + " zenith " + zenith + ": reflected " + (reflected / count).ToString("F4") +
                                          " transmitted (without delta) " + (transmitted / count).ToString("F4") + " total by Sample_f " + (total / count).ToString("F4"));
                        EXPECT_LT(total / count, 1.02);
                        EXPECT_GT(total / count, 0.85);
                    }
                }
            }
        }

        // The energy of the lobes that a ply scatters a beam into, against the part of the beam that the ply covers
        [TEST("Fabric", "PlyEnergy")]
        public static void PlyEnergy()
        {
            if (Environment.GetEnvironmentVariable("PBRT_FABRIC_FURNACE") == null)
            {
                return;
            }
            YarnSpecification s = new YarnSpecification();
            s.plies = 3;
            s.plyRadius = 27.5;
            s.fibers = 22;
            s.fiberRadius = 5;
            s.fiberPitch = 1800;
            s.plyPitch = 3000;
            s.eta = 1.53;
            s.fiberRoughness = 0;
            s.crossSection = FiberCrossSection.Circle;
            s.ellipseAspect = 0.7;
            s.incidentCount = 5;
            s.positionCount = 5;
            s.thetaBins = 60;
            s.phiBins = 120;
            s.thetaMaxDegrees = 60;
            s.instances = 16;
            s.raysPerInstance = 6000;
            s.rotationCount = 12;
            s.sigma = new double[] { 0, 0.016, 0.064, 0.26, 1.0 };
            FabricYarn yarn = FabricYarn.Bake(s, "/tmp/fabriccache", delegate (string m) { Console.Error.WriteLine("fabric: " + m); });
            foreach (double thetaDegrees in new double[] { 0, 30 })
            {
                double theta = thetaDegrees * Math.PI / 180;
                for (double h = -30; h <= 30; h += 7.5)
                {
                    PlyModel model = yarn.model;
                    LobeSet reflection = PlyModelEvaluator.Reflection(model, theta, h);
                    LobeSet high = PlyModelEvaluator.HighOrder(model, theta, h, 0);
                    double miss = PlyModelEvaluator.MissFraction(model, theta, h);
                    double energy = 0;
                    foreach (LobeSet set in new LobeSet[] { reflection, high })
                    {
                        for (int l = 0; l < set.count; ++l)
                        {
                            double mu1 = Math.Exp(set.q[l * FabricAsg.Parameters + 3]), mu2 = Math.Exp(set.q[l * FabricAsg.Parameters + 4]), c = Math.Exp(set.q[l * FabricAsg.Parameters + 5]);
                            energy += FabricAsg.Integral(mu1, mu2, c);
                        }
                    }
                    yarn.edge.Evaluate(0.55, theta, Math.Abs(h), out double e1, out double e2);
                    double[] edge = EdgeDiffraction.Lobe(theta, e1, e2);
                    double edgeEnergy = FabricAsg.Integral(Math.Exp(edge[3]), Math.Exp(edge[4]), Math.Exp(edge[5]));
                    Console.WriteLine("PLY edge energy " + edgeEnergy.ToString("F4") + " miss " + miss.ToString("F4"));
                    Console.WriteLine("PLY theta " + thetaDegrees + " h " + h + ": lobe energy " + energy.ToString("F4") + " covered " + (1 - miss).ToString("F4"));
                }
            }
        }

        // The energy of the diffraction pattern of a gap: for a gap of the beam the light goes through as a whole (a pattern that is
        // spread over the lower hemisphere with the energy 1)
        [TEST("Fabric", "GapEnergy")]
        public static void GapEnergy()
        {
            if (Environment.GetEnvironmentVariable("PBRT_FABRIC_FURNACE") == null)
            {
                return;
            }
            GapDiffraction table = new GapDiffraction(FabricYarn.BeamWaist, 2 * FabricYarn.BeamWaist);
            RNG rng = new RNG(1, 2);
            foreach (double aperture in new double[] { 1, 3, 8, 20 })
            {
                foreach (double zenith in new double[] { 0, 50 })
                {
                    double[] w = new double[] { Math.Sin(zenith * Math.PI / 180), 0, Math.Cos(zenith * Math.PI / 180) };
                    double sum = 0;
                    int count = 400000;
                    for (int i = 0; i < count; ++i)
                    {
                        double z = -rng.Uniform<Float>(), r = Math.Sqrt(Math.Max(0, 1 - z * z)), phi = 2 * Math.PI * rng.Uniform<Float>();
                        double[] v = new double[] { r * Math.Cos(phi), r * Math.Sin(phi), z };
                        sum += table.Evaluate(aperture, aperture, 0.55, w, v) * 2 * Math.PI;
                    }
                    Console.WriteLine("GAP aperture " + aperture + " zenith " + zenith + ": energy " + (sum / count).ToString("F4"));
                }
            }
        }

        // The cost of a point of a texture medium: the texture alone against the whole of SamplePoint
        [TEST("Fabric", "MediumPointCost")]
        public static void MediumPointCost()
        {
            if (Environment.GetEnvironmentVariable("PBRT_POINTCOST") == null)
            {
                return;
            }
            Bounds3f box = new Bounds3f(new Point3f(-1, 0, -1), new Point3f(1, 2, 1));
            FloatTexture texture = new FBmTexture(new PointTransformMapping(new Transform()), 6, 0.6f);
            TextureMedium medium = new TextureMedium(box, new Transform(), new ConstantSpectrum(0.5f), new ConstantSpectrum(1.5f), 6.0f, 0.1f,
                                                     texture, 0.6f, 1.0f, 8, 4, 0, 0.5f, null, 1.0f, null);
            SampledWavelengths lambda = SampledWavelengths.SampleVisible(0.37f);
            RNG rng = new RNG(1, 2);
            int count = 2000000;
            Point3f[] points = new Point3f[4096];
            for (int i = 0; i < points.Length; ++i)
            {
                points[i] = new Point3f(rng.Uniform<Float>() * 2 - 1, rng.Uniform<Float>() * 2, rng.Uniform<Float>() * 2 - 1);
            }
            double sink = 0;
            for (int round = 0; round < 2; ++round)
            {
                System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();
                for (int i = 0; i < count; ++i)
                {
                    TextureEvalContext ctx = new TextureEvalContext(points[i & 4095], default, default, default, default, 0, 0, 0, 0, 0);
                    sink += texture.Evaluate(ctx);
                }
                double textureTime = watch.Elapsed.TotalMilliseconds * 1000 / count;
                watch.Restart();
                for (int i = 0; i < count; ++i)
                {
                    sink += medium.SamplePoint(points[i & 4095], lambda).sigma_a[0];
                }
                double pointTime = watch.Elapsed.TotalMilliseconds * 1000 / count;
                Console.WriteLine("POINTCOST texture " + textureTime.ToString("F3") + " us, SamplePoint " + pointTime.ToString("F3") + " us (" + sink.ToString("F1") + ")");
            }
        }
    }
}
