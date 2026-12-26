// (not in pbrt-v4) feather.cs
//
// Structural colour of a bird feather barbule (peacock, kingfisher, starling, hummingbird): the barbule has a cortex of keratin on a layer
// of parallel melanin rods in keratin, in rows. The rods (with air holes) are the 2D photonic crystal of Zi, Yu, Li, Xu, Hu, Zhang et al.
// (PNAS 2003, "Coloration strategies in peacock feathers") and of Stavenga, Leertouwer, Marshall and Osorio (Proc. R. Soc. B 2011). The model is
// that of the multilayer that these papers fit, with the form birefringence of the rods that they leave out, so the colour depends on the direction
// of the barbule (a small effect for the spacings of real feathers, which are too fine for the crystal to diffract: the 2D crystal is then an effective layered
// medium, which is why the multilayer of the papers fits the measured spectra): each rod row is a layer of the thickness of the rod diameter with the dielectric tensor of the Maxwell Garnett mixture of
// melanin (a complex index, absorbing, with a fraction of air in the rod) in keratin, uniaxial with its axis along the rods (epsilon parallel
// = f e_r + (1 - f) e_k, epsilon across = e_k (e_r + e_k + f (e_r - e_k)) / (e_r + e_k - f (e_r - e_k)), f the area fraction of the rods in the row), and
// the keratin between the rows is isotropic. The stack, with a cortex on top and an absorbing melanin base, is solved by the 4 x 4 matrices of Berreman
// (BerremanStack of cholesteric.cs, complex tensors) for the cosine of the angle, the angle of the rods with the plane of incidence and the wavelength,
// and the polarised reflection (the Mueller matrix) is tabulated.
//
//   Material "feather" "float latticespacing" 150 "float roddiameter" 85 "float holefraction" 0.4 "integer rodlayers" 10
//       "float cortexthickness" 150 "float rotation" 0 "string orientation" "u" "float roughness" 0.1
//
//   "float latticespacing" (150 nm: the distance of rod centres along a row; hexagonal rows are a sqrt (3) / 2 apart; 140 is blue, 150 green, 165 yellow
//   in the peacock), "float roddiameter" (0.57 of the spacing), "float rowspacing" (0.866 of the spacing), "float holefraction" (0.4 of the
//   rod volume is air), "integer rodlayers" (10), "float cortexthickness" (150 nm, 0 for none), "float keratinindex" (1.56),
//   "float melaninindex" (2.0), "float melaninabsorption" (0.1: the imaginary part at 500 nm, falling as 1 / wavelength),
//   "float rotation" (degrees of the rods from the first tangent), "string orientation" ("u", "v", "circular", "radialuv" with "centeru" "centerv"),
//   "float roughness" and the usual roughness parameters of the barbule surface.
//
// What it leaves out: the diffraction of the 2D crystal as such (it is the one of an effective layer: no Bragg orders other than the specular one,
// which is what the layered model of the papers does), the curvature of the barbule (give it a surface with the normal map or a displacement), the
// keratin that is not a rod row between the rows (it is part of the isotropic spacer).

using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading.Tasks;
using Attenuation = pbrt.PolarisedLightSystem.Attenuation;

namespace pbrt
{
    using static pbrt;

    public sealed class FeatherStack
    {
        public double latticeSpacing = 150, rodDiameter = 85.5, rowSpacing = 129.9, holeFraction = 0.4, cortexThickness = 150, keratin = 1.56, melanin = 2.0, melaninAbsorption = 0.1;
        public int rodLayers = 10;

        // The complex permittivity of melanin at a wavelength (the index n + i k, k falling as 1 / wavelength)
        private Complex Melanin(double wavelength)
        {
            Complex index = new Complex(melanin, melaninAbsorption * 500 / wavelength);
            return index * index;
        }

        // The layer with the complex tensor, in the way of BerremanStack.Layer
        private static Complex[] Layer(Complex e11, Complex e12, Complex e22, Complex e33, double xi, double d, double wavelength)
        {
            double k0d = 2 * Math.PI * d / wavelength;
            Complex i = Complex.ImaginaryOne;
            Complex[] a = new Complex[16];
            a[0 * 4 + 1] = i * k0d * (1 - xi * xi / e33);
            a[1 * 4 + 0] = i * k0d * e11;
            a[1 * 4 + 2] = i * k0d * e12;
            a[2 * 4 + 3] = i * k0d;
            a[3 * 4 + 0] = i * k0d * e12;
            a[3 * 4 + 2] = i * k0d * (e22 - xi * xi);
            return BerremanStack.Exponential(a);
        }

        public Complex[] Matrix(double xi, double psi, double wavelength)
        {
            double ek = keratin * keratin;
            Complex er = (1 - holeFraction) * Melanin(wavelength) + holeFraction;
            double f = Math.Min(Math.Max(Math.PI * rodDiameter / (4 * latticeSpacing), 0), 0.99);
            Complex parallel = f * er + (1 - f) * ek;
            Complex across = ek * (er + ek + f * (er - ek)) / (er + ek - f * (er - ek));
            double c = Math.Cos(psi), s = Math.Sin(psi);
            Complex e11 = parallel * c * c + across * s * s, e22 = parallel * s * s + across * c * c, e12 = (parallel - across) * s * c;
            Complex[] rod = Layer(e11, e12, e22, across, xi, rodDiameter, wavelength);
            double gap = Math.Max(rowSpacing - rodDiameter, 0);
            Complex[] spacer = gap > 0 ? Layer(ek, 0, ek, ek, xi, gap, wavelength) : BerremanStack.Identity();
            // (from the top: the cortex, then the rows each with its spacer, then the melanin base; the product has the top layer last)
            Complex[] total = BerremanStack.Identity();
            if (cortexThickness > 0)
            {
                total = BerremanStack.Multiply(Layer(ek, 0, ek, ek, xi, cortexThickness, wavelength), total);
            }
            Complex[] row = BerremanStack.Multiply(spacer, rod);
            total = BerremanStack.Multiply(BerremanStack.Power(row, rodLayers), total);
            Complex em = Melanin(wavelength);
            total = BerremanStack.Multiply(Layer(em, 0, em, em, xi, 2000, wavelength), total);
            return total;
        }

        public void Mueller(double cosTheta, double psi, double wavelength, double[] m)
        {
            double sin = Math.Sqrt(Math.Max(0, 1 - cosTheta * cosTheta));
            Complex[] P = Matrix(sin, psi, wavelength);
            // (the layers are listed from the bottom of the product; the order of the product is the one of CholestericStack: layer * total, the top first)
            BerremanStack.Reflection(P, 1, cosTheta, keratin, out Complex rss, out Complex rsp, out Complex rps, out Complex rpp);
            SlabJones.Mueller(rss, rsp, rps, rpp, m);
        }

        public string Key()
        {
            return string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0}|{1}|{2}|{3}|{4}|{5}|{6}|{7}|{8}|{9}", latticeSpacing, rodDiameter, rowSpacing, holeFraction, cortexThickness, keratin, melanin, melaninAbsorption, rodLayers, "v1");
        }
    }

    // The table of the Mueller matrix by the angle, the angle of the rods with the plane of incidence (period pi) and the wavelength
    public sealed class FeatherTable
    {
        public const int Angles = 36, Azimuths = 16;
        public const double LambdaMin = 360, LambdaMax = 800, LambdaStep = 5;
        private readonly float[] data;
        private readonly int wavelengths;

        private FeatherTable(FeatherStack stack)
        {
            wavelengths = (int)Math.Round((LambdaMax - LambdaMin) / LambdaStep) + 1;
            data = new float[Angles * Azimuths * wavelengths * 16];
            Parallel.For(0, Angles * Azimuths * wavelengths, index =>
            {
                int w = index % wavelengths, rest = index / wavelengths, p = rest % Azimuths, a = rest / Azimuths;
                double theta = 0.5 * Math.PI * a / (Angles - 1);
                double cosTheta = Math.Max(Math.Cos(theta), 1e-4);
                double[] m = new double[16];
                stack.Mueller(cosTheta, Math.PI * p / Azimuths, LambdaMin + w * LambdaStep, m);
                for (int k = 0; k < 16; ++k)
                {
                    data[index * 16 + k] = (float)m[k];
                }
            });
        }

        private static readonly Dictionary<string, FeatherTable> cache = new Dictionary<string, FeatherTable>();

        public static FeatherTable Get(FeatherStack stack)
        {
            string key = stack.Key();
            lock (cache)
            {
                FeatherTable table;
                if (!cache.TryGetValue(key, out table))
                {
                    table = new FeatherTable(stack);
                    cache[key] = table;
                }
                return table;
            }
        }

        private float Value(int a, int p, int w, int k)
        {
            return data[(((a * Azimuths) + (p % Azimuths)) * wavelengths + w) * 16 + k];
        }

        // The Mueller matrix: the trilinear interpolation of the table (the azimuth is periodic with pi)
        public void Lookup(double cosTheta, double psi, double wavelength, double[] m)
        {
            double theta = Math.Acos(Math.Min(Math.Max(cosTheta, 0), 1));
            double x = theta / (0.5 * Math.PI) * (Angles - 1);
            double y = (Math.Min(Math.Max(wavelength, LambdaMin), LambdaMax) - LambdaMin) / LambdaStep;
            double turns = psi / Math.PI;
            turns -= Math.Floor(turns);
            double z = turns * Azimuths;
            int x0 = Math.Min((int)x, Angles - 2), y0 = Math.Min((int)y, wavelengths - 2), z0 = (int)z;
            double fx = x - x0, fy = y - y0, fz = z - z0;
            for (int k = 0; k < 16; ++k)
            {
                double sum = 0;
                for (int dx = 0; dx < 2; ++dx)
                {
                    for (int dy = 0; dy < 2; ++dy)
                    {
                        for (int dz = 0; dz < 2; ++dz)
                        {
                            double weight = (dx == 0 ? 1 - fx : fx) * (dy == 0 ? 1 - fy : fy) * (dz == 0 ? 1 - fz : fz);
                            sum += weight * Value(x0 + dx, z0 + dz, y0 + dy, k);
                        }
                    }
                }
                m[k] = sum;
            }
        }
    }

    // A rough or smooth barbule surface whose facets reflect as the stack of rods does (the colour depends on the angle between the rods and the plane of incidence), with its Mueller matrix
    public sealed unsafe class FeatherBxDF : BxDF
    {
        public FeatherBxDF() { }

        public FeatherBxDF(FeatherTable table, SampledWavelengths lambda, MicrofacetDistribution mfDistrib, Float rodAngle)
        {
            this.rodAngle = rodAngle;
            this.table = table;
            this.lambda = lambda;
            this.mfDistrib = mfDistrib;
        }

        public bool IsSpecular() { return mfDistrib.EffectivelySmooth(); }

        public static string Name() { return "FeatherBxDF"; }

        public override string ToString() { return StringPrintf("[ FeatherBxDF mfDistrib: %s ]", mfDistrib); }

        public override bool HasMuellerMatrix() { return true; }

        public override BxDFFlags Flags() { return mfDistrib.EffectivelySmooth() ? BxDFFlags.SpecularReflection : BxDFFlags.GlossyReflection; }

        public override void Regularize() { mfDistrib.Regularize(); }

        // The angle between the rods and the plane of incidence on the facet of the normal wm: the rods go along the angle rodAngle of the
        // surface, both are taken in the plane of the facet
        private double Azimuth(Vector3f wo, Vector3f wm)
        {
            Vector3f rod = new Vector3f((Float)Math.Cos(rodAngle), (Float)Math.Sin(rodAngle), 0);
            rod -= wm * Dot(rod, wm);
            Vector3f incidence = wo - wm * Dot(wo, wm);
            if (LengthSquared(rod) < 1e-12f || LengthSquared(incidence) < 1e-12f)
            {
                return 0;
            }
            rod = Normalize(rod);
            incidence = Normalize(incidence);
            Vector3f side = Cross(wm, incidence);
            return Math.Atan2(Dot(rod, side), Dot(rod, incidence));
        }

        // The reflectance for each wavelength and the matrices of the facet whose normal makes the cosine cosine with the direction
        private SampledSpectrum Facet(Vector3f wo, Vector3f wm, double[][] matrices)
        {
            SampledSpectrum r = new SampledSpectrum(0f);
            for (int c = 0; c < NSpectrumSamples; ++c)
            {
                table.Lookup(AbsDot(wo, wm), Azimuth(wo, wm), lambda[c], matrices[c]);
                r[c] = (Float)Math.Max(matrices[c][0], 0);
            }
            return r;
        }

        private static double[][] Storage()
        {
            double[][] m = new double[NSpectrumSamples][];
            for (int c = 0; c < NSpectrumSamples; ++c)
            {
                m[c] = new double[16];
            }
            return m;
        }

        private bool FacetMatrix(BSDF bsdf, Vector3f wo, Vector3f wi, Vector3f wm, TransportMode mode, double[][] matrices, out Attenuation matrix)
        {
            matrix = default;
            SampledSpectrum[] e = new SampledSpectrum[16];
            for (int k = 0; k < 16; ++k)
            {
                e[k] = new SampledSpectrum(0f);
                for (int c = 0; c < NSpectrumSamples; ++c)
                {
                    // (a wavelength that is not reflected has no weight either; the others have a first element of one)
                    e[k][c] = matrices[c][0] > 1e-9 ? (Float)(matrices[c][k] / matrices[c][0]) : (k == 0 ? 1f : 0f);
                }
            }
            matrix = new Attenuation(new MuellerMatrix(e[0], e[1], e[2], e[3], e[4], e[5], e[6], e[7], e[8], e[9], e[10], e[11], e[12], e[13], e[14], e[15]));
            matrix = matrix.Scattered(bsdf.LocalToRender(wo), bsdf.LocalToRender(wi), bsdf.LocalToRender(wm), mode == TransportMode.Radiance);
            return !matrix.HasNaNs();
        }

        public override SampledSpectrum f(Vector3f wo, Vector3f wi, TransportMode mode)
        {
            return Evaluate(default, wo, wi, mode, false, out bool _, out Attenuation _);
        }

        public override SampledSpectrum f(BSDF bsdf, Vector3f wo, Vector3f wi, TransportMode mode, out bool polarised, out Attenuation matrix)
        {
            return Evaluate(bsdf, wo, wi, mode, true, out polarised, out matrix);
        }

        private SampledSpectrum Evaluate(BSDF bsdf, Vector3f wo, Vector3f wi, TransportMode mode, bool keep, out bool polarised, out Attenuation matrix)
        {
            polarised = false;
            matrix = default;
            if (mfDistrib.EffectivelySmooth() || !SameHemisphere(wo, wi) || wo.z <= 0)
            {
                return new SampledSpectrum(0f);
            }
            Float cosTheta_o = AbsCosTheta(wo), cosTheta_i = AbsCosTheta(wi);
            Vector3f wm = wi + wo;
            if (cosTheta_i == 0 || cosTheta_o == 0 || LengthSquared(wm) == 0)
            {
                return new SampledSpectrum(0f);
            }
            wm = FaceForward(Normalize(wm), new Normal3f(0, 0, 1));
            double[][] matrices = Storage();
            SampledSpectrum R = Facet(wo, wm, matrices);
            if (keep)
            {
                polarised = FacetMatrix(bsdf, wo, wi, wm, mode, matrices, out matrix);
            }
            return R * (mfDistrib.DG(wo, wi, wm) / (4 * cosTheta_i * cosTheta_o));
        }

        public override pstd.optional<BSDFSample> Sample_f(Vector3f wo, Float uc, Point2f u, TransportMode mode, BxDFReflTransFlags sampleFlags)
        {
            return Sample(default, wo, u, mode, sampleFlags, false, out bool _, out Attenuation _, null);
        }

        public override pstd.optional<BSDFSample> Sample_f(BSDF bsdf, Vector3f wo, Float uc, Point2f u, TransportMode mode, BxDFReflTransFlags sampleFlags,
                                                           out bool polarised, out Attenuation matrix)
        {
            return Sample(bsdf, wo, u, mode, sampleFlags, true, out polarised, out matrix, null);
        }

        public override pstd.optional<BSDFSample> Sample_f(Vector3f wo, Float uc, Point2f u, TransportMode mode, BxDFReflTransFlags sampleFlags, Float* pdfReverse)
        {
            return Sample(default, wo, u, mode, sampleFlags, false, out bool _, out Attenuation _, pdfReverse);
        }

        private pstd.optional<BSDFSample> Sample(BSDF bsdf, Vector3f wo, Point2f u, TransportMode mode, BxDFReflTransFlags sampleFlags, bool keep,
                                                 out bool polarised, out Attenuation matrix, Float* pdfReverse)
        {
            if (pdfReverse != null)
            {
                *pdfReverse = 0;
            }
            polarised = false;
            matrix = default;
            if ((sampleFlags & BxDFReflTransFlags.Reflection) == 0 || wo.z <= 0)
            {
                return default;
            }
            double[][] matrices = Storage();
            if (mfDistrib.EffectivelySmooth())
            {
                Vector3f wiSpecular = new Vector3f(-wo.x, -wo.y, wo.z);
                SampledSpectrum Rs = Facet(wo, new Vector3f(0, 0, 1), matrices);
                if (keep)
                {
                    polarised = FacetMatrix(bsdf, wo, wiSpecular, new Vector3f(0, 0, 1), mode, matrices, out matrix);
                }
                return new BSDFSample(Rs / AbsCosTheta(wiSpecular), wiSpecular, 1, BxDFFlags.SpecularReflection);
            }
            Vector3f wm = mfDistrib.Sample_wm(wo, u);
            Vector3f wi = Reflect(wo, wm);
            if (!SameHemisphere(wo, wi))
            {
                return default;
            }
            Float pdf = mfDistrib.PDF(wo, wm) / (4 * AbsDot(wo, wm));
            if (pdfReverse != null)
            {
                *pdfReverse = mfDistrib.PDF(wi, wm) / (4 * AbsDot(wo, wm));
            }
            SampledSpectrum R = Facet(wo, wm, matrices);
            SampledSpectrum fr = R * (mfDistrib.DG(wo, wi, wm) / (4 * CosTheta(wi) * CosTheta(wo)));
            if (keep)
            {
                polarised = FacetMatrix(bsdf, wo, wi, wm, mode, matrices, out matrix);
            }
            return new BSDFSample(fr, wi, pdf, BxDFFlags.GlossyReflection);
        }

        public override Float PDF(Vector3f wo, Vector3f wi, TransportMode mode, BxDFReflTransFlags sampleFlags)
        {
            if ((sampleFlags & BxDFReflTransFlags.Reflection) == 0 || !SameHemisphere(wo, wi) || mfDistrib.EffectivelySmooth() || wo.z <= 0)
            {
                return 0;
            }
            Vector3f wm = wo + wi;
            if (LengthSquared(wm) == 0)
            {
                return 0;
            }
            wm = FaceForward(Normalize(wm), new Normal3f(0, 0, 1));
            return mfDistrib.PDF(wo, wm) / (4 * AbsDot(wo, wm));
        }

        private FeatherTable table;
        private Float rodAngle;
        private SampledWavelengths lambda;
        private MicrofacetDistribution mfDistrib;
    }

    public sealed unsafe class FeatherMaterial : Material
    {
        public override bool CanEvaluateTextures<TextureEvaluator>(TextureEvaluator texEval) { return true; }

        // The angle of the rods in the shading frame of the hit
        private double RodAngle(MaterialEvalContext ctx)
        {
            double angle = rotation;
            switch (orientation)
            {
            case ScratchOrientation.U:
                return angle;
            case ScratchOrientation.V:
                return angle + 0.5 * Math.PI;
            }
            Vector3f radial = ctx.si.dpdu * (Float)(ctx.uv.x - centerU) + ctx.si.dpdv * (Float)(ctx.uv.y - centerV);
            Vector3f n = (Vector3f)ctx.ns;
            radial -= n * Dot(radial, n);
            if (LengthSquared(radial) < 1e-12f)
            {
                return angle;
            }
            Frame frame = Frame.FromXZ(Normalize(ctx.dpdus), n);
            Vector3f local = frame.ToLocal(Normalize(radial));
            double along = Math.Atan2(local.y, local.x);
            return angle + (orientation == ScratchOrientation.Circular ? along + 0.5 * Math.PI : along);
        }

        public override BSDF GetBSDF<TextureEvaluator>(TextureEvaluator texEval, MaterialEvalContext ctx, ref SampledWavelengths lambda, ScratchBuffer buf)
        {
            Float uRough = texEval.Apply(uRoughness, ctx), vRough = texEval.Apply(vRoughness, ctx);
            if (remapRoughness)
            {
                uRough = TrowbridgeReitzDistribution.RoughnessToAlpha(uRough);
                vRough = TrowbridgeReitzDistribution.RoughnessToAlpha(vRough);
            }
            FeatherBxDF bxdf = new FeatherBxDF(table, lambda, new TrowbridgeReitzDistribution(uRough, vRough), (Float)RodAngle(ctx));
            return new BSDF(ctx.n, ctx.ns, ctx.dpdus, buf.Alloc(bxdf));
        }

        public static string Name() { return "FeatherMaterial"; }

        public override FloatTexture GetDisplacement() { return displacement; }
        public override Image GetNormalMap() { return normalMap; }
        public override bool HasSubsurfaceScattering() { return false; }

        public override BSSRDF GetBSSRDF<TextureEvaluator>(TextureEvaluator texEval, MaterialEvalContext ctx, ref SampledWavelengths lambda, ScratchBuffer buf)
        {
            return null;
        }

        public override string ToString() { return "[ FeatherMaterial ]"; }

        public static FeatherMaterial Create(TextureParameterDictionary parameters, Image normalMap, FileLoc loc, Allocator alloc)
        {
            FeatherMaterial m = new FeatherMaterial();
            FeatherStack stack = new FeatherStack();
            stack.latticeSpacing = parameters.GetOneFloat("latticespacing", 150f);
            stack.rodDiameter = parameters.GetOneFloat("roddiameter", (float)(0.57 * stack.latticeSpacing));
            stack.rowSpacing = parameters.GetOneFloat("rowspacing", (float)(0.866 * stack.latticeSpacing));
            stack.holeFraction = Math.Min(Math.Max(parameters.GetOneFloat("holefraction", 0.4f), 0f), 0.95f);
            stack.rodLayers = Math.Max(1, parameters.GetOneInt("rodlayers", 10));
            stack.cortexThickness = Math.Max(0f, parameters.GetOneFloat("cortexthickness", 150f));
            stack.keratin = parameters.GetOneFloat("keratinindex", 1.56f);
            stack.melanin = parameters.GetOneFloat("melaninindex", 2.0f);
            stack.melaninAbsorption = Math.Max(0f, parameters.GetOneFloat("melaninabsorption", 0.1f));
            if (!(stack.latticeSpacing > 0) || !(stack.rodDiameter > 0) || !(stack.rowSpacing >= stack.rodDiameter) || !(stack.keratin > 0) || !(stack.melanin > 0))
            {
                ErrorExit(loc, "\"feather\": the spacing, the rod diameter (at most the row spacing) and the indices must be positive.");
            }
            m.table = FeatherTable.Get(stack);
            m.rotation = parameters.GetOneFloat("rotation", 0f) * Math.PI / 180;
            m.centerU = parameters.GetOneFloat("centeru", 0.5f);
            m.centerV = parameters.GetOneFloat("centerv", 0.5f);
            string name = parameters.GetOneString("orientation", "u");
            if (name == "u")
            {
                m.orientation = ScratchOrientation.U;
            }
            else if (name == "v")
            {
                m.orientation = ScratchOrientation.V;
            }
            else if (name == "circular")
            {
                m.orientation = ScratchOrientation.Circular;
            }
            else if (name == "radialuv")
            {
                m.orientation = ScratchOrientation.Radial;
            }
            else
            {
                ErrorExit(loc, "\"feather\": \"orientation\" is \"u\", \"v\", \"circular\" or \"radialuv\".");
            }
            FloatTexture uRoughness = parameters.GetFloatTextureOrNull("uroughness", alloc);
            FloatTexture vRoughness = parameters.GetFloatTextureOrNull("vroughness", alloc);
            if (uRoughness == null)
            {
                uRoughness = parameters.GetFloatTexture("roughness", 0f, alloc);
            }
            if (vRoughness == null)
            {
                vRoughness = parameters.GetFloatTexture("roughness", 0f, alloc);
            }
            m.uRoughness = uRoughness;
            m.vRoughness = vRoughness;
            m.remapRoughness = parameters.GetOneBool("remaproughness", true);
            m.displacement = parameters.GetFloatTextureOrNull("displacement", alloc);
            m.normalMap = normalMap;
            return m;
        }

        private FeatherTable table;
        private double rotation, centerU, centerV;
        private ScratchOrientation orientation;
        private FloatTexture uRoughness, vRoughness, displacement;
        private bool remapRoughness;
        private Image normalMap;
    }
}
