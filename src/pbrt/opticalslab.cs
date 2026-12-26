// (not in pbrt-v4) opticalslab.cs
//
// A slab of a material that rotates the plane of polarisation (optical activity: quartz, sugar solutions, turpentine) and absorbs
// light by its polarisation (dichroism: tourmaline, iolite, polarising film; circular dichroism: the chiral dyes). The light goes
// straight through, as through pbrt's thin dielectric, and the slab acts on its Stokes vector as the whole of the material between its
// two faces, in one exact Mueller matrix:
//
//   "slab" "opticalslab"  "float thickness" 2 (mm)  "float eta" 1.55
//     "float rotation" 21.72            degrees per mm at 589.3 nm (quartz); positive turns the plane of polarisation clockwise as seen
//                                       by an observer facing the source (dextrorotatory), negative the other way
//     "float rotationresonance" 132     nm, the Drude resonance of the dispersion: rho(lambda) = A / (lambda^2 - lambda0^2). The
//                                       default fits quartz to 0.4 % at 405, 436, 546, 589 and 671 nm. "spectrum rotationspectrum"
//                                       gives rho(lambda) in degrees per mm instead
//     "spectrum absorption1", "absorption2"   the absorption coefficients (1/mm, of the intensity) of light polarised along the first
//                                       and the second axis of the slab (the axes are in the plane of the slab, at right angles);
//                                       "float" or "spectrum"
//     "spectrum absorption"             both axes at once, added
//     "spectrum circulardichroism"      alpha_left - alpha_right (1/mm): left circular light is the light that turns counterclockwise as
//                                       seen by an observer facing the source (positive Stokes V)
//     "float axis" 30                   the azimuth of the first axis in degrees from the tangent (dpdu) of the surface, counterclockwise
//                                       seen from the side of the normal
//
// The Jones matrix. With the amplitudes of the two linear axes, the rotation and the dichroism as one generator G (per mm), the field
// that went through the thickness d is exp(d G) of the field that entered:
//   G = [ -a1/2, rho + i dc/4 ; -(rho + i dc/4), -a2/2 ]      (a1, a2: intensity absorption, rho: rotation in radians, dc: the
//                                                              circular dichroism)
// exponentiated exactly (cosh and sinh of the eigenvalue), so that the rotation, the linear and the circular dichroism can be
// together; the product of their separate matrices would not be the matrix of a slab in which they all act at once. d is the
// thickness over the cosine of the angle in the slab. The faces transmit amplitudes (1 - F_s) and (1 - F_p) (the two crossings
// multiply to one minus the reflectance) in the plane of the incidence. The Jones matrix gives the Mueller matrix, and the first
// element of it is the intensity that unpolarised light keeps, which is the scalar value that a render without polarisation has.
//
// What it leaves out. The axes are taken in the plane of the slab, as they are for the light that goes through at right angles; the
// tilt of the beam inside the slab turns them by an angle of the order of the sine of the angle of the beam (a small thing for a
// glass of an index of 1.5). The light that is reflected inside the slab and goes through after two more crossings is taken as an
// intensity (the ladder of the thin sheet with the mean transmission of the slab), not as a polarised light: it carries a fraction
// of the light of the order of the reflectance squared, 0.2 % for glass. The reflection of the front face and of the ladder is that
// of the thin sheet.
using System;
using System.Collections.Generic;
using System.Numerics;
using static pbrt.pbrt;
using Attenuation = pbrt.PolarisedLightSystem.Attenuation;

namespace pbrt
{
    public static class SlabJones
    {
        // exp(d G) for the generator of the slab: the Jones matrix in the basis of its axes
        public static void Exponential(double a1, double a2, double rho, double dichroism, double d, out Complex j00, out Complex j01, out Complex j10, out Complex j11)
        {
            Complex g12 = new Complex(rho, dichroism * 0.25);
            Complex g21 = -g12;
            double mean = -0.25 * (a1 + a2);
            double h = 0.25 * (a2 - a1);
            Complex delta = Complex.Sqrt(h * h + g12 * g21);
            Complex x = d * delta;
            Complex cosh = Complex.Cosh(x);
            Complex sinhc = x.Magnitude < 1e-8 ? new Complex(d, 0) : Complex.Sinh(x) / delta;
            double scale = Math.Exp(d * mean);
            j00 = scale * (cosh + sinhc * h);
            j01 = scale * (sinhc * g12);
            j10 = scale * (sinhc * g21);
            j11 = scale * (cosh - sinhc * h);
        }

        // The Mueller matrix of a Jones matrix (Stokes S0 = |Ex|^2 + |Ey|^2, S1 = |Ex|^2 - |Ey|^2, S2 = 2 Re(Ex Ey*), S3 = 2 Im(Ex* Ey):
        // positive S3 is the light that turns counterclockwise as seen facing the source). Row-major 4 x 4 of doubles.
        public static void Mueller(Complex j00, Complex j01, Complex j10, Complex j11, double[] m)
        {
            for (int k = 0; k < 4; ++k)
            {
                double s0 = k == 0 ? 1 : 0, s1 = k == 1 ? 1 : 0, s2 = k == 2 ? 1 : 0, s3 = k == 3 ? 1 : 0;
                // (the coherency matrix of the Stokes vector)
                Complex c00 = new Complex(0.5 * (s0 + s1), 0), c11 = new Complex(0.5 * (s0 - s1), 0);
                Complex c01 = new Complex(0.5 * s2, -0.5 * s3), c10 = new Complex(0.5 * s2, 0.5 * s3);
                // C' = J C J^dagger
                Complex a00 = j00 * c00 + j01 * c10, a01 = j00 * c01 + j01 * c11;
                Complex a10 = j10 * c00 + j11 * c10, a11 = j10 * c01 + j11 * c11;
                Complex d00 = a00 * Complex.Conjugate(j00) + a01 * Complex.Conjugate(j01);
                Complex d01 = a00 * Complex.Conjugate(j10) + a01 * Complex.Conjugate(j11);
                Complex d10 = a10 * Complex.Conjugate(j00) + a11 * Complex.Conjugate(j01);
                Complex d11 = a10 * Complex.Conjugate(j10) + a11 * Complex.Conjugate(j11);
                m[0 * 4 + k] = d00.Real + d11.Real;
                m[1 * 4 + k] = d00.Real - d11.Real;
                m[2 * 4 + k] = d01.Real + d10.Real;
                m[3 * 4 + k] = 2 * d10.Imaginary;
            }
        }

        // The Jones matrix in the basis of a frame whose x axis makes the angle psi with the first axis of the slab
        public static void Rotated(double psi, Complex j00, Complex j01, Complex j10, Complex j11, out Complex k00, out Complex k01, out Complex k10, out Complex k11)
        {
            // (P takes the components in the frame to those on the axes; the matrix in the frame is P^T J P)
            double c = Math.Cos(psi), s = Math.Sin(psi);
            Complex t00 = j00 * c - j01 * s, t01 = j00 * s + j01 * c;
            Complex t10 = j10 * c - j11 * s, t11 = j10 * s + j11 * c;
            k00 = c * t00 - s * t10;
            k01 = c * t01 - s * t11;
            k10 = s * t00 + c * t10;
            k11 = s * t01 + c * t11;
        }
    }

    public sealed unsafe class OpticalSlabBxDF : BxDF
    {
        public OpticalSlabBxDF() { }

        // rotation: radians per mm; absorption1, absorption2, dichroism: 1 / mm, for each wavelength of the path
        public OpticalSlabBxDF(Float eta, Float thickness, SampledSpectrum rotation, SampledSpectrum absorption1, SampledSpectrum absorption2, SampledSpectrum dichroism, Float axis)
        {
            this.eta = eta;
            this.thickness = thickness;
            this.rotation = rotation;
            this.absorption1 = absorption1;
            this.absorption2 = absorption2;
            this.dichroism = dichroism;
            this.axis = axis;
        }

        public static string Name() { return "OpticalSlabBxDF"; }

        public override string ToString() { return StringPrintf("[ OpticalSlabBxDF eta: %f thickness: %f mm ]", eta, thickness); }

        public override BxDFFlags Flags() { return BxDFFlags.Reflection | BxDFFlags.Transmission | BxDFFlags.Specular; }

        public override void Regularize() { }

        public override bool HasMuellerMatrix() { return true; }

        // The enter end of the light that goes through: its direction of propagation and the normal on that side, as the frames of the
        // polarised integrator have them (Attenuation.Scattered)
        private void EnterEnd(Vector3f wo, TransportMode mode, out Vector3f direction, out Vector3f normal)
        {
            Float side = wo.z > 0 ? 1 : -1;
            if (mode == TransportMode.Radiance)
            {
                // (the light goes from wi = -wo to wo: it arrives along wo, on the side of -wo)
                direction = wo;
                normal = new Vector3f(0, 0, -side);
            }
            else
            {
                direction = -wo;
                normal = new Vector3f(0, 0, side);
            }
        }

        // The Mueller matrix of the light that goes through for each wavelength of the path: the first element is what unpolarised light
        // keeps. a is the mean transmission of the inside alone.
        private void Transmission(Vector3f wo, TransportMode mode, double[][] matrices, out SampledSpectrum transmitted, out SampledSpectrum inside, out Float cosInside)
        {
            Float cosine = std.abs(wo.z);
            Float Fs, Fp, Ds, Dp;
            FrDielectricPolarised(cosine, eta, out Fs, out Fp, out Ds, out Dp);
            cosInside = SafeSqrt(1 - (1 - cosine * cosine) / (eta * eta));
            Vector3f direction, normal;
            EnterEnd(wo, mode, out direction, out normal);
            Vector3f reference = Cross(normal, direction);
            PolarisationFrame frame = default;
            frame.SetFromZX(direction, LengthSquared(reference) == 0 ? new Vector3f(1, 0, 0) : reference);
            Vector3f firstAxis = new Vector3f(std.cos(axis), std.sin(axis), 0);
            double psi = Math.Atan2(Dot(firstAxis, frame.y), Dot(firstAxis, frame.x));
            double length = cosInside > 0 ? thickness / cosInside : 0;
            transmitted = new SampledSpectrum(0f);
            inside = new SampledSpectrum(0f);
            double[] mm = new double[16];
            for (int c = 0; c < NSpectrumSamples; ++c)
            {
                Complex j00, j01, j10, j11, k00, k01, k10, k11;
                SlabJones.Exponential(absorption1[c], absorption2[c], rotation[c], dichroism[c], length, out j00, out j01, out j10, out j11);
                SlabJones.Rotated(psi, j00, j01, j10, j11, out k00, out k01, out k10, out k11);
                // (the interior alone, for the mean transmission of the ladder)
                SlabJones.Mueller(k00, k01, k10, k11, mm);
                inside[c] = (Float)mm[0];
                // (the faces)
                double ts = 1 - Fs, tp = 1 - Fp;
                k00 *= ts;
                k01 *= ts;
                k10 *= tp;
                k11 *= tp;
                SlabJones.Mueller(k00, k01, k10, k11, matrices[c]);
                transmitted[c] = (Float)matrices[c][0];
            }
        }

        // The thin sheet of the ladder with the mean transmission of the inside, for the light that is reflected and for the factor that the
        // reflections add to what goes through
        private ThinSheetBxDF Sheet(SampledSpectrum inside, Float cosInside)
        {
            SampledSpectrum colour = new SampledSpectrum(0f);
            for (int c = 0; c < NSpectrumSamples; ++c)
            {
                colour[c] = cosInside > 0 ? std.pow(std.max<Float>(inside[c], 0f), cosInside) : 0;
            }
            return new ThinSheetBxDF(eta, 0, 0, colour);
        }

        // What the slab reflects and transmits of light that is not polarised
        private void Lobes(Vector3f wo, TransportMode mode, double[][] matrices, out SampledSpectrum R, out SampledSpectrum T, out ThinSheetBxDF sheet)
        {
            SampledSpectrum transmitted, inside;
            Float cosInside;
            Transmission(wo, mode, matrices, out transmitted, out inside, out cosInside);
            sheet = Sheet(inside, cosInside);
            SampledSpectrum sheetR, sheetT;
            sheet.Sheet(std.abs(wo.z), out sheetR, out sheetT);
            Float Fs, Fp, Ds, Dp;
            FrDielectricPolarised(std.abs(wo.z), eta, out Fs, out Fp, out Ds, out Dp);
            R = sheetR;
            T = new SampledSpectrum(0f);
            for (int c = 0; c < NSpectrumSamples; ++c)
            {
                // (the reflections between the faces add the ladder to the first order of each polarisation)
                double ts2 = (1 - Fs) * (1 - Fs), tp2 = (1 - Fp) * (1 - Fp), i2 = (double)inside[c] * inside[c];
                double ladderS = 1 - (double)Fs * Fs * i2, ladderP = 1 - (double)Fp * Fp * i2;
                double first = ts2 + tp2;
                T[c] = first > 0 && ladderS > 0 && ladderP > 0 ? (Float)(transmitted[c] * (ts2 / ladderS + tp2 / ladderP) / first) : 0f;
            }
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

        // The Mueller matrix of the light that goes through, with a first element of 1 (the value of f carries the rest)
        private bool Matrix(BSDF bsdf, Vector3f wo, Vector3f wi, TransportMode mode, double[][] matrices, out Attenuation matrix)
        {
            matrix = default;
            SampledSpectrum[] e = new SampledSpectrum[16];
            for (int k = 0; k < 16; ++k)
            {
                e[k] = new SampledSpectrum(0f);
                for (int c = 0; c < NSpectrumSamples; ++c)
                {
                    if (!(matrices[c][0] > 0))
                    {
                        return false;
                    }
                    e[k][c] = (Float)(matrices[c][k] / matrices[c][0]);
                }
            }
            Float side = wo.z > 0 ? 1 : -1;
            Vector3f normalAtWo = new Vector3f(0, 0, side), normalAtWi = new Vector3f(0, 0, -side);
            matrix = new Attenuation(new MuellerMatrix(e[0], e[1], e[2], e[3], e[4], e[5], e[6], e[7], e[8], e[9], e[10], e[11], e[12], e[13], e[14], e[15]));
            matrix = matrix.Scattered(bsdf.LocalToRender(wo), bsdf.LocalToRender(wi), bsdf.LocalToRender(normalAtWo), bsdf.LocalToRender(normalAtWi), mode == TransportMode.Radiance);
            return !matrix.HasNaNs();
        }

        public override SampledSpectrum f(Vector3f wo, Vector3f wi, TransportMode mode)
        {
            return new SampledSpectrum(0f);
        }

        public override Float PDF(Vector3f wo, Vector3f wi, TransportMode mode, BxDFReflTransFlags sampleFlags)
        {
            return 0;
        }

        private bool Choose(Vector3f wo, TransportMode mode, Float uc, BxDFReflTransFlags sampleFlags, double[][] matrices, out bool reflect, out Float chosen,
                            out SampledSpectrum R, out SampledSpectrum T, out ThinSheetBxDF sheet)
        {
            reflect = false;
            chosen = 0;
            Lobes(wo, mode, matrices, out R, out T, out sheet);
            Float pr = (sampleFlags & BxDFReflTransFlags.Reflection) != 0 ? R.Average() : 0;
            Float pt = (sampleFlags & BxDFReflTransFlags.Transmission) != 0 ? T.Average() : 0;
            if (wo.z == 0 || (pr == 0 && pt == 0))
            {
                return false;
            }
            reflect = uc < pr / (pr + pt);
            chosen = (reflect ? pr : pt) / (pr + pt);
            return true;
        }

        public override pstd.optional<BSDFSample> Sample_f(Vector3f wo, Float uc, Point2f u, TransportMode mode, BxDFReflTransFlags sampleFlags)
        {
            double[][] matrices = Storage();
            bool reflect;
            Float chosen;
            SampledSpectrum R, T;
            ThinSheetBxDF sheet;
            if (!Choose(wo, mode, uc, sampleFlags, matrices, out reflect, out chosen, out R, out T, out sheet))
            {
                return default;
            }
            Float cosine = std.abs(wo.z);
            Float side = reflect ? (wo.z > 0 ? 1 : -1) : (wo.z > 0 ? -1 : 1);
            Vector3f wi = new Vector3f(-wo.x, -wo.y, side * cosine);
            return new BSDFSample((reflect ? R : T) / cosine, wi, chosen, reflect ? BxDFFlags.SpecularReflection : BxDFFlags.SpecularTransmission);
        }

        public override SampledSpectrum f(BSDF bsdf, Vector3f wo, Vector3f wi, TransportMode mode, out bool polarised, out Attenuation matrix)
        {
            polarised = false;
            matrix = default;
            return new SampledSpectrum(0f);
        }

        public override pstd.optional<BSDFSample> Sample_f(BSDF bsdf, Vector3f wo, Float uc, Point2f u, TransportMode mode, BxDFReflTransFlags sampleFlags,
                                                           out bool polarised, out Attenuation matrix)
        {
            polarised = false;
            matrix = default;
            double[][] matrices = Storage();
            bool reflect;
            Float chosen;
            SampledSpectrum R, T;
            ThinSheetBxDF sheet;
            if (!Choose(wo, mode, uc, sampleFlags, matrices, out reflect, out chosen, out R, out T, out sheet))
            {
                return default;
            }
            if (reflect)
            {
                // (the front face and the ladder of the thin sheet, with the polarisation of the sheet)
                pstd.optional<BSDFSample> mirrored = sheet.Sample_f(bsdf, wo, 0.5f, u, mode, BxDFReflTransFlags.Reflection, out polarised, out matrix);
                if (!mirrored)
                {
                    return default;
                }
                BSDFSample s = mirrored.value();
                return new BSDFSample(s.f, s.wi, s.pdf * chosen, s.flags);
            }
            Float cosine = std.abs(wo.z);
            Vector3f wi = new Vector3f(-wo.x, -wo.y, (wo.z > 0 ? -1 : 1) * cosine);
            polarised = Matrix(bsdf, wo, wi, mode, matrices, out matrix);
            return new BSDFSample(T / cosine, wi, chosen, BxDFFlags.SpecularTransmission);
        }

        private Float eta = 1.55f, thickness = 1, axis = 0;
        private SampledSpectrum rotation, absorption1, absorption2, dichroism;
    }

    public sealed unsafe class OpticalSlabMaterial : Material
    {
        public override bool CanEvaluateTextures<TextureEvaluator>(TextureEvaluator texEval) { return true; }

        public OpticalSlabBxDF GetBxDF<TextureEvaluator>(TextureEvaluator texEval, MaterialEvalContext ctx, ref SampledWavelengths lambda)
            where TextureEvaluator : ITextureEvaluator
        {
            Float sampledEta = ParametricSpectra.SampleIndex(eta, etaTexture, texEval, ctx, ref lambda);
            SampledSpectrum rho = new SampledSpectrum(0f);
            for (int c = 0; c < NSpectrumSamples; ++c)
            {
                double degrees;
                if (rotationSpectrum != null)
                {
                    degrees = rotationSpectrum.Evaluate(lambda[c]);
                }
                else
                {
                    degrees = RotationDegrees(rotationAtD, resonance, lambda[c]);
                }
                rho[c] = (Float)(degrees * Math.PI / 180);
            }
            SampledSpectrum common = isotropic.Sample(lambda);
            return new OpticalSlabBxDF(sampledEta, thickness, rho, common + absorption1.Sample(lambda), common + absorption2.Sample(lambda), dichroism.Sample(lambda),
                                       axisDegrees * (Float)Math.PI / 180);
        }

        public override BSDF GetBSDF<TextureEvaluator>(TextureEvaluator texEval, MaterialEvalContext ctx, ref SampledWavelengths lambda, ScratchBuffer buf)
        {
            OpticalSlabBxDF bxdf = GetBxDF(texEval, ctx, ref lambda);
            return new BSDF(ctx.n, ctx.ns, ctx.dpdus, buf.Alloc(bxdf));
        }

        public static string Name() { return "OpticalSlabMaterial"; }

        public override FloatTexture GetDisplacement() { return displacement; }
        public override Image GetNormalMap() { return normalMap; }
        public override bool HasSubsurfaceScattering() { return false; }

        public override BSSRDF GetBSSRDF<TextureEvaluator>(TextureEvaluator texEval, MaterialEvalContext ctx, ref SampledWavelengths lambda, ScratchBuffer buf)
        {
            return null;
        }

        public override string ToString() { return StringPrintf("[ OpticalSlabMaterial thickness: %f mm ]", thickness); }

        private static Spectrum Coefficient(TextureParameterDictionary parameters, string name, Allocator alloc)
        {
            Spectrum s = parameters.GetOneSpectrum(name, null, SpectrumType.Unbounded, alloc);
            return s != null ? s : new ConstantSpectrum(parameters.GetOneFloat(name, 0f));
        }

        public static OpticalSlabMaterial Create(TextureParameterDictionary parameters, Image normalMap, FileLoc loc, Allocator alloc)
        {
            OpticalSlabMaterial m = new OpticalSlabMaterial();
            Spectrum eta = ParametricSpectra.Index(parameters, "eta", alloc);
            m.etaTexture = ParametricSpectra.IndexTexture(parameters, "eta", eta, alloc);
            m.eta = eta != null ? eta : new ConstantSpectrum(1.55f);
            m.thickness = parameters.GetOneFloat("thickness", 1f);
            m.rotationAtD = parameters.GetOneFloat("rotation", 0f);
            m.resonance = parameters.GetOneFloat("rotationresonance", 132f);
            m.rotationSpectrum = parameters.GetOneSpectrum("rotationspectrum", null, SpectrumType.Unbounded, alloc);
            m.isotropic = Coefficient(parameters, "absorption", alloc);
            m.absorption1 = Coefficient(parameters, "absorption1", alloc);
            m.absorption2 = Coefficient(parameters, "absorption2", alloc);
            m.dichroism = Coefficient(parameters, "circulardichroism", alloc);
            m.axisDegrees = parameters.GetOneFloat("axis", 0f);
            if (!(m.thickness > 0) || !(m.resonance >= 0) || !(m.resonance < 360))
            {
                ErrorExit(loc, "\"opticalslab\": \"thickness\" (mm) must be positive and \"rotationresonance\" (nm) 0 to 360.");
            }
            m.displacement = parameters.GetFloatTextureOrNull("displacement", alloc);
            m.normalMap = normalMap;
            return m;
        }

        // The rotation in degrees per mm at a wavelength (nm) of a slab that turns rotationAtD at 589.3 nm: A / (lambda^2 - lambda0^2)
        public static double RotationDegrees(double rotationAtD, double resonance, double wavelength)
        {
            return rotationAtD * (D2 - resonance * resonance) / (wavelength * wavelength - resonance * resonance);
        }

        public SpectrumTexture etaTexture;
        private const double D2 = 589.3 * 589.3;
        private FloatTexture displacement;
        private Image normalMap;
        private Spectrum eta, rotationSpectrum, isotropic, absorption1, absorption2, dichroism;
        private Float thickness, rotationAtD, resonance, axisDegrees;
    }
}
