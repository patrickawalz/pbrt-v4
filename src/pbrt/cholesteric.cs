// (not in pbrt-v4) cholesteric.cs
//
// Cholesteric (helicoidal) multilayer reflectors: the shells of the jewel beetles (Chrysina, Plusiotis), the cuticle of some
// scarabs, cholesteric liquid crystals. The material is a stack of layers whose axis of birefringence turns by a constant angle from
// one layer to the next, a helix of a pitch p in the normal of the surface. Light of the circular polarisation that turns with the
// helix is reflected in a band of wavelengths around n p (n the mean index) and the other handedness goes through: the shell is
// a mirror for one circular polarisation, and a band of its own colour, which moves to the blue at an angle.
//
//   Material "cholesteric" "float pitch" 355  "float pitches" 14  "float ordinaryindex" 1.5  "float extraordinaryindex" 1.6
//       "integer handedness" 1   "float roughness" 0.08
//
//   "float pitch"                the length of one turn of the helix in nanometres. The band is centred on (no + ne) / 2 * pitch
//   "float pitches"              the number of turns (14: the reflectance of the band is 0.99)
//   "float ordinaryindex",       the indices of the light polarised along the director (extraordinary) and across it (ordinary).
//   "float extraordinaryindex"   The band has the width (ne - no) * pitch
//   "integer handedness"         +1: a right-handed helix (the director turns counterclockwise as seen from the viewer who faces the
//                                surface, going into it), which reflects right circular light; -1 the left-handed helix, which reflects left
//   "float pitchgradient"        the relative change of the pitch from the top to the bottom (0.3: a pitch that is 30 % longer at the
//                                bottom), a broad band: the gold and silver beetles. The helix is cut in "integer zones" (6) of one
//                                pitch each
//   "float ambientindex",        the medium above (1), and the medium under the stack (1.55): the light that goes through the stack
//   "float substrateindex"       is absorbed by a base that does not reflect, as in the dark layer under the shell of a beetle
//   "float roughness", "bool remaproughness", "float anisotropy"   the microfacets of the surface (Trowbridge-Reitz); roughness 0: a mirror
//
// The optics is the exact solution of Maxwell's equations for a stack of anisotropic layers at any angle, the 4 x 4 matrix method of
// Berreman (1972): the fields (Ex, Hy, Ey, -Hx) go through a layer of the dielectric tensor e as exp(i k0 d D), D the matrix that is built
// from e and the sine of the angle. The helix is cut in 16 layers a turn, a turn is one matrix and the turns are its power; what the stack
// reflects is the 2 x 2 Jones matrix (the polarisations s and p of the plane of incidence, with the signs and the phases of the Fresnel
// terms of the renderer), which gives the Mueller matrix. A table of the Mueller matrix by angle and wavelength is made when the
// material is created; a facet of the surface reflects by it.
//
// What it leaves out: the dispersion of the indices (they are constants), the absorption of the layers, and the light that is lost
// below the stack (the base absorbs it).

using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading.Tasks;
using Attenuation = pbrt.PolarisedLightSystem.Attenuation;

namespace pbrt
{
    using static pbrt;

    // The 4 x 4 matrix method of Berreman for the reflection of a stack of layers of dielectric tensors
    public static class BerremanStack
    {
        // The identity
        public static Complex[] Identity()
        {
            Complex[] m = new Complex[16];
            for (int i = 0; i < 4; ++i)
            {
                m[i * 4 + i] = Complex.One;
            }
            return m;
        }

        public static Complex[] Multiply(Complex[] a, Complex[] b)
        {
            Complex[] c = new Complex[16];
            for (int i = 0; i < 4; ++i)
            {
                for (int j = 0; j < 4; ++j)
                {
                    Complex sum = Complex.Zero;
                    for (int k = 0; k < 4; ++k)
                    {
                        sum += a[i * 4 + k] * b[k * 4 + j];
                    }
                    c[i * 4 + j] = sum;
                }
            }
            return c;
        }

        // The power of a matrix by repeated squaring
        public static Complex[] Power(Complex[] a, int n)
        {
            Complex[] result = Identity();
            Complex[] square = a;
            while (n > 0)
            {
                if ((n & 1) != 0)
                {
                    result = Multiply(result, square);
                }
                n >>= 1;
                if (n > 0)
                {
                    square = Multiply(square, square);
                }
            }
            return result;
        }

        // exp(A) by scaling and squaring of the Taylor series
        public static Complex[] Exponential(Complex[] a)
        {
            double norm = 0;
            for (int i = 0; i < 16; ++i)
            {
                norm = Math.Max(norm, Complex.Abs(a[i]));
            }
            norm *= 4;
            int squarings = 0;
            while (norm > 0.25)
            {
                norm *= 0.5;
                ++squarings;
            }
            double scale = Math.Pow(0.5, squarings);
            Complex[] scaled = new Complex[16];
            for (int i = 0; i < 16; ++i)
            {
                scaled[i] = a[i] * scale;
            }
            Complex[] result = Identity();
            Complex[] term = Identity();
            for (int n = 1; n <= 14; ++n)
            {
                term = Multiply(term, scaled);
                for (int i = 0; i < 16; ++i)
                {
                    term[i] /= n;
                    result[i] += term[i];
                }
            }
            for (int s = 0; s < squarings; ++s)
            {
                result = Multiply(result, result);
            }
            return result;
        }

        // The matrix that takes the fields (Ex, Hy, Ey, -Hx) at the top of a layer of the dielectric tensor
        // e (row-major, the 3 x 3 of the fields) to the bottom, for the sine xi of the angle times the index of the ambient medium, of
        // thickness d nanometres at the wavelength lambda: exp(i k0 d D). The layers have no off-diagonal terms with z.
        public static Complex[] Layer(double e11, double e12, double e22, double e33, double xi, double d, double wavelength)
        {
            double k0d = 2 * Math.PI * d / wavelength;
            Complex[] a = new Complex[16];
            a[0 * 4 + 1] = new Complex(0, k0d * (1 - xi * xi / e33));
            a[1 * 4 + 0] = new Complex(0, k0d * e11);
            a[1 * 4 + 2] = new Complex(0, k0d * e12);
            a[2 * 4 + 3] = new Complex(0, k0d);
            a[3 * 4 + 0] = new Complex(0, k0d * e12);
            a[3 * 4 + 2] = new Complex(0, k0d * (e22 - xi * xi));
            return Exponential(a);
        }

        // The Jones matrix of the reflection of the stack P (the product of its layers, the top one last in the product) between the
        // ambient medium of the index n0, where the light arrives with the cosine cosTheta0, and the substrate of the index ns.
        // The matrix is [rss rsp; rps rpp] (output, input) in the signs and the phases of the renderer's Fresnel terms
        // (FrComplexPolarised: the field exp(i (omega t - k z)), the reflection of the parallel polarisation r = (eta cos_i - cos_t) / (eta cos_i + cos_t)).
        public static void Reflection(Complex[] P, double n0, double cosTheta0, double ns, out Complex rss, out Complex rsp, out Complex rps, out Complex rpp)
        {
            double sin0 = Math.Sqrt(Math.Max(0, 1 - cosTheta0 * cosTheta0));
            double xi = n0 * sin0;
            Complex g = Complex.Sqrt(new Complex(ns * ns - xi * xi, 0));
            if (g.Imaginary < 0)
            {
                g = -g;
            }
            double nc = n0 * cosTheta0;
            // The modes: p down, p up, s down, s up above; p down, s down below. Each (Ex, Hy, Ey, -Hx).
            Complex[] pDown = { cosTheta0, n0, 0, 0 };
            Complex[] pUp = { cosTheta0, -n0, 0, 0 };
            Complex[] sDown = { 0, 0, 1, nc };
            Complex[] sUp = { 0, 0, 1, -nc };
            Complex[] bottomP = { g / ns, ns, 0, 0 };
            Complex[] bottomS = { 0, 0, 1, g };
            Complex[,] r = new Complex[2, 2];
            for (int input = 0; input < 2; ++input)
            {
                Complex[] incident = input == 0 ? sDown : pDown;
                Complex[] pSUp = Apply(P, sUp), pPUp = Apply(P, pUp), pInc = Apply(P, incident);
                // unknowns: rs, rp, ts, tp
                Complex[,] system = new Complex[4, 5];
                for (int row = 0; row < 4; ++row)
                {
                    system[row, 0] = pSUp[row];
                    system[row, 1] = pPUp[row];
                    system[row, 2] = -bottomS[row];
                    system[row, 3] = -bottomP[row];
                    system[row, 4] = -pInc[row];
                }
                Complex[] solution = Solve(system);
                r[0, input] = solution[0];
                r[1, input] = solution[1];
            }
            // (the signs of the renderer: the parallel polarisation reflects with the opposite sign of the field components, and the phase is of
            // the field that goes as exp(i (omega t - k z)), the conjugate of the field of the method)
            rss = Complex.Conjugate(r[0, 0]);
            rsp = Complex.Conjugate(r[0, 1]);
            rps = -Complex.Conjugate(r[1, 0]);
            rpp = -Complex.Conjugate(r[1, 1]);
        }

        private static Complex[] Apply(Complex[] m, Complex[] v)
        {
            Complex[] w = new Complex[4];
            for (int i = 0; i < 4; ++i)
            {
                Complex sum = Complex.Zero;
                for (int k = 0; k < 4; ++k)
                {
                    sum += m[i * 4 + k] * v[k];
                }
                w[i] = sum;
            }
            return w;
        }

        // Gauss elimination with partial pivoting of a 4 x 5 system
        private static Complex[] Solve(Complex[,] a)
        {
            for (int col = 0; col < 4; ++col)
            {
                int pivot = col;
                for (int row = col + 1; row < 4; ++row)
                {
                    if (Complex.Abs(a[row, col]) > Complex.Abs(a[pivot, col]))
                    {
                        pivot = row;
                    }
                }
                if (pivot != col)
                {
                    for (int k = 0; k < 5; ++k)
                    {
                        Complex t = a[col, k];
                        a[col, k] = a[pivot, k];
                        a[pivot, k] = t;
                    }
                }
                for (int row = col + 1; row < 4; ++row)
                {
                    Complex factor = a[row, col] / a[col, col];
                    for (int k = col; k < 5; ++k)
                    {
                        a[row, k] -= factor * a[col, k];
                    }
                }
            }
            Complex[] x = new Complex[4];
            for (int row = 3; row >= 0; --row)
            {
                Complex sum = a[row, 4];
                for (int k = row + 1; k < 4; ++k)
                {
                    sum -= a[row, k] * x[k];
                }
                x[row] = sum / a[row, row];
            }
            return x;
        }
    }

    // The helix: the stack of the layers of a cholesteric and its reflection
    public sealed class CholestericStack
    {
        public double pitch = 355, pitches = 14, ordinary = 1.5, extraordinary = 1.6, handedness = 1, gradient = 0, ambient = 1, substrate = 1.55;
        public int zones = 6, sublayers = 16;

        // The matrix of the whole helix at a wavelength and for the sine xi of the angle (times the ambient index)
        public Complex[] Matrix(double xi, double wavelength)
        {
            int zoneCount = gradient == 0 ? 1 : Math.Max(1, zones);
            double e1 = extraordinary * extraordinary, e2 = ordinary * ordinary;
            double perUnit = pitches / zoneCount;
            Complex[] total = BerremanStack.Identity();
            double done = 0;
            for (int z = 0; z < zoneCount; ++z)
            {
                // (the pitch of the middle of the zone, growing linearly from the top by the gradient)
                double middle = (z + 0.5) / zoneCount;
                double zonePitch = pitch * (1 + gradient * (middle - 0.5));
                double count = z == zoneCount - 1 ? pitches - done : Math.Round(perUnit);
                done += count;
                if (count <= 0)
                {
                    continue;
                }
                int whole = (int)Math.Floor(count + 1e-9);
                int rest = (int)Math.Round((count - whole) * sublayers);
                Complex[] cell = BerremanStack.Identity();
                Complex[] partial = BerremanStack.Identity();
                double thickness = zonePitch / sublayers;
                for (int j = 0; j < sublayers; ++j)
                {
                    double phi = handedness * 2 * Math.PI * (j + 0.5) / sublayers;
                    double c = Math.Cos(phi), s = Math.Sin(phi);
                    double ex = e2 + (e1 - e2) * c * c, ey = e2 + (e1 - e2) * s * s, exy = (e1 - e2) * c * s;
                    Complex[] layer = BerremanStack.Layer(ex, exy, ey, e2, xi, thickness, wavelength);
                    cell = BerremanStack.Multiply(layer, cell);
                    if (j < rest)
                    {
                        partial = BerremanStack.Multiply(layer, partial);
                    }
                }
                Complex[] zoneMatrix = BerremanStack.Multiply(partial, BerremanStack.Power(cell, whole));
                total = BerremanStack.Multiply(zoneMatrix, total);
            }
            return total;
        }

        // The Jones matrix of the reflection for the cosine of the angle in the ambient medium
        public void Jones(double cosTheta, double wavelength, out Complex rss, out Complex rsp, out Complex rps, out Complex rpp)
        {
            double sin = Math.Sqrt(Math.Max(0, 1 - cosTheta * cosTheta));
            Complex[] P = Matrix(ambient * sin, wavelength);
            BerremanStack.Reflection(P, ambient, cosTheta, substrate, out rss, out rsp, out rps, out rpp);
        }

        // The Mueller matrix (row-major, in the basis s, p of the plane of incidence, as Attenuation.Fresnel has it) of the reflection
        public void Mueller(double cosTheta, double wavelength, double[] m)
        {
            Jones(cosTheta, wavelength, out Complex rss, out Complex rsp, out Complex rps, out Complex rpp);
            SlabJones.Mueller(rss, rsp, rps, rpp, m);
        }

        public string Key()
        {
            return string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0}|{1}|{2}|{3}|{4}|{5}|{6}|{7}|{8}|{9}|{10}", pitch, pitches, ordinary, extraordinary, handedness, gradient, ambient, substrate, zones, sublayers, "v1");
        }
    }

    // The table of the Mueller matrix of the reflection of a cholesteric by the angle (uniform in the angle) and the wavelength
    public sealed class CholestericTable
    {
        public const int Angles = 46;
        public const double LambdaMin = 360, LambdaMax = 800, LambdaStep = 4;
        private readonly float[] data;
        private readonly int wavelengths;

        private CholestericTable(CholestericStack stack)
        {
            wavelengths = (int)Math.Round((LambdaMax - LambdaMin) / LambdaStep) + 1;
            data = new float[Angles * wavelengths * 16];
            Parallel.For(0, Angles * wavelengths, index =>
            {
                int a = index / wavelengths, w = index % wavelengths;
                double theta = 0.5 * Math.PI * a / (Angles - 1);
                // (the angle of 90 degrees is taken a little under it: the stack is a mirror there)
                double cosTheta = Math.Max(Math.Cos(theta), 1e-4);
                double[] m = new double[16];
                stack.Mueller(cosTheta, LambdaMin + w * LambdaStep, m);
                for (int k = 0; k < 16; ++k)
                {
                    data[index * 16 + k] = (float)m[k];
                }
            });
        }

        private static readonly Dictionary<string, CholestericTable> cache = new Dictionary<string, CholestericTable>();

        public static CholestericTable Get(CholestericStack stack)
        {
            string key = stack.Key();
            lock (cache)
            {
                CholestericTable table;
                if (!cache.TryGetValue(key, out table))
                {
                    table = new CholestericTable(stack);
                    cache[key] = table;
                }
                return table;
            }
        }

        // The Mueller matrix for the cosine of the angle and a wavelength: the bilinear interpolation of the table
        public void Lookup(double cosTheta, double wavelength, double[] m)
        {
            double theta = Math.Acos(Math.Min(Math.Max(cosTheta, 0), 1));
            double x = theta / (0.5 * Math.PI) * (Angles - 1);
            double y = (Math.Min(Math.Max(wavelength, LambdaMin), LambdaMax) - LambdaMin) / LambdaStep;
            int x0 = Math.Min((int)x, Angles - 2), y0 = Math.Min((int)y, wavelengths - 2);
            double fx = x - x0, fy = y - y0;
            for (int k = 0; k < 16; ++k)
            {
                double v00 = data[((x0 * wavelengths) + y0) * 16 + k], v01 = data[((x0 * wavelengths) + y0 + 1) * 16 + k];
                double v10 = data[(((x0 + 1) * wavelengths) + y0) * 16 + k], v11 = data[(((x0 + 1) * wavelengths) + y0 + 1) * 16 + k];
                m[k] = (1 - fx) * ((1 - fy) * v00 + fy * v01) + fx * ((1 - fy) * v10 + fy * v11);
            }
        }
    }

    // A rough or smooth surface whose facets reflect as the stack does, with its Mueller matrix; the light that the stack does not reflect is absorbed
    public sealed unsafe class CholestericBxDF : BxDF
    {
        public CholestericBxDF() { }

        public CholestericBxDF(CholestericTable table, SampledWavelengths lambda, MicrofacetDistribution mfDistrib)
        {
            this.table = table;
            this.lambda = lambda;
            this.mfDistrib = mfDistrib;
        }

        public bool IsSpecular() { return mfDistrib.EffectivelySmooth(); }

        public static string Name() { return "CholestericBxDF"; }

        public override string ToString() { return StringPrintf("[ CholestericBxDF mfDistrib: %s ]", mfDistrib); }

        public override bool HasMuellerMatrix() { return true; }

        public override BxDFFlags Flags() { return mfDistrib.EffectivelySmooth() ? BxDFFlags.SpecularReflection : BxDFFlags.GlossyReflection; }

        public override void Regularize() { mfDistrib.Regularize(); }

        // The reflectance for each wavelength and the matrices of the facet whose normal makes the cosine cosine with the direction
        private SampledSpectrum Facet(Float cosine, double[][] matrices)
        {
            SampledSpectrum r = new SampledSpectrum(0f);
            for (int c = 0; c < NSpectrumSamples; ++c)
            {
                table.Lookup(cosine, lambda[c], matrices[c]);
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
            SampledSpectrum R = Facet(AbsDot(wo, wm), matrices);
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
                SampledSpectrum Rs = Facet(AbsCosTheta(wo), matrices);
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
            SampledSpectrum R = Facet(AbsDot(wo, wm), matrices);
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

        private CholestericTable table;
        private SampledWavelengths lambda;
        private MicrofacetDistribution mfDistrib;
    }

    public sealed unsafe class CholestericMaterial : Material
    {
        public override bool CanEvaluateTextures<TextureEvaluator>(TextureEvaluator texEval) { return true; }

        public CholestericBxDF GetBxDF<TextureEvaluator>(TextureEvaluator texEval, MaterialEvalContext ctx, ref SampledWavelengths lambda)
            where TextureEvaluator : ITextureEvaluator
        {
            Float uRough = texEval.Apply(uRoughness, ctx), vRough = texEval.Apply(vRoughness, ctx);
            if (remapRoughness)
            {
                uRough = TrowbridgeReitzDistribution.RoughnessToAlpha(uRough);
                vRough = TrowbridgeReitzDistribution.RoughnessToAlpha(vRough);
            }
            return new CholestericBxDF(table, lambda, new TrowbridgeReitzDistribution(uRough, vRough));
        }

        public override BSDF GetBSDF<TextureEvaluator>(TextureEvaluator texEval, MaterialEvalContext ctx, ref SampledWavelengths lambda, ScratchBuffer buf)
        {
            CholestericBxDF bxdf = GetBxDF(texEval, ctx, ref lambda);
            return new BSDF(ctx.n, ctx.ns, ctx.dpdus, buf.Alloc(bxdf));
        }

        public static string Name() { return "CholestericMaterial"; }

        public override FloatTexture GetDisplacement() { return displacement; }
        public override Image GetNormalMap() { return normalMap; }
        public override bool HasSubsurfaceScattering() { return false; }

        public override BSSRDF GetBSSRDF<TextureEvaluator>(TextureEvaluator texEval, MaterialEvalContext ctx, ref SampledWavelengths lambda, ScratchBuffer buf)
        {
            return null;
        }

        public override string ToString() { return "[ CholestericMaterial ]"; }

        public static CholestericMaterial Create(TextureParameterDictionary parameters, Image normalMap, FileLoc loc, Allocator alloc)
        {
            CholestericMaterial m = new CholestericMaterial();
            CholestericStack stack = new CholestericStack();
            stack.pitch = parameters.GetOneFloat("pitch", 355f);
            stack.pitches = parameters.GetOneFloat("pitches", 14f);
            stack.ordinary = parameters.GetOneFloat("ordinaryindex", 1.5f);
            stack.extraordinary = parameters.GetOneFloat("extraordinaryindex", 1.6f);
            stack.handedness = parameters.GetOneInt("handedness", 1) >= 0 ? 1 : -1;
            stack.gradient = parameters.GetOneFloat("pitchgradient", 0f);
            stack.zones = parameters.GetOneInt("zones", 6);
            stack.ambient = parameters.GetOneFloat("ambientindex", 1f);
            stack.substrate = parameters.GetOneFloat("substrateindex", 1.55f);
            if (!(stack.pitch > 0) || !(stack.pitches > 0) || !(stack.ordinary > 0) || !(stack.extraordinary > 0) || !(stack.ambient > 0) || !(stack.substrate > 0))
            {
                ErrorExit(loc, "\"cholesteric\": the pitch, the number of pitches and the indices must be positive.");
            }
            m.table = CholestericTable.Get(stack);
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

        private CholestericTable table;
        private FloatTexture uRoughness, vRoughness, displacement;
        private bool remapRoughness;
        private Image normalMap;
    }
}
