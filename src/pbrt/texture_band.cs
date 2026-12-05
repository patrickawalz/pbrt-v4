// (not in pbrt-v4) texture_band.cs
//
// LuxCore's band texture (slg/textures/band.cpp) as it is, beside the ramp of texture_ramp.cs, which stays as it was:
//
//     Texture "heat" "spectrum" "band" "texture amount" "density" "string interpolation" "cubic"
//         "float offset0" 0.0  "rgb value0" [ 0 0 0 ]
//         "float offset1" 0.4  "rgb value1" [ 1 0.2 0 ]
//         "float offset2" 1.0  "rgb value2" [ 1 1 1 ]
//
// A band is a lookup in a table of colours by a float texture, the amount, which is clamped to 0 to 1 first. The stops are
// numbered, offset0, value0, offset1, value1, and so on up to the first number that has no offset; the offsets are
// increasing, and the value of a stop is a colour (1 1 1 by default) or a grey:
//
//     none      the value of the last stop at or below the amount (what the ramp calls "step")
//     linear    a blend between the two stops that the amount is between, the default (what the ramp has)
//     cubic     Catmull-Rom through the two stops and the one on each side of them, the end stops repeated at the ends
//
// The amount is 0.5 where there is none. Below the first offset the value is that of the first stop, from the last offset on
// that of the last. The float texture is the luminance (Y) of the colour, as in LuxCore, so it is of the table's colours,
// and not of a table of floats; where the grey of a texture is what is wanted, the ramp has a table of floats of its own.
//
// How the two differ, in what is asked of the scene:
//
//                    band (here)                          ramp (texture_ramp.cs)
//     input          "amount", 0.5 by default, clamped    "tex", 0 by default, not clamped
//     stops          "offsetN" and "valueN", one each     "positions" and "values", arrays
//     interpolation  none, linear, cubic                  step, linear
//     float value    the luminance of the colour          its own table of floats
//     bounds         of the table                         of the input's range, exact
//
// Where it is not LuxCore's: the offsets must not decrease (LuxCore does not look, and the lookup of a table that does is not
// what anyone means), and the colour of a cubic band, which can go below 0 between the stops, is clamped to 0 where it is made
// a spectrum (an albedo spectrum has no negative colour); the float texture is not clamped, as LuxCore's is not. Bounds are of
// the whole table, whatever the range of the amount: of the stops for none and linear (exact), and for cubic of the stops
// and of the turning points of each segment's cubic, which the curve overshoots to.
//
//     BandTable             the offsets and the interpolation, with the lookup and the bounds of a channel of values
//     FloatBandTexture      Texture "name" "float" "band"
//     SpectrumBandTexture   Texture "name" "spectrum" "band"

using System;
using System.Collections.Generic;

namespace pbrt
{
    using static pbrt;

    // BandInterpolation Definition
    public enum BandInterpolation
    {
        None,
        Linear,
        Cubic
    }

    // BandTable Definition
    public sealed class BandTable
    {
        // BandTable Public Methods
        public BandTable(Float[] offsets, BandInterpolation interpolation)
        {
            this.offsets = offsets;
            this.interpolation = interpolation;
        }

        // The value of a channel (one number a stop) at an amount
        public Float Evaluate(Float[] values, Float amount)
        {
            Float clamped = amount > 0 ? (amount < 1 ? amount : 1) : 0;
            if (clamped < offsets[0])
            {
                return values[0];
            }
            if (clamped >= offsets[offsets.Length - 1])
            {
                return values[values.Length - 1];
            }
            // The first stop that is above the amount (the last stop is, so there is one)
            int upper = 0;
            while (clamped >= offsets[upper])
            {
                ++upper;
            }
            Float factor = (clamped - offsets[upper - 1]) / (offsets[upper] - offsets[upper - 1]);
            switch (interpolation)
            {
                case BandInterpolation.None:
                    return values[upper - 1];
                case BandInterpolation.Linear:
                    return (1 - factor) * values[upper - 1] + factor * values[upper];
                default:
                    return CatmullRom(factor, values[Math.Max(upper - 2, 0)], values[upper - 1], values[upper],
                                      values[Math.Min(upper + 1, values.Length - 1)]);
            }
        }

        // The derivative of the value of a channel with respect to the amount: of the segment that the amount is in, nothing where the
        // amount is held at an end of 0 to 1 or is outside the stops, nothing between the stops of "none"
        public Float Slope(Float[] values, Float amount)
        {
            if (!(amount > 0 && amount < 1))
            {
                return 0;
            }
            if (amount < offsets[0] || amount >= offsets[offsets.Length - 1])
            {
                return 0;
            }
            int upper = 0;
            while (amount >= offsets[upper])
            {
                ++upper;
            }
            Float width = offsets[upper] - offsets[upper - 1];
            switch (interpolation)
            {
                case BandInterpolation.None:
                    return 0;
                case BandInterpolation.Linear:
                    return (values[upper] - values[upper - 1]) / width;
                default:
                    return CatmullRomSlope((amount - offsets[upper - 1]) / width, values[Math.Max(upper - 2, 0)], values[upper - 1], values[upper],
                                           values[Math.Min(upper + 1, values.Length - 1)]) / width;
            }
        }

        // The smallest and the largest value that a channel takes over the whole table
        public void Bounds(Float[] values, out Float lo, out Float hi)
        {
            lo = Float.PositiveInfinity;
            hi = Float.NegativeInfinity;
            for (int i = 0; i < values.Length; ++i)
            {
                lo = std.min(lo, values[i]);
                hi = std.max(hi, values[i]);
            }
            if (interpolation != BandInterpolation.Cubic)
            {
                return;
            }

            // Between the stops i and i + 1 the curve is the cubic of t in 0 to 1 below, which may turn once or twice inside
            for (int i = 0; i + 1 < values.Length; ++i)
            {
                Float before = values[Math.Max(i - 1, 0)];
                Float start = values[i];
                Float end = values[i + 1];
                Float after = values[Math.Min(i + 2, values.Length - 1)];
                // f(t) = start + 0.5 (a t + b t^2 + c t^3), and its derivative 0.5 (a + 2 b t + 3 c t^2)
                Float a = end - before;
                Float b = 2 * before - 5 * start + 4 * end - after;
                Float c = 3 * (start - end) + after - before;
                Float[] roots = new Float[2];
                int rootCount = 0;
                Float quadratic = 3 * c;
                if (MathF.Abs(quadratic) < 1e-12f)
                {
                    if (MathF.Abs(b) > 1e-12f)
                    {
                        roots[rootCount++] = -a / (2 * b);
                    }
                }
                else
                {
                    Float discriminant = 4 * b * b - 4 * quadratic * a;
                    if (discriminant >= 0)
                    {
                        Float root = MathF.Sqrt(discriminant);
                        roots[rootCount++] = (-2 * b + root) / (2 * quadratic);
                        roots[rootCount++] = (-2 * b - root) / (2 * quadratic);
                    }
                }
                for (int r = 0; r < rootCount; ++r)
                {
                    if (roots[r] > 0 && roots[r] < 1)
                    {
                        Float value = CatmullRom(roots[r], before, start, end, after);
                        lo = std.min(lo, value);
                        hi = std.max(hi, value);
                    }
                }
            }
        }

        // The stops of a texture's parameters: "offsetN" and "valueN" from N = 0 while there is an offset
        public static BandTable Read(TextureParameterDictionary parameters, string name, FileLoc loc, out RGB[] values)
        {
            string interpolationName = parameters.GetOneString("interpolation", "linear");
            BandInterpolation interpolation;
            switch (interpolationName)
            {
                case "none":
                    interpolation = BandInterpolation.None;
                    break;
                case "linear":
                    interpolation = BandInterpolation.Linear;
                    break;
                case "cubic":
                    interpolation = BandInterpolation.Cubic;
                    break;
                default:
                    ErrorExit(loc, StringPrintf("%s: interpolation \"%s\" unknown; use \"none\", \"linear\" or \"cubic\".", name, interpolationName));
                    interpolation = BandInterpolation.Linear;
                    break;
            }

            List<Float> offsets = new List<Float>();
            List<RGB> colors = new List<RGB>();
            for (int i = 0; ; ++i)
            {
                List<Float> offset = parameters.GetFloatArray("offset" + i);
                if (offset.Count == 0)
                {
                    break;
                }
                offsets.Add(offset[0]);

                // The value is a colour or, as LuxCore also takes it, a grey
                List<RGB> color = parameters.GetRGBArray("value" + i);
                if (color.Count > 0)
                {
                    colors.Add(color[0]);
                }
                else
                {
                    List<Float> grey = parameters.GetFloatArray("value" + i);
                    colors.Add(grey.Count > 0 ? new RGB(grey[0], grey[0], grey[0]) : new RGB(1, 1, 1));
                }
            }
            if (offsets.Count == 0)
            {
                ErrorExit(loc, StringPrintf("%s: no stops; \"offset0\" and \"value0\" are the first.", name));
            }
            for (int i = 1; i < offsets.Count; ++i)
            {
                if (offsets[i] < offsets[i - 1])
                {
                    ErrorExit(loc, StringPrintf("%s: \"offset%d\" is below \"offset%d\"; the offsets must not decrease.", name, i, i - 1));
                }
            }
            values = colors.ToArray();
            return new BandTable(offsets.ToArray(), interpolation);
        }

        // BandTable Private Methods

        // The cubic of LuxCore's Cerp
        private static Float CatmullRom(Float t, Float before, Float start, Float end, Float after)
        {
            return start + 0.5f * t * (end - before + t * (2 * before - 5 * start + 4 * end - after + t * (3 * (start - end) + after - before)));
        }

        // The derivative of CatmullRom() with respect to t
        private static Float CatmullRomSlope(Float t, Float before, Float start, Float end, Float after)
        {
            return 0.5f * (end - before + t * 2 * (2 * before - 5 * start + 4 * end - after + t * 1.5f * (3 * (start - end) + after - before)));
        }

        // BandTable Private Members
        private Float[] offsets;
        private BandInterpolation interpolation;
    }

    // FloatBandTexture Definition
    public sealed unsafe class FloatBandTexture : FloatTexture
    {
        // FloatBandTexture Public Methods
        public FloatBandTexture(FloatTexture amount, BandTable table, RGB[] values)
        {
            this.amount = amount;
            this.table = table;
            // The luminance of a stop (a blend of colours has the blend of their luminances, so the table of them is the table of the float)
            luminances = new Float[values.Length];
            for (int i = 0; i < values.Length; ++i)
            {
                luminances[i] = 0.212671f * values[i].r + 0.715160f * values[i].g + 0.072169f * values[i].b;
            }
            table.Bounds(luminances, out lo, out hi);
        }

        public override Float MinValue()
        {
            return lo;
        }

        public override Float MaxValue()
        {
            return hi;
        }

        public override void RegionBounds(Bounds3f region, out Float regionLo, out Float regionHi)
        {
            regionLo = lo;
            regionHi = hi;
        }

        public override Float Evaluate(TextureEvalContext ctx)
        {
            return table.Evaluate(luminances, amount.Evaluate(ctx));
        }

        public override bool HasAnalyticDerivatives()
        {
            return true;
        }

        // The slope of the table where the amount is, times the change of the amount
        protected override Float ValueAndDerivatives(TextureEvalContext ctx, TextureDirections directions, Float* dfdu, Float* dfdv)
        {
            Float amountU = 0;
            Float amountV = 0;
            Float x = amount.Evaluate(ctx, directions, dfdu != null ? &amountU : null, dfdv != null ? &amountV : null);
            Float slope = table.Slope(luminances, x);
            if (dfdu != null)
            {
                *dfdu = slope * amountU;
            }
            if (dfdv != null)
            {
                *dfdv = slope * amountV;
            }
            return table.Evaluate(luminances, x);
        }

        public override string ToString()
        {
            return StringPrintf("[ FloatBandTexture amount: %s stops: %d ]", amount, luminances.Length);
        }

        public static FloatBandTexture Create(Transform renderFromTexture, TextureParameterDictionary parameters, FileLoc loc, Allocator alloc)
        {
            BandTable table = BandTable.Read(parameters, "band", loc, out RGB[] values);
            return new FloatBandTexture(parameters.GetFloatTexture("amount", 0.5f, alloc), table, values);
        }

        private FloatTexture amount;
        private BandTable table;
        private Float[] luminances;
        private Float lo, hi;
    }

    // SpectrumBandTexture Definition
    public sealed unsafe class SpectrumBandTexture : SpectrumRGBTexture
    {
        // SpectrumBandTexture Public Methods
        public SpectrumBandTexture(FloatTexture amount, BandTable table, RGB[] values, SpectrumType spectrumType) : base(spectrumType)
        {
            this.amount = amount;
            this.table = table;
            channels = new Float[3][] { new Float[values.Length], new Float[values.Length], new Float[values.Length] };
            for (int i = 0; i < values.Length; ++i)
            {
                channels[0][i] = values[i].r;
                channels[1][i] = values[i].g;
                channels[2][i] = values[i].b;
            }
            rgbTexture = new BandRGB(this);
        }

        public override Float MaxValue()
        {
            Float largest = 0;
            for (int channel = 0; channel < 3; ++channel)
            {
                table.Bounds(channels[channel], out Float lo, out Float hi);
                largest = std.max(largest, hi);
            }
            return RGBSpectrumBound(conversionType, RGBColorSpace.sRGB, largest);
        }

        public override string ToString()
        {
            return StringPrintf("[ SpectrumBandTexture amount: %s stops: %d ]", amount, channels[0].Length);
        }

        public static SpectrumBandTexture Create(Transform renderFromTexture, TextureParameterDictionary parameters, SpectrumType spectrumType,
                                                 FileLoc loc, Allocator alloc)
        {
            BandTable table = BandTable.Read(parameters, "band", loc, out RGB[] values);
            return new SpectrumBandTexture(parameters.GetFloatTexture("amount", 0.5f, alloc), table, values, spectrumType);
        }

        // The colour of the band: a table of each channel, the colour never below 0
        private sealed class BandRGB : RGBTexture
        {
            public BandRGB(SpectrumBandTexture owner)
            {
                this.owner = owner;
            }

            public override RGB Evaluate(TextureEvalContext ctx)
            {
                Float amount = owner.amount.Evaluate(ctx);
                return new RGB(std.max((Float)0, owner.table.Evaluate(owner.channels[0], amount)),
                               std.max((Float)0, owner.table.Evaluate(owner.channels[1], amount)),
                               std.max((Float)0, owner.table.Evaluate(owner.channels[2], amount)));
            }

            public override RGBColorSpace ColorSpace()
            {
                return RGBColorSpace.sRGB;
            }

            public override bool HasAnalyticDerivatives()
            {
                return true;
            }

            // A channel that the table takes below 0 is held at 0, and does not move
            protected override RGB ValueAndDerivatives(TextureEvalContext ctx, TextureDirections directions, RGB* dfdu, RGB* dfdv)
            {
                Float amountU = 0;
                Float amountV = 0;
                Float x = owner.amount.Evaluate(ctx, directions, dfdu != null ? &amountU : null, dfdv != null ? &amountV : null);
                Float red = owner.table.Evaluate(owner.channels[0], x);
                Float green = owner.table.Evaluate(owner.channels[1], x);
                Float blue = owner.table.Evaluate(owner.channels[2], x);
                RGB slope = new RGB(red > 0 ? owner.table.Slope(owner.channels[0], x) : 0, green > 0 ? owner.table.Slope(owner.channels[1], x) : 0,
                                    blue > 0 ? owner.table.Slope(owner.channels[2], x) : 0);
                if (dfdu != null)
                {
                    *dfdu = slope * amountU;
                }
                if (dfdv != null)
                {
                    *dfdv = slope * amountV;
                }
                return new RGB(std.max((Float)0, red), std.max((Float)0, green), std.max((Float)0, blue));
            }

            public override string ToString()
            {
                return "[ BandRGB ]";
            }

            private SpectrumBandTexture owner;
        }

        private FloatTexture amount;
        private BandTable table;
        private Float[][] channels;
    }
}
