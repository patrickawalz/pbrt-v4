// (not in pbrt-v4) oxidized.cs
//
// Metal with a film of its own oxide: the colours of tempered steel, of anodised titanium and niobium. The colour is the interference of the
// light that the top and the bottom of the oxide film reflect, so the material is the "thinfilm" material (a conductor substrate under an
// absorbing film, with the measured optical constants of the metal and the oxide), whose film thickness comes from the way the film grows:
//
//   Material "oxidized" "string metal" "steel" "float temperature" 260 "float time" 3600
//   Material "oxidized" "string metal" "titanium" "float voltage" 24
//   Material "oxidized" "string metal" "steel" "float thickness" 45
//
//   metal        "steel" (iron: the oxide is magnetite, "oxide" "hematite" for the red-brown of a rusted surface), "titanium" (titanium
//                dioxide), "niobium" (niobium pentoxide)
//   thickness    the thickness of the film in nanometres, a float texture; or
//   temperature  the temperature in degrees Celsius, a float texture (a heat gradient along a blade, a texture of the point), and
//   time         the time at that temperature in seconds (default 3600): the film of steel grows as the square root of the time (the
//                parabolic law of the growth of an oxide that the ions have to cross) and as exp (-Q / (2 R T)) with the temperature
//                (the rate of the diffusion): d = d230 sqrt (t / 3600 s) exp (B (1 / 503.15 K - 1 / T)). It is calibrated by one value
//                (d230 = "float thickness230", 20 nm: the pale straw of a steel tempered for an hour at 230 C) and the activation "float
//                activation" (B = Q / 2R = 3770 K, which makes the film of the blue 300 C about two and a half times that of the straw);
//                these two numbers are the ones to adjust to a steel and a surface. The colours are not put in: they follow from the
//                optical constants and the thickness (straw, brown, purple, blue, light blue as the film grows from 20 nm to 60 nm); or
//   voltage      the voltage of the anodising in volts, a float texture: the film of the titanium and of the niobium grows in proportion to
//                it, "float nmpervolt" (default 2 for titanium, 2.5 for niobium)
//   roughness, uroughness, vroughness, remaproughness, distribution, gamma, displacement, normalmap: as for "thinfilm"
//
// The optical constants are in oxidized_data.cs (refractiveindex.info, public domain).

using System;
using System.Collections.Generic;

namespace pbrt
{
    // The thickness of the film in nanometres from the temperature (degrees Celsius) of a tempered steel and the time
    public static class OxideGrowth
    {
        public const Float ReferenceTemperature = 503.15f;

        public static Float SteelThickness(Float celsius, Float seconds, Float thickness230, Float activation)
        {
            Float kelvin = celsius + 273.15f;
            if (!(kelvin > 0) || !(seconds > 0))
            {
                return 0;
            }
            return thickness230 * (Float)Math.Sqrt(seconds / 3600.0) * (Float)Math.Exp(activation * (1.0 / ReferenceTemperature - 1.0 / kelvin));
        }
    }

    // A float texture: the thickness of the film of a steel from the temperature that another float texture gives at the point
    public sealed unsafe class FloatOxideGrowthTexture : FloatTexture
    {
        public FloatOxideGrowthTexture(FloatTexture temperature, Float seconds, Float thickness230, Float activation)
        {
            this.temperature = temperature;
            this.seconds = seconds;
            this.thickness230 = thickness230;
            this.activation = activation;
        }

        public override Float Evaluate(TextureEvalContext ctx)
        {
            return OxideGrowth.SteelThickness(temperature.Evaluate(ctx), seconds, thickness230, activation);
        }

        public override Float MinValue()
        {
            return OxideGrowth.SteelThickness(temperature.MinValue(), seconds, thickness230, activation);
        }

        public override Float MaxValue()
        {
            return OxideGrowth.SteelThickness(temperature.MaxValue(), seconds, thickness230, activation);
        }

        public override string ToString() { return pbrt.StringPrintf("[ FloatOxideGrowthTexture seconds: %f ]", seconds); }

        private FloatTexture temperature;
        private Float seconds, thickness230, activation;
    }

    public static class OxidizedMaterial
    {
        public static PiecewiseLinearSpectrum Table(Float[] values)
        {
            Float[] lambdas = new Float[values.Length];
            for (int i = 0; i < values.Length; ++i)
            {
                lambdas[i] = OxidizedData.FirstWavelength + i * OxidizedData.WavelengthStep;
            }
            return new PiecewiseLinearSpectrum(lambdas, values);
        }

        public static ThinFilmMaterial Create(TextureParameterDictionary parameters, Image normalMap, FileLoc loc, Allocator alloc)
        {
            string metal = parameters.GetOneString("metal", "steel");
            string oxide = parameters.GetOneString("oxide", "");
            Float[] metalN, metalK, oxideN, oxideK;
            Float defaultNanometresPerVolt = 2f;
            if (metal == "steel" || metal == "iron")
            {
                metal = "steel";
                metalN = OxidizedData.IronN; metalK = OxidizedData.IronK;
                if (oxide == "hematite")
                {
                    oxideN = OxidizedData.HematiteN; oxideK = OxidizedData.HematiteK;
                }
                else if (oxide == "" || oxide == "magnetite")
                {
                    oxide = "magnetite";
                    oxideN = OxidizedData.MagnetiteN; oxideK = OxidizedData.MagnetiteK;
                }
                else
                {
                    pbrt.ErrorExit(loc, "oxidized: the oxide of steel is \"magnetite\" or \"hematite\".");
                    return null;
                }
            }
            else if (metal == "titanium")
            {
                metalN = OxidizedData.TitaniumN; metalK = OxidizedData.TitaniumK;
                oxideN = OxidizedData.TitaniumDioxideN; oxideK = OxidizedData.TitaniumDioxideK;
            }
            else if (metal == "niobium")
            {
                metalN = OxidizedData.NiobiumN; metalK = OxidizedData.NiobiumK;
                oxideN = OxidizedData.NiobiumPentoxideN; oxideK = OxidizedData.NiobiumPentoxideK;
                defaultNanometresPerVolt = 2.5f;
            }
            else
            {
                pbrt.ErrorExit(loc, "oxidized: \"metal\" is \"steel\", \"titanium\" or \"niobium\".");
                return null;
            }

            // The film: one layer of the oxide, of the thickness of one nanometre times the texture of the thickness
            ThinFilmLayers layers = new ThinFilmLayers();
            PiecewiseLinearSpectrum oxideIndex = Table(oxideN);
            layers.eta = new Float[] { oxideIndex.Evaluate(AbbeDispersionSpectrum.LambdaD) };
            layers.thickness = new Float[] { 1f };
            layers.spectra = new Spectrum[] { oxideIndex };
            layers.extinction = new Spectrum[] { Table(oxideK) };
            layers.repeat = 1;
            FloatTexture thickness = parameters.GetFloatTextureOrNull("thickness", alloc);
            FloatTexture temperature = parameters.GetFloatTextureOrNull("temperature", alloc);
            FloatTexture voltage = parameters.GetFloatTextureOrNull("voltage", alloc);
            if (thickness != null)
            {
                layers.thicknessScale = thickness;
            }
            else if (temperature != null)
            {
                if (metal != "steel")
                {
                    pbrt.ErrorExit(loc, "oxidized: \"temperature\" is for steel; titanium and niobium take a \"voltage\" or a \"thickness\".");
                }
                layers.thicknessScale = new FloatOxideGrowthTexture(temperature, parameters.GetOneFloat("time", 3600f),
                                                                    parameters.GetOneFloat("thickness230", 20f), parameters.GetOneFloat("activation", 3770f));
            }
            else if (voltage != null)
            {
                if (metal == "steel")
                {
                    pbrt.ErrorExit(loc, "oxidized: \"voltage\" is for titanium and niobium; steel takes a \"temperature\" or a \"thickness\".");
                }
                Float nanometresPerVolt = parameters.GetOneFloat("nmpervolt", defaultNanometresPerVolt);
                layers.thicknessScale = new FloatScaledTexture(voltage, new FloatConstantTexture(nanometresPerVolt));
            }
            else
            {
                layers.thicknessScale = new FloatConstantTexture(metal == "steel" ? 30f : 40f);
            }

            SpectrumTexture conductorEta = new SpectrumConstantTexture(Table(metalN));
            SpectrumTexture conductorK = new SpectrumConstantTexture(Table(metalK));
            FloatTexture displacement = parameters.GetFloatTextureOrNull("displacement", alloc);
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
            bool remapRoughness = parameters.GetOneBool("remaproughness", true);
            MicrofacetDistributionType distribution = MicrofacetDistribution.ParseType(parameters.GetOneString("distribution", "ggx"), loc);
            Float gamma = parameters.GetOneFloat("gamma", 2f);
            ThinFilmMaterial film = new ThinFilmMaterial(layers, new ConstantSpectrum(1.5f), conductorEta, conductorK, displacement, normalMap,
                                                         uRoughness, vRoughness, remapRoughness, distribution, gamma);
            film.blend = DistributionBlend.Parse(parameters, "", loc, alloc);
            return film;
        }
    }
}
