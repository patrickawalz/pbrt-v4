// (not in pbrt-v4) luxdisney.cs
//
// The disney material of SuperLuxCore (src/slg/materials/disney.cpp, "Physically Based Shading at Disney", SIGGRAPH 2012, with the
// additions of the fork): the diffuse and the subsurface fake of Burley, the anisotropic GTR2 specular lobe with the tinted
// Schlick Fresnel, the GTR1 clearcoat, the sheen (the Schlick one or, with "sheenroughness", the Charlie sheen of Estevez and
// Kulla), a thin film on the specular lobe ("filmamount", "filmthickness", "filmior"), the multiple scattering compensation of
// Turquin ("multibounce") and an integrated dielectric transmission lobe ("transmission", "transmissionroughness", "ior") with the
// dispersion of Cauchy ("cauchyb") or of Sellmeier ("sellmeier" with a glass name or "sellmeierb" and "sellmeierc"). The lobes are
// sampled with the ratios of ComputeRatio() and the density of a direction is the mixture of them.
//
// LuxCore returns f cos(light) from Evaluate(); f here is without the cosine, the light direction being wi in the radiance mode
// and wo in the importance one (where LuxCore's fromLight is set), so that the transport of the two modes is the adjoint pair.
// The exterior index is 1. With the dispersion on and the transmission lobe present the secondary wavelengths end at the
// material, as pbrt-v4's dielectric does, and the index of the hero wavelength drives the refraction.
//
// Scattering is depolarising: the lobes are a mix of models that have no Mueller matrix.
//
//   MakeNamedMaterial "m" "string type" "disney" "rgb basecolor" [.8 .2 .1] "float roughness" 0.3 "float metallic" 0 ...

using System;
using System.Collections.Generic;

namespace pbrt
{
    // LuxDispersion Definition: Dispersion of material.h. Cauchy's equation n = A + B / l^2 (l in um, A the index of the material)
    // or Sellmeier's n^2 = 1 + sum B_i l^2 / (l^2 - C_i)
    public struct LuxDispersion
    {
        public bool sellmeier;
        public Float cauchyB;
        public Float b0, b1, b2, c0, c1, c2;

        public bool Active() { return sellmeier || cauchyB > 0f; }

        public Float IOR(Float wavelength, Float baseIOR)
        {
            if (sellmeier)
            {
                Float l2 = (wavelength * 1e-3f) * (wavelength * 1e-3f);
                Float n2 = 1f;
                n2 += b0 * l2 / Denominator(l2 - c0);
                n2 += b1 * l2 / Denominator(l2 - c1);
                n2 += b2 * l2 / Denominator(l2 - c2);
                return MathF.Sqrt(Math.Max(n2, 1f));
            }
            Float um = wavelength / 1000f;
            return baseIOR + cauchyB / (um * um);
        }

        // (the sign of l2 - C is kept: the infrared resonance terms are negative at visible wavelengths)
        private static Float Denominator(Float d)
        {
            if (MathF.Abs(d) > 1e-9f)
            {
                return d;
            }
            return d < 0f ? -1e-9f : 1e-9f;
        }

        // The glass presets of the parser: the B1 B2 B3 and the C1 C2 C3 of the Schott catalogue and the references of LuxCore
        public static bool Preset(string name, out Float[] b, out Float[] c)
        {
            switch (name)
            {
                case "N-BK7":
                    b = new Float[] { 1.03961212f, 0.231792344f, 1.01046945f };
                    c = new Float[] { 0.00600069867f, 0.0200179144f, 103.560653f };
                    return true;
                case "N-SF6":
                    b = new Float[] { 1.72448482f, 0.390104889f, 1.04572858f };
                    c = new Float[] { 0.0134871947f, 0.0569318095f, 118.557185f };
                    return true;
                case "N-SF10":
                    b = new Float[] { 1.61625977f, 0.259229334f, 1.07762317f };
                    c = new Float[] { 0.0127534559f, 0.0581983954f, 116.607680f };
                    return true;
                case "F2":
                    b = new Float[] { 1.34533359f, 0.209073176f, 0.937357162f };
                    c = new Float[] { 0.00997743871f, 0.0470450767f, 111.886764f };
                    return true;
                case "fusedsilica":
                    b = new Float[] { 0.6961663f, 0.4079426f, 0.8974794f };
                    c = new Float[] { 0.004679148f, 0.013512063f, 97.9340025f };
                    return true;
                case "diamond":
                    b = new Float[] { 0.3306f, 4.3356f, 0f };
                    c = new Float[] { 0.030625f, 0.011236f, 1f };
                    return true;
                case "water":
                    b = new Float[] { 0.5684027565f, 0.1726177391f, 0.1130748688f };
                    c = new Float[] { 0.0051018297f, 0.0182115394f, 10.69792721f };
                    return true;
            }
            b = null;
            c = null;
            return false;
        }
    }

    // LuxThinFilm Definition: CalcFilmColor of thinfilmcoating.cpp, the colour of the interference of a film of the thickness (nm)
    // and the index, summed over 34 wavelengths of the reduced CIE tables and taken to RGB by the colour system of LuxCore
    // (the primaries .63 .34, .31 .595, .155 .07 and the white 1/3 1/3) with the constraint of the gamut
    public static class LuxThinFilm
    {
        private const int WavelengthCount = 34;
        private const int MinWavelength = 380;
        private const int MaxWavelength = 720;
        private const Float YSum = 10.683556556701660f;

        // The primaries of the colour system, for the constraint of the gamut
        private const Float xRed = .63f, yRed = .34f, xGreen = .31f, yGreen = .595f, xBlue = .155f, yBlue = .07f;

        // The matrix XYZ to RGB of that colour system (ColorSystem::ColorSystem of luxrays)
        private static readonly Float[,] XYZToRGB = new Float[,]
        {
            { 2.86870759f, -1.423544264f, -0.445163326f },
            { -1.132582322f, 2.095320624f, 0.037261698f },
            { 0.061924148f, -0.216627384f, 1.154703235f },
        };

        private static readonly Float[] CieX = new Float[]
        {
            0.001231153961271f, 0.003753236029297f, 0.012869009748101f, 0.038468241691589f, 0.120767198503017f, 0.271807909011841f,
            0.346129596233368f, 0.339094102382660f, 0.297257900238037f, 0.206811502575874f, 0.104297898709774f, 0.036412831395864f,
            0.006296345964074f, 0.006982080172747f, 0.055378608405590f, 0.153854206204414f, 0.277101695537567f, 0.418311506509781f,
            0.577821493148804f, 0.745518803596497f, 0.902318120002747f, 1.018006443977356f, 1.062909603118896f, 1.013047695159912f,
            0.872919976711273f, 0.663810372352600f, 0.466193914413452f, 0.298001110553741f, 0.174832299351692f, 0.093330606818199f,
            0.049818608909845f, 0.024452749639750f, 0.012129199691117f, 0.006195407826453f,
        };

        private static readonly Float[] CieY = new Float[]
        {
            0.000035215209209f, 0.000106136103568f, 0.000357266690116f, 0.001069879974239f, 0.003526400076225f, 0.010664430446923f,
            0.021718239411712f, 0.036225710064173f, 0.057458721101284f, 0.087232798337936f, 0.133452802896500f, 0.199417993426323f,
            0.308578014373779f, 0.482939511537552f, 0.690842390060425f, 0.849491596221924f, 0.947225213050842f, 0.992811620235443f,
            0.996898710727692f, 0.958134889602661f, 0.879781603813171f, 0.769154727458954f, 0.643844783306122f, 0.515632271766663f,
            0.393032014369965f, 0.275624513626099f, 0.182974398136139f, 0.112769097089767f, 0.064769759774208f, 0.034200478345156f,
            0.018120689317584f, 0.008846157230437f, 0.004380074795336f, 0.002237275009975f,
        };

        private static readonly Float[] CieZ = new Float[]
        {
            0.005802907049656f, 0.017730150371790f, 0.060998030006886f, 0.183256804943085f, 0.579530298709869f, 1.323929548263550f,
            1.730382084846497f, 1.775867104530334f, 1.688737154006958f, 1.338736176490784f, 0.856619298458099f, 0.491967290639877f,
            0.286168605089188f, 0.168560802936554f, 0.083845309913158f, 0.044898588210344f, 0.021989250555634f, 0.009529305621982f,
            0.004202399868518f, 0.002196799963713f, 0.001683066948317f, 0.001146667054854f, 0.000842560024466f, 0.000383466685889f,
            0.000202186696697f, 0.000056933331507f, 0.000021813330022f, 0.000001333332989f, 0.000000000000000f, 0.000000000000000f,
            0.000000000000000f, 0.000000000000000f, 0.000000000000000f, 0.000000000000000f,
        };

        private static RGB ToRGB(Float x, Float y, Float z)
        {
            return new RGB(XYZToRGB[0, 0] * x + XYZToRGB[0, 1] * y + XYZToRGB[0, 2] * z,
                           XYZToRGB[1, 0] * x + XYZToRGB[1, 1] * y + XYZToRGB[1, 2] * z,
                           XYZToRGB[2, 0] * x + XYZToRGB[2, 1] * y + XYZToRGB[2, 2] * z);
        }

        // ColorSystem::Constrain: a colour with a negative primary is desaturated to the closest point of the gamut
        private static RGB ToRGBConstrained(Float x, Float y, Float z)
        {
            RGB rgb = ToRGB(x, y, z);
            if (!(rgb.r < 0f || rgb.g < 0f || rgb.b < 0f))
            {
                return rgb;
            }
            Float luminance = y;
            if (!(luminance > 0f))
            {
                return new RGB(0f, 0f, 0f);
            }
            Float sum = x + y + z;
            Float xComp = x / sum;
            Float yComp = y / sum;

            Float aBR = (yRed - yBlue) / (xRed - xBlue);
            Float bBR = yBlue - (aBR * xBlue);
            Float aBG = (yGreen - yBlue) / (xGreen - xBlue);
            Float bBG = yBlue - (aBG * xBlue);
            Float aGR = (yRed - yGreen) / (xRed - xGreen);
            Float bGR = yGreen - (aGR * xGreen);

            if (yComp < (aBR * xComp + bBR))
            {
                Float aOrtho = -1f / aBR;
                Float bOrtho = -aOrtho * xComp + yComp;
                xComp = (bOrtho - bBR) / (aBR - aOrtho);
                yComp = aBR * xComp + bBR;
                if (xComp < xBlue)
                {
                    xComp = xBlue;
                    yComp = yBlue;
                }
                else if (xComp > xRed)
                {
                    xComp = xRed;
                    yComp = yRed;
                }
            }
            else if (yComp > (aBG * xComp + bBG))
            {
                Float aOrtho = -1f / aBG;
                Float bOrtho = -aOrtho * xComp + yComp;
                xComp = (bOrtho - bBG) / (aBG - aOrtho);
                yComp = aBG * xComp + bBG;
                if (xComp < xBlue)
                {
                    xComp = xBlue;
                    yComp = yBlue;
                }
                else if (xComp > xGreen)
                {
                    xComp = xGreen;
                    yComp = yGreen;
                }
            }
            else if (yComp > (aGR * xComp + bGR))
            {
                Float aOrtho = -1f / aGR;
                Float bOrtho = -aOrtho * xComp + yComp;
                xComp = (bOrtho - bGR) / (aGR - aOrtho);
                yComp = aGR * xComp + bGR;
                if (xComp < xGreen)
                {
                    xComp = xGreen;
                    yComp = yGreen;
                }
                else if (xComp > xRed)
                {
                    xComp = xRed;
                    yComp = yRed;
                }
            }
            return ToRGB((xComp * luminance) / yComp, luminance, (1f - xComp - yComp) * luminance / yComp);
        }

        public static RGB CalcFilmColor(Vector3f localFixedDir, Float filmThickness, Float filmIOR)
        {
            // (prevents the wrong values of a ratio between the index and the thickness that is too high)
            if (filmThickness * (filmIOR - .4f) > 2000f)
            {
                return new RGB(.5f, .5f, .5f);
            }
            Float sin2Theta = Math.Max(0f, 1f - localFixedDir.z * localFixedDir.z);
            Float s = MathF.Sqrt(Math.Max(0f, filmIOR * filmIOR - sin2Theta));
            Float x = 0f, y = 0f, z = 0f;
            int step = (MaxWavelength - MinWavelength) / (WavelengthCount - 1);
            for (int i = 0; i < WavelengthCount; ++i)
            {
                int wavelength = step * i + MinWavelength;
                Float pd = (4f * MathF.PI * filmThickness / (Float)wavelength) * s + MathF.PI;
                Float cosPd = MathF.Cos(pd);
                Float intensity = cosPd * cosPd;
                x += intensity * CieX[i];
                y += intensity * CieY[i];
                z += intensity * CieZ[i];
            }
            return ToRGBConstrained(x / YSum, y / YSum, z / YSum);
        }
    }

    // LuxDisneyBxDF Definition
    public sealed unsafe class LuxDisneyBxDF : BxDF
    {
        // LuxDisneyBxDF Public Methods
        public LuxDisneyBxDF() { }

        public LuxDisneyBxDF(SampledWavelengths lambda, SampledSpectrum color, Float luminance, Float subsurface, Float roughness, Float metallic, Float specular,
                             Float specularTint, Float clearcoat, Float clearcoatGloss, Float anisotropic, Float sheen, Float sheenTint,
                             Float sheenRoughness, Float filmAmount, Float filmThickness, Float filmIor, Float transmission,
                             Float transmissionRoughness, Float ior, LuxDispersion dispersion, bool multibounce)
        {
            this.lambda = lambda;
            this.color = color;
            this.luminance = luminance;
            this.subsurface = subsurface;
            this.roughness = roughness;
            this.metallic = metallic;
            this.specular = specular;
            this.specularTint = specularTint;
            this.clearcoat = clearcoat;
            this.clearcoatGloss = clearcoatGloss;
            this.anisotropic = anisotropic;
            this.sheen = sheen;
            this.sheenTint = sheenTint;
            this.sheenRoughness = sheenRoughness;
            this.filmAmount = filmAmount;
            this.filmThickness = filmThickness;
            this.filmIor = filmIor;
            this.transmission = transmission;
            this.transmissionRoughness = transmissionRoughness;
            this.ior = ior;
            this.dispersion = dispersion;
            this.multibounce = multibounce;
            ComputeRatio(metallic, clearcoat, transmission, out ratioGlossy, out ratioDiffuse, out ratioClearcoat, out ratioTransmit);
        }

        public override BxDFFlags Flags()
        {
            BxDFFlags flags = BxDFFlags.GlossyReflection;
            if (transmission * (1f - metallic) > 0f)
            {
                flags |= BxDFFlags.GlossyTransmission;
            }
            return flags;
        }

        // ---- LuxCore's DisneyEvaluate(), DisneyPdf() and Sample(), with the light and the eye direction of LuxCore ----

        private const Float CosineEpsilon = 1e-4f;
        private const Float Exterior = 1f;

        private static Float Schlick_Weight(Float cosi)
        {
            Float m = 1f - cosi;
            return MathF.Pow(m, 5f);
        }

        private static Float Lerp(Float t, Float a, Float b)
        {
            return (1f - t) * a + t * b;
        }

        private static SampledSpectrum Lerp(Float t, SampledSpectrum a, SampledSpectrum b)
        {
            return (1f - t) * a + t * b;
        }

        private static void ComputeRatio(Float metallic, Float clearcoat, Float transmission, out Float ratioGlossy, out Float ratioDiffuse,
                                         out Float ratioClearcoat, out Float ratioTransmit)
        {
            Float metallicBRDF = metallic;
            Float dielectricBRDF = 1f - metallic;
            Float specularWeight = metallicBRDF + dielectricBRDF;
            Float transmitWeight = dielectricBRDF * transmission;
            Float diffuseWeight = dielectricBRDF * (1f - transmission);
            Float clearcoatWeight = clearcoat;
            Float norm = 1f / (specularWeight + diffuseWeight + clearcoatWeight + transmitWeight);
            ratioGlossy = specularWeight * norm;
            ratioDiffuse = diffuseWeight * norm;
            ratioClearcoat = clearcoatWeight * norm;
            ratioTransmit = transmitWeight * norm;
        }

        // The tint of the colour: the colour over its luminance of the weights 0.3 0.6 1.0 of LuxCore on its red, green and blue channels (the
        // luminance is that of the reflectance at 610, 545 and 465 nm, which is how the channels of the colour are read here)
        private SampledSpectrum CalculateTint(SampledSpectrum colorValue)
        {
            return luminance > 0f ? colorValue * (1f / luminance) : new SampledSpectrum(1f);
        }

        private static Float GTR1(Float NdotH, Float a)
        {
            if (a >= 1f)
            {
                return pbrt.InvPi;
            }
            Float a2 = a * a;
            Float t = 1f + (a2 - 1f) * (NdotH * NdotH);
            return (a2 - 1f) / (MathF.PI * MathF.Log(a2) * t);
        }

        private static Float GTR2_Aniso(Float NdotH, Float HdotX, Float HdotY, Float ax, Float ay)
        {
            Float a = HdotX / ax;
            Float b = HdotY / ay;
            Float s = a * a + b * b + NdotH * NdotH;
            return 1f / (MathF.PI * ax * ay * s * s);
        }

        private static Float SmithG_GGX_Aniso(Float NdotV, Float VdotX, Float VdotY, Float ax, Float ay)
        {
            Float a = VdotX * ax;
            Float b = VdotY * ay;
            return 1f / (NdotV + MathF.Sqrt(a * a + b * b + NdotV * NdotV));
        }

        private static Float SmithG_GGX(Float NdotV, Float alphaG)
        {
            Float a = alphaG * alphaG;
            Float b = NdotV * NdotV;
            return 1f / (MathF.Abs(NdotV) + Math.Max(MathF.Sqrt(a + b - a * b), 0.0001f));
        }

        private static void Anisotropic_Params(Float anisotropic, Float roughness, out Float ax, out Float ay)
        {
            Float aspect = MathF.Sqrt(1f - 0.9f * anisotropic);
            ax = Math.Max(0.001f, roughness * roughness / aspect);
            ay = Math.Max(0.001f, roughness * roughness * aspect);
        }

        // The Schlick distribution of LuxCore without its anisotropy (the transmission lobe has none): D, the masking, the density of
        // the half vector (D cos) and its sampling
        private static Float SchlickZ(Float alpha, Float cosNH)
        {
            if (alpha > 0f)
            {
                Float cosNH2 = cosNH * cosNH;
                Float d = cosNH2 * alpha + (1f - cosNH2);
                return (alpha / d) / d;
            }
            return 0f;
        }

        private static Float SchlickD(Float alpha, Vector3f wh)
        {
            return SchlickZ(alpha, MathF.Abs(wh.z)) * pbrt.InvPi;
        }

        private static Float SchlickG1(Float alpha, Float cosTheta)
        {
            return cosTheta / (cosTheta * (1f - alpha) + alpha);
        }

        private static Float SchlickG(Float alpha, Vector3f wi, Vector3f wo)
        {
            return SchlickG1(alpha, MathF.Abs(wo.z)) * SchlickG1(alpha, MathF.Abs(wi.z));
        }

        private static Float SchlickPdf(Float alpha, Vector3f wh)
        {
            return SchlickD(alpha, wh) * MathF.Abs(wh.z);
        }

        private static Vector3f SchlickSampleH(Float alpha, Float u0, Float u1)
        {
            Float cos2Theta = u0 / (alpha * (1f - u0) + u0);
            Float cosTheta = MathF.Sqrt(cos2Theta);
            Float sinTheta = MathF.Sqrt(Math.Max(0f, 1f - cos2Theta));
            Float phi = 2f * MathF.PI * u1;
            return new Vector3f(sinTheta * MathF.Cos(phi), sinTheta * MathF.Sin(phi), cosTheta);
        }

        // The refractive index of the lobe at the wavelength of the path (the hero one)
        private Float HeroIOR()
        {
            return dispersion.Active() ? dispersion.IOR(lambda[0], ior) : ior;
        }

        // DispersiveFresnelR: the dielectric Fresnel of the transmission lobe, each wavelength with its index
        private SampledSpectrum DispersiveFresnelR(Float cosTheta)
        {
            SampledSpectrum F = new SampledSpectrum(0f);
            for (int i = 0; i < pbrt.NSpectrumSamples; ++i)
            {
                Float n = dispersion.Active() ? dispersion.IOR(lambda[i], ior) : ior;
                F[i] = CauchyEvaluate(n / Exterior, cosTheta);
            }
            return F;
        }

        private static Float CauchyEvaluate(Float eta, Float cosi)
        {
            bool entering = cosi > 0f;
            Float eta2 = eta * eta;
            Float sint2 = (entering ? 1f / eta2 : eta2) * Math.Max(0f, 1f - cosi * cosi);
            if (sint2 >= 1f)
            {
                return 1f;
            }
            Float cosAbs = MathF.Abs(cosi);
            Float cost = MathF.Sqrt(Math.Max(0f, 1f - sint2));
            Float e = entering ? eta : (1f / eta);
            Float rParl = e * cosAbs;
            rParl = (cost - rParl) / (cost + rParl);
            Float rPerp = e * cost;
            rPerp = (cosAbs - rPerp) / (cosAbs + rPerp);
            return (rParl * rParl + rPerp * rPerp) * .5f;
        }

        private SampledSpectrum DisneyDiffuse(Float NdotL, Float NdotV, Float LdotH)
        {
            Float FL = Schlick_Weight(NdotL);
            Float FV = Schlick_Weight(NdotV);
            Float Fd90 = 0.5f + 2f * (LdotH * LdotH) * (roughness * roughness);
            Float Fd = Lerp(FL, 1f, Fd90) * Lerp(FV, 1f, Fd90);
            return pbrt.InvPi * Fd * color;
        }

        private SampledSpectrum DisneySubsurface(Float NdotL, Float NdotV, Float LdotH)
        {
            Float FL = Schlick_Weight(NdotL);
            Float FV = Schlick_Weight(NdotV);
            Float Fss90 = LdotH * LdotH * roughness;
            Float Fss = Lerp(FL, 1f, Fss90) * Lerp(FV, 1f, Fss90);
            Float ss = 1.25f * (Fss * (1f / (NdotL + NdotV) - 0.5f) + 0.5f);
            return pbrt.InvPi * ss * color;
        }

        private SampledSpectrum SpecularColor()
        {
            SampledSpectrum Ctint = CalculateTint(color);
            SampledSpectrum CSpecTint = specular * 0.08f * Lerp(specularTint, new SampledSpectrum(1f), Ctint);
            return Lerp(metallic, CSpecTint, color);
        }

        private SampledSpectrum DisneyMetallic(Float NdotL, Float NdotV, Float NdotH, Float LdotH, Vector3f wi, Vector3f wo, Vector3f H)
        {
            SampledSpectrum Cspec0 = SpecularColor();
            Float ax, ay;
            Anisotropic_Params(anisotropic, roughness, out ax, out ay);
            Float Ds = GTR2_Aniso(NdotH, H.x, H.y, ax, ay);
            Float FH = Schlick_Weight(LdotH);
            SampledSpectrum Fs = Lerp(FH, Cspec0, new SampledSpectrum(1f));
            Float Gl = SmithG_GGX_Aniso(NdotL, wi.x, wi.y, ax, ay);
            Float Gv = SmithG_GGX_Aniso(NdotV, wo.x, wo.y, ax, ay);
            Float Gs = Gl * Gv;
            return Gs * Fs * Ds;
        }

        private static Float DisneyClearCoat(Float clearcoatAmount, Float gloss, Float NdotL, Float NdotV, Float NdotH, Float LdotH)
        {
            Float g = Lerp(gloss, 0.1f, 0.001f);
            Float Dr = GTR1(MathF.Abs(NdotH), g);
            Float FH = Schlick_Weight(LdotH);
            Float Fr = Lerp(FH, 0.04f, 1f);
            Float Gr = SmithG_GGX(NdotL, 0.25f) * SmithG_GGX(NdotV, 0.25f);
            return clearcoatAmount * Fr * Gr * Dr;
        }

        private SampledSpectrum DisneySheen(Vector3f wo, Vector3f wi, Float LdotH)
        {
            SampledSpectrum Ctint = CalculateTint(color);
            SampledSpectrum Csheen = Lerp(sheenTint, new SampledSpectrum(1f), Ctint);
            if (sheenRoughness >= 0f)
            {
                // The Charlie sheen of Estevez and Kulla, D V with F = 1
                Float eval = LuxCharlie.Eval(wo, wi, sheenRoughness);
                return pbrt.Clamp(eval * sheen * Csheen, 0f, 4f);
            }
            Float FH = Schlick_Weight(LdotH);
            return pbrt.Clamp(FH * sheen * Csheen, 0f, 1f);
        }

        // DisneyEvaluate(): f cos(light), the directions those of LuxCore (the light and the eye one)
        private SampledSpectrum Evaluate(Vector3f lightDir, Vector3f eyeDir)
        {
            Vector3f wo = pbrt.Normalize(eyeDir);
            Vector3f wi = pbrt.Normalize(lightDir);
            Float NdotL = MathF.Abs(wi.z);
            Float NdotV = MathF.Abs(wo.z);
            if (NdotL < CosineEpsilon || NdotV < CosineEpsilon)
            {
                return new SampledSpectrum(0f);
            }

            Float transmitWeight = transmission * (1f - metallic);
            if (wi.z * wo.z < 0f)
            {
                if (transmitWeight <= 0f)
                {
                    return new SampledSpectrum(0f);
                }
                Vector3f wh;
                Float eta, lengthSquared;
                if (!TransmissionHalfVector(wi, wo, out wh, out eta, out lengthSquared))
                {
                    return new SampledSpectrum(0f);
                }
                Float alpha = Math.Max(transmissionRoughness * transmissionRoughness, 1e-6f);
                Float cosThetaI = MathF.Abs(wo.z);
                Float cosThetaIH = MathF.Abs(pbrt.Dot(wo, wh));
                Float cosThetaOH = pbrt.Dot(wi, wh);
                Float D = SchlickD(alpha, wh);
                Float G = SchlickG(alpha, wi, wo);
                SampledSpectrum F = DispersiveFresnelR(cosThetaOH);
                SampledSpectrum f = (MathF.Abs(cosThetaOH) * cosThetaIH * D * G / (cosThetaI * lengthSquared)) * color *
                                    (new SampledSpectrum(1f) - F) * transmitWeight;
                return f * NdotL;
            }

            Vector3f H = pbrt.Normalize(wo + wi);
            Float NdotH = MathF.Abs(H.z);
            Float LdotH = pbrt.Dot(wi, H);
            SampledSpectrum diffuseEval = DisneyDiffuse(NdotL, NdotV, LdotH);
            SampledSpectrum subsurfaceEval = DisneySubsurface(NdotL, NdotV, LdotH);
            SampledSpectrum metallicEval = DisneyMetallic(NdotL, NdotV, NdotH, LdotH, wi, wo, H);
            if (multibounce)
            {
                // GTR2 is the GGX distribution, so the compensation of Turquin applies; the Fresnel has the endpoints Cspec0 and 1
                SampledSpectrum Cspec0 = SpecularColor();
                Float alphaGgx = Math.Max(roughness * roughness, 1e-4f);
                Float ess = LuxGgx.Ess(NdotV, alphaGgx);
                if (ess > 1e-4f)
                {
                    SampledSpectrum Favg = LuxGgx.FresnelAverage(Cspec0, new SampledSpectrum(1f));
                    metallicEval *= new SampledSpectrum(1f) + Favg * ((1f - ess) / ess);
                }
            }
            if (filmThickness > 0f)
            {
                RGB filmRgb = LuxThinFilm.CalcFilmColor(wo, filmThickness, filmIor);
                SampledSpectrum filmColor = new RGBUnboundedSpectrum(RGBColorSpace.sRGB, filmRgb).Sample(lambda);
                SampledSpectrum metallicWithFilmColor = metallicEval * filmColor;
                metallicEval = Lerp(filmAmount, metallicEval, metallicWithFilmColor);
            }
            SampledSpectrum clearCoatEval = new SampledSpectrum(DisneyClearCoat(clearcoat, clearcoatGloss, NdotL, NdotV, NdotH, LdotH));
            SampledSpectrum glossyEval = metallicEval + clearCoatEval;
            SampledSpectrum sheenEval = DisneySheen(wo, wi, LdotH);
            SampledSpectrum total = (Lerp(subsurface, diffuseEval, subsurfaceEval) + sheenEval) * ((1f - metallic) * (1f - transmission)) + glossyEval;
            return total * NdotL;
        }

        // The densities of DisneyPdf(), direct: the density of the sampled direction given the fixed one
        private Float Pdf(Vector3f lightDir, Vector3f eyeDir, bool fromLight)
        {
            if (lightDir.z * eyeDir.z <= 0f)
            {
                Float transmitPdf = 0f;
                if (ratioTransmit > 0f)
                {
                    transmitPdf = TransmissionPdf(lightDir, eyeDir, fromLight);
                }
                return ratioTransmit * transmitPdf;
            }
            Vector3f fixedDir = fromLight ? lightDir : eyeDir;
            Vector3f sampledDir = fromLight ? eyeDir : lightDir;

            Float diffusePdf = MathF.Abs(sampledDir.z) * pbrt.InvPi;

            Vector3f wh = pbrt.Normalize(eyeDir + lightDir);
            Float metallicPdf = 0f;
            {
                Float ax, ay;
                Anisotropic_Params(anisotropic, roughness, out ax, out ay);
                Float denom = wh.x * wh.x / (ax * ax) + wh.y * wh.y / (ay * ay) + wh.z * wh.z;
                if (denom != 0f)
                {
                    Float NdotH = MathF.Abs(wh.z);
                    Float pdfDistribution = NdotH / (MathF.PI * ax * ay * denom * denom);
                    metallicPdf = pdfDistribution / (4f * pbrt.Dot(fixedDir, wh));
                }
            }

            Float clearcoatPdf;
            {
                Float NdotH = MathF.Abs(wh.z);
                Float Dr = GTR1(NdotH, Lerp(clearcoatGloss, 0.1f, 0.001f));
                clearcoatPdf = Dr * NdotH / (4f * pbrt.Dot(fixedDir, wh));
            }
            return ratioDiffuse * diffusePdf + ratioGlossy * metallicPdf + ratioClearcoat * clearcoatPdf;
        }

        // The microfacet normal of a transmission pair of directions, in the upper hemisphere, the ratio of the indices and the squared
        // length of the generalised half vector. Both directions have to be on the side of the facet that they are on of the surface (the
        // visibility of Walter et al.): LuxCore flips the half vector to the upper hemisphere with no such test, so that a facet
        // that faces away is counted for the pairs of directions that its flipped one makes too, and its sampling reaches only one of them. With
        // the test the evaluation and the density are those of the sampling.
        private bool TransmissionHalfVector(Vector3f lightDir, Vector3f eyeDir, out Vector3f wh, out Float eta, out Float lengthSquared)
        {
            Float ntEff = HeroIOR();
            Float ntc = ntEff / Exterior;
            bool entering = lightDir.z > 0f;
            eta = entering ? (Exterior / ntEff) : ntc;
            wh = eta * lightDir + eyeDir;
            lengthSquared = pbrt.LengthSquared(wh);
            if (!(lengthSquared > 0f))
            {
                return false;
            }
            wh /= MathF.Sqrt(lengthSquared);
            if (wh.z < 0f)
            {
                wh = -wh;
            }
            if (pbrt.Dot(lightDir, wh) * lightDir.z <= 0f || pbrt.Dot(eyeDir, wh) * eyeDir.z <= 0f)
            {
                return false;
            }
            return true;
        }

        private Float TransmissionPdf(Vector3f lightDir, Vector3f eyeDir, bool fromLight)
        {
            Vector3f wh;
            Float eta, lengthSquared;
            if (!TransmissionHalfVector(lightDir, eyeDir, out wh, out eta, out lengthSquared))
            {
                return 0f;
            }
            Float alpha = Math.Max(transmissionRoughness * transmissionRoughness, 1e-6f);
            Float cosThetaIH = MathF.Abs(pbrt.Dot(eyeDir, wh));
            Float cosThetaOH = pbrt.Dot(lightDir, wh);
            Float specPdf = SchlickPdf(alpha, wh);
            return specPdf * (fromLight ? cosThetaIH : (MathF.Abs(cosThetaOH) * eta * eta)) / lengthSquared;
        }

        // ---- BxDF ----

        public override SampledSpectrum f(Vector3f wo, Vector3f wi, TransportMode mode)
        {
            bool fromLight = mode == TransportMode.Importance;
            Vector3f lightDir = fromLight ? wo : wi;
            Vector3f eyeDir = fromLight ? wi : wo;
            if (MathF.Abs(lightDir.z) < CosineEpsilon)
            {
                return new SampledSpectrum(0f);
            }
            return Evaluate(lightDir, eyeDir) / MathF.Abs(lightDir.z);
        }

        public override Float PDF(Vector3f wo, Vector3f wi, TransportMode mode, BxDFReflTransFlags sampleFlags)
        {
            bool fromLight = mode == TransportMode.Importance;
            Vector3f lightDir = fromLight ? wo : wi;
            Vector3f eyeDir = fromLight ? wi : wo;
            Float pdf = Pdf(lightDir, eyeDir, fromLight);
            return pdf > 0f ? pdf : 0f;
        }

        public override pstd.optional<BSDFSample> Sample_f(Vector3f wo, Float uc, Point2f u, TransportMode mode, BxDFReflTransFlags sampleFlags)
        {
            bool fromLight = mode == TransportMode.Importance;
            Vector3f wi;
            bool sampledTransmit = false;
            if (uc <= ratioGlossy)
            {
                wi = MetallicSample(wo, u.x, u.y);
            }
            else if (uc > ratioGlossy && uc <= ratioGlossy + ratioClearcoat)
            {
                wi = ClearcoatSample(wo, u.x, u.y);
            }
            else if (uc > ratioGlossy + ratioClearcoat && uc <= ratioGlossy + ratioClearcoat + ratioDiffuse)
            {
                wi = (wo.z > 0f ? 1f : (wo.z < 0f ? -1f : 0f)) * SampleCosineHemisphere(u);
            }
            else if (uc > ratioGlossy + ratioClearcoat + ratioDiffuse && uc <= ratioGlossy + ratioClearcoat + ratioDiffuse + ratioTransmit)
            {
                // The transmission lobe: the microfacet normal of the transmission roughness and the refraction of wo about it
                Float ntEff = HeroIOR();
                Float ntc = ntEff / Exterior;
                Float alpha = Math.Max(transmissionRoughness * transmissionRoughness, 1e-6f);
                Vector3f wh = SchlickSampleH(alpha, u.x, u.y);
                if (wh.z < 0f)
                {
                    wh = -wh;
                }
                Float cosThetaOH = pbrt.Dot(wo, wh);
                bool entering = wo.z > 0f;
                Float eta = entering ? (Exterior / ntEff) : ntc;
                Float sinThetaIH2 = eta * eta * Math.Max(0f, 1f - cosThetaOH * cosThetaOH);
                if (sinThetaIH2 >= 1f)
                {
                    return default;
                }
                Float cosThetaIH = MathF.Sqrt(1f - sinThetaIH2);
                if (entering)
                {
                    cosThetaIH = -cosThetaIH;
                }
                Float length = eta * cosThetaOH + cosThetaIH;
                wi = length * wh - eta * wo;
                sampledTransmit = true;
            }
            else
            {
                return default;
            }

            Vector3f lightDir = fromLight ? wo : wi;
            Vector3f eyeDir = fromLight ? wi : wo;
            // (a direction that the refraction of a rough lobe leaves on the side of wo is dropped, as the evaluation has no transmission there
            // and the density of PDF() is that of the reflection lobes only: LuxCore evaluates it as a reflection, which the density of the
            // transmission lobe does not match)
            if (sampledTransmit ? lightDir.z * eyeDir.z >= 0f : lightDir.z * eyeDir.z <= 0f)
            {
                return default;
            }
            if (MathF.Abs(lightDir.z) < CosineEpsilon || MathF.Abs(eyeDir.z) < CosineEpsilon)
            {
                return default;
            }
            Float pdf = Pdf(lightDir, eyeDir, fromLight);
            if (!(pdf > 0f))
            {
                return default;
            }
            SampledSpectrum value = Evaluate(lightDir, eyeDir) / MathF.Abs(lightDir.z);
            BxDFFlags flags = wo.z * wi.z < 0f ? BxDFFlags.GlossyTransmission : BxDFFlags.GlossyReflection;
            return new BSDFSample(value, wi, pdf, flags);
        }

        private Vector3f MetallicSample(Vector3f wo, Float u0, Float u1)
        {
            Float ax, ay;
            Anisotropic_Params(anisotropic, roughness, out ax, out ay);
            Float phi = MathF.Atan(ay / ax * MathF.Tan(2f * MathF.PI * u1 + 0.5f * MathF.PI));
            if (u1 > 0.5f)
            {
                phi += MathF.PI;
            }
            Float sinPhi = MathF.Sin(phi), cosPhi = MathF.Cos(phi);
            Float ax2 = ax * ax, ay2 = ay * ay;
            Float alpha2 = 1f / (cosPhi * cosPhi / ax2 + sinPhi * sinPhi / ay2);
            Float tanTheta2 = alpha2 * u0 / (1f - u0);
            Float cosTheta = 1f / MathF.Sqrt(1f + tanTheta2);
            Float sinTheta = MathF.Sqrt(Math.Max(0f, 1f - cosTheta * cosTheta));
            Vector3f wh = new Vector3f(sinTheta * cosPhi, sinTheta * sinPhi, cosTheta);
            // (on a back face wh goes into the hemisphere of wo, as the sampling of the clearcoat does)
            if (wo.z * wh.z <= 0f)
            {
                wh = -wh;
            }
            return pbrt.Normalize(2f * pbrt.Dot(wh, wo) * wh - wo);
        }

        private Vector3f ClearcoatSample(Vector3f wo, Float u0, Float u1)
        {
            Float gloss = Lerp(clearcoatGloss, 0.1f, 0.001f);
            Float alpha2 = gloss * gloss;
            Float cosTheta = MathF.Sqrt(Math.Max(0.0001f, (1f - MathF.Pow(alpha2, 1f - u0)) / (1f - alpha2)));
            Float sinTheta = MathF.Sqrt(Math.Max(0.0001f, 1f - cosTheta * cosTheta));
            Float phi = 2f * MathF.PI * u1;
            Vector3f wh = new Vector3f(sinTheta * MathF.Cos(phi), sinTheta * MathF.Sin(phi), cosTheta);
            if (wo.z * wh.z <= 0f)
            {
                wh = -wh;
            }
            return pbrt.Normalize(2f * pbrt.Dot(wh, wo) * wh - wo);
        }

        public static string Name() { return "LuxDisneyBxDF"; }

        public override void Regularize() { }

        public override string ToString()
        {
            return StringPrintf("[ LuxDisneyBxDF color: %s metallic: %f roughness: %f transmission: %f ]", color, metallic, roughness, transmission);
        }

        // LuxDisneyBxDF Private Members
        private SampledWavelengths lambda;
        private SampledSpectrum color;
        private Float luminance;
        private Float subsurface, roughness, metallic, specular, specularTint, clearcoat, clearcoatGloss, anisotropic, sheen, sheenTint, sheenRoughness;
        private Float filmAmount, filmThickness, filmIor, transmission, transmissionRoughness, ior;
        private LuxDispersion dispersion;
        private bool multibounce;
        private Float ratioGlossy, ratioDiffuse, ratioClearcoat, ratioTransmit;
    }

    // LuxDisneyMaterial Definition: the disney material of LuxCore
    public sealed unsafe class LuxDisneyMaterial : LuxMaterial
    {
        // LuxDisneyMaterial Public Methods
        public LuxDisneyMaterial(SpectrumTexture basecolor, FloatTexture subsurface, FloatTexture roughness, FloatTexture metallic,
                                 FloatTexture specular, FloatTexture specularTint, FloatTexture clearcoat, FloatTexture clearcoatGloss,
                                 FloatTexture anisotropic, FloatTexture sheen, FloatTexture sheenTint, FloatTexture sheenRoughness,
                                 FloatTexture filmAmount, FloatTexture filmThickness, FloatTexture filmIor, FloatTexture transmission,
                                 FloatTexture transmissionRoughness, FloatTexture ior, FloatTexture cauchyB, LuxDispersion sellmeier,
                                 bool multibounce, FloatTexture displacement, Image normalMap)
            : base(displacement, normalMap)
        {
            this.basecolor = basecolor;
            this.subsurface = subsurface;
            this.roughness = roughness;
            this.metallic = metallic;
            this.specular = specular;
            this.specularTint = specularTint;
            this.clearcoat = clearcoat;
            this.clearcoatGloss = clearcoatGloss;
            this.anisotropic = anisotropic;
            this.sheen = sheen;
            this.sheenTint = sheenTint;
            this.sheenRoughness = sheenRoughness;
            this.filmAmount = filmAmount;
            this.filmThickness = filmThickness;
            this.filmIor = filmIor;
            this.transmission = transmission;
            this.transmissionRoughness = transmissionRoughness;
            this.ior = ior;
            this.cauchyB = cauchyB;
            this.sellmeier = sellmeier;
            this.multibounce = multibounce;
        }

        public static string Name() { return "LuxDisneyMaterial"; }

        public override bool CanEvaluateTextures<TextureEvaluator>(TextureEvaluator texEval)
        {
            List<FloatTexture> floats = new List<FloatTexture> { subsurface, roughness, metallic, specular, specularTint, clearcoat, clearcoatGloss,
                                                                 anisotropic, sheen, sheenTint, transmission, ior };
            AddIfPresent(floats, sheenRoughness);
            AddIfPresent(floats, filmAmount);
            AddIfPresent(floats, filmThickness);
            AddIfPresent(floats, filmIor);
            AddIfPresent(floats, transmissionRoughness);
            AddIfPresent(floats, cauchyB);
            return texEval.CanEvaluate(floats.ToArray(), new SpectrumTexture[] { basecolor });
        }

        private static void AddIfPresent(List<FloatTexture> list, FloatTexture texture)
        {
            if (texture != null)
            {
                list.Add(texture);
            }
        }

        public LuxDisneyBxDF GetBxDF<TextureEvaluator>(TextureEvaluator texEval, MaterialEvalContext ctx, ref SampledWavelengths lambda)
            where TextureEvaluator : ITextureEvaluator
        {
            SampledSpectrum color = pbrt.Clamp(texEval.Apply(basecolor, ctx, lambda), 0f, 1f);
            Float[] proxyLambda = new Float[pbrt.NSpectrumSamples];
            Float[] proxyPdf = new Float[pbrt.NSpectrumSamples];
            for (int i = 0; i < pbrt.NSpectrumSamples; ++i)
            {
                proxyLambda[i] = i % 3 == 0 ? 610f : (i % 3 == 1 ? 545f : 465f);
                proxyPdf[i] = 1f;
            }
            SampledSpectrum proxy = pbrt.Clamp(texEval.Apply(basecolor, ctx, SampledWavelengths.FromSamples(proxyLambda, proxyPdf)), 0f, 1f);
            Float luminance = proxy[0] * 0.3f + proxy[1] * 0.6f + proxy[2] * 1f;
            Float roughnessValue = pbrt.Clamp(texEval.Apply(roughness, ctx), 0f, 1f);
            Float metallicValue = pbrt.Clamp(texEval.Apply(metallic, ctx), 0f, 1f);
            Float transmissionValue = pbrt.Clamp(texEval.Apply(transmission, ctx), 0f, 1f);
            Float transmissionRoughnessValue = transmissionRoughness != null ? pbrt.Clamp(texEval.Apply(transmissionRoughness, ctx), 0f, 1f)
                                                                             : roughnessValue;
            Float filmThicknessValue = filmThickness != null ? texEval.Apply(filmThickness, ctx) : 0f;
            Float filmIorValue = (filmThicknessValue > 0f && filmIor != null) ? texEval.Apply(filmIor, ctx) : 1f;
            LuxDispersion dispersion = sellmeier;
            if (!dispersion.sellmeier && cauchyB != null)
            {
                dispersion.cauchyB = texEval.Apply(cauchyB, ctx);
            }
            // The refraction with a dispersion follows the hero wavelength
            if (dispersion.Active() && transmissionValue * (1f - metallicValue) > 0f)
            {
                lambda.TerminateSecondary();
            }
            return new LuxDisneyBxDF(lambda, color, luminance, pbrt.Clamp(texEval.Apply(subsurface, ctx), 0f, 1f), roughnessValue, metallicValue,
                                     pbrt.Clamp(texEval.Apply(specular, ctx), 0f, 1f), pbrt.Clamp(texEval.Apply(specularTint, ctx), 0f, 1f),
                                     pbrt.Clamp(texEval.Apply(clearcoat, ctx), 0f, 1f), pbrt.Clamp(texEval.Apply(clearcoatGloss, ctx), 0f, 1f),
                                     pbrt.Clamp(texEval.Apply(anisotropic, ctx), 0f, 1f), texEval.Apply(sheen, ctx),
                                     pbrt.Clamp(texEval.Apply(sheenTint, ctx), 0f, 1f),
                                     sheenRoughness != null ? pbrt.Clamp(texEval.Apply(sheenRoughness, ctx), 0f, 1f) : -1f,
                                     filmAmount != null ? pbrt.Clamp(texEval.Apply(filmAmount, ctx), 0f, 1f) : 1f, filmThicknessValue,
                                     filmIorValue, transmissionValue, transmissionRoughnessValue, texEval.Apply(ior, ctx), dispersion, multibounce);
        }

        public override BSDF GetBSDF<TextureEvaluator>(TextureEvaluator texEval, MaterialEvalContext ctx, ref SampledWavelengths lambda,
                                                       ScratchBuffer buf)
        {
            LuxDisneyBxDF bxdf = GetBxDF(texEval, ctx, ref lambda);
            return new BSDF(ctx.n, ctx.ns, ctx.dpdus, buf.Alloc(bxdf));
        }

        public override string ToString()
        {
            return pbrt.StringPrintf("[ LuxDisneyMaterial displacement: %s ]", displacement);
        }

        // The parameters of LuxCore: basecolor (.5), subsurface, roughness, metallic, specular, speculartint, clearcoat, clearcoatgloss,
        // anisotropic, sheen, sheentint (all 0), sheenroughness (off when absent), the film (filmamount 1, filmthickness 0, filmior 1.5),
        // transmission (0), transmissionroughness (the roughness when absent), ior (1.5), cauchyb, "sellmeier" (a glass name) or
        // sellmeierb and sellmeierc (three floats each), multibounce
        public static LuxDisneyMaterial Create(TextureParameterDictionary parameters, Image normalMap, FileLoc loc, Allocator alloc)
        {
            LuxDispersion sellmeier = new LuxDispersion();
            string preset = parameters.GetOneString("sellmeier", "");
            if (preset.Length > 0)
            {
                Float[] b, c;
                if (!LuxDispersion.Preset(preset, out b, out c))
                {
                    pbrt.ErrorExit(loc, pbrt.StringPrintf("%s: unknown Sellmeier glass preset", preset));
                }
                sellmeier = FromCoefficients(b, c);
            }
            else
            {
                List<Float> sb = parameters.GetFloatArray("sellmeierb");
                List<Float> sc = parameters.GetFloatArray("sellmeierc");
                if (sb.Count == 3 && sc.Count == 3)
                {
                    sellmeier = FromCoefficients(sb.ToArray(), sc.ToArray());
                }
            }
            return new LuxDisneyMaterial(SpectrumParameter(parameters, "basecolor", 0.5f, alloc),
                                         parameters.GetFloatTexture("subsurface", 0f, alloc), parameters.GetFloatTexture("roughness", 0f, alloc),
                                         parameters.GetFloatTexture("metallic", 0f, alloc), parameters.GetFloatTexture("specular", 0f, alloc),
                                         parameters.GetFloatTexture("speculartint", 0f, alloc), parameters.GetFloatTexture("clearcoat", 0f, alloc),
                                         parameters.GetFloatTexture("clearcoatgloss", 0f, alloc), parameters.GetFloatTexture("anisotropic", 0f, alloc),
                                         parameters.GetFloatTexture("sheen", 0f, alloc), parameters.GetFloatTexture("sheentint", 0f, alloc),
                                         parameters.GetFloatTextureOrNull("sheenroughness", alloc),
                                         parameters.GetFloatTextureOrNull("filmamount", alloc),
                                         parameters.GetFloatTextureOrNull("filmthickness", alloc),
                                         parameters.GetFloatTextureOrNull("filmior", alloc), parameters.GetFloatTexture("transmission", 0f, alloc),
                                         parameters.GetFloatTextureOrNull("transmissionroughness", alloc), parameters.GetFloatTexture("ior", 1.5f, alloc),
                                         parameters.GetFloatTextureOrNull("cauchyb", alloc), sellmeier, parameters.GetOneBool("multibounce", false),
                                         parameters.GetFloatTextureOrNull("displacement", alloc), normalMap);
        }

        private static LuxDispersion FromCoefficients(Float[] b, Float[] c)
        {
            LuxDispersion result = new LuxDispersion();
            result.b0 = b[0];
            result.b1 = b[1];
            result.b2 = b[2];
            result.c0 = c[0];
            result.c1 = c[1];
            result.c2 = c[2];
            // (a negative B1 marks the Sellmeier equation as inactive)
            result.sellmeier = b[0] >= 0f;
            return result;
        }

        // LuxDisneyMaterial Private Data
        private SpectrumTexture basecolor;
        private FloatTexture subsurface, roughness, metallic, specular, specularTint, clearcoat, clearcoatGloss, anisotropic, sheen, sheenTint,
                             sheenRoughness, filmAmount, filmThickness, filmIor, transmission, transmissionRoughness, ior, cauchyB;
        private LuxDispersion sellmeier;
        private bool multibounce;
    }
}
