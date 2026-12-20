// (not in pbrt-v4) Unified Gaussian primitives (Zhou, Wu, Yan, "Unified Gaussian Primitives for Scene Representation and Rendering", TOG 2026) as a
// medium of the volume path tracer. The Gaussians stop a ray with a probability whose complement is linear (the free flight of the released
// renderer, ugp_scene.cs), and scatter with the principled closure over the distribution of the SGGX normals (ugp_material.cs).
//
//     MakeNamedMedium "cloud" "string type" "gaussians" "string filename" "scene.ply"          (a PLY of the released format, a 3DGS PLY or a .gsrc)
//         "string builtin" "random" | "ellipsoid" | "cylinder"                                       (instead of a file: the scenes of the release)
//         "string alpha" "raw" | "scale"          the reading of the intensity of the Gaussians of a 3DGS file ("scale": appendix A of the paper)
//         "rgb scalar" [1 1 1]                    the intensity scale of the Gaussians of a 3DGS file
//         "string eval" "consistent"              "consistent" (unbiased) or "release" (the released Eval)
//         "bool samplelights" true                the emissive Gaussians are sampled as lights at the collisions (false: their emission is only met)
//         "bool exponential" false                the decomposition of the paper into exponential primitives (every Gaussian is its own medium)
//         "float bounceoffset" 0                  the start of the rays that leave a Gaussian (the release: a positive offset, or the negative of the
//                                                 threshold of its filter of the normals; the Gaussian that the ray leaves is always skipped)
//         "float emission" 1                      the scale of the radiance of the emissive Gaussians
//
//         "bool radiancefield" false              the PLY is a radiance field (Section 8): its emission is radiance, and the Gaussians are no lights
//
//     Section 7 (conversion; the Gaussians are opaque with a delta or SGGX normal):
//         "string builtin" "mesh", "string meshfile" "m.ply", "integer count" N              a mesh made into N Gaussians (Section 7.1)
//         "string filename" "3dgs.ply" "string source" "m.ply"                                a 3DGS reconstruction of the mesh made into Gaussians (7.1)
//         "integer optimize" N  ("integer views", "integer resolution", "float rate", "float rotationrate")   N iterations of the transmittance optimisation (7.2)
//
//     Section 8 (radiance field reconstruction from views):
//         "string dataset" "dir"  ("string split", "integer maxwidth", "integer iterations", "integer correspondences", "float extent", "integer seed",
//                                  "string output" "field.ply", "float mincorrelation", "float agreement", "float reprojection", "integer matchingblur",
//                                  "integer neighbours", "float betastart", "float betafraction", "float emissionrate", "float magnituderate", "integer pruneinterval")
//         the dense initialisation of the views (EDGS style), then the training with the radiance surface loss that gradually becomes the image loss
//
// What the volume does: a ray is stopped by a Gaussian with the probability of the paper (the weight of the collision is one), the collision is at
// the point where the ray enters the bounding ellipsoid of that Gaussian, and the scattering there is the closure of the Gaussian. The estimates are
// unbiased; the filter of the normals (a heuristic of the release against self occlusion) is off by default and, where it is on, may bias.
namespace pbrt
{
    using System;
    using System.Collections.Generic;
    using static pbrt;
    using PAttenuation = PolarisedLightSystem.Attenuation;

    // GaussianPhase Definition: the scattering of one collision with a Gaussian. The value of the scattering of a Gaussian is a stochastic estimate (the
    // normals are marginalised by sampling), so the realisation is fixed for a pair of directions by a hash, or is that of the sample.
    public sealed unsafe class GaussianPhase : PhaseFunction
    {
        public GaussianPhase(UgpMaterial material, int primitive, SampledSpectrum albedo, SampledSpectrum emission, ulong seed)
        {
            this.material = material;
            this.primitive = primitive;
            this.albedo = albedo;
            this.emission = emission;
            this.seed = seed;
            random = new UgpRandom(seed, 0x9e3779b97f4a7c15UL);
        }

        public int primitive;
        public SampledSpectrum emission;
        public UgpMaterial Material() { return material; }

        private static UgpVector ToUgp(Vector3f v)
        {
            return new UgpVector(v.x, v.y, v.z);
        }

        private static ulong Mix(ulong h, uint bits)
        {
            h ^= bits + 0x9e3779b97f4a7c15UL + (h << 6) + (h >> 2);
            h *= 0xbf58476d1ce4e5b9UL;
            h ^= h >> 31;
            return h;
        }

        private static uint Bits(Float value)
        {
            return unchecked((uint)BitConverter.SingleToInt32Bits(value));
        }

        private UgpLobes Realisation(Vector3f wo, Vector3f wi)
        {
            if (haveSample && sampleWo.x == wo.x && sampleWo.y == wo.y && sampleWo.z == wo.z && sampleWi.x == wi.x && sampleWi.y == wi.y && sampleWi.z == wi.z)
            {
                return sampleLobes;
            }
            ulong h = seed;
            h = Mix(h, Bits(wo.x));
            h = Mix(h, Bits(wo.y));
            h = Mix(h, Bits(wo.z));
            h = Mix(h, Bits(wi.x));
            h = Mix(h, Bits(wi.y));
            h = Mix(h, Bits(wi.z));
            UgpRandom rng = new UgpRandom(h, 1);
            return material.EvalLobes(ToUgp(wo), ToUgp(wi), rng);
        }

        private SampledSpectrum Spectral(UgpLobes lobes)
        {
            SampledSpectrum value = new SampledSpectrum(0f);
            for (int i = 0; i < NSpectrumSamples; ++i)
            {
                value[i] = (Float)Math.Max(0.0, lobes.Total(albedo[i]));
            }
            return value;
        }

        public override Float p(Vector3f wo, Vector3f wi)
        {
            return pSpectral(wo, wi).Average();
        }

        public override SampledSpectrum pSpectral(Vector3f wo, Vector3f wi)
        {
            return Spectral(Realisation(wo, wi));
        }

        public override Float PDF(Vector3f wo, Vector3f wi)
        {
            return (Float)material.MisPdf(ToUgp(wo), ToUgp(wi));
        }

        public override pstd.optional<PhaseFunctionSample> Sample_p(Vector3f wo, Point2f u)
        {
            UgpVector direction;
            UgpLobes weight = material.SampleLobes(ToUgp(wo), out direction, random.Next(), random.Next(), random.Next(), u.x, u.y);
            Vector3f wi = new Vector3f((Float)direction.x, (Float)direction.y, (Float)direction.z);
            Float length = Length(wi);
            if (!(length > 0))
            {
                return default;
            }
            wi = wi / length;
            Float pdf = (Float)material.MisPdf(ToUgp(wo), ToUgp(wi));
            if (!(pdf > 0) || !Single.IsFinite(pdf))
            {
                return default;
            }
            // the value of the sample over its density is the weight of the release: value = weight * pdf
            sampleLobes = weight * (double)pdf;
            sampleWo = wo;
            sampleWi = wi;
            haveSample = true;
            SampledSpectrum value = Spectral(sampleLobes);
            if (!(value.MaxComponentValue() > 0))
            {
                return default;
            }
            PhaseFunctionSample sample = new PhaseFunctionSample();
            sample.p = value.Average();
            sample.wi = wi;
            sample.pdf = pdf;
            return sample;
        }

        public override bool DependsOnAngleOnly() { return false; }

        // The direction that Sample_p drew last, if it drew one
        public bool SampledDirection(out Vector3f direction)
        {
            direction = sampleWi;
            return haveSample;
        }

        public override bool WavelengthDependent() { return true; }

        // The Mueller matrix of the scattering, with the scalar value divided out. The lobes that are mirrors of a facet whose normal is the half
        // vector (the metal and the dielectric reflection and refraction) have the matrices of the Fresnel equations of that facet whatever the
        // normal of the Gaussian; the diffuse lobes depolarise. A matrix is the sum of those of the lobes of the realisation, by their shares.
        public bool MuellerMatrix(Vector3f wo, Vector3f wi, bool fromCamera, out PAttenuation attenuation)
        {
            attenuation = default;
            UgpLobes lobes = Realisation(wo, wi);
            SampledSpectrum diffuse = new SampledSpectrum(0f), metal = new SampledSpectrum(0f), reflection = new SampledSpectrum(0f), refraction = new SampledSpectrum(0f);
            SampledSpectrum total = new SampledSpectrum(0f);
            for (int i = 0; i < NSpectrumSamples; ++i)
            {
                diffuse[i] = (Float)Math.Max(0.0, lobes.Depolarising(albedo[i]));
                metal[i] = (Float)Math.Max(0.0, lobes.Metallic(albedo[i]));
                reflection[i] = (Float)Math.Max(0.0, lobes.dielectricReflection);
                refraction[i] = (Float)Math.Max(0.0, lobes.dielectricRefraction);
                total[i] = diffuse[i] + metal[i] + reflection[i] + refraction[i];
            }
            if (!(total.MaxComponentValue() > 0))
            {
                return false;
            }
            SampledSpectrum inverse = new SampledSpectrum(0f);
            for (int i = 0; i < NSpectrumSamples; ++i)
            {
                inverse[i] = total[i] > 0 ? 1 / total[i] : 0;
            }
            Vector3f h = wo + wi;
            Float length2 = LengthSquared(h);
            if (length2 < 1e-12f)
            {
                return false;
            }
            h = h / std.sqrt(length2);
            PAttenuation sum = PAttenuation.Zero();
            if (diffuse.MaxComponentValue() > 0)
            {
                sum += PAttenuation.Lambert(diffuse * inverse);
            }
            if (metal.MaxComponentValue() > 0)
            {
                // the conductor of the metallic lobe: the normal reflectance of the colour of the Gaussian, with the index 1 and the extinction that gives it
                Float cosine = AbsDot(wo, h);
                SampledSpectrum Fs = new SampledSpectrum(0f), Fp = new SampledSpectrum(0f), Ds = new SampledSpectrum(0f), Dp = new SampledSpectrum(0f);
                SampledSpectrum scale = new SampledSpectrum(0f);
                for (int i = 0; i < NSpectrumSamples; ++i)
                {
                    Float r0 = std.min<Float>(std.max<Float>(albedo[i], 0), 0.9999f);
                    Float k = 2 * std.sqrt(r0 / (1 - r0));
                    Float fs, fp, ds, dp;
                    FrComplexPolarised(cosine, new pstd.complex(1, k), out fs, out fp, out ds, out dp);
                    Fs[i] = fs;
                    Fp[i] = fp;
                    Ds[i] = ds;
                    Dp[i] = dp;
                    Float f = 0.5f * (fs + fp);
                    scale[i] = f > 0 ? metal[i] * inverse[i] / f : 0;
                }
                sum += PAttenuation.Fresnel(scale, Fs, Fp, Ds, Dp).Scattered(wo, wi, h, fromCamera);
            }
            if (reflection.MaxComponentValue() > 0)
            {
                Float eta = lobes.eta > 0 ? (Float)lobes.eta : 1.5f;
                Float fs, fp, ds, dp;
                FrDielectricPolarised(AbsDot(wo, h), eta, out fs, out fp, out ds, out dp);
                Float f = 0.5f * (fs + fp);
                if (f > 0)
                {
                    sum += PAttenuation.Fresnel(reflection * inverse / f, fs, fp, ds, dp).Scattered(wo, wi, h, fromCamera);
                }
                else
                {
                    sum += PAttenuation.Lambert(reflection * inverse);
                }
            }
            if (refraction.MaxComponentValue() > 0)
            {
                Float eta = lobes.eta > 0 ? (Float)lobes.eta : 1.5f;
                Vector3f ht = wo + wi * eta;
                Float lengthT = LengthSquared(ht);
                if (lengthT > 1e-12f)
                {
                    ht = ht / std.sqrt(lengthT);
                    Float fs, fp, ds, dp;
                    FrDielectricPolarised(AbsDot(wo, ht), eta, out fs, out fp, out ds, out dp);
                    Float f = 1 - 0.5f * (fs + fp);
                    if (f > 0)
                    {
                        sum += PAttenuation.Fresnel(refraction * inverse / f, 1 - fs, 1 - fp, 0, 0).Scattered(wo, wi, ht, fromCamera);
                    }
                    else
                    {
                        sum += PAttenuation.Lambert(refraction * inverse);
                    }
                }
                else
                {
                    sum += PAttenuation.Lambert(refraction * inverse);
                }
            }
            attenuation = sum;
            return true;
        }

        public override string ToString()
        {
            return StringPrintf("[ GaussianPhase primitive: %d ]", primitive);
        }

        private readonly UgpMaterial material;
        private readonly SampledSpectrum albedo;
        private readonly ulong seed;
        private readonly UgpRandom random;
        private bool haveSample;
        private Vector3f sampleWo, sampleWi;
        private UgpLobes sampleLobes;
    }

    // GaussianMedium Definition: a cloud of Gaussian primitives. Seen by the classical machinery it is empty; its volume is GaussianVolume.
    public sealed unsafe class GaussianMedium : Medium, IMajorantMedium<RayMajorantIterator>
    {
        public GaussianMedium(UgpAsset asset, bool exponential, double bounceOffset, double emission, Allocator alloc)
        {
            this.asset = asset;
            scene = new UgpScene(asset);
            this.exponential = exponential;
            this.bounceOffset = bounceOffset;
            this.emission = emission;
            RGBColorSpace colorSpace = RGBColorSpace.sRGB;
            this.colorSpace = colorSpace;
            illuminantScale = 1 / SpectrumToPhotometric(colorSpace.illuminant);
            for (int i = 0; i < asset.materials.Count; ++i)
            {
                if (!asset.materials[i].closure.emissive.IsZero())
                {
                    emissive = true;
                }
            }
            // the emissive Gaussians are lights: chosen by their power (the release's light sampler)
            lightCdf = new double[asset.lights.Count];
            double total = 0.0;
            for (int i = 0; i < asset.lights.Count; ++i)
            {
                UgpVector power = asset.lights[i].Power();
                total += Math.Max(0.299 * power.x + 0.587 * power.y + 0.114 * power.z, 0.0);
                lightCdf[i] = total;
            }
            lightTotal = total;
        }

        private double[] lightCdf;
        private double lightTotal;

        // Whether the emissive Gaussians are sampled as lights at the collisions (the light is the one of the release: a Gaussian that emits is an
        // ellipsoid of its bounding scale)
        public bool sampleLights = true;
        public bool SamplesLights() { return sampleLights && lightTotal > 0.0; }

        // The light for a random number, with its probability
        public int ChooseLight(double u, out double probability)
        {
            double target = u * lightTotal;
            int low = 0, high = lightCdf.Length - 1;
            while (low < high)
            {
                int mid = (low + high) / 2;
                if (lightCdf[mid] > target)
                {
                    high = mid;
                }
                else
                {
                    low = mid + 1;
                }
            }
            double before = low > 0 ? lightCdf[low - 1] : 0.0;
            probability = (lightCdf[low] - before) / lightTotal;
            return low;
        }

        public double LightProbability(int light)
        {
            double before = light > 0 ? lightCdf[light - 1] : 0.0;
            return (lightCdf[light] - before) / lightTotal;
        }

        public SampledSpectrum Emission(UgpVector e, SampledWavelengths lambda)
        {
            if (e.IsZero())
            {
                return new SampledSpectrum(0f);
            }
            RGB rgb = ClampZero(new RGB((Float)e.x, (Float)e.y, (Float)e.z));
            return (Float)emission * illuminantScale * new RGBIlluminantSpectrum(colorSpace, rgb).Sample(lambda);
        }

        public UgpAsset asset;
        public UgpScene scene;
        public bool exponential;
        public double bounceOffset;
        public double emission;
        public RGBColorSpace colorSpace;
        public Float illuminantScale;
        private bool emissive;

        // The release: a positive offset is the start of the rays that leave a Gaussian, a negative one the threshold of the filter of the normals
        public double RayStart() { return Math.Max(bounceOffset, 0.0); }
        public double NormalThreshold() { return bounceOffset; }

        public override bool IsEmissive() { return emissive; }

        public override MediumProperties SamplePoint(Point3f p, SampledWavelengths lambda)
        {
            return new MediumProperties { sigma_a = new SampledSpectrum(0f), sigma_s = new SampledSpectrum(0f), phase = null, Le = new SampledSpectrum(0f) };
        }

        public RayMajorantIterator SampleRay(Ray ray, Float tMax, SampledWavelengths lambda)
        {
            return new HomogeneousMajorantIterator();
        }

        public override RayMajorantIterator SampleRay(Ray ray, Float tMax, SampledWavelengths lambda, ScratchBuffer buf)
        {
            return SampleRay(ray, tMax, lambda);
        }

        public override string ToString()
        {
            return StringPrintf("[ GaussianMedium count: %d exponential: %s ]", asset.Count, exponential ? "true" : "false");
        }

        public SampledSpectrum Albedo(UgpMaterial material, SampledWavelengths lambda)
        {
            UgpVector c = material.closure.basecolor;
            RGB rgb = new RGB((Float)Math.Min(Math.Max(c.x, 0.0), 1.0), (Float)Math.Min(Math.Max(c.y, 0.0), 1.0), (Float)Math.Min(Math.Max(c.z, 0.0), 1.0));
            return new RGBAlbedoSpectrum(colorSpace, rgb).Sample(lambda);
        }

        public SampledSpectrum Emission(UgpMaterial material, SampledWavelengths lambda)
        {
            UgpVector e = material.closure.emissive;
            if (e.IsZero())
            {
                return new SampledSpectrum(0f);
            }
            RGB rgb = ClampZero(new RGB((Float)e.x, (Float)e.y, (Float)e.z));
            return (Float)emission * illuminantScale * new RGBIlluminantSpectrum(colorSpace, rgb).Sample(lambda);
        }

        private static UgpSimilarity Similarity(Transform renderFromMedium, FileLoc loc)
        {
            SquareMatrix4 m = renderFromMedium.GetMatrix();
            UgpMatrix linear = UgpMatrix.FromRows(new UgpVector(m[0][0], m[0][1], m[0][2]), new UgpVector(m[1][0], m[1][1], m[1][2]), new UgpVector(m[2][0], m[2][1], m[2][2]));
            double a = new UgpVector(m[0][0], m[1][0], m[2][0]).Norm(), b = new UgpVector(m[0][1], m[1][1], m[2][1]).Norm(), c = new UgpVector(m[0][2], m[1][2], m[2][2]).Norm();
            if (Math.Abs(a - b) > 1e-3 * a || Math.Abs(a - c) > 1e-3 * a || !(linear.Determinant() > 0))
            {
                ErrorExit(loc, "\"gaussians\": the transform of the medium must be a rotation, a translation and a uniform scale (no mirroring).");
            }
            return new UgpSimilarity(linear, new UgpVector(m[0][3], m[1][3], m[2][3]));
        }

        // Section 7.2 after a conversion: "integer optimize" iterations of the transmittance optimisation against "integer views" views of the source of "integer resolution" pixels
        private static UgpAsset OptimizeTransmittance(UgpAsset asset, UgpMesh source, ParameterDictionary parameters)
        {
            int iterations = parameters.GetOneInt("optimize", 0);
            if (iterations <= 0)
            {
                return asset;
            }
            UgpOptimizerSettings settings = new UgpOptimizerSettings();
            settings.iterations = iterations;
            settings.rotationRate = parameters.GetOneFloat("rotationrate", (float)settings.rotationRate);
            settings.otherRate = parameters.GetOneFloat("rate", (float)settings.otherRate);
            return UgpTransmittanceOptimizer.OptimizeAgainstMesh(asset, source, parameters.GetOneInt("views", 8), parameters.GetOneInt("resolution", 128), settings, (iteration, loss) =>
            {
                if (iteration % 10 == 0)
                {
                    Console.Error.WriteLine("transmittance optimisation: iteration " + iteration + ", loss " + loss);
                }
            });
        }

        private static UgpConversionSettings ConversionSettings(ParameterDictionary parameters)
        {
            UgpConversionSettings settings = new UgpConversionSettings();
            settings.extentInSpacings = parameters.GetOneFloat("extent", (float)settings.extentInSpacings);
            settings.samples = parameters.GetOneInt("convertsamples", settings.samples);
            settings.parameterThreshold = parameters.GetOneFloat("parameterthreshold", (float)settings.parameterThreshold);
            settings.normalThreshold = parameters.GetOneFloat("normalthreshold", (float)settings.normalThreshold);
            settings.distanceThreshold = parameters.GetOneFloat("distancethreshold", (float)settings.distanceThreshold);
            settings.seed = (ulong)parameters.GetOneInt("seed", 1);
            return settings;
        }

        // The source mesh of a conversion: "point3 P" with "integer indices" and "normal N", or "string meshfile" (PLY); one material for all of it
        private static UgpMesh ReadMesh(ParameterDictionary parameters, UgpClosure closure, FileLoc loc)
        {
            string meshFile = parameters.GetOneString("meshfile", "");
            UgpVector[] positions;
            int[] indices;
            UgpVector[] normals = null;
            if (meshFile != "")
            {
                TriQuadMesh ply = TriQuadMesh.ReadPLY(ResolveFilename(meshFile));
                ply.ConvertToOnlyTriangles();
                positions = new UgpVector[ply.p.size()];
                for (int i = 0; i < positions.Length; ++i)
                {
                    positions[i] = new UgpVector(ply.p[i].x, ply.p[i].y, ply.p[i].z);
                }
                indices = new int[ply.triIndices.size()];
                for (int i = 0; i < indices.Length; ++i)
                {
                    indices[i] = ply.triIndices[i];
                }
                if ((int)ply.n.size() == positions.Length)
                {
                    normals = new UgpVector[positions.Length];
                    for (int i = 0; i < normals.Length; ++i)
                    {
                        normals[i] = new UgpVector(ply.n[i].x, ply.n[i].y, ply.n[i].z);
                    }
                }
            }
            else
            {
                List<Point3f> points = parameters.GetPoint3fArray("P");
                List<int> triangles = parameters.GetIntArray("indices");
                if (points.Count == 0 || triangles.Count == 0 || triangles.Count % 3 != 0)
                {
                    ErrorExit(loc, "\"gaussians\": a mesh needs \"point3 P\" and \"integer indices\" (or \"string meshfile\").");
                }
                positions = new UgpVector[points.Count];
                for (int i = 0; i < positions.Length; ++i)
                {
                    positions[i] = new UgpVector(points[i].x, points[i].y, points[i].z);
                }
                indices = triangles.ToArray();
                List<Normal3f> vertexNormals = parameters.GetNormal3fArray("N");
                if (vertexNormals.Count == positions.Length)
                {
                    normals = new UgpVector[positions.Length];
                    for (int i = 0; i < normals.Length; ++i)
                    {
                        normals[i] = new UgpVector(vertexNormals[i].x, vertexNormals[i].y, vertexNormals[i].z);
                    }
                }
            }
            return new UgpMesh(positions, indices, normals, (triangle, u, v) => closure);
        }

        private static int dumped;

        private static double MeanPsnr(UgpAsset asset, IList<UgpView> views)
        {
            UgpScene scene = new UgpScene(asset);
            double sum = 0.0;
            foreach (UgpView view in views)
            {
                float[] rendered = UgpRadianceField.Render(scene, view.camera, null);
                if (Environment.GetEnvironmentVariable("UGP_DUMP") != null)
                {
                    byte[] bytes = new byte[rendered.Length * 4];
                    Buffer.BlockCopy(rendered, 0, bytes, 0, bytes.Length);
                    System.IO.File.WriteAllBytes(Environment.GetEnvironmentVariable("UGP_DUMP") + "_" + dumped++ + ".bin", bytes);
                }
                sum += UgpRadianceField.Psnr(rendered, view.image);
            }
            return sum / views.Count;
        }

        // The Gaussians of the parameters (a file, a dataset, a mesh, or a builtin scene); null after an error
        public static UgpAsset CreateAsset(ParameterDictionary parameters, Transform renderFromMedium, FileLoc loc, Allocator alloc)
        {
            UgpSimilarity similarity = Similarity(renderFromMedium, loc);
            string filename = parameters.GetOneString("filename", "");
            string builtin = parameters.GetOneString("builtin", "");
            string alphaName = parameters.GetOneString("alpha", "raw");
            if (alphaName != "raw" && alphaName != "scale")
            {
                ErrorExit(loc, "\"gaussians\": \"alpha\" is \"raw\" or \"scale\".");
            }
            UgpAlpha alpha = alphaName == "raw" ? UgpAlpha.Raw : UgpAlpha.Scale;
            List<Float> scalar = parameters.GetFloatArray("scalar");
            UgpVector rawScalar = scalar.Count >= 3 ? new UgpVector(scalar[0], scalar[1], scalar[2]) : new UgpVector(1, 1, 1);
            UgpAsset asset;
            if (filename != "")
            {
                string path = ResolveFilename(filename);
                if (path.EndsWith(".gsrc", StringComparison.OrdinalIgnoreCase))
                {
                    asset = UgpScenes.LoadGsrc(path, similarity);
                }
                else
                {
                    string sourceName = parameters.GetOneString("source", "");
                    if (sourceName != "")
                    {
                        // Section 7.1 conversion from 3DGS: the PLY is a 3DGS reconstruction of the model in "string source" (a PLY mesh)
                        List<Float> colour = parameters.GetFloatArray("basecolor");
                        UgpVector basecolor = colour.Count >= 3 ? new UgpVector(colour[0], colour[1], colour[2]) : new UgpVector(0.8, 0.8, 0.8);
                        UgpClosure sourceClosure = UgpScenes.PrincipledClosure(basecolor, parameters.GetOneFloat("roughness", 0.5f), parameters.GetOneFloat("metallic", 0f), 1.5, 0.5, UgpVector.Zero);
                        UgpMesh source = ReadMesh(parameters, sourceClosure, loc);
                        asset = UgpConversion.From3dgs(UgpScenes.LoadPly(path, UgpAlpha.Raw, new UgpVector(1, 1, 1), null), source, ConversionSettings(parameters));
                        asset = OptimizeTransmittance(asset, source, parameters);
                        asset = UgpScenes.Transform(asset, similarity);
                    }
                    else
                    {
                        // "bool radiancefield": the PLY is a radiance field of Section 8 ("string output" of a "string dataset"): its emission is radiance, not a light
                        bool radianceField = parameters.GetOneBool("radiancefield", false);
                        asset = UgpScenes.LoadPly(path, alpha, rawScalar, similarity, !radianceField);
                    }
                }
            }
            else if (parameters.GetOneString("dataset", "") != "")
            {
                // Section 8: the radiance field of the views of a NeRF style dataset (transforms_<split>.json), from the dense initialisation of EDGS; the Gaussians do not
                // scatter, they emit what they have learned (and are no lights): the volume path tracer then adds up Equation 19 in expectation
                int iterations = parameters.GetOneInt("iterations", 1000);
                List<UgpView> views = UgpDataset.LoadNerf(ResolveFilename(parameters.GetOneString("dataset", "")), parameters.GetOneString("split", "train"), parameters.GetOneInt("maxwidth", 128), alloc);
                UgpDenseInitSettings initial = new UgpDenseInitSettings();
                initial.correspondencesPerView = parameters.GetOneInt("correspondences", initial.correspondencesPerView);
                initial.seed = (ulong)parameters.GetOneInt("seed", 1);
                initial.minimumCorrelation = parameters.GetOneFloat("mincorrelation", (float)initial.minimumCorrelation);
                initial.agreement = parameters.GetOneFloat("agreement", (float)initial.agreement);
                initial.reprojectionError = parameters.GetOneFloat("reprojection", (float)initial.reprojectionError);
                initial.matchingBlur = parameters.GetOneInt("matchingblur", initial.matchingBlur);
                initial.neighbours = parameters.GetOneInt("neighbours", initial.neighbours);
                UgpAsset start = UgpDenseInitialization.Create(views, initial);
                Console.Error.WriteLine("radiance field: " + start.Count + " Gaussians from the dense initialisation of " + views.Count + " views");
                List<UgpView> testViews = UgpDataset.LoadNerf(ResolveFilename(parameters.GetOneString("dataset", "")), "test", parameters.GetOneInt("maxwidth", 128), alloc);
                Console.Error.WriteLine("radiance field: initialisation, PSNR train " + MeanPsnr(start, views) + " dB, test " + MeanPsnr(start, testViews) + " dB");
                UgpReconstructionSettings training = new UgpReconstructionSettings();
                training.iterations = iterations;
                training.betaStart = parameters.GetOneFloat("betastart", (float)training.betaStart);
                training.betaFraction = parameters.GetOneFloat("betafraction", (float)training.betaFraction);
                training.emissionRate = parameters.GetOneFloat("emissionrate", (float)training.emissionRate);
                training.magnitudeRate = parameters.GetOneFloat("magnituderate", (float)training.magnitudeRate);
                training.pruneInterval = parameters.GetOneInt("pruneinterval", training.pruneInterval);
                training.sceneExtent = parameters.GetOneFloat("extent", 1f);
                training.seed = (ulong)parameters.GetOneInt("seed", 1);
                asset = UgpRadianceField.Train(start, views, training, (iteration, loss, beta) =>
                {
                    if (iteration % 50 == 0)
                    {
                        Console.Error.WriteLine("radiance field: iteration " + iteration + ", loss " + loss + ", beta " + beta);
                    }
                });
                Console.Error.WriteLine("radiance field: trained, " + asset.Count + " Gaussians, PSNR train " + MeanPsnr(asset, views) + " dB, test " + MeanPsnr(asset, testViews) + " dB");
                for (int i = 0; i < asset.Count; ++i)
                {
                    asset.materials[i].closure.basecolor = UgpVector.Zero;
                    asset.materials[i].closure.specularR0Multiplier = 0.0;
                    asset.materials[i].closure.metallic = 0.0;
                }
                string output = parameters.GetOneString("output", "");
                if (output != "")
                {
                    UgpScenes.SavePly(asset, output);
                }
                asset = UgpScenes.Transform(asset, similarity, false);
            }
            else if (builtin == "mesh")
            {
                // Section 7.1 conversion of a mesh: "point3 P" and "integer indices" (and "normal N"), or "string meshfile" (PLY), made into "integer count" Gaussians
                List<Float> colour = parameters.GetFloatArray("basecolor");
                UgpVector basecolor = colour.Count >= 3 ? new UgpVector(colour[0], colour[1], colour[2]) : new UgpVector(0.8, 0.8, 0.8);
                List<Float> glow = parameters.GetFloatArray("emissive");
                UgpVector emissive = glow.Count >= 3 ? new UgpVector(glow[0], glow[1], glow[2]) : UgpVector.Zero;
                UgpClosure meshClosure = UgpScenes.PrincipledClosure(basecolor, parameters.GetOneFloat("roughness", 0.5f), parameters.GetOneFloat("metallic", 0f), 1.5, 0.5, emissive);
                UgpMesh mesh = ReadMesh(parameters, meshClosure, loc);
                UgpConversionSettings settings = ConversionSettings(parameters);
                asset = UgpConversion.FromMesh(mesh, parameters.GetOneInt("count", 10000), settings);
                asset = OptimizeTransmittance(asset, mesh, parameters);
                asset = UgpScenes.Transform(asset, similarity);
            }
            else if (builtin == "random" || builtin == "ellipsoid" || builtin == "cylinder")
            {
                List<Float> colour = parameters.GetFloatArray("basecolor");
                UgpVector basecolor = colour.Count >= 3 ? new UgpVector(colour[0], colour[1], colour[2]) : new UgpVector(0.8, 0.8, 0.8);
                List<Float> glow = parameters.GetFloatArray("emissive");
                UgpVector emissive = glow.Count >= 3 ? new UgpVector(glow[0], glow[1], glow[2]) : UgpVector.Zero;
                UgpClosure closure = UgpScenes.PrincipledClosure(basecolor, parameters.GetOneFloat("roughness", 0.5f), parameters.GetOneFloat("metallic", 0f), 1.5, 0.5, emissive);
                double intensity = parameters.GetOneFloat("intensity", 1f);
                double sigma = parameters.GetOneFloat("sigma", 0.5f);
                double radius = parameters.GetOneFloat("radius", 0.5f);
                if (builtin == "random")
                {
                    asset = UgpScenes.CreateRandom(parameters.GetOneInt("count", 1000), new UgpVector(-1, -1, -1), new UgpVector(1, 1, 1), intensity, new UgpVector(0, 0, 1), sigma,
                                                   true, parameters.GetOneFloat("roughness", 0.5f), parameters.GetOneFloat("metallic", 0f), (ulong)parameters.GetOneInt("seed", 1));
                }
                else if (builtin == "ellipsoid")
                {
                    asset = UgpScenes.CreateEllipsoid(new UgpVector(0, 0, 0), UgpQuaternion.Identity, new UgpVector(radius, radius, radius), intensity, sigma, new UgpVector(0, 0, 1), closure);
                }
                else
                {
                    asset = UgpScenes.CreateCylinder(parameters.GetOneFloat("length", 1f), radius, parameters.GetOneInt("segments", 32), intensity, sigma, new UgpVector(0, 0, 1), closure);
                }
                // the colour of the Gaussians of the random cloud, and the first "emissivecount" of them emissive (all if it is not given): emissive Gaussians are lights
                int emissiveCount = parameters.GetOneInt("emissivecount", asset.Count);
                for (int i = 0; i < asset.Count; ++i)
                {
                    if (builtin == "random")
                    {
                        if (colour.Count >= 3)
                        {
                            asset.materials[i].closure.basecolor = basecolor;
                        }
                        if (!emissive.IsZero() && i < emissiveCount)
                        {
                            asset.materials[i].closure.emissive = emissive;
                        }
                    }
                }
                asset = UgpScenes.Transform(asset, similarity);
            }
            else
            {
                ErrorExit(loc, "\"gaussians\": \"string filename\" or \"string builtin\" is needed.");
                return null;
            }
            return asset;
        }

        public static GaussianMedium Create(ParameterDictionary parameters, Transform renderFromMedium, FileLoc loc, Allocator alloc)
        {
            UgpAsset asset = CreateAsset(parameters, renderFromMedium, loc, alloc);
            if (asset == null)
            {
                return null;
            }
            // "string eval": "consistent" (default) scatters with the material whose Eval and Sample are the same function, "release" with the released Eval
            // (its Eval has no retro reflection, diffuse transmission or refraction that its Sample has, so the estimators of the release disagree: it is biased)
            string eval = parameters.GetOneString("eval", "consistent");
            if (eval != "consistent" && eval != "release")
            {
                ErrorExit(loc, "\"eval\" is \"consistent\" or \"release\".");
            }
            UgpMaterial.releaseEvaluation = eval == "release";
            bool sampleLights = parameters.GetOneBool("samplelights", true);
            GaussianMedium medium = new GaussianMedium(asset, parameters.GetOneBool("exponential", false), parameters.GetOneFloat("bounceoffset", 0f), parameters.GetOneFloat("emission", 1f), alloc);
            medium.sampleLights = sampleLights;
            return medium;
        }
    }

    // GaussianVolume Definition: the free flight of the release in the volume path tracer
    public sealed unsafe class GaussianVolume : Volume
    {
        public GaussianVolume(VolumeContext ctx, GaussianMedium medium) : base(ctx, medium)
        {
            cloud = medium;
        }

        private UgpRandom Random(VolumeServices rs)
        {
            ulong a = (ulong)(rs.GenerateRandomNumber() * 4503599627370496.0);
            ulong b = (ulong)(rs.GenerateRandomNumber() * 4503599627370496.0);
            return new UgpRandom(a, b);
        }

        private UgpRay MakeRay(Point3f o, Vector3f d, double tmax, bool leavesCollision)
        {
            UgpRay ray = new UgpRay(new UgpVector(o.x, o.y, o.z), new UgpVector(d.x, d.y, d.z), 0.0, tmax);
            if (leavesCollision && m_ctx.gaussianVertex != null)
            {
                // the ray that leaves a Gaussian starts after it (the release: bounce offset), and does not meet that Gaussian again
                ray.tmin = cloud.RayStart();
                ray.previousPrimitive = m_ctx.gaussianVertex.primitive;
                UgpGaussian previous = cloud.asset.gaussians[ray.previousPrimitive];
                ray.previousNormal = previous.normal;
                ray.previousCentre = previous.mu;
                ray.normalFilterThreshold = cloud.NormalThreshold();
            }
            return ray;
        }

        // Whether the ray continues the direction that the phase function of the last collision sampled (through the boundaries of the volume that a ray crosses on its
        // way), and so is the ray that the sampling of the lights at that collision is weighed against
        private bool OnSampledLine(Ray wi)
        {
            GaussianPhase vertex = m_ctx.gaussianVertex;
            if (vertex == null || !vertex.SampledDirection(out Vector3f direction))
            {
                return false;
            }
            if (Dot(direction, wi.d) < 1 - 1e-6f)
            {
                return false;
            }
            Vector3f offset = wi.o - m_ctx.gaussianVertexPoint;
            return LengthSquared(Cross(offset, direction)) <= 1e-8f * (1 + LengthSquared(offset));
        }

        // The context of a connection knows the Gaussian collision at one of its ends
        public static void RememberVertex(VolumeContext ctx, Interaction end)
        {
            MediumInteraction scatter = end as MediumInteraction;
            if (scatter != null && scatter.phase is GaussianPhase)
            {
                ctx.gaussianVertex = (GaussianPhase)scatter.phase;
                ctx.gaussianVertexMedium = scatter.GetMedium();
                ctx.gaussianVertexPoint = scatter.p();
            }
        }

        private bool AtVertex(Point3f p)
        {
            return m_ctx.gaussianVertex != null && m_ctx.gaussianVertexMedium == medium &&
                   DistanceSquared(p, m_ctx.gaussianVertexPoint) <= 1e-10f * (1 + LengthSquared(new Vector3f(p)));
        }

        public override bool Integrate(VolumeServices rs, Ray wi, out SampledSpectrum L, out SampledSpectrum transmittance, out SampledSpectrum weight,
                                       out Point3f P, out Ray wo, out VolumeGeometry g)
        {
            Float distance;
            bool hit = rs.GetNearestHit(wi, out P, out distance, out g);
            L = new SampledSpectrum(0f);
            transmittance = new SampledSpectrum(1f);
            weight = new SampledSpectrum(1f);
            wo = new Ray(P, wi.d, wi.time);
            bool leaves = AtVertex(wi.o);
            UgpRay ray = MakeRay(wi.o, wi.d, Single.IsInfinity(distance) ? double.PositiveInfinity : distance, leaves);
            UgpMaterial material;
            int primitive;
            double t0;
            if (cloud.exponential)
            {
                UgpRandom rng = Random(rs);
                double t = cloud.scene.SampleFreeFlightExponential(ray, rng, out material, out primitive);
                if (primitive < 0 || !(t < ray.tmax))
                {
                    m_ctx.gaussianVertex = null;
                    return hit;
                }
                t0 = t;
            }
            else
            {
                UgpFreeFlight flight = cloud.scene.SampleFreeFlightWithMaterial(ray, rs.GenerateRandomNumber(), rs.GenerateRandomNumber(), out material);
                if (!flight.hit)
                {
                    m_ctx.gaussianVertex = null;
                    return hit;
                }
                primitive = flight.primitive;
                // the collision is where the ray enters the bounding ellipsoid of the Gaussian
                t0 = Math.Max(flight.t0, ray.tmin);
                if (t0 > ray.tmax)
                {
                    t0 = ray.tmax;
                }
            }
            P = wi.Apply((Float)t0);
            SampledSpectrum albedo = cloud.Albedo(material, m_ctx.lambda);
            SampledSpectrum emitted = cloud.Emission(material, m_ctx.lambda);
            ulong seed = (ulong)(rs.GenerateRandomNumber() * 9007199254740992.0) ^ ((ulong)primitive << 40);
            GaussianPhase phase = new GaussianPhase(material, primitive, albedo, emitted, seed);
            g = new VolumeGeometry();
            g.isSurface = false;
            g.phase = phase;
            g.scatter = new MediumInteraction(P, -wi.d, wi.time, medium, phase);
            wo = new Ray(P, wi.d, wi.time);
            // (not in the release's media: its lights are sampled at the collisions of the cloud itself. The strategies of a collision, the phase function and
            // the sampling of the emissive Gaussians, are weighed against each other (the power heuristic of the release); a ray from anywhere else has the
            // emission whole, as the release's camera ray has. No sampling of the lights where the light is polarised: that is the emission whole as well.)
            bool lights = cloud.SamplesLights() && m_ctx.polar == null && !m_ctx.importance;
            bool fromCollision = lights && material.lightIndex >= 0 && m_ctx.gaussianVertexSampledLights && OnSampledLine(wi);
            if (fromCollision)
            {
                double scatterPdf = m_ctx.gaussianVertex.PDF(m_ctx.gaussianVertexWo, wi.d);
                UgpLight emitter = cloud.asset.lights[material.lightIndex];
                double lightPdf = emitter.Pdf(new UgpVector(wi.o.x, wi.o.y, wi.o.z), new UgpVector(wi.d.x, wi.d.y, wi.d.z), t0) * cloud.LightProbability(material.lightIndex);
                if (lightPdf > 0.0 && scatterPdf > 0.0)
                {
                    emitted = emitted * (Float)(scatterPdf * scatterPdf / (scatterPdf * scatterPdf + lightPdf * lightPdf));
                }
                else if (lightPdf > 0.0)
                {
                    emitted = new SampledSpectrum(0f);
                }
            }
            L = emitted;
            m_ctx.gaussianVertex = phase;
            m_ctx.gaussianVertexMedium = medium;
            m_ctx.gaussianVertexPoint = P;
            m_ctx.gaussianVertexWo = -wi.d;
            m_ctx.gaussianVertexSampledLights = false;
            if (lights && m_ctx.mayScatter)
            {
                L = L + SampleLights(rs, phase, primitive, P, -wi.d, g.scatter);
                m_ctx.gaussianVertexSampledLights = true;
            }
            return true;
        }

        // The sampling of an emissive Gaussian from a collision: its radiance through the phase function over the density of the point, weighed against the
        // phase function (the Gaussian of the collision lights nothing here: it is the surface that the collision is on)
        private SampledSpectrum SampleLights(VolumeServices rs, GaussianPhase phase, int primitive, Point3f P, Vector3f wo, MediumInteraction scatter)
        {
            double probability;
            int index = cloud.ChooseLight(rs.GenerateRandomNumber(), out probability);
            UgpLight emitter = cloud.asset.lights[index];
            double u0 = rs.GenerateRandomNumber(), u1 = rs.GenerateRandomNumber();
            if (emitter.primitive == primitive || !(probability > 0.0))
            {
                return new SampledSpectrum(0f);
            }
            UgpVector direction;
            double distance, pdf;
            UgpVector weight = emitter.Sample(new UgpVector(P.x, P.y, P.z), u0, u1, out direction, out distance, out pdf);
            if (!(pdf > 0.0) || !(distance > 0.0))
            {
                return new SampledSpectrum(0f);
            }
            Vector3f wi = new Vector3f((Float)direction.x, (Float)direction.y, (Float)direction.z);
            Point3f target = P + wi * (Float)distance;
            // (the point of the Gaussian of the collision is where the connection starts: the context knows that Gaussian)
            m_ctx.gaussianVertex = phase;
            m_ctx.gaussianVertexMedium = medium;
            m_ctx.gaussianVertexPoint = P;
            SampledSpectrum beam, beamR;
            VolumePlace place;
            if (!rs.Connect(m_ctx, scatter, target, out beam, out beamR, out place) || !(bool)beam)
            {
                return new SampledSpectrum(0f);
            }
            SampledSpectrum f = phase.pSpectral(wo, wi);
            if (!(bool)f)
            {
                return new SampledSpectrum(0f);
            }
            double scatterPdf = phase.PDF(wo, wi);
            double lightPdf = pdf * probability;
            double mis = lightPdf * lightPdf / (lightPdf * lightPdf + scatterPdf * scatterPdf);
            return cloud.Emission(weight, m_ctx.lambda) * f * beam * (Float)(mis / probability);
        }

        public override SampledSpectrum Transmittance(VolumeServices rs, Point3f P0, Point3f P1)
        {
            Vector3f d = P1 - P0;
            Float length = Length(d);
            if (!(length > 0))
            {
                return new SampledSpectrum(1f);
            }
            d = d / length;
            bool leaves = AtVertex(P0) || AtVertex(P1);
            UgpRay ray = MakeRay(P0, d, length, leaves);
            UgpRandom rng = Random(rs);
            double tr = cloud.exponential ? cloud.scene.EvalTransmittanceExponential(ray, rng) : cloud.scene.EvalTransmittance(ray, rng);
            return new SampledSpectrum((Float)tr);
        }


        // (the emission of the Gaussians is at the collisions: Integrate returns it)
        public override SampledSpectrum Emission(VolumeServices rs, Point3f P0, Point3f P1)
        {
            return new SampledSpectrum(0f);
        }

        private readonly GaussianMedium cloud;
    }
}
