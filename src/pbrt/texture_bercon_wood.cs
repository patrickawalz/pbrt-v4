// (not in pbrt-v4) texture_bercon_wood.cs
//
// The Wood map of BerconMaps (see berconnoise.cs): the rings of a log, one after another along its radius, that vary in width, in
// how bright they are and in angle, with a trunk that leans and wobbles along its length and a grain over all of it.
//
//     Texture "plank" "spectrum" "bercon_wood" "float size" 3 "spectrum tex1" [ .77 .57 .25 ] "spectrum tex2" [ .39 .24 0 ] "spectrum tex3" [ .55 .34 0 ]
//     Texture "ring" "float" "bercon_wood" "string woodtype" "linear"
//
// The wood is the log along z, cut by the rings in x and y, so a board is the log cut along its length: scale and turn the mapping.
//
//     woodtype         radial (round rings, the default), perlin and simplex (rings of a noise, as the rings of burl), linear (straight, by x)
//     size             the size of the wood in texture space: 3 by default
//     tex1, tex2       what the ring is at its 0 and at its 1 (the early wood and the late wood): the browns of BerconMaps by default
//     tex3             what the grain is, when it is not "lockgrain"; "lockgrain" gives the grain the colour tex2 (false)
//     grain            how much grain there is, 0.2; below 0.001 there is none. "grainfrequency" is 5
//     lowthreshold, highthreshold   the ring is smoothed from the one to the other: 0.3 and 1
//     skew             where the ring turns from early to late wood, 0 to 1, 0.75
//     widthvariation   how much the rings differ in width, 0.5;  "gainvariation" how much in brightness, 0.75
//     trunkstrength, trunkfrequency     the trunk wobble: 1 and 0.04 (the distance and the rate along the length of the log)
//     radialstrength, radialfrequency, radialz   the radial wobble of the rings: 0.25, 0.1 and 0.01
//     anglestrength, anglefrequency, angleradius  the rings that vary with the angle: 0.1, 1 and 15
//     seed             12.345, any number; a log is the same for it
//     samples          the footprint of a pixel is sampled this many times in each direction (4)
//     filter           true by default: the noises fade away with the footprint of the pixel, and the rings are sampled in it
//
//     WoodSettings          the parameters that both textures read, and the rings and the grain at a point
//     FloatBerconWoodTexture    Texture "name" "float" "bercon_wood"
//     SpectrumBerconWoodTexture Texture "name" "spectrum" "bercon_wood"

using System;

namespace pbrt
{
    using static pbrt;

    // WoodSettings Definition
    public sealed unsafe class WoodSettings
    {
        // WoodSettings Public Methods
        public WoodSettings(TextureMapping3D mapping, WoodParameters wood, float size, float grainAmount, float grainFrequency, bool filter, bool lockGrain)
        {
            this.mapping = mapping;
            this.wood = wood;
            this.size = size;
            this.grainAmount = grainAmount;
            this.grainFrequency = grainFrequency;
            this.filter = filter;
            LockGrain = lockGrain;
        }

        public bool LockGrain { get; private set; }

        // The rings (0 to 1) and the grain (0 to 1) at a context
        public void Value(TextureEvalContext ctx, out float ring, out float grain)
        {
            TexCoord3D c = mapping.Map(ctx);
            NoisePoint p = new NoisePoint((float)c.p.x / size, (float)c.p.y / size, (float)c.p.z / size);
            NoisePoint gradientPoint;
            if (filter)
            {
                NoisePoint dpdx = new NoisePoint((float)c.dpdx.x / (size / 2f), (float)c.dpdx.y / (size / 2f), (float)c.dpdx.z / (size / 2f));
                NoisePoint dpdy = new NoisePoint((float)c.dpdy.x / (size / 2f), (float)c.dpdy.y / (size / 2f), (float)c.dpdy.z / (size / 2f));
                ring = BerconNoiseLibrary.Wood(p, dpdx, dpdy, wood, out gradientPoint);
            }
            else
            {
                ring = BerconNoiseLibrary.Wood(p, wood, out gradientPoint);
            }
            grain = grainAmount > 0.001f ? BerconNoiseLibrary.Grain(gradientPoint, grainAmount, grainFrequency) : 0f;
        }

        // The derivatives of the rings and of the grain along the two directions of the surface (BerconNoiseLibrary.WoodDerivative()): the
        // gradient by the point of the wood, taken to the point of the mapping, by the size, and along the change of that point with the
        // surface. The footprint of the filter is the size of the pixel and does not move with the point.
        public void Derivatives(TextureEvalContext ctx, TextureDirections directions, Float* ringU, Float* ringV, Float* grainU, Float* grainV)
        {
            TexCoord3D c = mapping.Map(ctx);
            NoisePoint p = new NoisePoint((float)c.p.x / size, (float)c.p.y / size, (float)c.p.z / size);
            NoisePoint dpdx = default;
            NoisePoint dpdy = default;
            if (filter)
            {
                dpdx = new NoisePoint((float)c.dpdx.x / (size / 2f), (float)c.dpdx.y / (size / 2f), (float)c.dpdx.z / (size / 2f));
                dpdy = new NoisePoint((float)c.dpdy.x / (size / 2f), (float)c.dpdy.y / (size / 2f), (float)c.dpdy.z / (size / 2f));
            }
            BerconNoiseLibrary.WoodDerivative(p, filter, dpdx, dpdy, wood, grainAmount, grainFrequency, out NoisePoint ringGradient,
                                              out NoisePoint grainGradient);

            Vector3f dpdu = default;
            Vector3f dpdv = default;
            mapping.MapDerivatives(ctx, directions, ringU != null || grainU != null ? &dpdu : null, ringV != null || grainV != null ? &dpdv : null);
            if (ringU != null)
            {
                *ringU = (ringGradient.x * dpdu.x + ringGradient.y * dpdu.y + ringGradient.z * dpdu.z) / size;
            }
            if (ringV != null)
            {
                *ringV = (ringGradient.x * dpdv.x + ringGradient.y * dpdv.y + ringGradient.z * dpdv.z) / size;
            }
            if (grainU != null)
            {
                *grainU = (grainGradient.x * dpdu.x + grainGradient.y * dpdu.y + grainGradient.z * dpdu.z) / size;
            }
            if (grainV != null)
            {
                *grainV = (grainGradient.x * dpdv.x + grainGradient.y * dpdv.y + grainGradient.z * dpdv.z) / size;
            }
        }

        public override string ToString()
        {
            return StringPrintf("[ WoodSettings size: %f grain: %f ]", size, grainAmount);
        }

        public static WoodSettings Read(TextureParameterDictionary parameters, Transform renderFromTexture, FileLoc loc, Allocator alloc)
        {
            WoodParameters wood = new WoodParameters();
            string typeName = parameters.GetOneString("woodtype", "radial");
            switch (typeName)
            {
                case "radial":
                    wood.woodType = WoodParameters.WoodType.Radial;
                    break;
                case "perlin":
                    wood.woodType = WoodParameters.WoodType.Perlin;
                    break;
                case "simplex":
                    wood.woodType = WoodParameters.WoodType.Simplex;
                    break;
                case "linear":
                    wood.woodType = WoodParameters.WoodType.Linear;
                    break;
                default:
                    ErrorExit(loc, StringPrintf("bercon_wood: unknown \"woodtype\" \"%s\"; it is radial, perlin, simplex or linear.", typeName));
                    break;
            }

            wood.lowThreshold = (float)parameters.GetOneFloat("lowthreshold", 0.3f);
            wood.highThreshold = (float)parameters.GetOneFloat("highthreshold", 1f);
            if (wood.highThreshold < wood.lowThreshold)
            {
                float swap = wood.lowThreshold;
                wood.lowThreshold = wood.highThreshold;
                wood.highThreshold = swap;
            }
            wood.skew = (float)parameters.GetOneFloat("skew", 0.75f);
            if (wood.skew <= 0f || wood.skew >= 1f)
            {
                ErrorExit(loc, "bercon_wood: \"skew\" must be above 0 and below 1.");
            }
            wood.widthVariation = (float)parameters.GetOneFloat("widthvariation", 0.5f);
            wood.gainVariation = (float)parameters.GetOneFloat("gainvariation", 0.75f);
            wood.trunkStrength = (float)parameters.GetOneFloat("trunkstrength", 1f);
            wood.trunkFrequency = (float)parameters.GetOneFloat("trunkfrequency", 0.04f);
            wood.radialStrength = (float)parameters.GetOneFloat("radialstrength", 0.25f);
            wood.radialFrequency = (float)parameters.GetOneFloat("radialfrequency", 0.1f);
            wood.radialZ = (float)parameters.GetOneFloat("radialz", 0.01f);
            wood.angleStrength = (float)parameters.GetOneFloat("anglestrength", 0.1f);
            wood.angleFrequency = (float)parameters.GetOneFloat("anglefrequency", 1f);
            wood.angleRadius = (float)parameters.GetOneFloat("angleradius", 15f);
            if (wood.angleRadius <= 0f)
            {
                ErrorExit(loc, "bercon_wood: \"angleradius\" must be above 0.");
            }
            wood.randomSeed = (float)parameters.GetOneFloat("seed", 12.345f);
            wood.samples = Math.Max(1, parameters.GetOneInt("samples", 4));

            float size = (float)parameters.GetOneFloat("size", 3f);
            if (size <= 0f)
            {
                ErrorExit(loc, "bercon_wood: \"size\" must be above 0.");
            }

            return new WoodSettings(TextureMapping3D.Create(parameters, renderFromTexture, loc, alloc), wood, size,
                                    (float)parameters.GetOneFloat("grain", 0.2f), (float)parameters.GetOneFloat("grainfrequency", 5f),
                                    parameters.GetOneBool("filter", true), parameters.GetOneBool("lockgrain", false));
        }

        private TextureMapping3D mapping;
        private WoodParameters wood;
        private float size, grainAmount, grainFrequency;
        private bool filter;
    }

    // FloatBerconWoodTexture Definition
    public sealed unsafe partial class FloatBerconWoodTexture : FloatTexture
    {
        // FloatBerconWoodTexture Public Methods
        public FloatBerconWoodTexture(WoodSettings settings, FloatTexture early, FloatTexture late, FloatTexture grain)
        {
            this.settings = settings;
            this.early = early;
            this.late = late;
            this.grain = grain;
        }

        public override Float MinValue()
        {
            return std.min(early.MinValue(), std.min(late.MinValue(), settings.LockGrain ? late.MinValue() : grain.MinValue()));
        }

        public override Float MaxValue()
        {
            return std.max(early.MaxValue(), std.max(late.MaxValue(), settings.LockGrain ? late.MaxValue() : grain.MaxValue()));
        }

        public override void RegionBounds(Bounds3f region, out Float lo, out Float hi)
        {
            lo = MinValue();
            hi = MaxValue();
        }

        public override Float Evaluate(TextureEvalContext ctx)
        {
            settings.Value(ctx, out float ringValue, out float grainValue);
            Float colour = (1 - ringValue) * early.Evaluate(ctx) + ringValue * late.Evaluate(ctx);
            Float grainColour = settings.LockGrain ? late.Evaluate(ctx) : grain.Evaluate(ctx);
            return (1 - grainValue) * colour + grainValue * grainColour;
        }

        public override bool HasAnalyticDerivatives() { return true; }

        // The blend of the ring colours by the rings, and of that by the grain: the slope of each weight times what it blends, and the
        // slopes of the colours by their weights
        protected override Float ValueAndDerivatives(TextureEvalContext ctx, TextureDirections directions, Float* dfdu, Float* dfdv)
        {
            Slope ring = default;
            Slope grainWeight = default;
            Slope earlySlope = default;
            Slope lateSlope = default;
            Slope grainSlope = default;
            settings.Value(ctx, out float ringValue, out float grainValue);
            settings.Derivatives(ctx, directions, dfdu != null ? &ring.u : null, dfdv != null ? &ring.v : null, dfdu != null ? &grainWeight.u : null,
                                 dfdv != null ? &grainWeight.v : null);
            Float earlyValue = early.Evaluate(ctx, directions, dfdu != null ? &earlySlope.u : null, dfdv != null ? &earlySlope.v : null);
            Float lateValue = late.Evaluate(ctx, directions, dfdu != null ? &lateSlope.u : null, dfdv != null ? &lateSlope.v : null);
            Float grainValueColour;
            if (settings.LockGrain)
            {
                grainValueColour = lateValue;
                grainSlope = lateSlope;
            }
            else
            {
                grainValueColour = grain.Evaluate(ctx, directions, dfdu != null ? &grainSlope.u : null, dfdv != null ? &grainSlope.v : null);
            }
            Float colour = (1 - ringValue) * earlyValue + ringValue * lateValue;
            if (dfdu != null)
            {
                Float colourSlope = (1 - ringValue) * earlySlope.u + ringValue * lateSlope.u + ring.u * (lateValue - earlyValue);
                *dfdu = (1 - grainValue) * colourSlope + grainValue * grainSlope.u + grainWeight.u * (grainValueColour - colour);
            }
            if (dfdv != null)
            {
                Float colourSlope = (1 - ringValue) * earlySlope.v + ringValue * lateSlope.v + ring.v * (lateValue - earlyValue);
                *dfdv = (1 - grainValue) * colourSlope + grainValue * grainSlope.v + grainWeight.v * (grainValueColour - colour);
            }
            return (1 - grainValue) * colour + grainValue * grainValueColour;
        }

        public override string ToString()
        {
            return StringPrintf("[ FloatBerconWoodTexture settings: %s ]", settings);
        }

        public static FloatBerconWoodTexture Create(Transform renderFromTexture, TextureParameterDictionary parameters, FileLoc loc, Allocator alloc)
        {
            return new FloatBerconWoodTexture(WoodSettings.Read(parameters, renderFromTexture, loc, alloc), parameters.GetFloatTexture("tex1", 0f, alloc),
                                              parameters.GetFloatTexture("tex2", 1f, alloc), parameters.GetFloatTexture("tex3", 0.5f, alloc));
        }

        private WoodSettings settings;
        private FloatTexture early, late, grain;
    }

    // SpectrumBerconWoodTexture Definition
    public sealed unsafe partial class SpectrumBerconWoodTexture : SpectrumTexture
    {
        // SpectrumBerconWoodTexture Public Methods
        public SpectrumBerconWoodTexture(WoodSettings settings, SpectrumTexture early, SpectrumTexture late, SpectrumTexture grain)
        {
            this.settings = settings;
            this.early = early;
            this.late = late;
            this.grain = grain;
        }

        public override Float MaxValue()
        {
            return std.max(early.MaxValue(), std.max(late.MaxValue(), settings.LockGrain ? late.MaxValue() : grain.MaxValue()));
        }

        public override Float MinValue()
        {
            return std.min(early.MinValue(), std.min(late.MinValue(), settings.LockGrain ? late.MinValue() : grain.MinValue()));
        }

        public override Float RegionMax(Bounds3f region)
        {
            return std.max(early.RegionMax(region), std.max(late.RegionMax(region), settings.LockGrain ? late.RegionMax(region) : grain.RegionMax(region)));
        }

        public override SampledSpectrum Evaluate(TextureEvalContext ctx, SampledWavelengths lambda)
        {
            settings.Value(ctx, out float ringValue, out float grainValue);
            SampledSpectrum colour = (1 - ringValue) * early.Evaluate(ctx, lambda) + ringValue * late.Evaluate(ctx, lambda);
            SampledSpectrum grainColour = settings.LockGrain ? late.Evaluate(ctx, lambda) : grain.Evaluate(ctx, lambda);
            return (1 - grainValue) * colour + grainValue * grainColour;
        }

        public override bool HasAnalyticDerivatives() { return true; }

        protected override SampledSpectrum ValueAndDerivatives(TextureEvalContext ctx, SampledWavelengths lambda, TextureDirections directions,
                                                               SampledSpectrum* dfdu, SampledSpectrum* dfdv)
        {
            Slope ring = default;
            Slope grainWeight = default;
            SampledSpectrum earlyU = new SampledSpectrum(0f);
            SampledSpectrum earlyV = new SampledSpectrum(0f);
            SampledSpectrum lateU = new SampledSpectrum(0f);
            SampledSpectrum lateV = new SampledSpectrum(0f);
            SampledSpectrum grainU = new SampledSpectrum(0f);
            SampledSpectrum grainV = new SampledSpectrum(0f);
            settings.Value(ctx, out float ringValue, out float grainValue);
            settings.Derivatives(ctx, directions, dfdu != null ? &ring.u : null, dfdv != null ? &ring.v : null, dfdu != null ? &grainWeight.u : null,
                                 dfdv != null ? &grainWeight.v : null);
            SampledSpectrum earlyValue = early.Evaluate(ctx, lambda, directions, dfdu != null ? &earlyU : null, dfdv != null ? &earlyV : null);
            SampledSpectrum lateValue = late.Evaluate(ctx, lambda, directions, dfdu != null ? &lateU : null, dfdv != null ? &lateV : null);
            SampledSpectrum grainColour;
            if (settings.LockGrain)
            {
                grainColour = lateValue;
                grainU = lateU;
                grainV = lateV;
            }
            else
            {
                grainColour = grain.Evaluate(ctx, lambda, directions, dfdu != null ? &grainU : null, dfdv != null ? &grainV : null);
            }
            SampledSpectrum colour = (1 - ringValue) * earlyValue + ringValue * lateValue;
            if (dfdu != null)
            {
                SampledSpectrum colourSlope = (1 - ringValue) * earlyU + ringValue * lateU + ring.u * (lateValue - earlyValue);
                *dfdu = (1 - grainValue) * colourSlope + grainValue * grainU + grainWeight.u * (grainColour - colour);
            }
            if (dfdv != null)
            {
                SampledSpectrum colourSlope = (1 - ringValue) * earlyV + ringValue * lateV + ring.v * (lateValue - earlyValue);
                *dfdv = (1 - grainValue) * colourSlope + grainValue * grainV + grainWeight.v * (grainColour - colour);
            }
            return (1 - grainValue) * colour + grainValue * grainColour;
        }

        public override string ToString()
        {
            return StringPrintf("[ SpectrumBerconWoodTexture settings: %s ]", settings);
        }

        public static SpectrumBerconWoodTexture Create(Transform renderFromTexture, TextureParameterDictionary parameters, SpectrumType spectrumType,
                                                       FileLoc loc, Allocator alloc)
        {
            Spectrum earlyDefault = new RGBAlbedoSpectrum(RGBColorSpace.sRGB, new RGB(0.768f, 0.568f, 0.25f));
            Spectrum lateDefault = new RGBAlbedoSpectrum(RGBColorSpace.sRGB, new RGB(0.392f, 0.243f, 0f));
            Spectrum grainDefault = new RGBAlbedoSpectrum(RGBColorSpace.sRGB, new RGB(0.549f, 0.337f, 0f));
            return new SpectrumBerconWoodTexture(WoodSettings.Read(parameters, renderFromTexture, loc, alloc),
                                                 parameters.GetSpectrumTexture("tex1", earlyDefault, spectrumType, alloc),
                                                 parameters.GetSpectrumTexture("tex2", lateDefault, spectrumType, alloc),
                                                 parameters.GetSpectrumTexture("tex3", grainDefault, spectrumType, alloc));
        }

        private WoodSettings settings;
        private SpectrumTexture early, late, grain;
    }
}
