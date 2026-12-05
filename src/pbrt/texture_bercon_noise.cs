// (not in pbrt-v4) texture_bercon_noise.cs
//
// The Noise map of BerconMaps (see berconnoise.cs): any of Perlin, simplex and Worley noise, in 2, 3 or 4 dimensions, summed by one of
// seven fractals, with a threshold, and a footprint that fades the noise away where a pixel covers all of its detail.
//
//     Texture "grain" "float" "bercon_noise" "string noise" "simplex3d" "string fractal" "fbm" "float levels" 5 "float size" 0.4
//     Texture "stone" "spectrum" "bercon_noise" "string noise" "worley" "float f1" -1 "float f2" 1 "float spread" 1.5
//                                               "spectrum tex1" [ .2 .2 .22 ] "spectrum tex2" [ .8 .78 .7 ]
//
//     noise          perlin2d, perlin3d (the default), perlin4d, simplex2d, simplex3d, simplex4d or worley; the 2D noises
//                    are of x and y, and the 4D of x, y, z and "phase"
//     fractal        none (the default), fractal, turbulence, fbm, fbmturbulence, hetero, hybrid or ridged
//     levels         the octaves, 3 by default; a part of an octave counts for its part
//     h, lacunarity, offset, gain    of the fractals: 0.5, 2, 0, 5
//     phase          the fourth coordinate of the 4D noises, 0
//     size           the size of the noise in texture space, 1 by default: a point is divided by it
//     low, high      the noise from "low" to "high" is stretched to 0 to 1, as the noise in Max does; 0 and 1 are no change
//     filter         true by default: the noise fades away to 0.5 as the footprint of the pixel grows to the size of its detail
//     coordinates    xyz (the default), radial (the distance from the z axis, so rings) or spherical (the distance from the origin, so shells)
//     worleydistance linear (the default), square, manhattan, chebychev, minkowskihalf or minkowskifour
//     f1 to f4       the weights of the 4 nearest points of Worley noise, 1 0 0 0 (so the distance to the nearest)
//     spread         the weighted distances are divided by it, then stretched from 0 to 2, to -1 to 1; 3 by default
//     tex1, tex2     what the noise 0 and 1 are, black and white by default: a spectrum for the spectrum texture, a float for the float
//
// The float texture is the noise itself when tex1 and tex2 are not given.
//
//     NoiseSettings              the parameters that both textures read, and the noise at a point
//     FloatBerconNoiseTexture    Texture "name" "float" "bercon_noise"
//     SpectrumBerconNoiseTexture Texture "name" "spectrum" "bercon_noise"

using System;

namespace pbrt
{
    using static pbrt;

    // NoiseSettings Definition
    public sealed unsafe class NoiseSettings
    {
        // How the coordinates of the point are changed before the noise
        public enum Coordinates
        {
            Xyz,
            Radial,
            Spherical
        }

        // NoiseSettings Public Methods
        public NoiseSettings(TextureMapping3D mapping, NoiseParameters parameters, float size, bool filter, Coordinates coordinates)
        {
            this.mapping = mapping;
            this.parameters = parameters;
            this.size = size;
            this.filter = filter;
            this.coordinates = coordinates;
        }

        // The noise, 0 to 1, at a context
        public float Value(TextureEvalContext ctx)
        {
            TexCoord3D c = mapping.Map(ctx);
            NoisePoint p = new NoisePoint((float)c.p.x / size, (float)c.p.y / size, (float)c.p.z / size);
            switch (coordinates)
            {
                case Coordinates.Radial:
                    p = new NoisePoint(MathF.Sqrt(p.x * p.x + p.y * p.y), 0f, p.z);
                    break;
                case Coordinates.Spherical:
                    p = new NoisePoint(MathF.Sqrt(p.x * p.x + p.y * p.y + p.z * p.z), 0f, 0f);
                    break;
            }

            if (!filter)
            {
                return BerconNoiseLibrary.Limited(p, parameters);
            }
            NoisePoint dpdx = new NoisePoint((float)c.dpdx.x / size, (float)c.dpdx.y / size, (float)c.dpdx.z / size);
            NoisePoint dpdy = new NoisePoint((float)c.dpdy.x / size, (float)c.dpdy.y / size, (float)c.dpdy.z / size);
            return BerconNoiseLibrary.Limited(p, Math.Max(dpdx.Length(), dpdy.Length()), parameters);
        }

        // The derivative of the noise along each of the two directions of the surface, where a pointer is given: the gradient of the
        // noise (BerconNoiseLibrary.LimitedDerivative) by the point it is of, taken to the point of the mapping, by the coordinates, and
        // along the change of that point with the surface. The footprint of the filter is the size of the pixel and does not move
        // with the point.
        public void Derivatives(TextureEvalContext ctx, TextureDirections directions, Float* derivativeU, Float* derivativeV)
        {
            TexCoord3D c = mapping.Map(ctx);
            float x = (float)c.p.x / size;
            float y = (float)c.p.y / size;
            float z = (float)c.p.z / size;
            NoisePoint p = new NoisePoint(x, y, z);
            float length = 0f;
            switch (coordinates)
            {
                case Coordinates.Radial:
                    length = MathF.Sqrt(x * x + y * y);
                    p = new NoisePoint(length, 0f, z);
                    break;
                case Coordinates.Spherical:
                    length = MathF.Sqrt(x * x + y * y + z * z);
                    p = new NoisePoint(length, 0f, 0f);
                    break;
            }

            float footprint = 0f;
            if (filter)
            {
                NoisePoint dpdx = new NoisePoint((float)c.dpdx.x / size, (float)c.dpdx.y / size, (float)c.dpdx.z / size);
                NoisePoint dpdy = new NoisePoint((float)c.dpdy.x / size, (float)c.dpdy.y / size, (float)c.dpdy.z / size);
                footprint = Math.Max(dpdx.Length(), dpdy.Length());
            }
            NoisePoint gradient = BerconNoiseLibrary.LimitedDerivative(p, filter, footprint, parameters);

            // The gradient by the point of the mapping (before the division by the size): the coordinates of the noise are functions of it
            float gradientX = gradient.x;
            float gradientY = gradient.y;
            float gradientZ = gradient.z;
            switch (coordinates)
            {
                case Coordinates.Radial:
                    gradientX = length > 0f ? gradient.x * x / length : 0f;
                    gradientY = length > 0f ? gradient.x * y / length : 0f;
                    gradientZ = gradient.z;
                    break;
                case Coordinates.Spherical:
                    gradientX = length > 0f ? gradient.x * x / length : 0f;
                    gradientY = length > 0f ? gradient.x * y / length : 0f;
                    gradientZ = length > 0f ? gradient.x * z / length : 0f;
                    break;
            }
            gradientX /= size;
            gradientY /= size;
            gradientZ /= size;

            Vector3f dpdu = default;
            Vector3f dpdv = default;
            mapping.MapDerivatives(ctx, directions, derivativeU != null ? &dpdu : null, derivativeV != null ? &dpdv : null);
            if (derivativeU != null)
            {
                *derivativeU = gradientX * dpdu.x + gradientY * dpdu.y + gradientZ * dpdu.z;
            }
            if (derivativeV != null)
            {
                *derivativeV = gradientX * dpdv.x + gradientY * dpdv.y + gradientZ * dpdv.z;
            }
        }

        public override string ToString()
        {
            return StringPrintf("[ NoiseSettings size: %f filter: %s ]", size, filter ? "true" : "false");
        }

        public static NoiseSettings Read(TextureParameterDictionary parameters, Transform renderFromTexture, FileLoc loc, Allocator alloc)
        {
            NoiseParameters noise = new NoiseParameters();
            string noiseName = parameters.GetOneString("noise", "perlin3d");
            switch (noiseName)
            {
                case "perlin2d":
                    noise.noiseFunction = NoiseParameters.NoiseFunction.Perlin2D;
                    break;
                case "perlin3d":
                    noise.noiseFunction = NoiseParameters.NoiseFunction.Perlin3D;
                    break;
                case "perlin4d":
                    noise.noiseFunction = NoiseParameters.NoiseFunction.Perlin4D;
                    break;
                case "simplex2d":
                    noise.noiseFunction = NoiseParameters.NoiseFunction.Simplex2D;
                    break;
                case "simplex3d":
                    noise.noiseFunction = NoiseParameters.NoiseFunction.Simplex3D;
                    break;
                case "simplex4d":
                    noise.noiseFunction = NoiseParameters.NoiseFunction.Simplex4D;
                    break;
                case "worley":
                    noise.noiseFunction = NoiseParameters.NoiseFunction.Worley;
                    break;
                default:
                    ErrorExit(loc, StringPrintf("bercon_noise: unknown \"noise\" \"%s\"; it is perlin2d, perlin3d, perlin4d, simplex2d, simplex3d, simplex4d or worley.", noiseName));
                    break;
            }

            string fractalName = parameters.GetOneString("fractal", "none");
            switch (fractalName)
            {
                case "none":
                    noise.fractalFunction = NoiseParameters.FractalFunction.None;
                    break;
                case "fractal":
                    noise.fractalFunction = NoiseParameters.FractalFunction.Fractal;
                    break;
                case "turbulence":
                    noise.fractalFunction = NoiseParameters.FractalFunction.Turbulence;
                    break;
                case "fbm":
                    noise.fractalFunction = NoiseParameters.FractalFunction.FractionalBrownianMotion;
                    break;
                case "fbmturbulence":
                    noise.fractalFunction = NoiseParameters.FractalFunction.FractionalBrownianMotionTurbulence;
                    break;
                case "hetero":
                    noise.fractalFunction = NoiseParameters.FractalFunction.HeteroTerrain;
                    break;
                case "hybrid":
                    noise.fractalFunction = NoiseParameters.FractalFunction.HybridMultiFractal;
                    break;
                case "ridged":
                    noise.fractalFunction = NoiseParameters.FractalFunction.RidgedMultiFractal;
                    break;
                default:
                    ErrorExit(loc, StringPrintf("bercon_noise: unknown \"fractal\" \"%s\"; it is none, fractal, turbulence, fbm, fbmturbulence, hetero, hybrid or ridged.", fractalName));
                    break;
            }

            string distanceName = parameters.GetOneString("worleydistance", "linear");
            switch (distanceName)
            {
                case "linear":
                    noise.worleyDistance = NoiseParameters.WorleyDistance.Linear;
                    break;
                case "square":
                    noise.worleyDistance = NoiseParameters.WorleyDistance.Square;
                    break;
                case "manhattan":
                    noise.worleyDistance = NoiseParameters.WorleyDistance.Manhattan;
                    break;
                case "chebychev":
                    noise.worleyDistance = NoiseParameters.WorleyDistance.Chebychev;
                    break;
                case "minkowskihalf":
                    noise.worleyDistance = NoiseParameters.WorleyDistance.MinkowskiHalf;
                    break;
                case "minkowskifour":
                    noise.worleyDistance = NoiseParameters.WorleyDistance.MinkowskiFour;
                    break;
                default:
                    ErrorExit(loc, StringPrintf("bercon_noise: unknown \"worleydistance\" \"%s\"; it is linear, square, manhattan, chebychev, minkowskihalf or minkowskifour.", distanceName));
                    break;
            }

            noise.phase = (float)parameters.GetOneFloat("phase", 0f);
            noise.spread = (float)parameters.GetOneFloat("spread", 3f);
            noise.worleyWeight1 = (float)parameters.GetOneFloat("f1", 1f);
            noise.worleyWeight2 = (float)parameters.GetOneFloat("f2", 0f);
            noise.worleyWeight3 = (float)parameters.GetOneFloat("f3", 0f);
            noise.worleyWeight4 = (float)parameters.GetOneFloat("f4", 0f);
            noise.levels = (float)parameters.GetOneFloat("levels", 3f);
            noise.hurst = (float)parameters.GetOneFloat("h", 0.5f);
            noise.lacunarity = (float)parameters.GetOneFloat("lacunarity", 2f);
            noise.offset = (float)parameters.GetOneFloat("offset", 0f);
            noise.gain = (float)parameters.GetOneFloat("gain", 5f);
            noise.low = (float)parameters.GetOneFloat("low", 0f);
            noise.high = (float)parameters.GetOneFloat("high", 1f);

            float size = (float)parameters.GetOneFloat("size", 1f);
            if (size <= 0f)
            {
                ErrorExit(loc, "bercon_noise: \"size\" must be above 0.");
            }

            Coordinates coordinates = Coordinates.Xyz;
            string coordinatesName = parameters.GetOneString("coordinates", "xyz");
            switch (coordinatesName)
            {
                case "xyz":
                    coordinates = Coordinates.Xyz;
                    break;
                case "radial":
                    coordinates = Coordinates.Radial;
                    break;
                case "spherical":
                    coordinates = Coordinates.Spherical;
                    break;
                default:
                    ErrorExit(loc, StringPrintf("bercon_noise: unknown \"coordinates\" \"%s\"; it is xyz, radial or spherical.", coordinatesName));
                    break;
            }

            return new NoiseSettings(TextureMapping3D.Create(parameters, renderFromTexture, loc, alloc), noise, size, parameters.GetOneBool("filter", true), coordinates);
        }

        private TextureMapping3D mapping;
        private NoiseParameters parameters;
        private float size;
        private bool filter;
        private Coordinates coordinates;
    }

    // FloatBerconNoiseTexture Definition
    public sealed unsafe class FloatBerconNoiseTexture : FloatTexture
    {
        // FloatBerconNoiseTexture Public Methods
        public FloatBerconNoiseTexture(NoiseSettings settings, FloatTexture zero, FloatTexture one)
        {
            this.settings = settings;
            this.zero = zero;
            this.one = one;
        }

        public override Float MinValue()
        {
            return std.min(zero.MinValue(), one.MinValue());
        }

        public override Float MaxValue()
        {
            return std.max(zero.MaxValue(), one.MaxValue());
        }

        public override void RegionBounds(Bounds3f region, out Float lo, out Float hi)
        {
            lo = MinValue();
            hi = MaxValue();
        }

        public override Float Evaluate(TextureEvalContext ctx)
        {
            Float amount = settings.Value(ctx);
            return (1 - amount) * zero.Evaluate(ctx) + amount * one.Evaluate(ctx);
        }

        public override bool HasAnalyticDerivatives()
        {
            return true;
        }

        // The mix of the two textures by the noise: the slope of the noise times their difference, and their slopes by their weights
        protected override Float ValueAndDerivatives(TextureEvalContext ctx, TextureDirections directions, Float* dfdu, Float* dfdv)
        {
            Slope noise = default;
            Slope first = default;
            Slope second = default;
            Float amount = settings.Value(ctx);
            settings.Derivatives(ctx, directions, dfdu != null ? &noise.u : null, dfdv != null ? &noise.v : null);
            Float zeroValue = zero.Evaluate(ctx, directions, dfdu != null ? &first.u : null, dfdv != null ? &first.v : null);
            Float oneValue = one.Evaluate(ctx, directions, dfdu != null ? &second.u : null, dfdv != null ? &second.v : null);
            if (dfdu != null)
            {
                *dfdu = noise.u * (oneValue - zeroValue) + (1 - amount) * first.u + amount * second.u;
            }
            if (dfdv != null)
            {
                *dfdv = noise.v * (oneValue - zeroValue) + (1 - amount) * first.v + amount * second.v;
            }
            return (1 - amount) * zeroValue + amount * oneValue;
        }

        public override string ToString()
        {
            return StringPrintf("[ FloatBerconNoiseTexture settings: %s ]", settings);
        }

        public static FloatBerconNoiseTexture Create(Transform renderFromTexture, TextureParameterDictionary parameters, FileLoc loc, Allocator alloc)
        {
            return new FloatBerconNoiseTexture(NoiseSettings.Read(parameters, renderFromTexture, loc, alloc), parameters.GetFloatTexture("tex1", 0f, alloc),
                                               parameters.GetFloatTexture("tex2", 1f, alloc));
        }

        private NoiseSettings settings;
        private FloatTexture zero, one;
    }

    // SpectrumBerconNoiseTexture Definition
    public sealed unsafe class SpectrumBerconNoiseTexture : SpectrumTexture
    {
        // SpectrumBerconNoiseTexture Public Methods
        public SpectrumBerconNoiseTexture(NoiseSettings settings, SpectrumTexture zero, SpectrumTexture one)
        {
            this.settings = settings;
            this.zero = zero;
            this.one = one;
        }

        public override Float MaxValue()
        {
            return std.max(zero.MaxValue(), one.MaxValue());
        }

        public override Float MinValue()
        {
            return std.min(zero.MinValue(), one.MinValue());
        }

        public override Float RegionMax(Bounds3f region)
        {
            return std.max(zero.RegionMax(region), one.RegionMax(region));
        }

        public override SampledSpectrum Evaluate(TextureEvalContext ctx, SampledWavelengths lambda)
        {
            Float amount = settings.Value(ctx);
            return (1 - amount) * zero.Evaluate(ctx, lambda) + amount * one.Evaluate(ctx, lambda);
        }

        public override bool HasAnalyticDerivatives()
        {
            return true;
        }

        protected override SampledSpectrum ValueAndDerivatives(TextureEvalContext ctx, SampledWavelengths lambda, TextureDirections directions,
                                                               SampledSpectrum* dfdu, SampledSpectrum* dfdv)
        {
            Slope noise = default;
            SampledSpectrum firstU = new SampledSpectrum(0f);
            SampledSpectrum firstV = new SampledSpectrum(0f);
            SampledSpectrum secondU = new SampledSpectrum(0f);
            SampledSpectrum secondV = new SampledSpectrum(0f);
            Float amount = settings.Value(ctx);
            settings.Derivatives(ctx, directions, dfdu != null ? &noise.u : null, dfdv != null ? &noise.v : null);
            SampledSpectrum zeroValue = zero.Evaluate(ctx, lambda, directions, dfdu != null ? &firstU : null, dfdv != null ? &firstV : null);
            SampledSpectrum oneValue = one.Evaluate(ctx, lambda, directions, dfdu != null ? &secondU : null, dfdv != null ? &secondV : null);
            if (dfdu != null)
            {
                *dfdu = noise.u * (oneValue - zeroValue) + (1 - amount) * firstU + amount * secondU;
            }
            if (dfdv != null)
            {
                *dfdv = noise.v * (oneValue - zeroValue) + (1 - amount) * firstV + amount * secondV;
            }
            return (1 - amount) * zeroValue + amount * oneValue;
        }

        public override string ToString()
        {
            return StringPrintf("[ SpectrumBerconNoiseTexture settings: %s ]", settings);
        }

        public static SpectrumBerconNoiseTexture Create(Transform renderFromTexture, TextureParameterDictionary parameters, SpectrumType spectrumType,
                                                        FileLoc loc, Allocator alloc)
        {
            Spectrum black = new ConstantSpectrum(0f);
            Spectrum white = new ConstantSpectrum(1f);
            return new SpectrumBerconNoiseTexture(NoiseSettings.Read(parameters, renderFromTexture, loc, alloc),
                                                  parameters.GetSpectrumTexture("tex1", black, spectrumType, alloc),
                                                  parameters.GetSpectrumTexture("tex2", white, spectrumType, alloc));
        }

        private NoiseSettings settings;
        private SpectrumTexture zero, one;
    }
}
