// (not in pbrt-v4) luxhair.cs
//
// The hairmat material of SuperLuxCore (src/slg/materials/hairmat.cpp), with its two scattering models:
//
//  "chiang" (default): the hair model of Chiang et al. 2016 as pbrt-v4 has it (R, TT, TRT and the residual lobes of a cylinder, a
//    longitudinal Gaussian-like Mp and a logistic azimuthal Np), but with the offset h of the hit and the strand tangent taken from the
//    geometry the way LuxCore does: the tangent is "dpdv" (the strand direction of a strand-like uv layout; "string tangent" "dpdu" for
//    the shapes of Magi whose dpdu runs along the strand, as the curves and the ribbons of the hair tessellator), and h is the sine of the
//    angle between the radial direction of the shading normal and the plane of the ray. sigma_a comes from "sigma_a", "color" (the
//    reflectance of Chiang 2019) or the melanin "eumelanin" and "pheomelanin" (the brown 1.3 / 0 default).
//
//  "huang": the microfacet hair model of Huang, Hullin and Hanika 2022 (GGX facets on the cross-section of the fibre, circular or an
//    ellipse of "aspectratio", a cuticle tilt of "alpha" degrees, the energy of a rough interface restored by the table of the directional
//    albedo, the R lobe in closed form and the TT, TRT and TRRT+ lobes through the fibre) of Cycles, as LuxCore ports it. Differences from
//    LuxCore, all for the sake of being unbiased:
//      * LuxCore evaluates the residual lobes (TT, TRT, TRRT) with eight and four fixed visible normals (a quadrature, whose error is
//        a bias). Here the same points are shifted by a random offset modulo one (a Cranley-Patterson rotation) from the directions: an
//        unbiased estimate of the same integral, so f is a stochastic function of the directions (it is the same for the same pair).
//      * LuxCore's sampler returns the energy of the lobe it chose with a density of one, and its Pdf() is one; MIS then takes the density
//        of a light sample for what the sampled direction had. Here the sample has the weight of LuxCore (the estimate of f times the cosine,
//        divided by the probability of choosing the lobe) with the "proportional" density flag of pbrt-v4's layered BxDF, and PDF() is
//        a proper density of the same lobes (the Chiang mixture of the same widths) so that the MIS weights of the two strategies add up to one.
//    The match of the sampler and the evaluation (the weights of Sample_f against the integral of f) is measured by a test.
//
// Parameters: sigma_a | color | eumelanin, pheomelanin, eta (1.55), beta_m (.3), beta_n (.3), alpha (2 degrees), model, roughness (.3),
// aspectratio (1), scale_r, scale_tt, scale_trt (1 each, clamped to [0, 1]).
//
// Scattering is depolarising.

using System;

namespace pbrt
{
    // LuxHairModel Definition
    public enum LuxHairModel
    {
        Chiang,
        Huang
    }

    // LuxHairContext Definition: the setup of a hit for the direction of the eye
    public struct LuxHairContext
    {
        public Vector3f tangent;
        public Float eta;
        public SampledSpectrum sigmaA;
        // Chiang
        public Float[] v;
        public Float s;
        public Float[] sin2kAlpha, cos2kAlpha;
        public Float gammaO;
        // Huang
        public Float tilt, rough, aspect, hDivR, radius;
        public Vector3f frameX, frameY, frameZ, wi;
    }

    // LuxHuang Definition: the geometry and the GGX terms of the model of Huang et al., on the sphere of directions with y the strand
    public static class LuxHuang
    {
        public static Float SinThetaT(Vector3f w) { return w.y; }
        public static Float CosThetaT(Vector3f w) { return MathF.Sqrt(Math.Max(0f, w.x * w.x + w.z * w.z)); }
        public static Float DirPhi(Vector3f w) { return MathF.Atan2(w.x, w.z); }
        public static bool IsCircular(Float b) { return b == 1f; }

        public static Float ToPhi(Float gamma, Float b)
        {
            if (IsCircular(b))
            {
                return gamma;
            }
            return MathF.Atan2(b * MathF.Sin(gamma), MathF.Cos(gamma));
        }

        public static Float ToGamma(Float phi, Float b)
        {
            if (IsCircular(b))
            {
                return phi;
            }
            return MathF.Atan2(MathF.Sin(phi), b * MathF.Cos(phi));
        }

        public static Float HToGamma(Float hDivR, Float b, Vector3f wi)
        {
            return IsCircular(b) ? -pbrt.SafeASin(hDivR) : MathF.Atan2(wi.z, -b * wi.x) - MathF.Acos(-hDivR);
        }

        public static Vector3f ToPoint(Float gamma, Float b)
        {
            return new Vector3f(MathF.Sin(gamma), b * MathF.Cos(gamma), 0f);
        }

        public static Vector3f SphgDir(Float theta, Float gamma, Float b)
        {
            Float st = MathF.Sin(theta);
            Float ct = MathF.Cos(theta);
            Float sg = MathF.Sin(gamma);
            Float cg = MathF.Cos(gamma);
            Float sp, cp;
            if (IsCircular(b) || MathF.Abs(cg) < 1e-6f)
            {
                sp = sg;
                cp = cg;
            }
            else
            {
                Float tanP = b * sg / cg;
                cp = (cg < 0f ? -1f : 1f) / MathF.Sqrt(tanP * tanP + 1f);
                sp = cp * tanP;
            }
            return new Vector3f(sp * ct, st, cp * ct);
        }

        public static Float ArcLength(Float e2, Float gamma)
        {
            return e2 == 0f ? 1f : MathF.Sqrt(1f - e2 * MathF.Sin(gamma) * MathF.Sin(gamma));
        }

        public static Vector3f RefractAngle(Vector3f i, Vector3f n, Float cosThetaT, Float invEta)
        {
            return n * (invEta * pbrt.Dot(n, i) + cosThetaT) - i * invEta;
        }

        public static Vector3f ReflectDir(Vector3f i, Vector3f n)
        {
            return n * (2f * pbrt.Dot(i, n)) - i;
        }

        public static bool MicrofacetVisible(Vector3f v, Vector3f m, Vector3f h)
        {
            return pbrt.Dot(v, h) > 0f && pbrt.Dot(v, m) > 0f;
        }

        public static bool MicrofacetVisible(Vector3f wi, Vector3f wo, Vector3f m, Vector3f h)
        {
            return MicrofacetVisible(wi, m, h) && MicrofacetVisible(wo, m, h);
        }

        public static Float Lambda(Float alpha2, Float cosN)
        {
            Float c = MathF.Abs(cosN);
            if (c < 1e-7f)
            {
                return 1e30f;
            }
            return 0.5f * (MathF.Sqrt(1f + alpha2 * (1f / (c * c) - 1f)) - 1f);
        }

        public static Float G(Float alpha2, Float cosI, Float cosO)
        {
            return 1f / (1f + Lambda(alpha2, cosI) + Lambda(alpha2, cosO));
        }

        public static Float Go(Float alpha2, Float cosNI, Float cosNO)
        {
            return (1f + Lambda(alpha2, cosNI)) / (1f + Lambda(alpha2, cosNI) + Lambda(alpha2, cosNO));
        }

        public static Float D(Float alpha2, Float cosNH)
        {
            Float c2 = Math.Min(cosNH * cosNH, 1f);
            Float d = 1f - c2 + alpha2 * c2;
            return alpha2 / (MathF.PI * d * d);
        }

        // The dielectric Fresnel term, also the transmitted cosine
        public static Float FresnelT(Float cosI, Float eta, out Float cosT)
        {
            Float c = MathF.Abs(cosI);
            Float sin2T = (1f - c * c) / (eta * eta);
            if (sin2T >= 1f)
            {
                cosT = 0f;
                return 1f;
            }
            Float t = MathF.Sqrt(1f - sin2T);
            cosT = t;
            Float rp = (eta * c - t) / (eta * c + t);
            Float rs = (c - eta * t) / (c + eta * t);
            return 0.5f * (rp * rp + rs * rs);
        }

        // The dielectric Fresnel term of the form of Cycles (the conductor one with the index of refraction as the real part)
        public static Float FresnelC(Float cosI, Float eta)
        {
            Float c = MathF.Abs(cosI);
            Float g = eta * eta - 1f + c * c;
            if (g <= 0f)
            {
                return 1f;
            }
            Float gs = MathF.Sqrt(g);
            Float a = (gs - c) / (gs + c);
            Float b = ((gs + c) * c - 1f) / ((gs - c) * c + 1f);
            return 0.5f * a * a * (1f + b * b);
        }

        // The correction of the energy of a rough interface
        public static Float EnergyScale(Float mu, Float sqrtAlpha, Float eta)
        {
            return 1f / Math.Max(LuxHairHuangLut.GlassE(mu, sqrtAlpha, eta), 1e-4f);
        }

        // A visible normal about a tilted mesonormal
        public static unsafe Vector3f SampleWh(Float alpha, Vector3f wi, Vector3f wm, Float u0, Float u1)
        {
            Vector3f s, t;
            pbrt.CoordinateSystem(wm, &s, &t);
            Vector3f wiWm = new Vector3f(pbrt.Dot(wi, s), pbrt.Dot(wi, t), pbrt.Dot(wi, wm));
            Vector3f whWm = LuxGgx.SampleVNDF(wiWm, alpha, alpha, u0, u1);
            return s * whWm.x + t * whWm.y + wm * whWm.z;
        }

        // The remaining orders of the geometric series (Chiang 2016)
        public static SampledSpectrum EvalTRRT(Float T, Float R, SampledSpectrum A)
        {
            Float tAvg = Math.Max(1f - R, 1e-5f);
            SampledSpectrum trrt = A * A * A * (T * R * R * tAvg);
            return trrt / (new SampledSpectrum(1f) - A * (1f - tAvg));
        }

        public static Vector3f ToLocal(Vector3f w, Vector3f x, Vector3f y, Vector3f z)
        {
            return new Vector3f(pbrt.Dot(w, x), pbrt.Dot(w, y), pbrt.Dot(w, z));
        }

        // The points of the quadrature of LuxCore (Hammersley 8 and 4), here shifted at random for an unbiased estimate
        public static readonly Float[,] QuadWh1 = new Float[,]
        {
            { 0.125f, 0.0625f }, { 0.625f, 0.1875f }, { 0.375f, 0.3125f }, { 0.875f, 0.4375f },
            { 0.250f, 0.5625f }, { 0.750f, 0.6875f }, { 0.500f, 0.8125f }, { 0.0625f, 0.9375f }
        };

        public static readonly Float[,] QuadWh2 = new Float[,]
        {
            { 0.19f, 0.41f }, { 0.69f, 0.83f }, { 0.44f, 0.09f }, { 0.94f, 0.61f }
        };

        public static Float Wrap(Float x)
        {
            return x - MathF.Floor(x);
        }
    }

    // LuxHairBxDF Definition
    public sealed unsafe class LuxHairBxDF : BxDF
    {
        // LuxHairBxDF Public Constants
        private const int pMax = 3;
        private const Float SqrtPiOver8 = 0.626657069f;

        // LuxHairBxDF Public Methods
        public LuxHairBxDF() { }

        public LuxHairBxDF(LuxHairModel model, Vector3f tangent, Float eta, SampledSpectrum sigmaA, Float betaM, Float betaN, Float alphaDegrees,
                           Float roughness, Float aspect, Float scaleR, Float scaleTT, Float scaleTRT)
        {
            this.model = model;
            this.tangent = pbrt.Normalize(tangent);
            this.eta = eta;
            this.sigmaA = sigmaA;
            this.betaM = betaM;
            this.betaN = betaN;
            this.alphaDegrees = alphaDegrees;
            this.roughness = roughness;
            this.aspect = aspect;
            this.scaleR = scaleR;
            this.scaleTT = scaleTT;
            this.scaleTRT = scaleTRT;
            // The longitudinal variances and the azimuthal scale of Chiang's model
            v = new Float[pMax + 1];
            v[0] = Sqr(0.726f * betaM + 0.812f * Sqr(betaM) + 3.7f * MathF.Pow(betaM, 20f));
            v[1] = 0.25f * v[0];
            v[2] = 4f * v[0];
            v[3] = v[2];
            s = SqrtPiOver8 * (0.265f * betaN + 1.194f * Sqr(betaN) + 5.372f * MathF.Pow(betaN, 22f));
            sin2kAlpha = new Float[3];
            cos2kAlpha = new Float[3];
            sin2kAlpha[0] = MathF.Sin(pbrt.Radians(alphaDegrees));
            cos2kAlpha[0] = pbrt.SafeSqrt(1f - Sqr(sin2kAlpha[0]));
            for (int i = 1; i < 3; ++i)
            {
                sin2kAlpha[i] = 2f * cos2kAlpha[i - 1] * sin2kAlpha[i - 1];
                cos2kAlpha[i] = Sqr(cos2kAlpha[i - 1]) - Sqr(sin2kAlpha[i - 1]);
            }
        }

        private static Float Sqr(Float x) { return x * x; }

        public override BxDFFlags Flags() { return BxDFFlags.GlossyReflection; }

        // ---- Chiang's model ----

        private static Float I0(Float x)
        {
            Float val = 0f;
            Float x2i = 1f;
            long ifact = 1;
            int i4 = 1;
            for (int i = 0; i < 10; ++i)
            {
                if (i > 1)
                {
                    ifact *= i;
                }
                val += x2i / (i4 * (Float)(ifact * ifact));
                x2i *= x * x;
                i4 *= 4;
            }
            return val;
        }

        private static Float LogI0(Float x)
        {
            if (x > 12f)
            {
                return x + 0.5f * (-MathF.Log(2f * MathF.PI) + MathF.Log(1f / x) + 1f / (8f * x));
            }
            return MathF.Log(I0(x));
        }

        private static Float Mp(Float cosThetaI, Float cosThetaO, Float sinThetaI, Float sinThetaO, Float variance)
        {
            Float a = cosThetaI * cosThetaO / variance;
            Float b = sinThetaI * sinThetaO / variance;
            return variance <= 0.1f ? MathF.Exp(LogI0(a) - b - 1f / variance + 0.6931f + MathF.Log(1f / (2f * variance)))
                                    : (MathF.Exp(-b) * I0(a)) / (MathF.Sinh(1f / variance) * 2f * variance);
        }

        private static Float Phi(int p, Float gammaO, Float gammaT)
        {
            return 2f * p * gammaT - 2f * gammaO + p * MathF.PI;
        }

        private static Float Logistic(Float x, Float scale)
        {
            x = MathF.Abs(x);
            Float e = MathF.Exp(-x / scale);
            return e / (scale * Sqr(1f + e));
        }

        private static Float LogisticCDF(Float x, Float scale)
        {
            return 1f / (1f + MathF.Exp(-x / scale));
        }

        private static Float TrimmedLogistic(Float x, Float scale, Float a, Float b)
        {
            return Logistic(x, scale) / (LogisticCDF(b, scale) - LogisticCDF(a, scale));
        }

        private static Float Np(Float phi, int p, Float scale, Float gammaO, Float gammaT)
        {
            Float dphi = phi - Phi(p, gammaO, gammaT);
            while (dphi > MathF.PI)
            {
                dphi -= 2f * MathF.PI;
            }
            while (dphi < -MathF.PI)
            {
                dphi += 2f * MathF.PI;
            }
            return TrimmedLogistic(dphi, scale, -MathF.PI, MathF.PI);
        }

        private static Float SampleTrimmedLogistic(Float u, Float scale, Float a, Float b)
        {
            Float k = LogisticCDF(b, scale) - LogisticCDF(a, scale);
            Float x = -scale * MathF.Log(1f / (u * k + LogisticCDF(a, scale)) - 1f);
            return pbrt.Clamp(x, a, b);
        }

        private void Ap(Float cosThetaO, Float h, SampledSpectrum T, SampledSpectrum[] ap)
        {
            Float cosGammaO = pbrt.SafeSqrt(1f - h * h);
            Float cosTheta = cosThetaO * cosGammaO;
            Float f = pbrt.FrDielectric(cosTheta, eta);
            ap[0] = new SampledSpectrum(f);
            ap[1] = T * Sqr(1f - f);
            for (int p = 2; p < pMax; ++p)
            {
                ap[p] = ap[p - 1] * T * f;
            }
            ap[pMax] = ap[pMax - 1] * T * f / (new SampledSpectrum(1f) - T * f);
        }

        private void TiltThetaO(int p, Float sinThetaO, Float cosThetaO, out Float sinThetaOp, out Float cosThetaOp)
        {
            if (p == 0)
            {
                sinThetaOp = sinThetaO * cos2kAlpha[1] - cosThetaO * sin2kAlpha[1];
                cosThetaOp = cosThetaO * cos2kAlpha[1] + sinThetaO * sin2kAlpha[1];
            }
            else if (p == 1)
            {
                sinThetaOp = sinThetaO * cos2kAlpha[0] + cosThetaO * sin2kAlpha[0];
                cosThetaOp = cosThetaO * cos2kAlpha[0] - sinThetaO * sin2kAlpha[0];
            }
            else if (p == 2)
            {
                sinThetaOp = sinThetaO * cos2kAlpha[2] + cosThetaO * sin2kAlpha[2];
                cosThetaOp = cosThetaO * cos2kAlpha[2] - sinThetaO * sin2kAlpha[2];
            }
            else
            {
                sinThetaOp = sinThetaO;
                cosThetaOp = cosThetaO;
            }
            cosThetaOp = MathF.Abs(cosThetaOp);
        }

        // The radial direction e1 of the hair (the shading normal without its part along the strand) and e2
        private static void HairFrame(Vector3f T, out Vector3f e1, out Vector3f e2)
        {
            Vector3f nPerp = new Vector3f(0f, 0f, 1f) - T * T.z;
            if (pbrt.LengthSquared(nPerp) < 1e-12f)
            {
                nPerp = new Vector3f(1f, 0f, 0f) - T * T.x;
            }
            e1 = pbrt.Normalize(nPerp);
            e2 = pbrt.Cross(T, e1);
        }

        // The offset angle of the hit (Chiang) for the direction of the eye
        private Float GammaO(Vector3f eye)
        {
            Vector3f e1, e2;
            HairFrame(tangent, out e1, out e2);
            Vector3f e1wo = eye - tangent * pbrt.Dot(eye, tangent);
            if (pbrt.LengthSquared(e1wo) < 1e-12f)
            {
                e1wo = e1;
            }
            else
            {
                e1wo = pbrt.Normalize(e1wo);
            }
            Vector3f e2wo = pbrt.Cross(tangent, e1wo);
            Float h = pbrt.Clamp(pbrt.Dot(e1, e2wo), -1f, 1f);
            return pbrt.SafeASin(h);
        }

        // f times the cosine of the light direction of the model of Chiang
        private SampledSpectrum ChiangF(Vector3f light, Vector3f eye)
        {
            Vector3f T = tangent;
            Vector3f e1, e2;
            HairFrame(T, out e1, out e2);
            Float gammaO = GammaO(eye);
            Float sinThetaO = pbrt.Dot(eye, T);
            Float cosThetaO = pbrt.SafeSqrt(1f - Sqr(sinThetaO));
            Float phiO = MathF.Atan2(pbrt.Dot(eye, e2), pbrt.Dot(eye, e1));
            Float sinThetaI = pbrt.Dot(light, T);
            Float cosThetaI = pbrt.SafeSqrt(1f - Sqr(sinThetaI));
            Float phiI = MathF.Atan2(pbrt.Dot(light, e2), pbrt.Dot(light, e1));

            Float sinThetaT = sinThetaO / eta;
            Float cosThetaT = pbrt.SafeSqrt(1f - Sqr(sinThetaT));
            Float h = MathF.Sin(gammaO);
            Float etap = MathF.Sqrt(eta * eta - Sqr(sinThetaO)) / cosThetaO;
            Float sinGammaT = h / etap;
            Float cosGammaT = pbrt.SafeSqrt(1f - Sqr(sinGammaT));
            Float gammaT = pbrt.SafeASin(sinGammaT);
            SampledSpectrum Tt = pbrt.Exp(-sigmaA * (2f * cosGammaT / cosThetaT));

            Float phi = phiI - phiO;
            SampledSpectrum[] ap = new SampledSpectrum[pMax + 1];
            Ap(cosThetaO, h, Tt, ap);
            SampledSpectrum fsum = new SampledSpectrum(0f);
            for (int p = 0; p < pMax; ++p)
            {
                Float sinThetaOp, cosThetaOp;
                TiltThetaO(p, sinThetaO, cosThetaO, out sinThetaOp, out cosThetaOp);
                fsum += ap[p] * (Mp(cosThetaI, cosThetaOp, sinThetaI, sinThetaOp, v[p]) * Np(phi, p, s, gammaO, gammaT));
            }
            fsum += ap[pMax] * (Mp(cosThetaI, cosThetaO, sinThetaI, sinThetaO, v[pMax]) / (2f * MathF.PI));
            return fsum;
        }

        // The probabilities of the lobes p = 0 .. pMax for the cosine of the eye angle
        private void ApPdf(Vector3f eye, Float cosThetaO, Float[] apPdf)
        {
            Float gammaO = GammaO(eye);
            Float sinThetaO = pbrt.SafeSqrt(1f - cosThetaO * cosThetaO);
            Float sinThetaT = sinThetaO / eta;
            Float cosThetaT = pbrt.SafeSqrt(1f - Sqr(sinThetaT));
            Float h = MathF.Sin(gammaO);
            Float etap = MathF.Sqrt(eta * eta - Sqr(sinThetaO)) / cosThetaO;
            Float sinGammaT = h / etap;
            Float cosGammaT = pbrt.SafeSqrt(1f - Sqr(sinGammaT));
            SampledSpectrum T = pbrt.Exp(-sigmaA * (2f * cosGammaT / cosThetaT));
            SampledSpectrum[] ap = new SampledSpectrum[pMax + 1];
            Ap(cosThetaO, h, T, ap);
            Float sumY = 0f;
            for (int i = 0; i <= pMax; ++i)
            {
                sumY += ap[i].Average();
            }
            for (int i = 0; i <= pMax; ++i)
            {
                apPdf[i] = sumY > 0f ? ap[i].Average() / sumY : 0f;
            }
        }

        // The density of the light direction given the eye, of the lobes of Chiang's model
        private Float ChiangPdf(Vector3f light, Vector3f eye)
        {
            Vector3f T = tangent;
            Vector3f e1, e2;
            HairFrame(T, out e1, out e2);
            Float gammaO = GammaO(eye);
            Float sinThetaO = pbrt.Dot(eye, T);
            Float cosThetaO = pbrt.SafeSqrt(1f - Sqr(sinThetaO));
            Float phiO = MathF.Atan2(pbrt.Dot(eye, e2), pbrt.Dot(eye, e1));
            Float sinThetaI = pbrt.Dot(light, T);
            Float cosThetaI = pbrt.SafeSqrt(1f - Sqr(sinThetaI));
            Float phiI = MathF.Atan2(pbrt.Dot(light, e2), pbrt.Dot(light, e1));
            Float h = MathF.Sin(gammaO);
            Float etap = MathF.Sqrt(eta * eta - Sqr(sinThetaO)) / cosThetaO;
            Float gammaT = pbrt.SafeASin(h / etap);
            Float[] apPdf = new Float[pMax + 1];
            ApPdf(eye, cosThetaO, apPdf);
            Float phi = phiI - phiO;
            Float pdf = 0f;
            for (int p = 0; p < pMax; ++p)
            {
                Float sinThetaOp, cosThetaOp;
                TiltThetaO(p, sinThetaO, cosThetaO, out sinThetaOp, out cosThetaOp);
                pdf += Mp(cosThetaI, cosThetaOp, sinThetaI, sinThetaOp, v[p]) * apPdf[p] * Np(phi, p, s, gammaO, gammaT);
            }
            pdf += Mp(cosThetaI, cosThetaO, sinThetaI, sinThetaO, v[pMax]) * apPdf[pMax] * (1f / (2f * MathF.PI));
            return pdf;
        }

        private pstd.optional<BSDFSample> ChiangSample(Vector3f eye, Float u0, Point2f u)
        {
            Vector3f T = tangent;
            Vector3f e1, e2;
            HairFrame(T, out e1, out e2);
            Float gammaO = GammaO(eye);
            Float sinThetaO = pbrt.Dot(eye, T);
            Float cosThetaO = pbrt.SafeSqrt(1f - Sqr(sinThetaO));
            Float phiO = MathF.Atan2(pbrt.Dot(eye, e2), pbrt.Dot(eye, e1));
            // The four dimensions of the sample: the lobe, the azimuth, the longitudinal angle and its azimuth
            RNG rng = new RNG(pbrt.MixBits(((ulong)pbrt.FloatToBits(u0) << 32) | pbrt.FloatToBits(u.x)), pbrt.MixBits(pbrt.FloatToBits(u.y) + 0x9e37u));
            Float[,] us = new Float[2, 2];
            us[0, 0] = u0;
            us[0, 1] = u.x;
            us[1, 0] = u.y;
            us[1, 1] = rng.Uniform<Float>();
            Float[] apPdf = new Float[pMax + 1];
            ApPdf(eye, cosThetaO, apPdf);
            int pLobe;
            Float sel = us[0, 0];
            for (pLobe = 0; pLobe < pMax; ++pLobe)
            {
                if (sel < apPdf[pLobe])
                {
                    break;
                }
                sel -= apPdf[pLobe];
            }
            Float sinThetaOp, cosThetaOp;
            TiltThetaO(pLobe, sinThetaO, cosThetaO, out sinThetaOp, out cosThetaOp);
            Float u10 = Math.Max(us[1, 0], 1e-5f);
            Float cosTheta = 1f + v[pLobe] * MathF.Log(u10 + (1f - u10) * MathF.Exp(-2f / v[pLobe]));
            Float sinTheta = pbrt.SafeSqrt(1f - Sqr(cosTheta));
            Float cosPhi = MathF.Cos(2f * MathF.PI * us[1, 1]);
            Float sinThetaI = -cosTheta * sinThetaOp + sinTheta * cosPhi * cosThetaOp;
            Float cosThetaI = pbrt.SafeSqrt(1f - Sqr(sinThetaI));
            Float h = MathF.Sin(gammaO);
            Float etap = MathF.Sqrt(eta * eta - Sqr(sinThetaO)) / cosThetaO;
            Float gammaT = pbrt.SafeASin(h / etap);
            Float dphi;
            if (pLobe < pMax)
            {
                dphi = Phi(pLobe, gammaO, gammaT) + SampleTrimmedLogistic(us[0, 1], s, -MathF.PI, MathF.PI);
            }
            else
            {
                dphi = 2f * MathF.PI * us[0, 1];
            }
            Float phiI = phiO + dphi;
            Vector3f wi = T * sinThetaI + e1 * (cosThetaI * MathF.Cos(phiI)) + e2 * (cosThetaI * MathF.Sin(phiI));
            Float pdf = ChiangPdf(wi, eye);
            if (!(pdf > 0f) || wi.z == 0f)
            {
                return default;
            }
            SampledSpectrum f = ChiangF(wi, eye) / MathF.Abs(wi.z);
            return new BSDFSample(f, wi, pdf, BxDFFlags.GlossyReflection);
        }

        // ---- the model of Huang et al. ----

        private LuxHairContext HuangSetup(Vector3f eye, out bool valid)
        {
            LuxHairContext ctx = new LuxHairContext();
            ctx.tangent = tangent;
            ctx.eta = eta;
            ctx.sigmaA = sigmaA;
            ctx.tilt = -pbrt.Radians(alphaDegrees);
            ctx.rough = pbrt.Clamp(roughness, 0.001f, 1f);
            ctx.aspect = pbrt.Clamp(aspect, 0.1f, 1f);
            Float b = ctx.aspect;
            Vector3f xRay = pbrt.Cross(tangent, eye);
            Float xRayLen = pbrt.Length(xRay);
            Vector3f X;
            if (LuxHuang.IsCircular(b))
            {
                X = xRayLen >= 1e-8f ? xRay / xRayLen : new Vector3f(1f, 0f, 0f);
            }
            else
            {
                Vector3f nPerp = new Vector3f(0f, 0f, 1f) - tangent * tangent.z;
                X = pbrt.LengthSquared(nPerp) < 1e-12f ? new Vector3f(1f, 0f, 0f) : pbrt.Normalize(nPerp);
            }
            if (xRayLen < 1e-8f)
            {
                ctx.hDivR = 0f;
                ctx.radius = 1f;
            }
            else
            {
                Float h = -xRay.z / xRayLen;
                Float e2 = 1f - Sqr(b);
                Float wiX = pbrt.Dot(eye, X);
                Float wiZ = pbrt.Dot(eye, pbrt.Cross(X, tangent));
                ctx.radius = e2 == 0f ? 1f : MathF.Sqrt(1f - e2 * Sqr(wiX) / (Sqr(wiX) + Sqr(wiZ)));
                ctx.hDivR = h / ctx.radius;
            }
            valid = MathF.Abs(ctx.hDivR) < 1f;
            ctx.frameX = X;
            ctx.frameY = tangent;
            ctx.frameZ = pbrt.Cross(ctx.frameX, ctx.frameY);
            ctx.wi = LuxHuang.ToLocal(eye, ctx.frameX, ctx.frameY, ctx.frameZ);
            return ctx;
        }

        // f times the cosine of the light direction of the model of Huang, the residual lobes by the random shifts of the points of the quadrature
        private SampledSpectrum HuangEval(LuxHairContext ctx, Vector3f woLight, RNG rng)
        {
            Float b = ctx.aspect;
            Float e2 = 1f - Sqr(b);
            Float alpha = ctx.rough;
            Float alpha2 = Sqr(alpha);
            Float sqrtAlpha = MathF.Sqrt(alpha);
            Float etaH = ctx.eta;
            Float invEta = 1f / etaH;
            Vector3f wi = ctx.wi;
            Vector3f wo = woLight;

            Float gammaMi = LuxHuang.HToGamma(ctx.hDivR, b, wi);
            Vector3f wmi_ = LuxHuang.SphgDir(0f, gammaMi, b);
            Vector3f wmi = LuxHuang.SphgDir(ctx.tilt, gammaMi, b);
            Float cosMi = pbrt.Dot(wi, wmi);
            // (LuxCore also ends here when the light direction is below the macronormal, which cuts off every lobe that goes through the fibre
            // (TT, TRT and TRRT leave on the other side) so only R is left; the visibility of the R lobe is tested in its own block)
            if (cosMi <= 0f || pbrt.Dot(wi, wmi_) < 0f)
            {
                return new SampledSpectrum(0f);
            }
            Float arcI = LuxHuang.ArcLength(e2, gammaMi);
            Float kSurf = 1f / Math.Max(arcI * cosMi, 1e-4f);
            SampledSpectrum result = new SampledSpectrum(0f);

            // The R lobe: the GGX BRDF about the tilted mesonormal
            if (scaleR > 0f)
            {
                Vector3f wh = pbrt.Normalize(wi + wo);
                if (LuxHuang.MicrofacetVisible(wi, wo, wmi_, wh))
                {
                    Float cosMo = pbrt.Dot(wo, wmi);
                    Float F = LuxHuang.FresnelC(pbrt.Dot(wi, wh), etaH);
                    Float D = LuxHuang.D(alpha2, pbrt.Dot(wmi, wh));
                    Float G = LuxHuang.G(alpha2, cosMi, cosMo);
                    Float scale = LuxHuang.EnergyScale(cosMi, sqrtAlpha, etaH);
                    result += new SampledSpectrum(scaleR * 0.25f * F * D * G * scale / cosMi);
                }
            }

            // The residual lobes TT, TRT and TRRT+
            if (scaleTT > 0f || scaleTRT > 0f)
            {
                SampledSpectrum muA = ctx.sigmaA;
                SampledSpectrum sTT = new SampledSpectrum(0f);
                SampledSpectrum sTRT = new SampledSpectrum(0f);
                SampledSpectrum sTRRT = new SampledSpectrum(0f);
                // The random shift of each set of points
                Float shift1x = rng.Uniform<Float>();
                Float shift1y = rng.Uniform<Float>();
                Float shift2x = rng.Uniform<Float>();
                Float shift2y = rng.Uniform<Float>();
                int count1 = LuxHuang.QuadWh1.GetLength(0);
                int count2 = LuxHuang.QuadWh2.GetLength(0);
                for (int q = 0; q < count1; ++q)
                {
                    Vector3f wh1 = LuxHuang.SampleWh(alpha, wi, wmi, LuxHuang.Wrap(LuxHuang.QuadWh1[q, 0] + shift1x),
                                                     LuxHuang.Wrap(LuxHuang.QuadWh1[q, 1] + shift1y));
                    Float cosHi1 = pbrt.Dot(wi, wh1);
                    if (cosHi1 <= 0f)
                    {
                        continue;
                    }
                    Float cosThetaT1;
                    Float F1 = LuxHuang.FresnelT(cosHi1, etaH, out cosThetaT1);
                    Float T1 = 1f - F1;
                    Float scale1 = LuxHuang.EnergyScale(cosMi, sqrtAlpha, etaH);
                    Vector3f wt = LuxHuang.RefractAngle(wi, wh1, -cosThetaT1, invEta);
                    Float phiT = LuxHuang.DirPhi(wt);
                    Float gammaMt = 2f * LuxHuang.ToPhi(phiT, b) - gammaMi;
                    Vector3f wmt = LuxHuang.SphgDir(-ctx.tilt, gammaMt, b);
                    Vector3f wmt_ = LuxHuang.SphgDir(0f, gammaMt, b);
                    Float cosMo1 = pbrt.Dot(-wt, wmi);
                    Float cosMi2 = pbrt.Dot(-wt, wmt);
                    Float G1o = LuxHuang.Go(alpha2, cosMi, cosMo1);
                    if (!LuxHuang.MicrofacetVisible(wi, -wt, wmi, wh1) || !LuxHuang.MicrofacetVisible(wi, -wt, wmi_, wh1))
                    {
                        continue;
                    }
                    Float chord = LuxHuang.IsCircular(b) ? 2f * MathF.Cos(gammaMi - phiT)
                                                         : -pbrt.Length(LuxHuang.ToPoint(gammaMi, b) - LuxHuang.ToPoint(gammaMt + MathF.PI, b));
                    SampledSpectrum At = pbrt.Exp(muA * (chord / LuxHuang.CosThetaT(wt)));
                    Float scale2 = LuxHuang.EnergyScale(cosMi2, sqrtAlpha, invEta);

                    // TT
                    if (scaleTT > 0f && pbrt.Dot(wo, wt) >= invEta - 1e-5f)
                    {
                        Vector3f wh2 = wo * invEta - wt;
                        Float rcpWh2 = 1f / pbrt.Length(wh2);
                        wh2 = wh2 * rcpWh2;
                        Float cosMh2 = pbrt.Dot(wmt, wh2);
                        if (cosMh2 >= 0f)
                        {
                            Float cosHi2 = pbrt.Dot(-wt, wh2);
                            Float cosHo2 = pbrt.Dot(-wo, wh2);
                            Float cosMo2 = pbrt.Dot(-wo, wmt);
                            Float T2 = (1f - LuxHuang.FresnelC(cosHi2, invEta)) * scale2;
                            Float D2 = LuxHuang.D(alpha2, cosMh2);
                            Float G2 = LuxHuang.G(alpha2, cosMi2, cosMo2);
                            SampledSpectrum r = At * (T1 * scale1 * T2 * D2 * G1o * G2 * cosHi2 * cosHo2 * Sqr(rcpWh2) / cosMo1 *
                                                      (LuxHuang.ArcLength(e2, gammaMt) / arcI));
                            if ((bool)r && !r.HasNaNs())
                            {
                                sTT += r;
                            }
                        }
                    }

                    // TRT: the internal reflection and the exit
                    if (scaleTRT > 0f)
                    {
                        for (int q2 = 0; q2 < count2; ++q2)
                        {
                            Vector3f wh2 = LuxHuang.SampleWh(alpha, -wt, wmt, LuxHuang.Wrap(LuxHuang.QuadWh2[q2, 0] + shift2x),
                                                             LuxHuang.Wrap(LuxHuang.QuadWh2[q2, 1] + shift2y));
                            Float cosHi2 = pbrt.Dot(-wt, wh2);
                            if (cosHi2 <= 0f)
                            {
                                continue;
                            }
                            Float R2 = LuxHuang.FresnelC(cosHi2, invEta);
                            Vector3f wtr = LuxHuang.ReflectDir(wt, wh2);
                            if (pbrt.Dot(-wtr, wo) < invEta - 1e-5f)
                            {
                                sTRRT += LuxHuang.EvalTRRT(T1, R2, At);
                                continue;
                            }
                            if (!LuxHuang.MicrofacetVisible(-wt, -wtr, wmt, wh2) || !LuxHuang.MicrofacetVisible(-wt, -wtr, wmt_, wh2))
                            {
                                continue;
                            }
                            Float phiTr = LuxHuang.DirPhi(wtr);
                            Float gammaMtr = gammaMi - 2f * (LuxHuang.ToPhi(phiT, b) - LuxHuang.ToPhi(phiTr, b)) + MathF.PI;
                            Vector3f wmtr = LuxHuang.SphgDir(-ctx.tilt, gammaMtr, b);
                            Vector3f wmtr_ = LuxHuang.SphgDir(0f, gammaMtr, b);
                            Vector3f wh3 = wtr + wo * invEta;
                            Float rcpWh3 = 1f / pbrt.Length(wh3);
                            wh3 = wh3 * rcpWh3;
                            Float cosMh3 = pbrt.Dot(wmtr, wh3);
                            if (cosMh3 < 0f || !LuxHuang.MicrofacetVisible(wtr, -wo, wmtr, wh3) || !LuxHuang.MicrofacetVisible(wtr, -wo, wmtr_, wh3))
                            {
                                sTRRT += LuxHuang.EvalTRRT(T1, R2, At);
                                continue;
                            }
                            Float cosHi3 = pbrt.Dot(wh3, wtr);
                            Float cosHo3 = pbrt.Dot(wh3, -wo);
                            Float cosMi3 = pbrt.Dot(wmtr, wtr);
                            Float T3 = (1f - LuxHuang.FresnelC(cosHi3, invEta)) * LuxHuang.EnergyScale(cosMi3, sqrtAlpha, invEta);
                            Float D3 = LuxHuang.D(alpha2, cosMh3);
                            SampledSpectrum Atr = pbrt.Exp(muA * ((LuxHuang.IsCircular(b) ? -2f * MathF.Abs(MathF.Cos(phiTr - gammaMt))
                                                                                          : -pbrt.Length(LuxHuang.ToPoint(gammaMtr, b) - LuxHuang.ToPoint(gammaMt, b))) /
                                                                  LuxHuang.CosThetaT(wtr)));
                            Float cosMo2 = pbrt.Dot(wmt, -wtr);
                            Float G2o = LuxHuang.Go(alpha2, cosMi2, cosMo2);
                            Float G3 = LuxHuang.G(alpha2, cosMi3, pbrt.Dot(wmtr, -wo));
                            SampledSpectrum r = At * Atr * (T1 * scale1 * R2 * scale2 * T3 * D3 * G1o * G2o * G3 * cosMi2 * cosHi3 * cosHo3 * Sqr(rcpWh3) /
                                                            (cosMo1 * cosMo2) * (LuxHuang.ArcLength(e2, gammaMtr) / arcI));
                            if ((bool)r && !r.HasNaNs())
                            {
                                sTRT += r;
                            }
                            sTRRT += LuxHuang.EvalTRRT(T1, R2, At);
                        }
                    }
                }
                sTT = sTT / count1;
                sTRT = sTRT / (count1 * count2);
                sTRRT = sTRRT / (count1 * count2);

                Float sinTi = LuxHuang.SinThetaT(wi);
                Float cosTi = LuxHuang.CosThetaT(wi);
                Float sinTo = LuxHuang.SinThetaT(wo);
                Float cosTo = LuxHuang.CosThetaT(wo);
                Float M = Mp(cosTi, cosTo, sinTi, sinTo, 4f * alpha);
                Float N = 1f / (2f * MathF.PI);
                result += ((sTT * scaleTT + sTRT * scaleTRT) * Sqr(invEta) + sTRRT * (M * N * (2f / MathF.PI))) * kSurf;
            }
            return result;
        }

        // The estimate of f times the cosine of a light direction (the random shifts come from the pair of directions, so that f is a function
        // of them)
        private SampledSpectrum HuangF(Vector3f light, Vector3f eye)
        {
            bool valid;
            LuxHairContext ctx = HuangSetup(eye, out valid);
            if (!valid)
            {
                return new SampledSpectrum(0f);
            }
            Vector3f lightHair = LuxHuang.ToLocal(light, ctx.frameX, ctx.frameY, ctx.frameZ);
            ulong a = pbrt.MixBits(((ulong)pbrt.FloatToBits(light.x) << 32) | pbrt.FloatToBits(light.y));
            ulong c = pbrt.MixBits(((ulong)pbrt.FloatToBits(eye.x) << 32) | pbrt.FloatToBits(eye.y) ^ a);
            RNG rng = new RNG(a ^ (ulong)pbrt.FloatToBits(light.z), c ^ ((ulong)pbrt.FloatToBits(eye.z) << 17));
            return HuangEval(ctx, lightHair, rng);
        }


        // ---- BxDF ----

        public override SampledSpectrum f(Vector3f wo, Vector3f wi, TransportMode mode)
        {
            if (wo.z == 0f)
            {
                return new SampledSpectrum(0f);
            }
            SampledSpectrum value = model == LuxHairModel.Huang ? HuangF(wi, wo) : ChiangF(wi, wo);
            if (wi.z == 0f)
            {
                return new SampledSpectrum(0f);
            }
            return value / MathF.Abs(wi.z);
        }

        public override Float PDF(Vector3f wo, Vector3f wi, TransportMode mode, BxDFReflTransFlags sampleFlags)
        {
            if (wo.z == 0f)
            {
                return 0f;
            }
            // (the widths of Chiang's lobes from the roughness are used for the density of Huang's model too)
            return ChiangPdf(wi, wo);
        }

        public override pstd.optional<BSDFSample> Sample_f(Vector3f wo, Float uc, Point2f u, TransportMode mode, BxDFReflTransFlags sampleFlags)
        {
            if (wo.z == 0f)
            {
                return default;
            }
            pstd.optional<BSDFSample> chiang = ChiangSample(wo, uc, u);
            if (model != LuxHairModel.Huang || !chiang.has_value())
            {
                return chiang;
            }
            // The directions of Huang's model are importance sampled from the density of Chiang's lobes and weighted by the estimate of Huang's f,
            // so that the sampler and the evaluation agree (LuxCore's own sampler of the model returns the energy of a lobe, which is not
            // the same expectation as its evaluation)
            BSDFSample chosen = chiang.value();
            SampledSpectrum value = HuangF(chosen.wi, wo);
            if (chosen.pdf <= 0f || chosen.wi.z == 0f)
            {
                return default;
            }
            return new BSDFSample(value / MathF.Abs(chosen.wi.z), chosen.wi, chosen.pdf, chosen.flags, 1f, false);
        }

        public static string Name() { return "LuxHairBxDF"; }

        public override void Regularize() { }

        public override string ToString() { return StringPrintf("[ LuxHairBxDF model: %s eta: %f ]", model, eta); }

        // LuxHairBxDF Private Members
        private LuxHairModel model;
        private Vector3f tangent;
        private Float eta, betaM, betaN, alphaDegrees, roughness, aspect, scaleR, scaleTT, scaleTRT;
        private SampledSpectrum sigmaA;
        private Float[] v, sin2kAlpha, cos2kAlpha;
        private Float s;
    }

    // LuxHairMaterial Definition
    public sealed unsafe class LuxHairMaterial : LuxMaterial
    {
        // LuxHairMaterial Public Methods
        public LuxHairMaterial(SpectrumTexture sigmaA, SpectrumTexture color, FloatTexture eumelanin, FloatTexture pheomelanin, FloatTexture eta,
                               FloatTexture betaM, FloatTexture betaN, FloatTexture alpha, FloatTexture roughness, FloatTexture aspectRatio,
                               Float scaleR, Float scaleTT, Float scaleTRT, LuxHairModel model, bool tangentAlongU, FloatTexture displacement,
                               Image normalMap)
            : base(displacement, normalMap)
        {
            this.sigmaA = sigmaA;
            this.color = color;
            this.eumelanin = eumelanin;
            this.pheomelanin = pheomelanin;
            this.eta = eta;
            this.betaM = betaM;
            this.betaN = betaN;
            this.alpha = alpha;
            this.roughness = roughness;
            this.aspectRatio = aspectRatio;
            this.scaleR = scaleR;
            this.scaleTT = scaleTT;
            this.scaleTRT = scaleTRT;
            this.model = model;
            this.tangentAlongU = tangentAlongU;
        }

        public static string Name() { return "LuxHairMaterial"; }

        public override bool CanEvaluateTextures<TextureEvaluator>(TextureEvaluator texEval)
        {
            return texEval.CanEvaluate(new FloatTexture[] { eumelanin, pheomelanin, eta, betaM, betaN, alpha, roughness, aspectRatio },
                                       new SpectrumTexture[] { sigmaA, color });
        }

        public override BSDF GetBSDF<TextureEvaluator>(TextureEvaluator texEval, MaterialEvalContext ctx, ref SampledWavelengths lambda,
                                                       ScratchBuffer buf)
        {
            Float bm = pbrt.Clamp(texEval.Apply(betaM, ctx), 1e-2f, 1f);
            Float bn = pbrt.Clamp(texEval.Apply(betaN, ctx), 1e-2f, 1f);
            Float a = texEval.Apply(alpha, ctx);
            Float e = texEval.Apply(eta, ctx);
            SampledSpectrum sig;
            if (sigmaA != null)
            {
                sig = pbrt.ClampZero(texEval.Apply(sigmaA, ctx, lambda));
            }
            else if (color != null)
            {
                sig = HairBxDF.SigmaAFromReflectance(pbrt.Clamp(texEval.Apply(color, ctx, lambda), 0, 1), bn, lambda);
            }
            else
            {
                // (the brown default of LuxCore: eumelanin 1.3, pheomelanin 0)
                Float ce = eumelanin != null ? Math.Max(0f, texEval.Apply(eumelanin, ctx)) : 1.3f;
                Float cp = pheomelanin != null ? Math.Max(0f, texEval.Apply(pheomelanin, ctx)) : 0f;
                sig = HairBxDF.SigmaAFromConcentration(ce, cp).Sample(lambda);
            }
            // The strand direction in the shading frame
            Vector3f strand = tangentAlongU ? ctx.si.dpdu : ctx.si.dpdv;
            if (pbrt.LengthSquared(strand) < 1e-12f)
            {
                strand = tangentAlongU ? ctx.si.dpdv : ctx.si.dpdu;
            }
            Frame frame = Frame.FromXZ(pbrt.Normalize(ctx.dpdus), (Vector3f)ctx.ns);
            Vector3f tangentLocal = pbrt.Normalize(frame.ToLocal(pbrt.Normalize(strand)));
            LuxHairBxDF bxdf = new LuxHairBxDF(model, tangentLocal, e, sig, bm, bn, a, texEval.Apply(roughness, ctx), texEval.Apply(aspectRatio, ctx),
                                              scaleR, scaleTT, scaleTRT);
            return new BSDF(ctx.n, ctx.ns, ctx.dpdus, buf.Alloc(bxdf));
        }

        public override string ToString() { return pbrt.StringPrintf("[ LuxHairMaterial model: %s ]", model); }

        public static LuxHairMaterial Create(TextureParameterDictionary parameters, Image normalMap, FileLoc loc, Allocator alloc)
        {
            SpectrumTexture sigmaA = parameters.GetSpectrumTextureOrNull("sigma_a", SpectrumType.Unbounded, alloc);
            SpectrumTexture color = parameters.GetSpectrumTextureOrNull("color", SpectrumType.Albedo, alloc);
            FloatTexture eumelanin = parameters.GetFloatTextureOrNull("eumelanin", alloc);
            FloatTexture pheomelanin = parameters.GetFloatTextureOrNull("pheomelanin", alloc);
            string modelName = parameters.GetOneString("model", "chiang");
            LuxHairModel model;
            if (modelName == "chiang")
            {
                model = LuxHairModel.Chiang;
            }
            else if (modelName == "huang")
            {
                model = LuxHairModel.Huang;
            }
            else
            {
                pbrt.ErrorExit(loc, pbrt.StringPrintf("Unknown hairmat model: %s (expected 'chiang' or 'huang')", modelName));
                return null;
            }
            string tangent = parameters.GetOneString("tangent", "dpdv");
            if (tangent != "dpdv" && tangent != "dpdu")
            {
                pbrt.ErrorExit(loc, pbrt.StringPrintf("Unknown hairmat tangent: %s (expected 'dpdv' or 'dpdu')", tangent));
            }
            return new LuxHairMaterial(sigmaA, color, eumelanin, pheomelanin, parameters.GetFloatTexture("eta", 1.55f, alloc),
                                       parameters.GetFloatTexture("beta_m", 0.3f, alloc), parameters.GetFloatTexture("beta_n", 0.3f, alloc),
                                       parameters.GetFloatTexture("alpha", 2f, alloc), parameters.GetFloatTexture("roughness", 0.3f, alloc),
                                       parameters.GetFloatTexture("aspectratio", 1f, alloc),
                                       pbrt.Clamp(parameters.GetOneFloat("scale_r", 1f), 0f, 1f), pbrt.Clamp(parameters.GetOneFloat("scale_tt", 1f), 0f, 1f),
                                       pbrt.Clamp(parameters.GetOneFloat("scale_trt", 1f), 0f, 1f), model, tangent == "dpdu",
                                       parameters.GetFloatTextureOrNull("displacement", alloc), normalMap);
        }

        // LuxHairMaterial Private Data
        private SpectrumTexture sigmaA, color;
        private FloatTexture eumelanin, pheomelanin, eta, betaM, betaN, alpha, roughness, aspectRatio;
        private Float scaleR, scaleTT, scaleTRT;
        private LuxHairModel model;
        private bool tangentAlongU;
    }
}
