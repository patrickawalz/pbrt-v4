// (not in pbrt-v4) lightunits.cs
//
// The physical units of the lights, in the way of SuperLuxCore (power, efficiency, normalizebycolor, gain, temperature), read in one place for
// all the lights.
//
//   "float power"          The power of the light in watts. The luminous flux of the light is power x efficacy, in lumens. Without an
//                          "efficacy" the power is taken as lumens (efficacy 1), which is what "power" was in Magi before.
//   "float efficacy"       The luminous efficacy of the source in lumens per watt (SuperLuxCore calls it "efficiency", which is read as well, and
//                          its misspelling "efficency"). A power without an efficacy of its own is a power in lumens.
//   "bool normalizebycolor" With a power (or an illuminance) the colour of the light changes its hue and not its flux: the colour is divided by its luminance
//                          (default true, as in SuperLuxCore). Without a power the colour scales the emission, as in pbrt.
//   "float gain" or "rgb gain" A factor on the emission after the normalisation ("scale" does the same, the two multiply). An rgb gain tints
//                          the emission and scales it by its luminance.
//   "float temperature"    The light is a blackbody of this temperature in kelvin (tinted by the rgb colour of the light, if it has one). The
//                          emission is always normalised photometrically, which is what SuperLuxCore's "temperature.normalize" asks for.
//   "float illuminance"    (the lights at infinity) lux on a surface that faces the light; "float irradiance" the same in watts per square
//                          meter, times the efficacy.
//
// A light that is given a power emits exactly that luminous flux: the lights apply flux / k_e with the k_e of their shape.

using System;

namespace pbrt
{
    public struct LightEmission
    {
        // The spectrum of the emission, with the temperature and the tint of the gain applied
        public Spectrum spectrum;
        // The factor that makes the spectrum 1 nit (or 1 candela) times "scale" and "gain"
        public Float scale;
        // The luminous flux in lumens, -1 if the light has no power
        public Float luminousFlux;
    }

    public static class LightUnits
    {
        // The luminous efficacy in lumens per watt, -1 if none was given
        public static Float Efficacy(ParameterDictionary parameters)
        {
            Float efficacy = parameters.GetOneFloat("efficacy", -1);
            if (efficacy <= 0)
                efficacy = parameters.GetOneFloat("efficiency", -1);
            if (efficacy <= 0)
                efficacy = parameters.GetOneFloat("efficency", -1);
            return efficacy;
        }

        // The luminous flux of the light in lumens, -1 if it has no power
        // (`defaultPower` and `defaultEfficacy`, where they are not -1, are the power and the efficacy of a light that is not given them)
        public static Float LuminousFlux(ParameterDictionary parameters, Float defaultPower = -1, Float defaultEfficacy = -1)
        {
            Float power = parameters.GetOneFloat("power", defaultPower);
            Float efficacy = Efficacy(parameters);
            if (efficacy <= 0)
                efficacy = defaultEfficacy;
            if (!(power > 0))
                return -1;
            Float flux = power * (efficacy > 0 ? efficacy : 1);
            return float.IsInfinity(flux) || float.IsNaN(flux) ? -1 : flux;
        }

        // The illuminance in lux of a light at infinity, -1 if none was given
        public static Float Illuminance(ParameterDictionary parameters)
        {
            Float illuminance = parameters.GetOneFloat("illuminance", -1);
            Float irradiance = parameters.GetOneFloat("irradiance", -1);
            Float efficacy = Efficacy(parameters);
            if (illuminance > 0)
                return illuminance;
            if (irradiance > 0)
                return irradiance * (efficacy > 0 ? efficacy : 1);
            return -1;
        }

        private static readonly System.Collections.Generic.Dictionary<string, IesProfile> iesCache =
            new System.Collections.Generic.Dictionary<string, IesProfile>();

        // The profile of an IES file, read once for all the lights that use it; a file that cannot be used is an error of the scene, with
        // the reason
        public static IesProfile LoadIes(string filename, FileLoc loc)
        {
            string key;
            try
            {
                key = System.IO.Path.GetFullPath(filename) + "|" + System.IO.File.GetLastWriteTimeUtc(filename).Ticks;
            }
            catch (Exception)
            {
                key = filename;
            }
            lock (iesCache)
            {
                if (iesCache.TryGetValue(key, out IesProfile cached))
                    return cached;
                IesProfile profile = null;
                try
                {
                    profile = IesProfile.Load(filename);
                }
                catch (IesFormatException e)
                {
                    pbrt.ErrorExit(loc, e.Message);
                }
                if (!(profile.Flux > 0))
                    pbrt.Warning(loc, filename + ": the luminaire emits no light.");
                iesCache[key] = profile;
                return profile;
            }
        }

        // The luminance of a spectrum with its colour, in the units of SpectrumToPhotometric (that one leaves out the colour of an rgb spectrum)
        public static Float FullPhotometric(Spectrum s)
        {
            return pbrt.InnerProduct(Spectra.Y(), s);
        }

        // The emission of a light from its parameters: the spectrum under `name` ("I" or "L"), the temperature, the gain, the scale and the
        // normalisation. `defaultSpectrum` is the spectrum of a light that has none.
        public static LightEmission Read(ParameterDictionary parameters, string name, Spectrum defaultSpectrum, RGBColorSpace colorSpace,
                                         Allocator alloc, Float defaultPower = -1, Float defaultEfficacy = -1)
        {
            LightEmission emission = default;
            Spectrum spectrum = parameters.GetOneSpectrum(name, defaultSpectrum, SpectrumType.Illuminant, alloc);
            Float scale = parameters.GetOneFloat("scale", 1);

            // The temperature: the spectrum of a blackbody (Planck's law) times the rgb colour of the light, as a LuxRender blackbody texture: its
            // largest value in 380 to 720 nm is one (luxtemperature.cs) and nothing else normalises it, so that a light without a power has the
            // luminance of that spectrum, 683 times its product with the CIE y. A light with a power or an illuminance divides out the luminance
            // of the whole spectrum below, as LuxRender does with the spectrum of its area lights. "temperature.normalize" true is
            // SuperLuxCore's division of the unnormalised light by 89159.6
            Float temperature = parameters.GetOneFloat("temperature", -1);
            bool temperatureNormalizeIfAbsentTrue = parameters.GetOneBool("temperature.normalize", true);
            bool temperatureNormalizeIfAbsentFalse = parameters.GetOneBool("temperature.normalize", false);
            bool temperatureNormalizeWritten = temperatureNormalizeIfAbsentTrue == temperatureNormalizeIfAbsentFalse;
            bool temperatureNormalize = temperatureNormalizeWritten && temperatureNormalizeIfAbsentTrue;
            Float temperatureScale = 1;
            if (temperature > 0)
            {
                pstd.optional<RGB> rgb = parameters.GetOneRGB(name);
                RGB tint = rgb ? rgb.value() : new RGB(1, 1, 1);
                Spectrum blackbody = new BlackbodySpectrum(temperature);
                spectrum = new ProductSpectrum(new RGBUnboundedSpectrum(colorSpace, tint), blackbody);
                temperatureScale = (Float)(LuxBlackbody.WindowPeakFactor(temperature) * (temperatureNormalize ? 1 / LuxBlackbody.NormalizedMaximum : 1));
            }
            // (SuperLuxCore's "gain.normalize" divides the colour by its luminance where the light has no power)
            bool gainNormalizeIfAbsentTrue = parameters.GetOneBool("gain.normalize", true);
            bool gainNormalizeIfAbsentFalse = parameters.GetOneBool("gain.normalize", false);
            bool gainNormalize = gainNormalizeIfAbsentTrue == gainNormalizeIfAbsentFalse && gainNormalizeIfAbsentTrue;

            Float flux = LuminousFlux(parameters, defaultPower, defaultEfficacy);
            bool normaliseByColor = parameters.GetOneBool("normalizebycolor", true);

            // The normalisation to one nit
            // (a light with an image has no spectrum of its own: the image is in the colour space and is lit by its illuminant)
            Spectrum photometricSpectrum = spectrum != null ? spectrum : colorSpace.illuminant;
            Float photometric = pbrt.SpectrumToPhotometric(photometricSpectrum);
            // (a power or an illuminance is a target: the colour of the light then changes its hue and not the target)
            bool targeted = flux > 0 || Illuminance(parameters) > 0;
            if ((targeted && normaliseByColor) || (!targeted && gainNormalize && spectrum != null))
            {
                Float full = FullPhotometric(photometricSpectrum);
                if (full > 0)
                    photometric = full;
                else
                    flux = -1;
            }
            // (a temperature without a target keeps the luminance of its spectrum: its scale is the 683 lm/W of LuxRender's Y())
            if (temperature > 0 && !targeted)
                scale *= temperatureScale * 683;
            else
                scale /= photometric;

            // The gain: a number, or a colour that tints the light and scales it by its luminance
            Float gain = parameters.GetOneFloat("gain", float.NaN);
            if (float.IsNaN(gain))
            {
                Spectrum gainSpectrum = parameters.GetOneSpectrum("gain", null, SpectrumType.Unbounded, alloc);
                if (gainSpectrum != null && spectrum == null)
                {
                    // (an image keeps its colours: the gain scales it by the luminance of the colour of the gain)
                    gain = FullPhotometric(new ProductSpectrum(colorSpace.illuminant, gainSpectrum)) / FullPhotometric(colorSpace.illuminant);
                }
                else if (gainSpectrum != null)
                {
                    spectrum = new ProductSpectrum(spectrum, gainSpectrum);
                    // (the product has the luminance of the colour of the gain; the photometric factor above is the one of the light alone,
                    //  and the colour of the gain is a luminance that the light is given: a gain of 2 2 2 is a gain of 2)
                    gain = 1;
                }
                else
                {
                    gain = 1;
                }
            }
            scale *= gain;

            emission.spectrum = spectrum;
            emission.scale = scale;
            emission.luminousFlux = flux;
            return emission;
        }
    }
}
