// (not in pbrt-v4) fabricmaterial.cs
//
// Material "fabric": a woven cloth after "Realistic Cloth Rendering with a Ray-Wave Hybrid Shading Model" (Yu, Walter, Marschner,
// Weidlich 2025). The mesh is a surface (a flat sheet of the weave); the yarns run along the u axis (the wefts) and the v axis (the
// warps) of its texture coordinates, which carry the weave. The yarns are baked from the description of their plies and fibers
// (FabricYarn: simulation, ASG fits, multi-ply tables, diffraction, absorption), once, into a cache directory.
//
//   "string weave"          "plain" (the default), "twill", "satin" or "basket"
//   "integer over"          (2) "integer under" (1)   of a twill: the warp goes over this many wefts and under that many
//   "integer harness"       (5) "integer step" (2)    of a satin: the number of yarns of its repeat and the step of its interlacing
//   "float yarncount"       (40) the number of yarns of each direction for each unit of the texture coordinates
//   "spectrum reflectance"  (0.5) the albedo of the color of the fibers (RGB or a spectrum), turned to an absorption (equation S.42)
//   "bool diffraction"      (true) the diffraction of the wave optics; false: the light that does not meet the plies goes straight on
//   "bool noise"            (true) the wave optics noise functions of the fibers (speckle of the reflection and the higher-order scattering)
//   "string cache"          (fabriccache) the directory of the baked yarns
//   "string quality"        "draft", "normal" (the default) or "high": the size of the simulation of the plies
//
// The yarns, "warp_" and "weft_" before each (the name alone sets both):
//   "integer plies" (1)  "float plyradius" (22, micrometers)  "integer fibers" (30)  "float fiberradius" (5)
//   "float fiberpitch" (1000, the pitch of the twist of the fibers)  "float plypitch" (3000, of the plies around the yarn)
//   "float eta" (1.54)  "float roughness" (0)  "float spacing" (the distance between the centers of the yarns, 1.15 times the
//   diameter of the yarn)  "string crosssection" ("circle", "ellipse", "kidney" or "triangle")  "float aspect" (0.7, of an ellipse)
//   "integer twist" (1: the plies twist one way, -1: the other)

using System;
using System.Collections.Generic;

namespace pbrt
{
    // FabricMaterial Definition
    public sealed unsafe class FabricMaterial : Material
    {
        // FabricMaterial Public Methods
        public FabricMaterial(FabricYarn warp, FabricYarn weft, Spectrum albedo, int weave, int over, int under, int harness, int step, Float yarnCount, double warpSpacing, double weftSpacing,
                              int warpTwist, int weftTwist, bool diffraction, FabricDoubleLayer doubleLayer, GapDiffraction gapTable, FabricNoise warpNoise, FabricNoise weftNoise)
        {
            this.warp = warp;
            this.weft = weft;
            this.albedo = albedo;
            this.weave = weave;
            this.over = over;
            this.under = under;
            this.harness = harness;
            this.step = step;
            this.yarnCount = yarnCount;
            this.warpSpacing = warpSpacing;
            this.weftSpacing = weftSpacing;
            this.warpTwist = warpTwist;
            this.weftTwist = weftTwist;
            this.diffraction = diffraction;
            this.doubleLayer = doubleLayer;
            this.gapTable = gapTable;
            this.warpNoise = warpNoise;
            this.weftNoise = weftNoise;
        }

        public static string Name()
        {
            return "FabricMaterial";
        }

        public override bool CanEvaluateTextures<TextureEvaluator>(TextureEvaluator texEval)
        {
            return true;
        }

        public override BSDF GetBSDF<TextureEvaluator>(TextureEvaluator texEval, MaterialEvalContext ctx, ref SampledWavelengths lambda, ScratchBuffer buf)
        {
            // The texture coordinates in yarns, and the cell of the weave
            double x = ctx.uv[0] * yarnCount, y = ctx.uv[1] * yarnCount;
            double cellX = Math.Floor(x), cellY = Math.Floor(y);
            int i = (int)cellX, j = (int)cellY;
            double fractionX = x - cellX, fractionY = y - cellY;
            // The directions of u and v in the shading frame (x along dpdu, z the normal)
            Vector3f xAxis = pbrt.Normalize(ctx.dpdus);
            Vector3f zAxis = new Vector3f(ctx.ns.x, ctx.ns.y, ctx.ns.z);
            Vector3f yAxis = pbrt.Cross(zAxis, xAxis);
            Vector3f dpdv = ctx.si.shading.dpdv;
            double vx = pbrt.Dot(dpdv, xAxis), vy = pbrt.Dot(dpdv, yAxis);
            double vl = Math.Sqrt(vx * vx + vy * vy);
            if (!(vl > 0))
            {
                vx = 0;
                vy = 1;
            }
            else
            {
                vx /= vl;
                vy /= vl;
            }
            // The positions across the yarns, in micrometers: across a warp along u, across a weft along v
            double alongU = (fractionX - 0.5) * warpSpacing, alongV = (fractionY - 0.5) * weftSpacing;
            double[] wavelengths = new double[FabricLayer.Wavelengths];
            for (int k = 0; k < FabricLayer.Wavelengths; ++k)
            {
                wavelengths[k] = lambda[k] / 1000.0;
            }
            FabricLayerPoint warpPoint = new FabricLayerPoint();
            warpPoint.yarn = warp;
            warpPoint.tangentX = vx;
            warpPoint.tangentY = vy;
            // (L = z x t points to -u for a warp along v)
            warpPoint.offset = -alongU;
            warpPoint.spacing = warpSpacing;
            warpPoint.phase = 2 * Math.PI * ((y * weftSpacing) / warp.specification.plyPitch + FabricLayer.Unit((uint)i, 11));
            warpPoint.seed = (uint)(i * 73856093) ^ 0x9e3779b9u;
            warpPoint.twistDirection = warpTwist;
            warpPoint.along = y * weftSpacing;
            warpPoint.noise = warpNoise;
            FabricLayerPoint weftPoint = new FabricLayerPoint();
            weftPoint.yarn = weft;
            weftPoint.tangentX = 1;
            weftPoint.tangentY = 0;
            weftPoint.offset = alongV;
            weftPoint.spacing = weftSpacing;
            weftPoint.phase = 2 * Math.PI * ((x * warpSpacing) / weft.specification.plyPitch + FabricLayer.Unit((uint)j, 23));
            weftPoint.seed = (uint)(j * 19349663) ^ 0x85ebca6bu;
            weftPoint.twistDirection = weftTwist;
            weftPoint.along = x * warpSpacing;
            weftPoint.noise = weftNoise;
            for (int k = 0; k < FabricLayer.Wavelengths; ++k)
            {
                double c = albedo.Evaluate(lambda[k]);
                warpPoint.sigma[k] = warp.Absorption(c);
                weftPoint.sigma[k] = weft.Absorption(c);
            }
            bool warpOnTop = WarpOnTop(i, j);
            FabricGapPoint gap = new FabricGapPoint();
            Gap(alongU, warpSpacing, warp.Radius, out gap.leftX, out gap.rightX);
            Gap(alongV, weftSpacing, weft.Radius, out gap.lowY, out gap.highY);
            FabricLayerPoint topPoint = warpOnTop ? warpPoint : weftPoint, bottomPoint = warpOnTop ? weftPoint : warpPoint;
            return new BSDF(ctx.n, ctx.ns, ctx.dpdus, buf.Alloc(new FabricBxDF(topPoint, bottomPoint, warpOnTop, gap, wavelengths, doubleLayer, gapTable, diffraction)));
        }

        // Whether the warp is over the weft where the warp i crosses the weft j
        private bool WarpOnTop(int i, int j)
        {
            switch (weave)
            {
                case 1:
                {
                    // Twill: the warp is over for a part of the repeat that goes along the diagonal
                    int n = over + under;
                    int k = ((i + j) % n + n) % n;
                    return k < over;
                }
                case 2:
                {
                    // Satin: the weft is over at one crossing of the repeat of each warp, the others have the warp over
                    int a = ((j - i * step) % harness + harness) % harness;
                    return a != 0;
                }
                case 3:
                {
                    // Basket: plain with the yarns in pairs
                    return (((i >> 1) + (j >> 1)) & 1) == 0;
                }
                default:
                {
                    return ((i + j) & 1) == 0;
                }
            }
        }

        // The distances from a position across a yarn (from its center) to the edges of the yarns on both sides, when it is in the gap
        // between them (and 1e9 otherwise)
        private static void Gap(double position, double spacing, double radius, out double left, out double right)
        {
            left = 1e9;
            right = 1e9;
            if (Math.Abs(position) < radius)
            {
                return;
            }
            if (position >= 0)
            {
                left = position - radius;
                right = spacing - radius - position;
            }
            else
            {
                right = -position - radius;
                left = position + spacing - radius;
            }
            left = Math.Max(0, left);
            right = Math.Max(0, right);
        }

        public override FloatTexture GetDisplacement()
        {
            return null;
        }

        public override bool HasSubsurfaceScattering()
        {
            return false;
        }

        public override Image GetNormalMap()
        {
            return null;
        }

        public override BSSRDF GetBSSRDF<TextureEvaluator>(TextureEvaluator texEval, MaterialEvalContext ctx, ref SampledWavelengths lambda, ScratchBuffer buf)
        {
            return null;
        }

        public override string ToString()
        {
            return pbrt.StringPrintf("[ FabricMaterial weave: %d yarncount: %f ]", weave, yarnCount);
        }

        public static FabricMaterial Create(TextureParameterDictionary parameters, FileLoc loc, Allocator alloc)
        {
            string weaveName = parameters.GetOneString("weave", "plain");
            int weave = weaveName == "plain" ? 0 : weaveName == "twill" ? 1 : weaveName == "satin" ? 2 : weaveName == "basket" ? 3 : -1;
            if (weave < 0)
            {
                pbrt.ErrorExit(loc, "fabric: \"weave\" is \"plain\", \"twill\", \"satin\" or \"basket\".");
            }
            string quality = parameters.GetOneString("quality", "normal");
            if (quality != "draft" && quality != "normal" && quality != "high")
            {
                pbrt.ErrorExit(loc, "fabric: \"quality\" is \"draft\", \"normal\" or \"high\".");
            }
            Spectrum albedo = parameters.GetOneSpectrum("reflectance", null, SpectrumType.Albedo, alloc);
            if (albedo == null)
            {
                albedo = new ConstantSpectrum(0.5f);
            }
            string cache = parameters.GetOneString("cache", "fabriccache");
            Action<string> log = delegate (string message)
            {
                Console.Error.WriteLine("fabric: " + message);
            };
            YarnSpecification warpSpec = Specification(parameters, "warp_", quality, loc);
            YarnSpecification weftSpec = Specification(parameters, "weft_", quality, loc);
            FabricYarn warp = FabricYarn.Bake(warpSpec, cache, log);
            FabricYarn weft = warpSpec.Key() == weftSpec.Key() ? warp : FabricYarn.Bake(weftSpec, cache, log);
            double warpSpacing = parameters.GetOneFloat("warp_spacing", parameters.GetOneFloat("spacing", (Float)(1.15 * 2 * warp.Radius)));
            double weftSpacing = parameters.GetOneFloat("weft_spacing", parameters.GetOneFloat("spacing", (Float)(1.15 * 2 * weft.Radius)));
            // The double-layer tables for the color of the fabric
            double[] warpSigma = new double[FabricLayerTable.WavelengthCount], weftSigma = new double[FabricLayerTable.WavelengthCount];
            for (int l = 0; l < FabricLayerTable.WavelengthCount; ++l)
            {
                double c = albedo.Evaluate((Float)(1000 * FabricLayerTable.Wavelength(l)));
                warpSigma[l] = warp.Absorption(c);
                weftSigma[l] = weft.Absorption(c);
            }
            log("building the double-layer tables");
            FabricDoubleLayer doubleLayer = new FabricDoubleLayer(warp, weft, warpSigma, weftSigma, warpSpacing, weftSpacing, log);
            GapDiffraction gapTable = new GapDiffraction(FabricYarn.BeamWaist, 2 * FabricYarn.BeamWaist);
            FabricNoise warpNoise = null, weftNoise = null;
            if (parameters.GetOneBool("noise", true))
            {
                log("building the noise functions");
                warpNoise = FabricNoise.Get(warpSpec.fiberRadius, warpSpec.eta, log);
                weftNoise = FabricNoise.Get(weftSpec.fiberRadius, weftSpec.eta, log);
            }
            return new FabricMaterial(warp, weft, albedo, weave, Math.Max(1, parameters.GetOneInt("over", 2)), Math.Max(1, parameters.GetOneInt("under", 1)),
                                      Math.Max(2, parameters.GetOneInt("harness", 5)), Math.Max(1, parameters.GetOneInt("step", 2)), Math.Max(1f, parameters.GetOneFloat("yarncount", 40f)),
                                      warpSpacing, weftSpacing, parameters.GetOneInt("warp_twist", parameters.GetOneInt("twist", 1)) < 0 ? -1 : 1,
                                      parameters.GetOneInt("weft_twist", parameters.GetOneInt("twist", 1)) < 0 ? -1 : 1, parameters.GetOneBool("diffraction", true), doubleLayer, gapTable,
                                      warpNoise, weftNoise);
        }

        private static YarnSpecification Specification(TextureParameterDictionary parameters, string prefix, string quality, FileLoc loc)
        {
            YarnSpecification s = new YarnSpecification();
            s.plies = Math.Max(1, parameters.GetOneInt(prefix + "plies", parameters.GetOneInt("plies", 1)));
            s.plyRadius = parameters.GetOneFloat(prefix + "plyradius", parameters.GetOneFloat("plyradius", 22f));
            s.fibers = Math.Max(1, parameters.GetOneInt(prefix + "fibers", parameters.GetOneInt("fibers", 30)));
            s.fiberRadius = parameters.GetOneFloat(prefix + "fiberradius", parameters.GetOneFloat("fiberradius", 5f));
            s.fiberPitch = parameters.GetOneFloat(prefix + "fiberpitch", parameters.GetOneFloat("fiberpitch", 1000f));
            s.plyPitch = parameters.GetOneFloat(prefix + "plypitch", parameters.GetOneFloat("plypitch", 3000f));
            s.eta = parameters.GetOneFloat(prefix + "eta", parameters.GetOneFloat("eta", 1.54f));
            s.fiberRoughness = parameters.GetOneFloat(prefix + "roughness", parameters.GetOneFloat("roughness", 0f));
            string shape = parameters.GetOneString(prefix + "crosssection", parameters.GetOneString("crosssection", "circle"));
            s.crossSection = shape == "ellipse" ? FiberCrossSection.Ellipse : shape == "kidney" ? FiberCrossSection.Kidney : shape == "triangle" ? FiberCrossSection.Triangle : FiberCrossSection.Circle;
            s.ellipseAspect = parameters.GetOneFloat(prefix + "aspect", parameters.GetOneFloat("aspect", 0.7f));
            if (quality == "draft")
            {
                s.incidentCount = 5;
                s.positionCount = 5;
                s.thetaBins = 60;
                s.phiBins = 120;
                s.thetaMaxDegrees = 60;
                s.instances = 16;
                s.raysPerInstance = 6000;
                s.rotationCount = 12;
                s.sigma = new double[] { 0, 0.016, 0.064, 0.26, 1.0 };
            }
            else if (quality == "high")
            {
                s.instances = 48;
                s.raysPerInstance = 8000;
                s.fitIterations = 500;
            }
            else
            {
                s.instances = 24;
                s.raysPerInstance = 6000;
            }
            return s;
        }

        // FabricMaterial Private Members
        private readonly FabricYarn warp, weft;
        private readonly Spectrum albedo;
        private readonly int weave, over, under, harness, step, warpTwist, weftTwist;
        private readonly Float yarnCount;
        private readonly double warpSpacing, weftSpacing;
        private readonly bool diffraction;
        private readonly FabricDoubleLayer doubleLayer;
        private readonly GapDiffraction gapTable;
        private readonly FabricNoise warpNoise, weftNoise;
    }
}
