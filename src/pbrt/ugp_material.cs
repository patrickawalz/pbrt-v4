// (not in pbrt-v4) ugp_material.cs
//
// Unified Gaussian Primitives (Zhou, Wu and Yan, ACM TOG 2026), the port of the material of the released CPU renderer: the SGGX distribution
// of the normals of a Gaussian (sggx.cpp, after Heitz et al. 2015), the principled closure (ks/principled_bsdf.cpp with the GGX distribution of
// ks/microfacet.h) and the stochastic evaluation of the material over the SGGX distribution (gaussian_material.cpp), and the Gaussian light
// (the emissive Gaussians, sampled as the ellipsoid seen from the point or, from inside, as the surface of the ellipsoid).

using System;
using System.Collections.Generic;

namespace pbrt
{
    using static UgpMath;

    // UgpSggx Definition: the SGGX matrix S of the distribution of the normals of a Gaussian (the lower triangle), Heitz et al. 2015
    public struct UgpSggx
    {
        public double xx, xy, yy, xz, yz, zz;

        public static UgpSggx Default()
        {
            UgpSggx s = new UgpSggx();
            s.xx = 1;
            s.yy = 1;
            s.zz = 1;
            return s;
        }

        public static UgpSggx FromMatrix(UgpMatrix m)
        {
            UgpSggx s = new UgpSggx();
            s.xx = m.m00;
            s.yy = m.m11;
            s.zz = m.m22;
            s.xy = m.m10;
            s.xz = m.m20;
            s.yz = m.m21;
            return s;
        }

        // The distribution of the flakes around the direction w: a surface (the normals around w) or a fibre (the normals across w)
        public static UgpSggx FromDirection(UgpVector w, double sigma, bool surface)
        {
            UgpVector x, y;
            OrthonormalBasis(w, out x, out y);
            UgpMatrix basis = UgpMatrix.FromColumns(x, y, w);
            double sigmaSquared = sigma * sigma;
            UgpMatrix spectrum = surface ? UgpMatrix.Diagonal(sigmaSquared, sigmaSquared, 1.0) : UgpMatrix.Diagonal(1.0, sigmaSquared, sigmaSquared);
            return FromMatrix(basis * spectrum * basis.Transposed());
        }

        public UgpMatrix ToMatrix()
        {
            return UgpMatrix.FromRows(new UgpVector(xx, xy, xz), new UgpVector(xy, yy, yz), new UgpVector(xz, yz, zz));
        }

        // The delta distribution of a single normal is stored as xx, xy, yy = n and xz = yz = zz = 0
        public bool IsDelta()
        {
            return xz == 0 && yz == 0 && zz == 0;
        }

        public UgpVector DeltaNormal()
        {
            return new UgpVector(xx, xy, yy);
        }

        public static UgpSggx FromDeltaNormal(UgpVector n)
        {
            UgpSggx s = new UgpSggx();
            s.xx = n.x;
            s.xy = n.y;
            s.yy = n.z;
            return s;
        }

        public double EvalD(UgpVector wm)
        {
            double detS = ToMatrix().Determinant();
            double den = wm.x * wm.x * (yy * zz - yz * yz) + wm.y * wm.y * (xx * zz - xz * xz) + wm.z * wm.z * (xx * yy - xy * xy) +
                         2.0 * (wm.x * wm.y * (xz * yz - zz * xy) + wm.x * wm.z * (xy * yz - yy * xz) + wm.y * wm.z * (xy * xz - xx * yz));
            if (den == 0.0)
            {
                return 0.0;
            }
            return Math.Pow(Math.Abs(detS), 1.5) / (Math.PI * den * den);
        }

        public double EvalDvis(UgpVector wi, UgpVector wm)
        {
            return Saturate(wi.Dot(wm)) * EvalD(wm) / Sigma(wi);
        }

        public double Sigma(UgpVector wi)
        {
            double sigmaSquared = wi.x * wi.x * xx + wi.y * wi.y * yy + wi.z * wi.z * zz + 2.0 * (wi.x * wi.y * xy + wi.x * wi.z * xz + wi.y * wi.z * yz);
            return Math.Sqrt(Math.Max(sigmaSquared, 1e-12));
        }

        private double Quadratic(UgpVector a, UgpVector b)
        {
            return a.x * b.x * xx + a.y * b.y * yy + a.z * b.z * zz + (a.x * b.y + a.y * b.x) * xy + (a.x * b.z + a.z * b.x) * xz + (a.y * b.z + a.z * b.y) * yz;
        }

        // A normal of the distribution of the visible normals (Heitz et al. 2015)
        public UgpVector SampleDvis(UgpVector wi, double u1, double u2)
        {
            double r = Math.Sqrt(u1);
            double phi = TwoPi * u2;
            double u = r * Math.Cos(phi);
            double v = r * Math.Sin(phi);
            double w = Math.Sqrt(Math.Max(0.0, 1.0 - u * u - v * v));
            UgpVector wk, wj;
            OrthonormalBasis(wi, out wk, out wj);
            double skk = Quadratic(wk, wk), sjj = Quadratic(wj, wj), sii = Quadratic(wi, wi);
            double skj = Quadratic(wk, wj), ski = Quadratic(wk, wi), sji = Quadratic(wj, wi);
            double sqrtDet = Math.Sqrt(Math.Abs(skk * sjj * sii - skj * skj * sii - ski * ski * sjj - sji * sji * skk + 2.0 * skj * ski * sji));
            const double eps = 1e-5;
            double inverseSqrtSii = 1.0 / Math.Sqrt(Math.Max(sii, eps));
            double tmp = Math.Sqrt(Math.Max(sjj * sii - sji * sji, eps));
            UgpVector mk = new UgpVector(sqrtDet / tmp, 0.0, 0.0);
            UgpVector mj = new UgpVector(-inverseSqrtSii * (ski * sji - skj * sii) / tmp, inverseSqrtSii * tmp, 0.0);
            UgpVector mi = new UgpVector(inverseSqrtSii * ski, inverseSqrtSii * sji, inverseSqrtSii * sii);
            UgpVector wmKji = (u * mk + v * mj + w * mi).Normalized();
            return wmKji.x * wk + wmKji.y * wj + wmKji.z * wi;
        }
    }

    // UgpGgx Definition: the GGX distribution of ks/microfacet.h with the alphas passed in (clamped to [0.001, 1] as the code does)
    public static class UgpGgx
    {
        private const double MinAlpha = 1e-3;

        private static double Clamp(double alpha)
        {
            return Math.Min(Math.Max(alpha, MinAlpha), 1.0);
        }

        public static double D(double ax, double ay, UgpVector wm)
        {
            ax = Clamp(ax);
            ay = Clamp(ay);
            if (wm.z <= 0.0)
            {
                return 0.0;
            }
            if (ax == ay)
            {
                double a2 = ax * ax;
                double t = 1.0 + (a2 - 1.0) * wm.z * wm.z;
                return a2 / (Math.PI * t * t);
            }
            double hx = wm.x / ax, hy = wm.y / ay;
            double s = hx * hx + hy * hy + wm.z * wm.z;
            return 1.0 / (Math.PI * ax * ay * s * s);
        }

        private static double Lambda(double ax, double ay, UgpVector w)
        {
            if (w.z >= 1.0 || w.z <= -1.0)
            {
                return 0.0;
            }
            double alpha;
            if (ax == ay)
            {
                alpha = ax;
            }
            else
            {
                double inverseSineSquared = 1.0 / (1.0 - w.z * w.z);
                double cosPhiSquared = w.x * w.x * inverseSineSquared;
                double sinPhiSquared = w.y * w.y * inverseSineSquared;
                alpha = Math.Sqrt(cosPhiSquared * ax * ax + sinPhiSquared * ay * ay);
            }
            double alphaSquared = alpha * alpha;
            double cosineSquared = w.z * w.z;
            double tt = (1.0 - cosineSquared) * alphaSquared / cosineSquared;
            return 0.5 * (-1.0 + Math.Sqrt(1.0 + tt));
        }

        public static double G1(double ax, double ay, UgpVector w)
        {
            ax = Clamp(ax);
            ay = Clamp(ay);
            return 1.0 / (1.0 + Lambda(ax, ay, w));
        }

        public static double G2(double ax, double ay, UgpVector wo, UgpVector wi)
        {
            ax = Clamp(ax);
            ay = Clamp(ay);
            if (wo.z * wi.z >= 0.0)
            {
                return 1.0 / (1.0 + Lambda(ax, ay, wo) + Lambda(ax, ay, wi));
            }
            return Beta(1.0 + Lambda(ax, ay, wo), 1.0 + Lambda(ax, ay, wi));
        }

        // The density of the normals of the distribution (not the visible ones)
        public static double Pdf(double ax, double ay, UgpVector wm)
        {
            return D(ax, ay, wm) * Math.Abs(wm.z);
        }

        // A visible normal
        public static UgpVector SampleVisible(double ax, double ay, UgpVector wo, double u0, double u1)
        {
            ax = Clamp(ax);
            ay = Clamp(ay);
            UgpVector vh = new UgpVector(ax * wo.x, ay * wo.y, wo.z).Normalized();
            double lengthSquared = vh.x * vh.x + vh.y * vh.y;
            UgpVector t1 = lengthSquared > 0 ? new UgpVector(-vh.y, vh.x, 0.0) * (1.0 / Math.Sqrt(lengthSquared)) : new UgpVector(1.0, 0.0, 0.0);
            UgpVector t2 = vh.Cross(t1);
            double r = Math.Sqrt(u0);
            double phi = TwoPi * u1;
            double p1 = r * Math.Cos(phi);
            double p2 = r * Math.Sin(phi);
            double s = 0.5 * (1.0 + vh.z);
            p2 = (1.0 - s) * Math.Sqrt(1.0 - p1 * p1) + s * p2;
            UgpVector nh = p1 * t1 + p2 * t2 + Math.Sqrt(Math.Max(0.0, 1.0 - p1 * p1 - p2 * p2)) * vh;
            return new UgpVector(ax * nh.x, ay * nh.y, Math.Max(0.0, nh.z)).Normalized();
        }

        // A normal of the distribution of the normals
        public static UgpVector Sample(double ax, double ay, double u0, double u1)
        {
            ax = Clamp(ax);
            ay = Clamp(ay);
            double cosine, phi = TwoPi * u1;
            if (ax == ay)
            {
                double tanSquared = ax * ax * u0 / (1.0 - u0);
                cosine = 1.0 / Math.Sqrt(1.0 + tanSquared);
            }
            else
            {
                phi = Math.Atan(ay / ax * Math.Tan(TwoPi * u1 + 0.5 * Math.PI));
                if (u1 > 0.5)
                {
                    phi += Math.PI;
                }
                double sinPhi = Math.Sin(phi), cosPhi = Math.Cos(phi);
                double alphaSquared = 1.0 / (cosPhi * cosPhi / (ax * ax) + sinPhi * sinPhi / (ay * ay));
                double tanSquared = alphaSquared * u0 / (1.0 - u0);
                cosine = 1.0 / Math.Sqrt(1.0 + tanSquared);
            }
            double sine = Math.Sqrt(Math.Max(0.0, 1.0 - cosine * cosine));
            return new UgpVector(sine * Math.Cos(phi), sine * Math.Sin(phi), cosine);
        }
    }

    // UgpClosure Definition: the parameters of the principled BSDF at a point (PrincipledBSDF::Closure)
    public sealed class UgpClosure
    {
        public UgpVector basecolor = new UgpVector(1, 1, 1);
        public double roughness = 1, ax = 1, ay = 1, metallic = 0, ior = 1.5, specularR0Multiplier = 0.5, specularTransmission = 0;
        public double diffuseTransmission = 0, diffuseTransmissionForward = 0;
        public UgpVector emissive = UgpVector.Zero;

        public UgpClosure Clone()
        {
            return (UgpClosure)MemberwiseClone();
        }
    }

    // UgpLobes Definition: the value of the principled closure by lobe, without its colour (see UgpPrincipled.EvalLobes)
    public struct UgpLobes
    {
        public double diffuse, diffuseTransmission, metallicColour, metallicWhite, dielectricReflection, dielectricRefraction;
        // The index of refraction of the dielectric lobes over that of the side of wo (0: not set)
        public double eta;

        public static UgpLobes operator +(UgpLobes a, UgpLobes b)
        {
            UgpLobes r = new UgpLobes();
            r.diffuse = a.diffuse + b.diffuse;
            r.diffuseTransmission = a.diffuseTransmission + b.diffuseTransmission;
            r.metallicColour = a.metallicColour + b.metallicColour;
            r.metallicWhite = a.metallicWhite + b.metallicWhite;
            r.dielectricReflection = a.dielectricReflection + b.dielectricReflection;
            r.dielectricRefraction = a.dielectricRefraction + b.dielectricRefraction;
            r.eta = a.eta != 0.0 ? a.eta : b.eta;
            return r;
        }

        public static UgpLobes operator *(UgpLobes a, double s)
        {
            UgpLobes r = new UgpLobes();
            r.diffuse = a.diffuse * s;
            r.diffuseTransmission = a.diffuseTransmission * s;
            r.metallicColour = a.metallicColour * s;
            r.metallicWhite = a.metallicWhite * s;
            r.dielectricReflection = a.dielectricReflection * s;
            r.dielectricRefraction = a.dielectricRefraction * s;
            r.eta = a.eta;
            return r;
        }

        // The parts that scatter all polarisations the same, and the parts of the metal, for the colour (one channel or one wavelength)
        public double Depolarising(double colour)
        {
            return colour * (diffuse + diffuseTransmission);
        }

        public double Metallic(double colour)
        {
            return colour * metallicColour + metallicWhite;
        }

        public double Total(double colour)
        {
            return Depolarising(colour) + Metallic(colour) + dielectricReflection + dielectricRefraction;
        }

        public UgpVector ToColour(UgpVector basecolor)
        {
            return new UgpVector(Total(basecolor.x), Total(basecolor.y), Total(basecolor.z));
        }
    }

    // UgpPrincipled Definition: PrincipledBSDF::internal of ks/principled_bsdf.cpp. In the frame of the sampled normal; eval and sample return the
    // value times the cosine of the incoming direction.
    public static class UgpPrincipled
    {
        private const double DiffuseTransmissionStrategySwitch = 0.05;

        // The lobes with the colour of the closure left out, so that the value can be had at any colour (a wavelength) and the polarisation of
        // each lobe applied: the diffuse lobes scale with the base colour, the metallic one is the colour times a and plus b, the dielectric ones
        // have no colour
        public static UgpLobes EvalLobes(UgpVector wo, UgpVector wi, UgpClosure c)
        {
            UgpLobes lobes = new UgpLobes();
            if (wo.z == 0.0 || wi.z == 0.0)
            {
                return lobes;
            }
            if (wo.z > 0.0 && wi.z > 0.0)
            {
                lobes.diffuse = DiffuseLobe(wo, wi, c);
                MetallicLobes(wo, wi, c, out lobes.metallicColour, out lobes.metallicWhite);
            }
            if (wo.z > 0.0 && wi.z < 0.0)
            {
                lobes.diffuseTransmission = DiffuseTransmissionLobe(wo, wi, c);
            }
            DielectricLobes(wo, wi, c, out lobes.dielectricReflection, out lobes.dielectricRefraction);
            lobes.eta = wo.z >= 0.0 ? c.ior : 1.0 / c.ior;
            return lobes;
        }

        public static UgpVector Eval(UgpVector wo, UgpVector wi, UgpClosure c)
        {
            return EvalLobes(wo, wi, c).ToColour(c.basecolor);
        }

        public static double DiffuseLobe(UgpVector wo, UgpVector wi, UgpClosure c)
        {
            double lobeWeight = (1.0 - c.metallic) * (1.0 - c.specularTransmission) * (1.0 - c.diffuseTransmission);
            if (lobeWeight == 0.0)
            {
                return 0.0;
            }
            UgpVector wh = (wo + wi).Normalized();
            double fd90 = 0.5 + 2.0 * c.roughness * wh.z;
            double retro = Lerp(1.0, fd90, FresnelSchlick(wi.z)) * Lerp(1.0, fd90, FresnelSchlick(wo.z));
            return lobeWeight * InversePi * retro * wi.z;
        }

        private static double DiffuseTransmissionLobe(UgpVector wo, UgpVector wi, UgpClosure c)
        {
            double lobeWeight = (1.0 - c.metallic) * (1.0 - c.specularTransmission) * c.diffuseTransmission;
            if (lobeWeight == 0.0)
            {
                return 0.0;
            }
            double forward = HenyeyGreenstein(wo.Dot(-wi), c.diffuseTransmissionForward);
            return lobeWeight * InversePi * (-wi.z) * forward;
        }

        // The metallic lobe is (basecolor + (1 - basecolor) schlick) times its geometry: basecolor times `colour` (the geometry times 1 - schlick)
        // plus `white` (the geometry times schlick)
        public static void MetallicLobes(UgpVector wo, UgpVector wi, UgpClosure c, out double colour, out double white)
        {
            colour = 0.0;
            white = 0.0;
            double lobeWeight = c.metallic;
            if (lobeWeight == 0.0)
            {
                return;
            }
            UgpVector wh = (wo + wi).Normalized();
            double d = UgpGgx.D(c.ax, c.ay, wh);
            double g = UgpGgx.G2(c.ax, c.ay, wo, wi);
            double schlick = FresnelSchlick(wo.Dot(wh));
            double geometry = lobeWeight * d * g / (4.0 * wo.z);
            colour = geometry * (1.0 - schlick);
            white = geometry * schlick;
        }

        public static void DielectricLobes(UgpVector wo, UgpVector wi, UgpClosure c, out double reflection, out double refraction)
        {
            reflection = 0.0;
            refraction = 0.0;
            double lobeWeight = 1.0 - c.metallic;
            if (lobeWeight == 0.0)
            {
                return;
            }
            bool reflect = wo.z * wi.z >= 0.0;
            double eta = wo.z >= 0.0 ? c.ior : 1.0 / c.ior;
            UgpVector wh;
            if (reflect)
            {
                wh = (wo + wi).Normalized();
            }
            else
            {
                wh = (wo + wi * eta).Normalized();
                lobeWeight *= c.specularTransmission;
            }
            if (wh.z < 0.0)
            {
                wh = -wh;
            }
            double d = UgpGgx.D(c.ax, c.ay, wh);
            double g = UgpGgx.G2(c.ax, c.ay, wo, wi);
            double absWoDotWh = Math.Abs(wo.Dot(wh));
            double fr = FresnelDielectric(absWoDotWh, 1.0 / eta);
            if (reflect)
            {
                double adjust = DielectricSpecularAdjust(absWoDotWh, c);
                reflection = lobeWeight * d * g * (fr * adjust) / (4.0 * Math.Abs(wo.z));
            }
            else
            {
                // (not in the released code, whose Eval takes the half vector that no refraction has: the normal has to see both directions, wo on its
                // front and wi on its back, as the sampling of the refraction makes it)
                if (wo.Dot(wh) * wo.z <= 0.0 || wi.Dot(wh) * wi.z <= 0.0)
                {
                    return;
                }
                double denominator = Square(wo.Dot(wh) + eta * wi.Dot(wh));
                double specular = d * g * (1.0 - fr) * wo.Dot(wh) * wi.Dot(wh) / (denominator * wo.z);
                // (not applied, as in the released code: the eta^2 scaling of the radiance at a refraction)
                refraction = lobeWeight * Math.Abs(specular);
            }
        }

        public static UgpVector EvalMetallicSpecular(UgpVector wo, UgpVector wi, UgpClosure c)
        {
            double colour, white;
            MetallicLobes(wo, wi, c, out colour, out white);
            return c.basecolor * colour + new UgpVector(white, white, white);
        }

        public static UgpVector EvalDielectricSpecular(UgpVector wo, UgpVector wi, UgpClosure c)
        {
            double reflection, refraction;
            DielectricLobes(wo, wi, c, out reflection, out refraction);
            double value = reflection + refraction;
            return new UgpVector(value, value, value);
        }

        private static double DielectricSpecularAdjust(double woDotWh, UgpClosure c)
        {
            double r0 = Square((1.0 - c.ior) / (1.0 + c.ior));
            double schlick = FresnelSchlick(woDotWh);
            return Lerp(c.specularR0Multiplier * r0, 1.0, schlick) / Lerp(r0, 1.0, schlick);
        }

        // The weights of the four lobes: diffuse, diffuse transmission, metallic specular, dielectric specular
        private static double[] LobeSampleWeights(UgpVector wo, UgpClosure c)
        {
            double luminance = Luminance(c.basecolor);
            double wd = wo.z > 0.0 ? (1.0 - c.metallic) * (1.0 - c.specularTransmission) * luminance * InversePi : 0.0;
            double weightDiffuse = wd * (1.0 - c.diffuseTransmission);
            double weightDiffuseTransmission = wd * c.diffuseTransmission;
            double weightMetallic = wo.z > 0.0 ? c.metallic * Lerp(luminance, 1.0, FresnelSchlick(wo.z)) : 0.0;
            double eta = wo.z >= 0.0 ? c.ior : 1.0 / c.ior;
            double weightDielectric = (1.0 - c.metallic) * FresnelDielectric(Math.Abs(wo.z), 1.0 / eta);
            double sum = weightDiffuse + weightDiffuseTransmission + weightMetallic + weightDielectric;
            if (sum == 0.0)
            {
                return null;
            }
            return new double[] { weightDiffuse / sum, weightDiffuseTransmission / sum, weightMetallic / sum, weightDielectric / sum };
        }

        // The weight (value over density) of a sampled direction; the density is returned
        public static UgpLobes SampleLobes(UgpVector wo, out UgpVector wi, UgpClosure c, double uLobe, double u0, double u1, out double pdf)
        {
            wi = UgpVector.Zero;
            pdf = 0.0;
            if (wo.z == 0.0)
            {
                return new UgpLobes();
            }
            double[] weights = LobeSampleWeights(wo, c);
            if (weights == null)
            {
                return new UgpLobes();
            }
            double lobeRemapped;
            int lobe = SampleSmallDistribution(weights, uLobe, out lobeRemapped);
            double[] pdfLobe = new double[4];
            if (lobe == 0)
            {
                wi = SampleCosineHemisphere(u0, u1);
                pdfLobe[0] = wi.z * InversePi;
                if (wi.IsZero() || pdfLobe[0] == 0.0)
                {
                    return new UgpLobes();
                }
                if (wo.z > 0.0 && wi.z > 0.0)
                {
                    pdfLobe[2] = PdfMetallicSpecular(wo, wi, c);
                }
                pdfLobe[3] = PdfDielectricSpecular(wo, wi, c);
            }
            else if (lobe == 1)
            {
                wi = SampleDiffuseTransmission(wo, c, u0, u1, out pdfLobe[1]);
                if (wi.IsZero() || pdfLobe[1] == 0.0)
                {
                    return new UgpLobes();
                }
                pdfLobe[3] = PdfDielectricSpecular(wo, wi, c);
            }
            else if (lobe == 2)
            {
                wi = SampleMetallicSpecular(wo, c, u0, u1, out pdfLobe[2]);
                if (wi.IsZero() || pdfLobe[2] == 0.0)
                {
                    return new UgpLobes();
                }
                if (wo.z > 0.0 && wi.z > 0.0)
                {
                    pdfLobe[0] = wi.z * InversePi;
                }
                pdfLobe[3] = PdfDielectricSpecular(wo, wi, c);
            }
            else
            {
                wi = SampleDielectricSpecular(wo, c, lobeRemapped, u0, u1, out pdfLobe[3]);
                if (wi.IsZero() || pdfLobe[3] == 0.0)
                {
                    return new UgpLobes();
                }
                if (wo.z > 0.0 && wi.z > 0.0)
                {
                    pdfLobe[0] = wi.z * InversePi;
                    pdfLobe[2] = PdfMetallicSpecular(wo, wi, c);
                }
                if (wo.z > 0.0 && wi.z < 0.0)
                {
                    pdfLobe[1] = PdfDiffuseTransmission(wo, wi, c);
                }
            }
            // (not as in the released code, whose lobes leave out the densities of the other lobes at a direction that the lobe sampled on the other
            // side of the surface: the density of the mixture is the one that Pdf() has, for every direction)
            pdf = SamplingPdf(wo, wi, c);
            if (!(pdf > 0.0) || !double.IsFinite(pdf))
            {
                pdf = 0.0;
                return new UgpLobes();
            }
            return EvalLobes(wo, wi, c) * (1.0 / pdf);
        }

        public static UgpVector Sample(UgpVector wo, out UgpVector wi, UgpClosure c, double uLobe, double u0, double u1, out double pdf)
        {
            return SampleLobes(wo, out wi, c, uLobe, u0, u1, out pdf).ToColour(c.basecolor);
        }

        // The density with which Sample() draws a direction: Pdf() but for the diffuse transmission, which a Henyey-Greenstein lobe draws on the upper side
        // of the surface too (where the closure has no value for it, and Pdf() takes none)
        private static double SamplingPdf(UgpVector wo, UgpVector wi, UgpClosure c)
        {
            if (wo.z == 0.0 || wi.z == 0.0)
            {
                return 0.0;
            }
            double[] weights = LobeSampleWeights(wo, c);
            if (weights == null)
            {
                return 0.0;
            }
            double pdf = 0.0;
            if (wo.z > 0.0 && wi.z > 0.0)
            {
                pdf += weights[0] * wi.z * InversePi + weights[2] * PdfMetallicSpecular(wo, wi, c);
            }
            if (wo.z > 0.0)
            {
                pdf += weights[1] * Math.Max(0.0, PdfDiffuseTransmission(wo, wi, c));
            }
            return pdf + weights[3] * PdfDielectricSpecular(wo, wi, c);
        }

        public static double Pdf(UgpVector wo, UgpVector wi, UgpClosure c)
        {
            if (wo.z == 0.0 || wi.z == 0.0)
            {
                return 0.0;
            }
            double[] weights = LobeSampleWeights(wo, c);
            if (weights == null)
            {
                return 0.0;
            }
            double[] pdfLobe = new double[4];
            if (wo.z > 0.0 && wi.z > 0.0)
            {
                pdfLobe[0] = wi.z * InversePi;
                pdfLobe[2] = PdfMetallicSpecular(wo, wi, c);
            }
            if (wo.z > 0.0 && wi.z < 0.0)
            {
                pdfLobe[1] = PdfDiffuseTransmission(wo, wi, c);
            }
            pdfLobe[3] = PdfDielectricSpecular(wo, wi, c);
            return pdfLobe[0] * weights[0] + pdfLobe[1] * weights[1] + pdfLobe[2] * weights[2] + pdfLobe[3] * weights[3];
        }

        private static UgpVector SampleDiffuseTransmission(UgpVector wo, UgpClosure c, double u0, double u1, out double pdf)
        {
            if (c.diffuseTransmissionForward > DiffuseTransmissionStrategySwitch)
            {
                return SampleHenyeyGreenstein(-wo, c.diffuseTransmissionForward, u0, u1, out pdf);
            }
            UgpVector wi = SampleCosineHemisphere(u0, u1);
            pdf = wi.z * InversePi;
            wi.z = -wi.z;
            return wi;
        }

        private static UgpVector SampleMetallicSpecular(UgpVector wo, UgpClosure c, double u0, double u1, out double pdf)
        {
            pdf = 0.0;
            if (wo.z == 0.0)
            {
                return UgpVector.Zero;
            }
            double sign = wo.z >= 0 ? 1.0 : -1.0;
            UgpVector wh = UgpGgx.SampleVisible(c.ax, c.ay, sign * wo, u0, u1);
            UgpVector wi = Reflect(wo, wh);
            if (wo.z * wi.z < 0.0)
            {
                return UgpVector.Zero;
            }
            pdf = UgpGgx.D(c.ax, c.ay, wh) * UgpGgx.G1(c.ax, c.ay, wo) / (4.0 * Math.Abs(wo.z));
            return wi;
        }

        private static UgpVector SampleDielectricSpecular(UgpVector wo, UgpClosure c, double uLobe, double u0, double u1, out double pdf)
        {
            pdf = 0.0;
            if (wo.z == 0.0)
            {
                return UgpVector.Zero;
            }
            double sign = wo.z >= 0 ? 1.0 : -1.0;
            UgpVector wh = UgpGgx.SampleVisible(c.ax, c.ay, sign * wo, u0, u1);
            double d = UgpGgx.D(c.ax, c.ay, wh);
            double g1 = UgpGgx.G1(c.ax, c.ay, wo);
            double eta = wo.z >= 0.0 ? c.ior : 1.0 / c.ior;
            double absWoDotWh = Math.Abs(wo.Dot(wh));
            double fr = FresnelDielectric(absWoDotWh, 1.0 / eta);
            double adjust = DielectricSpecularAdjust(absWoDotWh, c);
            double reflected = fr * adjust;
            double refracted = (1.0 - fr) * c.specularTransmission;
            if (refracted == 0.0)
            {
                reflected = 1.0;
            }
            UgpVector wi;
            if (uLobe < reflected / (reflected + refracted))
            {
                wi = Reflect(wo, wh);
                if (wo.z * wi.z < 0.0)
                {
                    return UgpVector.Zero;
                }
                pdf = d * g1 / (4.0 * Math.Abs(wo.z));
                pdf *= reflected / (reflected + refracted);
            }
            else
            {
                if (!Refract(wo, sign * wh, 1.0 / eta, out wi))
                {
                    return UgpVector.Zero;
                }
                if (wo.z * wi.z > 0.0)
                {
                    return UgpVector.Zero;
                }
                double denominator = Square(wo.Dot(wh) + eta * wi.Dot(wh));
                double jacobian = eta * eta * Math.Abs(wi.Dot(wh)) / denominator;
                pdf = d * g1 * Math.Abs(wo.Dot(wh)) / Math.Abs(wo.z) * jacobian;
                pdf *= refracted / (reflected + refracted);
            }
            return wi;
        }

        private static double PdfDiffuseTransmission(UgpVector wo, UgpVector wi, UgpClosure c)
        {
            if (c.diffuseTransmissionForward > DiffuseTransmissionStrategySwitch)
            {
                return HenyeyGreenstein(wo.Dot(-wi), c.diffuseTransmissionForward);
            }
            return -wi.z * InversePi;
        }

        private static double PdfMetallicSpecular(UgpVector wo, UgpVector wi, UgpClosure c)
        {
            UgpVector wh = (wo + wi).Normalized();
            return UgpGgx.D(c.ax, c.ay, wh) * UgpGgx.G1(c.ax, c.ay, wo) / (4.0 * Math.Abs(wo.z));
        }

        private static double PdfDielectricSpecular(UgpVector wo, UgpVector wi, UgpClosure c)
        {
            bool reflect = wo.z * wi.z >= 0.0;
            double eta = wo.z >= 0.0 ? c.ior : 1.0 / c.ior;
            UgpVector wh = reflect ? (wo + wi).Normalized() : (wo + wi * eta).Normalized();
            if (wh.z < 0.0)
            {
                wh = -wh;
            }
            double d = UgpGgx.D(c.ax, c.ay, wh);
            double g1 = UgpGgx.G1(c.ax, c.ay, wo);
            double absWoDotWh = Math.Abs(wo.Dot(wh));
            double fr = FresnelDielectric(absWoDotWh, 1.0 / eta);
            double adjust = DielectricSpecularAdjust(absWoDotWh, c);
            double reflected = fr * adjust;
            double refracted = (1.0 - fr) * c.specularTransmission;
            if (refracted == 0.0)
            {
                reflected = 1.0;
            }
            if (reflect)
            {
                return d * g1 / (4.0 * Math.Abs(wo.z)) * (reflected / (reflected + refracted));
            }
            double denominator = Square(wo.Dot(wh) + eta * wi.Dot(wh));
            double jacobian = eta * eta * Math.Abs(wi.Dot(wh)) / denominator;
            return d * g1 * Math.Abs(wo.Dot(wh)) / Math.Abs(wo.z) * jacobian * (refracted / (reflected + refracted));
        }
    }

    // UgpMaterial Definition: GaussianMaterial. The scattering of a Gaussian: the principled closure over the distribution of the normals, which is
    // a single normal (a delta distribution) or an SGGX distribution; the value of the scattering is estimated stochastically, by sampling a normal.
    public sealed class UgpMaterial
    {
        public UgpMaterial()
        {
            sggx = UgpSggx.Default();
            closure = new UgpClosure();
            Prepare();
        }

        public UgpMaterial(UgpSggx sggx, UgpClosure closure)
        {
            this.sggx = sggx;
            this.closure = closure;
            Prepare();
        }

        private void Prepare()
        {
            if (!sggx.IsDelta())
            {
                SymmetricEigen(sggx.ToMatrix(), out sigmaSquared, out eigenVectors);
            }
        }

        public UgpSggx sggx;
        public UgpClosure closure;
        // The eigen decomposition of the SGGX matrix (ascending eigenvalues, the vectors as columns)
        public UgpMatrix eigenVectors;
        public UgpVector sigmaSquared;
        public int lightIndex = -1;

        private UgpVector DeltaNormalFacing(UgpVector wo)
        {
            UgpVector wm = sggx.DeltaNormal();
            return wo.Dot(wm) < 0.0 ? -wm : wm;
        }

        // The value of the scattering times the cosine (a stochastic estimate)
        public UgpVector Eval(UgpVector wo, UgpVector wi, UgpRandom rng)
        {
            return EvalLobes(wo, wi, rng).ToColour(closure.basecolor);
        }

        // The same by lobe, without the colour: the realisation of the estimate does not depend on the colour, so the value at any colour (a
        // wavelength) and the polarisation of each lobe come from one estimate
        // Whether the value of a normal distribution is that of the released code (true), whose Eval leaves out the retro reflection of the diffuse lobe, the
        // diffuse transmission and the refraction that its Sample has, so that its two strategies of a multiple importance sampling estimate different
        // functions (a few percent to a tenth apart); or (false) the same function as Sample: the closure averaged over the normals.
        public static bool releaseEvaluation = false;

        public UgpLobes EvalLobes(UgpVector wo, UgpVector wi, UgpRandom rng)
        {
            if (sggx.IsDelta())
            {
                UgpFrame frame = new UgpFrame(DeltaNormalFacing(wo));
                return UgpPrincipled.EvalLobes(frame.ToLocal(wo), frame.ToLocal(wi), closure);
            }
            UgpVector wm = sggx.SampleDvis(wo, rng.Next(), rng.Next());
            double pdfDvis = sggx.EvalDvis(wo, wm);
            if (releaseEvaluation)
            {
                double released = EvalDiffuse(wo, wi, wm, pdfDvis, rng);
                UgpLobes releasedLobes = EvalSpecular(wo, wi, wm, pdfDvis, rng);
                releasedLobes.diffuse = released;
                releasedLobes.eta = closure.ior;
                return releasedLobes;
            }
            UgpLobes lobes = EvalSpecular(wo, wi, wm, pdfDvis, rng);
            double sharedLobe = (1.0 - closure.metallic) * (1.0 - closure.specularTransmission);
            if (sharedLobe > 0.0)
            {
                UgpVector woCopy = wo, wiCopy = wi;
                double reflection = (1.0 - closure.diffuseTransmission) * MisDvisDot(wo, wi, wm, pdfDvis, rng, delegate (UgpVector normal) { return BurleyRetro(woCopy, wiCopy, normal); });
                lobes.diffuse = sharedLobe * reflection;
                if (closure.diffuseTransmission > 0.0)
                {
                    // the light that goes through the flake: the cosine of the normals that see wo and have wi on their back
                    double forward = HenyeyGreenstein(wo.Dot(-wi), closure.diffuseTransmissionForward);
                    lobes.diffuseTransmission = sharedLobe * closure.diffuseTransmission * forward * MisDvisDot(wo, -wi, wm, pdfDvis, rng, null);
                }
            }
            lobes.eta = closure.ior;
            return lobes;
        }

        // The retro reflection of the diffuse lobe of the principled closure at the normal of a flake
        private double BurleyRetro(UgpVector wo, UgpVector wi, UgpVector wm)
        {
            UgpVector wh = (wo + wi).Normalized();
            double fd90 = 0.5 + 2.0 * closure.roughness * wh.Dot(wm);
            return Lerp(1.0, fd90, FresnelSchlick(wi.Dot(wm))) * Lerp(1.0, fd90, FresnelSchlick(wo.Dot(wm)));
        }

        private double EvalDiffuse(UgpVector wo, UgpVector wi, UgpVector wmDvis, double pdfDvis, UgpRandom rng)
        {
            double lobeWeight = (1.0 - closure.metallic) * (1.0 - closure.specularTransmission);
            if (lobeWeight == 0.0)
            {
                return 0.0;
            }
            return lobeWeight * MisDvisDot(wo, wi, wmDvis, pdfDvis, rng);
        }

        // The estimate of the integral of the visible normals times the clamped cosine of wi, by multiple importance sampling of the visible normals and of
        // the cosine
        private double MisDvisDot(UgpVector wo, UgpVector wi, UgpVector wmDvis, double pdfDvis, UgpRandom rng)
        {
            return MisDvisDot(wo, wi, wmDvis, pdfDvis, rng, null);
        }

        // The same with a weight of the normal inside of the integral
        private double MisDvisDot(UgpVector wo, UgpVector wi, UgpVector wmDvis, double pdfDvis, UgpRandom rng, Func<UgpVector, double> weight)
        {
            double estimate = 0.0;
            if (pdfDvis > 0.0)
            {
                double dot = Saturate(wmDvis.Dot(wi));
                double pdfCosine = dot * InversePi;
                estimate += InversePi * dot * BalanceHeuristic(pdfDvis, pdfCosine) * (weight != null ? weight(wmDvis) : 1.0);
            }
            UgpVector wmCosine = SampleCosineAround(rng.Next(), rng.Next(), wi);
            double estimateCosine = sggx.EvalDvis(wo, wmCosine);
            double pdfCosineSample = Saturate(wmCosine.Dot(wi)) * InversePi;
            estimate += estimateCosine * BalanceHeuristic(pdfCosineSample, estimateCosine) * (weight != null ? weight(wmCosine) : 1.0);
            return estimate;
        }

        private UgpLobes EvalSpecular(UgpVector wo, UgpVector wi, UgpVector wmDvis, double pdfDvis, UgpRandom rng)
        {
            UgpLobes estimate = new UgpLobes();
            {
                UgpFrame frame = new UgpFrame(wmDvis);
                UgpVector woLocal = frame.ToLocal(wo), wiLocal = frame.ToLocal(wi);
                if (woLocal.z > 0.0 && wiLocal.z > 0.0)
                {
                    UgpLobes estimateDvis = SpecularLobes(woLocal, wiLocal);
                    if (pdfDvis > 0.0)
                    {
                        UgpVector wh = (wo + wi).Normalized();
                        UgpVector x, y;
                        OrthonormalBasis(wh, out x, out y);
                        UgpVector wm = new UgpVector(x.Dot(wmDvis), y.Dot(wmDvis), wh.Dot(wmDvis));
                        double pdfMicro = UgpGgx.Pdf(closure.ax, closure.ay, wm);
                        estimate = estimate + estimateDvis * BalanceHeuristic(pdfDvis, pdfMicro);
                    }
                }
            }
            {
                UgpVector wh = (wo + wi).Normalized();
                UgpVector wm = UgpGgx.Sample(closure.ax, closure.ay, rng.Next(), rng.Next());
                double pdfMicro = UgpGgx.Pdf(closure.ax, closure.ay, wm);
                UgpVector x, y;
                OrthonormalBasis(wh, out x, out y);
                wm = x * wm.x + y * wm.y + wh * wm.z;
                UgpFrame frame = new UgpFrame(wm);
                UgpVector woLocal = frame.ToLocal(wo), wiLocal = frame.ToLocal(wi);
                if (woLocal.z > 0.0 && wiLocal.z > 0.0 && pdfMicro > 0.0)
                {
                    UgpLobes estimateMicro = SpecularLobes(woLocal, wiLocal) * (sggx.EvalDvis(wo, wm) / pdfMicro);
                    {
                        double pdfDvisSample = sggx.EvalDvis(wo, wm);
                        estimate = estimate + estimateMicro * BalanceHeuristic(pdfMicro, pdfDvisSample);
                    }
                }
            }
            if (!releaseEvaluation && closure.specularTransmission > 0.0 && closure.metallic < 1.0)
            {
                estimate = estimate + EvalRefraction(wo, wi, wmDvis, pdfDvis, rng);
            }
            return estimate;
        }

        // The refraction through the flakes (the released Eval leaves it out): the principled closure averaged over the normals, by the same two
        // strategies as the reflection. The generalised half vector of a refraction may point to either side of the normal, so the normals are
        // drawn around the half vector and around its opposite, each with half of the density.
        private UgpLobes EvalRefraction(UgpVector wo, UgpVector wi, UgpVector wmDvis, double pdfDvis, UgpRandom rng)
        {
            UgpLobes estimate = new UgpLobes();
            UgpVector wht = (wo + wi * closure.ior).Normalized();
            {
                UgpFrame frame = new UgpFrame(wmDvis);
                UgpVector woLocal = frame.ToLocal(wo), wiLocal = frame.ToLocal(wi);
                if (woLocal.z > 0.0 && wiLocal.z < 0.0 && pdfDvis > 0.0)
                {
                    UgpLobes estimateDvis = RefractionLobes(woLocal, wiLocal);
                    double pdfMicro = MicroPdf(wht, wmDvis);
                    estimate = estimate + estimateDvis * BalanceHeuristic(pdfDvis, pdfMicro);
                }
            }
            {
                UgpVector wh = rng.Next() < 0.5 ? wht : -wht;
                UgpVector wmLocal = UgpGgx.Sample(closure.ax, closure.ay, rng.Next(), rng.Next());
                UgpVector x, y;
                OrthonormalBasis(wh, out x, out y);
                UgpVector wm = x * wmLocal.x + y * wmLocal.y + wh * wmLocal.z;
                double pdfMicro = MicroPdf(wht, wm);
                UgpFrame frame = new UgpFrame(wm);
                UgpVector woLocal = frame.ToLocal(wo), wiLocal = frame.ToLocal(wi);
                if (woLocal.z > 0.0 && wiLocal.z < 0.0 && pdfMicro > 0.0)
                {
                    double pdfDvisSample = sggx.EvalDvis(wo, wm);
                    UgpLobes estimateMicro = RefractionLobes(woLocal, wiLocal) * (pdfDvisSample / pdfMicro);
                    estimate = estimate + estimateMicro * BalanceHeuristic(pdfMicro, pdfDvisSample);
                }
            }
            return estimate;
        }

        // The density of the normal wm when it is drawn around the half vector wht or around its opposite, one of the two with a half each: only
        // one of them has wm on the upper side of its hemisphere, and the density of the distribution is the same on the two sides
        private double MicroPdf(UgpVector wht, UgpVector wm)
        {
            UgpVector x, y;
            OrthonormalBasis(wht, out x, out y);
            UgpVector local = new UgpVector(x.Dot(wm), y.Dot(wm), wht.Dot(wm));
            return 0.5 * UgpGgx.Pdf(closure.ax, closure.ay, local);
        }

        private UgpLobes RefractionLobes(UgpVector woLocal, UgpVector wiLocal)
        {
            UgpLobes lobes = new UgpLobes();
            double reflection;
            UgpPrincipled.DielectricLobes(woLocal, wiLocal, closure, out reflection, out lobes.dielectricRefraction);
            return lobes;
        }


        private UgpLobes SpecularLobes(UgpVector woLocal, UgpVector wiLocal)
        {
            UgpLobes lobes = new UgpLobes();
            UgpPrincipled.MetallicLobes(woLocal, wiLocal, closure, out lobes.metallicColour, out lobes.metallicWhite);
            UgpPrincipled.DielectricLobes(woLocal, wiLocal, closure, out lobes.dielectricReflection, out lobes.dielectricRefraction);
            lobes.eta = woLocal.z >= 0.0 ? closure.ior : 1.0 / closure.ior;
            return lobes;
        }


        // A direction; the result is the weight of the scattering (the value times the cosine over the density of the sample)
        public UgpVector Sample(UgpVector wo, out UgpVector wi, double uWm0, double uWm1, double uLobe, double uWi0, double uWi1)
        {
            return SampleLobes(wo, out wi, uWm0, uWm1, uLobe, uWi0, uWi1).ToColour(closure.basecolor);
        }

        // The same by lobe, without the colour
        public UgpLobes SampleLobes(UgpVector wo, out UgpVector wi, double uWm0, double uWm1, double uLobe, double uWi0, double uWi1)
        {
            UgpVector wm = sggx.IsDelta() ? DeltaNormalFacing(wo) : sggx.SampleDvis(wo, uWm0, uWm1);
            UgpFrame frame = new UgpFrame(wm);
            UgpVector woLocal = frame.ToLocal(wo);
            UgpVector wiLocal;
            double pdf;
            UgpLobes weight = UgpPrincipled.SampleLobes(woLocal, out wiLocal, closure, uLobe, uWi0, uWi1, out pdf);
            wi = frame.ToWorld(wiLocal);
            return weight;
        }

        // The density that the multiple importance sampling of the path tracer takes for the sampling of a direction: an approximation, as the
        // true density needs the integral over the normals. It only has to be the same in both strategies.
        public double MisPdf(UgpVector wo, UgpVector wi)
        {
            if (sggx.IsDelta())
            {
                UgpFrame frame = new UgpFrame(DeltaNormalFacing(wo));
                return UgpPrincipled.Pdf(frame.ToLocal(wo), frame.ToLocal(wi), closure);
            }
            UgpVector wh = (wo + wi).Normalized();
            double pdfDiffuse = InversePi * Saturate(wh.Dot(wo));
            int maxIndex = 0;
            double maxSigmaSquared = sigmaSquared.x;
            if (sigmaSquared.y > maxSigmaSquared)
            {
                maxIndex = 1;
                maxSigmaSquared = sigmaSquared.y;
            }
            if (sigmaSquared.z > maxSigmaSquared)
            {
                maxIndex = 2;
                maxSigmaSquared = sigmaSquared.z;
            }
            UgpVector roughened = UgpVector.Zero;
            roughened[maxIndex] = maxSigmaSquared;
            for (int i = 1; i < 3; ++i)
            {
                roughened[(maxIndex + i) % 3] = Math.Min(maxSigmaSquared, sigmaSquared[(maxIndex + i) % 3] + maxSigmaSquared * closure.ax * closure.ay);
            }
            UgpMatrix roughenedMatrix = eigenVectors * UgpMatrix.Diagonal(roughened.x, roughened.y, roughened.z) * eigenVectors.Transposed();
            UgpSggx roughenedSggx = UgpSggx.FromMatrix(roughenedMatrix);
            double pdfSpecular = roughenedSggx.EvalDvis(wo, wh);
            double weightDiffuse = (1.0 - closure.metallic) * Luminance(closure.basecolor) * InversePi;
            double weightSpecular = 1.0;
            return (weightSpecular * pdfSpecular + weightDiffuse * pdfDiffuse) / (weightSpecular + weightDiffuse);
        }
    }

    // UgpLight Definition: GaussianLight. An emissive Gaussian, a light that is the ellipsoid of its bounding scale
    public sealed class UgpLight
    {
        public UgpLight(UgpVector mu, UgpMatrix rotation, UgpVector scale, UgpVector emission, int primitive, double boundingEllipsoidScale)
        {
            this.mu = mu;
            Le = emission;
            this.primitive = primitive;
            scale /= boundingEllipsoidScale;
            UgpMatrix s = UgpMatrix.Diagonal(scale.x, scale.y, scale.z);
            UgpMatrix sInverse = UgpMatrix.Diagonal(1.0 / scale.x, 1.0 / scale.y, 1.0 / scale.z);
            m = rotation * s * rotation.Transposed();
            mInverse = rotation * sInverse * rotation.Transposed();
            rsInverse = sInverse * rotation.Transposed();
            UgpMatrix rs = rotation * s;
            UgpMatrix covariance = rs * rs.Transposed();
            l = Cholesky(covariance);
            const double p = 1.6075;
            surfaceArea = 4.0 * Math.PI * Math.Pow((Math.Pow(scale.x * scale.y, p) + Math.Pow(scale.x * scale.z, p) + Math.Pow(scale.y * scale.z, p)) / 3.0, 1.0 / p);
        }

        public UgpVector mu, Le;
        public UgpMatrix m, mInverse, l, rsInverse;
        public double surfaceArea;
        public int primitive;

        private static UgpMatrix Cholesky(UgpMatrix a)
        {
            double l11 = Math.Sqrt(a.m00);
            double l21 = a.m10 / l11;
            double l22 = Math.Sqrt(a.m11 - l21 * l21);
            double l31 = a.m20 / l11;
            double l32 = (a.m21 - l31 * l21) / l22;
            double l33 = Math.Sqrt(a.m22 - (l31 * l31 + l32 * l32));
            return UgpMatrix.FromRows(new UgpVector(l11, 0, 0), new UgpVector(l21, l22, 0), new UgpVector(l31, l32, l33));
        }

        // The ellipse that the ellipsoid (centre mu, relative to the origin) projects to, as seen from the origin: its centre, its axes and half lengths
        private static bool EllipsoidToEllipse(UgpVector mu, UgpMatrix m, UgpMatrix mInverse, out UgpVector pd, out UgpVector d1, out UgpVector d2, out double h1, out double h2)
        {
            pd = d1 = d2 = UgpVector.Zero;
            h1 = h2 = 0.0;
            UgpVector pb = mInverse * mu;
            double theta = Math.Asin(Math.Min(Math.Max(1.0 / pb.Norm(), -1.0), 1.0));
            theta = Math.Min(Math.Max(theta, -HalfPi), HalfPi);
            UgpVector pc = Square(Math.Cos(theta)) * pb;
            double pcNorm = pc.Norm();
            if (pcNorm == 0.0)
            {
                return false;
            }
            double radius = Math.Tan(theta) * pcNorm;
            UgpVector c1, c2;
            OrthonormalBasis(pc / pcNorm, out c1, out c2);
            pd = m * pc;
            UgpVector e1 = m * (c1 * radius);
            UgpVector e2 = m * (c2 * radius);
            // the principal axes of the ellipse: the eigen decomposition of the 2x2 matrix of the products
            double q00 = e1.Dot(e1), q01 = e1.Dot(e2), q11 = e2.Dot(e2);
            double mean = 0.5 * (q00 + q11);
            double radiusOfEigen = Math.Sqrt(0.25 * (q00 - q11) * (q00 - q11) + q01 * q01);
            double lambda0 = mean - radiusOfEigen, lambda1 = mean + radiusOfEigen;
            double v00, v10, v01, v11;
            if (radiusOfEigen == 0.0)
            {
                v00 = 1; v10 = 0; v01 = 0; v11 = 1;
            }
            else
            {
                // the eigenvector of lambda0: (q01, lambda0 - q00) up to its length, the other is orthogonal
                double a = q01, b = lambda0 - q00;
                if (Math.Abs(a) + Math.Abs(b) == 0.0)
                {
                    a = 1;
                    b = 0;
                }
                double norm = Math.Sqrt(a * a + b * b);
                v00 = a / norm;
                v10 = b / norm;
                v01 = -v10;
                v11 = v00;
            }
            d1 = (e1 * v00 + e2 * v10).Normalized();
            d2 = (e1 * v01 + e2 * v11).Normalized();
            h1 = Math.Sqrt(Math.Max(lambda0, 0.0));
            h2 = Math.Sqrt(Math.Max(lambda1, 0.0));
            return double.IsFinite(h1) && h1 > 0.0 && double.IsFinite(h2) && h2 > 0.0 && d1.AllFinite() && d2.AllFinite();
        }

        // A point of the light for the shading point: the throughput weight (the emission over the density) and the direction and distance to it
        public UgpVector Sample(UgpVector shadePoint, double u0, double u1, out UgpVector wi, out double distance, out double pdf)
        {
            wi = UgpVector.Zero;
            distance = 0.0;
            pdf = 0.0;
            UgpVector local = rsInverse * (shadePoint - mu);
            UgpVector p, n;
            if (local.SquaredNorm() <= 1.0)
            {
                UgpVector onSphere = SampleUniformSphere(u0, u1);
                p = l * onSphere + mu;
                pdf = 1.0 / surfaceArea;
                n = (rsInverse.Transposed() * (rsInverse * onSphere)).Normalized();
            }
            else
            {
                UgpVector pd, d1, d2;
                double h1, h2;
                if (!EllipsoidToEllipse(mu - shadePoint, m, mInverse, out pd, out d1, out d2, out h1, out h2))
                {
                    return UgpVector.Zero;
                }
                double dx, dy;
                SampleDisk(u0, u1, out dx, out dy);
                p = d1 * (dx * h1) + d2 * (dy * h2) + pd + shadePoint;
                pdf = 1.0 / (Math.PI * h1 * h2);
                n = d1.Cross(d2);
            }
            wi = p - shadePoint;
            double distanceSquared = wi.SquaredNorm();
            if (distanceSquared == 0.0)
            {
                pdf = 0.0;
                return UgpVector.Zero;
            }
            distance = Math.Sqrt(distanceSquared);
            wi /= distance;
            double absDot = Math.Abs(n.Dot(wi));
            if (absDot == 0.0)
            {
                distance = 0.0;
                pdf = 0.0;
                return UgpVector.Zero;
            }
            pdf *= distanceSquared / absDot;
            // the distance is pushed back to before the ellipsoid, to avoid the self occlusion of the shadow ray
            const double shadowEpsilon = 1e-2;
            UgpVector qd = rsInverse * wi;
            UgpVector qf = rsInverse * (shadePoint - mu);
            double a = qd.Dot(qd);
            double b = -qd.Dot(qf);
            double c = qf.Dot(qf) - 1.0;
            if (!(a == 0.0 && b == 0.0))
            {
                if (a == 0.0)
                {
                    distance = Math.Max(0.5 * c / b - shadowEpsilon, 0.0);
                }
                else
                {
                    double discriminant = 1.0 - (qf + qd * (b / a)).SquaredNorm();
                    if (discriminant >= 0.0)
                    {
                        double sqrtAd = Math.Sqrt(a * discriminant);
                        double q = b < 0.0 ? b - sqrtAd : b + sqrtAd;
                        double t0 = q / a, t1 = c / q;
                        if (t0 > t1)
                        {
                            double swap = t0;
                            t0 = t1;
                            t1 = swap;
                        }
                        if (t0 > 0.0)
                        {
                            distance = Math.Max(t0 - shadowEpsilon, 0.0);
                        }
                        else if (t1 > 0.0)
                        {
                            distance = Math.Max(t1 - shadowEpsilon, 0.0);
                        }
                    }
                }
            }
            return Le / pdf;
        }

        // The density (of the direction) of the light for a direction that hits it, at the distance wi_dist
        public double Pdf(UgpVector shadePoint, UgpVector wi, double distance)
        {
            double pdf;
            UgpVector local = rsInverse * (shadePoint - mu);
            UgpVector n;
            if (local.SquaredNorm() <= 1.0)
            {
                pdf = 1.0 / surfaceArea;
                UgpVector p = shadePoint + wi * distance;
                UgpVector onSphere = rsInverse * (p - mu);
                n = (rsInverse.Transposed() * (rsInverse * onSphere)).Normalized();
            }
            else
            {
                UgpVector pd, d1, d2;
                double h1, h2;
                if (!EllipsoidToEllipse(mu - shadePoint, m, mInverse, out pd, out d1, out d2, out h1, out h2))
                {
                    return 0.0;
                }
                pdf = 1.0 / (Math.PI * h1 * h2);
                n = d1.Cross(d2);
                distance = pd.Dot(n) / wi.Dot(n);
            }
            double absDot = Math.Abs(n.Dot(wi));
            if (absDot == 0.0)
            {
                return 0.0;
            }
            return pdf * (distance * distance) / absDot;
        }

        public UgpVector Power()
        {
            return Le * (Math.PI * surfaceArea);
        }
    }
}
