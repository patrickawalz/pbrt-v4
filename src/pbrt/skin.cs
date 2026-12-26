// (not in pbrt-v4) skin.cs
//
// Material "skin": layered skin from its chromophores. A thin oily film (sebum) over the stratum corneum, an epidermis that absorbs with melanin, a dermis that absorbs
// with the haemoglobin of its blood (oxygenated and deoxygenated: the oxygenation is a parameter), and a diffuse base (fat and bone) below. The layers are those of the
// `layered` material (layerstack.cs: the stack of interfaces and media in one random walk, with the polarisation of the events), and what this file adds is
// the absorption spectra: it computes them from the amounts of melanin and blood.
//
//   Material "skin" "float melanin" 0.03 "float blood" 0.03 "float oxygenation" 0.7 "float oiliness" 0.5
//
//   "float melanin"           (0.03) the volume fraction of melanosomes in the epidermis: 0.01-0.03 light skin, 0.11-0.16 tanned, 0.18-0.43 dark (Jacques)
//   "float blood"             (0.03) the volume fraction of blood in the dermis (0.002-0.07)
//   "float oxygenation"       (0.7)  the share of the haemoglobin that carries oxygen: 1 arterial, 0.6-0.7 skin, 0 deoxygenated
//   "float hemoglobin"        (150)  haemoglobin in the blood, g/L
//   "float epidermis"         (0.1)  thickness of the epidermis, mm
//   "float dermis"            (4)    thickness of the dermis, mm
//   "float scattering"        (3.2)  reduced scattering coefficient of the epidermis and the dermis, 1/mm (isotropic scattering of that coefficient, the similarity relation)
//   "float oiliness"          (0)    0: dry skin; above 0 a film of sebum on the surface, 0.01 mm thick, whose roughness falls from the skin's to "oilroughness" as it rises to 1
//   "float roughness"         (0.35) the roughness (alpha) of the surface of the stratum corneum
//   "float oilroughness"      (0.12) the roughness of the film at oiliness 1
//   "spectrum base"           (0.5)  the albedo of the base under the dermis
//   "float skineta"           (1.4)  the index of the stratum corneum and the epidermis; the dermis is 1.39 and the sebum 1.46
//   "integer maxdepth", "integer nsamples" as `layered`
//
// Absorption in 1/cm (Jacques, "Optical properties of biological tissues: a review", 2013, and Skin Optics, OMLC), lambda in nm:
//   melanin       6.6e11 lambda^-3.33
//   baseline      0.244 + 85.3 exp (-(lambda - 154) / 66.2)           the skin without blood and melanin
//   blood         2.303 (g/L) / 64500 (S eps_HbO2 + (1 - S) eps_Hb)    eps in 1/(cm M), Prahl's table (omlc.org/spectra/hemoglobin)
//   epidermis     melanin fraction * melanin + (1 - fraction) baseline
//   dermis        blood fraction * blood + (1 - fraction) baseline
// The tables of haemoglobin are at 4 nm over the bands of the Soret peak (400-460 nm) and the Q bands (500-620 nm) and at 20 nm elsewhere.
//
// What this leaves out: the scattering is the same at every wavelength (the coefficient of the layer is one number in the walk; the dermis scatters about 1.6 times more at
// 450 nm than at 650 nm), the surface is flat in its texture (no pores, no hair), and there is no blood vessel structure, no fat layer of a thickness (a diffuse base),
// no water or lipid bands (the baseline holds them), and the constants are those for Caucasian skin from the cited tables.

using System;
using System.Collections.Generic;

namespace pbrt
{
    using static pbrt;

    public static class SkinData
    {
        // wavelength nm, HbO2 and Hb molar extinction in 1/(cm M)
        private static readonly double[] table = new double[]
        {
            360, 94744, 134940, 380, 109564, 145232,
            400, 266232, 223296, 404, 308716, 253368, 408, 422320, 287356, 412, 500200, 321344, 416, 521880, 363848, 420, 480360, 407560,
            424, 376236, 461200, 428, 283112, 500840, 432, 214120, 552160, 436, 132820, 547040, 440, 102580, 413280, 444, 81444, 282724,
            448, 67044, 173320, 452, 58864, 62640, 456, 49496, 30698.8, 460, 44480, 23388.8, 480, 26629.2, 14550,
            500, 20932.8, 20862, 504, 20418, 22803.6, 508, 19996, 24745.2, 512, 20150.4, 26936.8, 516, 21001.6, 29263.2, 520, 24202.4, 31589.6,
            524, 29269.2, 34397.6, 528, 35990, 37490, 532, 43876, 40584, 536, 49752, 43592, 540, 53236, 46592, 544, 52096, 49708,
            548, 46660, 52496, 552, 39675.2, 54080, 556, 34476.8, 54540, 560, 32613.2, 53788, 564, 33915.6, 50572, 568, 40172, 46948,
            572, 49172, 43340, 576, 55540, 40092, 580, 50104, 37020, 584, 34639.6, 34332.8, 588, 19763.2, 31075.2, 592, 10468.4, 25470,
            596, 5683.6, 19800, 600, 3200, 14677.2, 604, 2128, 12567.6, 608, 1647.6, 10477.6, 612, 1364.4, 8591.2, 616, 1110, 7344.8,
            620, 942, 6509.6, 640, 442, 4345.2, 660, 319.6, 3226.56, 680, 277.6, 2407.92, 700, 290, 1794.28, 720, 348, 1325.88,
            740, 446, 1115.88, 760, 586, 1548.52, 780, 710, 1075.44, 800, 816, 761.72
        };

        // The molar extinction of oxygenated (column 0) or deoxygenated (column 1) haemoglobin at a wavelength, linear between the table's rows and held beyond them
        public static double Extinction(double wavelength, int column)
        {
            int rows = table.Length / 3;
            if (wavelength <= table[0])
            {
                return table[1 + column];
            }
            for (int i = 0; i + 1 < rows; ++i)
            {
                double a = table[3 * i], b = table[3 * (i + 1)];
                if (wavelength <= b)
                {
                    double t = (wavelength - a) / (b - a);
                    return (1 - t) * table[3 * i + 1 + column] + t * table[3 * (i + 1) + 1 + column];
                }
            }
            return table[3 * (rows - 1) + 1 + column];
        }

        // Absorption of the blood in 1/cm, for the oxygenation S and the haemoglobin concentration in g/L
        public static double Blood(double wavelength, double oxygenation, double concentration)
        {
            return 2.303 * concentration / 64500 * (oxygenation * Extinction(wavelength, 0) + (1 - oxygenation) * Extinction(wavelength, 1));
        }

        public static double Melanin(double wavelength)
        {
            return 6.6e11 * Math.Pow(wavelength, -3.33);
        }

        public static double Baseline(double wavelength)
        {
            return 0.244 + 85.3 * Math.Exp(-(wavelength - 154) / 66.2);
        }

        // 1/mm
        public static double Epidermis(double wavelength, double melanin)
        {
            return (melanin * Melanin(wavelength) + (1 - melanin) * Baseline(wavelength)) / 10;
        }

        public static double Dermis(double wavelength, double blood, double oxygenation, double concentration)
        {
            return (blood * Blood(wavelength, oxygenation, concentration) + (1 - blood) * Baseline(wavelength)) / 10;
        }

        public static Spectrum Make(Func<double, double> coefficient, Allocator alloc)
        {
            List<Float> samples = new List<Float>();
            for (double wavelength = 360; wavelength <= 830; wavelength += 5)
            {
                samples.Add((Float)wavelength);
                samples.Add((Float)coefficient(wavelength));
            }
            return PiecewiseLinearSpectrum.FromInterleaved(samples.ToArray(), false, alloc);
        }
    }

    public static class SkinMaterial
    {
        public static Material Create(TextureParameterDictionary parameters, Image normalMap, FileLoc loc, Allocator alloc)
        {
            double melanin = Clamp(parameters.GetOneFloat("melanin", 0.03f), 0, 0.5f);
            double blood = Clamp(parameters.GetOneFloat("blood", 0.03f), 0, 0.2f);
            double oxygenation = Clamp(parameters.GetOneFloat("oxygenation", 0.7f), 0, 1);
            double concentration = parameters.GetOneFloat("hemoglobin", 150f);
            Float epidermis = parameters.GetOneFloat("epidermis", 0.1f), dermis = parameters.GetOneFloat("dermis", 4f);
            Float scattering = parameters.GetOneFloat("scattering", 3.2f);
            Float oiliness = Clamp(parameters.GetOneFloat("oiliness", 0f), 0, 1);
            Float roughness = parameters.GetOneFloat("roughness", 0.35f), oilRoughness = parameters.GetOneFloat("oilroughness", 0.12f);
            Float skinEta = parameters.GetOneFloat("skineta", 1.4f);
            Spectrum baseAlbedo = parameters.GetOneSpectrum("base", null, SpectrumType.Albedo, alloc);
            SpectrumTexture reflectance = new SpectrumConstantTexture(baseAlbedo != null ? baseAlbedo : new ConstantSpectrum(0.5f));
            bool oily = oiliness > 0;
            List<string> kinds = new List<string>();
            List<Spectrum> eta = new List<Spectrum>();
            List<FloatTexture> alpha = new List<FloatTexture>(), thickness = new List<FloatTexture>(), sigma = new List<FloatTexture>(), g = new List<FloatTexture>();
            List<SpectrumTexture> absorption = new List<SpectrumTexture>(), albedo = new List<SpectrumTexture>();
            SpectrumTexture none = new SpectrumConstantTexture(new ConstantSpectrum(0f)), white = new SpectrumConstantTexture(new ConstantSpectrum(1f));
            if (oily)
            {
                // the film of sebum: a rough dielectric over a clear layer
                kinds.Add("dielectric");
                eta.Add(new ConstantSpectrum(1.46f));
                alpha.Add(new FloatConstantTexture(Lerp(oiliness, roughness, oilRoughness)));
                thickness.Add(new FloatConstantTexture(0.01f));
                sigma.Add(new FloatConstantTexture(0));
                g.Add(new FloatConstantTexture(0));
                absorption.Add(none);
                albedo.Add(white);
            }
            // the stratum corneum and the epidermis
            kinds.Add("dielectric");
            eta.Add(new ConstantSpectrum(skinEta));
            alpha.Add(new FloatConstantTexture(roughness));
            thickness.Add(new FloatConstantTexture(epidermis));
            sigma.Add(new FloatConstantTexture(scattering));
            g.Add(new FloatConstantTexture(0));
            absorption.Add(new SpectrumConstantTexture(SkinData.Make((double wavelength) => SkinData.Epidermis(wavelength, melanin), alloc)));
            albedo.Add(white);
            // the boundary of the dermis (almost no step of the index) and the dermis
            kinds.Add("dielectric");
            eta.Add(new ConstantSpectrum(1.39f));
            alpha.Add(new FloatConstantTexture(0));
            thickness.Add(new FloatConstantTexture(dermis));
            sigma.Add(new FloatConstantTexture(scattering));
            g.Add(new FloatConstantTexture(0));
            absorption.Add(new SpectrumConstantTexture(SkinData.Make((double wavelength) => SkinData.Dermis(wavelength, blood, oxygenation, concentration), alloc)));
            albedo.Add(white);
            // the base
            kinds.Add("diffuse");
            eta.Add(new ConstantSpectrum(1f));
            alpha.Add(new FloatConstantTexture(0));
            LayeredMaterial material = new LayeredMaterial(kinds.ToArray(), eta.ToArray(), alpha.ToArray(), false, false, reflectance, false,
                                                           GetNamedSpectrum("metal-Cu-eta"), GetNamedSpectrum("metal-Cu-k"), thickness.ToArray(), absorption.ToArray(),
                                                           sigma.ToArray(), albedo.ToArray(), g.ToArray(), parameters.GetOneInt("maxdepth", 256), parameters.GetOneInt("nsamples", 1),
                                                           parameters.GetFloatTextureOrNull("displacement", alloc), normalMap);
            return material;
        }
    }
}
