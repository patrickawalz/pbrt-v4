// (not in pbrt-v4) texture_band_test.cs: the band against LuxCore's own lookup (band.cpp, compiled on its own for one channel), the
// bounds of its cubic, and the float texture as the luminance of the colours.

using System;
using testing;

namespace pbrt
{
    using static pbrt;
    using static testing.Gtest;

    public static unsafe class BandTextureTests
    {
        private static readonly Float[] offsets = { 0.1f, 0.3f, 0.45f, 0.8f };
        private static readonly Float[] values = { 0.9f, 0.2f, 0.7f, 0.1f };

        // For none, linear and cubic, and the amounts -0.1 to 1.3 in steps of 0.05 (the ends are outside the table and the clamp)
        private static readonly float[] referenceValues =
        {
            0.899999976f, 0.899999976f, 0.899999976f, 0.899999976f, 0.899999976f, 0.899999976f,
            0.899999976f, 0.899999976f, 0.200000003f, 0.200000003f, 0.200000003f, 0.699999988f,
            0.699999988f, 0.699999988f, 0.699999988f, 0.699999988f, 0.699999988f, 0.699999988f,
            0.100000001f, 0.100000001f, 0.100000001f, 0.100000001f, 0.100000001f, 0.100000001f,
            0.100000001f, 0.100000001f, 0.100000001f, 0.100000001f, 0.100000001f, 0.899999976f,
            0.899999976f, 0.899999976f, 0.899999976f, 0.899999976f, 0.724999964f, 0.549999952f,
            0.37500006f, 0.200000003f, 0.366666615f, 0.533333361f, 0.699999928f, 0.614285707f,
            0.528571427f, 0.442857116f, 0.357142776f, 0.271428585f, 0.185714304f, 0.100000001f,
            0.100000001f, 0.100000001f, 0.100000001f, 0.100000001f, 0.100000001f, 0.100000001f,
            0.100000001f, 0.100000001f, 0.100000001f, 0.100000001f, 0.899999976f, 0.899999976f,
            0.899999976f, 0.899999976f, 0.899999976f, 0.74609375f, 0.518749952f, 0.307031214f,
            0.200000003f, 0.31851846f, 0.570370436f, 0.699999988f, 0.666763842f, 0.591253638f,
            0.488338143f, 0.37288624f, 0.259766847f, 0.163848519f, 0.100000001f, 0.100000001f,
            0.100000001f, 0.100000001f, 0.100000001f, 0.100000001f, 0.100000001f, 0.100000001f,
            0.100000001f, 0.100000001f, 0.100000001f,
        };

        [TEST("BandTexture", "MatchesLuxCore")]
        public static void MatchesLuxCore()
        {
            BandInterpolation[] modes = { BandInterpolation.None, BandInterpolation.Linear, BandInterpolation.Cubic };
            int next = 0;
            for (int mode = 0; mode < 3; ++mode)
            {
                BandTable table = new BandTable(offsets, modes[mode]);
                for (int i = -2; i <= 26; ++i)
                {
                    EXPECT_NEAR(table.Evaluate(values, 0.05f * i), referenceValues[next++], 1e-6);
                }
            }
            EXPECT_EQ(next, referenceValues.Length);
        }

        [TEST("BandTexture", "BoundsContainTheCurve")]
        public static void BoundsContainTheCurve()
        {
            Float[] overshooting = { 0f, 1f, 1f, 0f, 0.2f, 0.9f, 0.1f };
            Float[] stops = { 0f, 0.15f, 0.3f, 0.5f, 0.6f, 0.8f, 1f };
            foreach (BandInterpolation mode in new BandInterpolation[] { BandInterpolation.None, BandInterpolation.Linear, BandInterpolation.Cubic })
            {
                BandTable table = new BandTable(stops, mode);
                table.Bounds(overshooting, out Float lo, out Float hi);
                Float seenLo = Float.PositiveInfinity, seenHi = Float.NegativeInfinity;
                for (int i = 0; i <= 20000; ++i)
                {
                    Float value = table.Evaluate(overshooting, i / 20000f);
                    seenLo = Math.Min(seenLo, value);
                    seenHi = Math.Max(seenHi, value);
                }
                EXPECT_TRUE(lo <= seenLo + 1e-6f);
                EXPECT_TRUE(hi >= seenHi - 1e-6f);
                // The bounds are not loose: within a thousandth of the largest value seen
                EXPECT_NEAR(hi, seenHi, 1e-3);
                EXPECT_NEAR(lo, seenLo, 1e-3);
                if (mode == BandInterpolation.Cubic)
                {
                    // This table does overshoot, above 1 and below 0
                    EXPECT_TRUE(hi > 1f);
                }
            }
        }

        [TEST("BandTexture", "FloatIsTheLuminance")]
        public static void FloatIsTheLuminance()
        {
            BandTable table = new BandTable(new Float[] { 0f, 1f }, BandInterpolation.Linear);
            RGB[] colors = { new RGB(1, 0, 0), new RGB(0, 0, 1) };
            FloatBandTexture band = new FloatBandTexture(new FloatConstantTexture(0.5f), table, colors);
            EXPECT_NEAR(band.Evaluate(new TextureEvalContext()), 0.5 * 0.212671 + 0.5 * 0.072169, 1e-6);
            EXPECT_NEAR(band.MinValue(), 0.072169, 1e-6);
            EXPECT_NEAR(band.MaxValue(), 0.212671, 1e-6);
        }
    }
}
