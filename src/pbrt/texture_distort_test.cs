// (not in pbrt-v4) texture_distort_test.cs: the distort texture looks a texture up at the point that the offset moves.

using System;
using testing;

namespace pbrt
{
    using static pbrt;
    using static testing.Gtest;

    public static unsafe class DistortTextureTests
    {
        private static TextureEvalContext ContextAt(float x, float y, float z)
        {
            TextureEvalContext ctx = new TextureEvalContext();
            ctx.p = new Point3f(x, y, z);
            ctx.uv = new Point2f(0.25f, 0.5f);
            return ctx;
        }

        [TEST("DistortTexture", "MovesThePointByTheOffsetTimesTheStrength")]
        public static void MovesThePointByTheOffsetTimesTheStrength()
        {
            TextureMapping3D mapping = new PointTransformMapping(Scale(1f, 1f, 1f));
            BlenderTexture wood = new BlenderWoodTexture(mapping, BlenderWoodTexture.WoodType.Bands, BlenderNoiseBasis.BlenderOriginal,
                                                         BlenderWave.Sine, 0.25f, 5f, false, 1f, 1f);
            DistortOffset offset = new DistortOffset(null, new FloatConstantTexture(0.1f), new FloatConstantTexture(-0.05f),
                                                     new FloatConstantTexture(0.02f), 2f);
            FloatDistortTexture distort = new FloatDistortTexture(wood, offset);
            RNG rng = new RNG(3);
            for (int i = 0; i < 100; ++i)
            {
                float x = 2f * (float)rng.Uniform<Float>(), y = 2f * (float)rng.Uniform<Float>(), z = 2f * (float)rng.Uniform<Float>();
                EXPECT_NEAR(distort.Evaluate(ContextAt(x, y, z)), wood.Evaluate(ContextAt(x + 0.2f, y - 0.1f, z + 0.04f)), 1e-6);
            }
            EXPECT_NEAR(distort.MinValue(), 0.0, 0.0);
            EXPECT_NEAR(distort.MaxValue(), 1.0, 0.0);
        }

        [TEST("DistortTexture", "TheChannelsOfAColourAreTheComponents")]
        public static void TheChannelsOfAColourAreTheComponents()
        {
            TextureMapping3D mapping = new PointTransformMapping(Scale(1f, 1f, 1f));
            BlenderMagicTexture magic = new BlenderMagicTexture(mapping, 3, 5f, 1f, 1f);
            BlenderSpectrumTexture colour = new BlenderSpectrumTexture(magic, SpectrumType.Unbounded);
            DistortOffset offset = new DistortOffset(colour.RGB(), null, null, null, 0.5f);
            TextureEvalContext ctx = ContextAt(0.3f, 0.7f, -0.2f);
            RGB rgb = magic.Color(ctx);
            TextureEvalContext moved = offset.Move(ctx);
            EXPECT_NEAR(moved.p.x, 0.3 + 0.5 * rgb.r, 1e-6);
            EXPECT_NEAR(moved.p.y, 0.7 + 0.5 * rgb.g, 1e-6);
            EXPECT_NEAR(moved.p.z, -0.2 + 0.5 * rgb.b, 1e-6);
            // The uv moves by the first two
            EXPECT_NEAR(moved.uv.x, 0.25 + 0.5 * rgb.r, 1e-6);
            EXPECT_NEAR(moved.uv.y, 0.5 + 0.5 * rgb.g, 1e-6);
        }
    }
}
