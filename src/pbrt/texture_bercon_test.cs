// (not in pbrt-v4) texture_bercon_test.cs: the gradient shapes, loops and the textures made of the noise and the wood of BerconMaps.

using System;
using testing;

namespace pbrt
{
    using static pbrt;
    using static testing.Gtest;

    public static unsafe class BerconTextureTests
    {
        private static TextureEvalContext ContextAt(float x, float y, float z)
        {
            TextureEvalContext ctx = new TextureEvalContext();
            ctx.p = new Point3f(x, y, z);
            ctx.uv = new Point2f(x, y);
            return ctx;
        }

        private static TextureMapping3D Identity()
        {
            return new PointTransformMapping(Scale(1f, 1f, 1f));
        }

        private static GradientSettings Gradient(GradientSettings.Shape shape, float rangeMinimum, float rangeMaximum, GradientSettings.Loop loop, bool reverse)
        {
            return new GradientSettings(Identity(), shape, GradientSettings.Source.Uvw, 2, GradientSettings.NormalFunction.Perpendicular, 1.6f, rangeMinimum,
                                        rangeMaximum, loop, reverse, null, 0.05f);
        }

        [TEST("BerconTexture", "ShapesAreWhatBerconMapsDefines")]
        public static void ShapesAreWhatBerconMapsDefines()
        {
            EXPECT_NEAR(GradientSettings.ShapeValue(GradientSettings.Shape.Linear, 0.3f, 0.9f, 0.1f), 0.3, 1e-6);
            EXPECT_NEAR(GradientSettings.ShapeValue(GradientSettings.Shape.Radial, 0.5f, 0.5f, 0f), 1.0, 1e-6);
            EXPECT_NEAR(GradientSettings.ShapeValue(GradientSettings.Shape.Radial, 1f, 0.5f, 0f), 0.0, 1e-6);
            EXPECT_NEAR(GradientSettings.ShapeValue(GradientSettings.Shape.Rectangle, 0.5f, 1f, 0f), 0.0, 1e-6);
            EXPECT_NEAR(GradientSettings.ShapeValue(GradientSettings.Shape.Diagonal, 0.2f, 0.2f, 0f), 1.0, 1e-6);
            EXPECT_NEAR(GradientSettings.ShapeValue(GradientSettings.Shape.Diagonal, 0f, 1f, 0f), 0.0, 1e-6);
            EXPECT_NEAR(GradientSettings.ShapeValue(GradientSettings.Shape.Spiral, 1f, 0.5f, 0f), 0.25, 1e-6);
            EXPECT_NEAR(GradientSettings.ShapeValue(GradientSettings.Shape.Spiral, 0f, 0.5f, 0f), 0.75, 1e-6);
            EXPECT_NEAR(GradientSettings.ShapeValue(GradientSettings.Shape.Sweep, 1f, 0f, 0f), 1.0, 1e-6);
            EXPECT_NEAR(GradientSettings.ShapeValue(GradientSettings.Shape.Sweep, 0f, 1f, 0f), 0.0, 1e-6);
            EXPECT_NEAR(GradientSettings.ShapeValue(GradientSettings.Shape.Pong, 1f, 1f, 0f), 1.0, 1e-5);
            EXPECT_NEAR(GradientSettings.ShapeValue(GradientSettings.Shape.Tartan, 0.5f, 0.9f, 0f), 1.0, 1e-6);
            EXPECT_NEAR(GradientSettings.ShapeValue(GradientSettings.Shape.Spherical, 0.5f, 0.5f, 0.5f), 1.0, 1e-6);
            EXPECT_NEAR(GradientSettings.ShapeValue(GradientSettings.Shape.Box, 0.5f, 0.5f, 0.9f), 0.2, 1e-6);
        }

        [TEST("BerconTexture", "LoopsAndRange")]
        public static void LoopsAndRange()
        {
            float number;
            GradientSettings stretch = Gradient(GradientSettings.Shape.Linear, 0f, 1f, GradientSettings.Loop.Stretch, false);
            EXPECT_TRUE(stretch.Value(ContextAt(1.25f, 0f, 0f), out number));
            EXPECT_NEAR(number, 1.0, 1e-6);

            GradientSettings tile = Gradient(GradientSettings.Shape.Linear, 0f, 1f, GradientSettings.Loop.Tile, false);
            EXPECT_TRUE(tile.Value(ContextAt(1.25f, 0f, 0f), out number));
            EXPECT_NEAR(number, 0.25, 1e-6);
            EXPECT_TRUE(tile.Value(ContextAt(-0.25f, 0f, 0f), out number));
            EXPECT_NEAR(number, 0.75, 1e-6);

            GradientSettings mirror = Gradient(GradientSettings.Shape.Linear, 0f, 1f, GradientSettings.Loop.Mirror, false);
            EXPECT_TRUE(mirror.Value(ContextAt(1.25f, 0f, 0f), out number));
            EXPECT_NEAR(number, 0.75, 1e-6);

            GradientSettings none = Gradient(GradientSettings.Shape.Linear, 0f, 1f, GradientSettings.Loop.None, false);
            EXPECT_TRUE(!none.Value(ContextAt(1.25f, 0f, 0f), out number));
            EXPECT_TRUE(none.Value(ContextAt(0.25f, 0f, 0f), out number));

            GradientSettings ranged = Gradient(GradientSettings.Shape.Linear, 0.2f, 0.6f, GradientSettings.Loop.Stretch, true);
            EXPECT_TRUE(ranged.Value(ContextAt(0.4f, 0f, 0f), out number));
            EXPECT_NEAR(number, 0.5, 1e-5);
        }

        [TEST("BerconTexture", "NoiseAndWoodAreTheirLibrary")]
        public static void NoiseAndWoodAreTheirLibrary()
        {
            NoiseParameters noise = new NoiseParameters();
            noise.noiseFunction = NoiseParameters.NoiseFunction.Simplex3D;
            noise.fractalFunction = NoiseParameters.FractalFunction.FractionalBrownianMotion;
            noise.levels = 4f;
            NoiseSettings settings = new NoiseSettings(Identity(), noise, 0.5f, false, NoiseSettings.Coordinates.Xyz);
            FloatBerconNoiseTexture texture = new FloatBerconNoiseTexture(settings, new FloatConstantTexture(0f), new FloatConstantTexture(1f));
            for (int i = 0; i < 20; ++i)
            {
                float x = 0.31f * i, y = 0.17f * i - 1f, z = 0.07f * i;
                EXPECT_NEAR(texture.Evaluate(ContextAt(x, y, z)), BerconNoiseLibrary.Limited(new NoisePoint(x / 0.5f, y / 0.5f, z / 0.5f), noise), 1e-6);
            }
            EXPECT_NEAR(texture.MinValue(), 0.0, 0.0);
            EXPECT_NEAR(texture.MaxValue(), 1.0, 0.0);

            // Far from the camera the footprint is wide, and the filtered noise is its average
            NoiseSettings filtered = new NoiseSettings(Identity(), noise, 1f, true, NoiseSettings.Coordinates.Xyz);
            TextureEvalContext wide = ContextAt(0.3f, 0.4f, 0.5f);
            wide.dpdx = new Vector3f(50f, 0f, 0f);
            wide.dpdy = new Vector3f(0f, 50f, 0f);
            EXPECT_NEAR(filtered.Value(wide), 0.5, 1e-6);

            WoodParameters wood = new WoodParameters();
            WoodSettings woodSettings = new WoodSettings(Identity(), wood, 3f, 0.2f, 5f, false, false);
            FloatBerconWoodTexture grain = new FloatBerconWoodTexture(woodSettings, new FloatConstantTexture(0f), new FloatConstantTexture(1f), new FloatConstantTexture(0.5f));
            for (int i = 0; i < 20; ++i)
            {
                float x = 0.9f * i - 5f, y = 0.4f * i, z = 0.2f * i;
                float ring = BerconNoiseLibrary.Wood(new NoisePoint(x / 3f, y / 3f, z / 3f), wood, out NoisePoint gradientPoint);
                float grainAmount = BerconNoiseLibrary.Grain(gradientPoint, 0.2f, 5f);
                EXPECT_NEAR(grain.Evaluate(ContextAt(x, y, z)), (1f - grainAmount) * ring + grainAmount * 0.5f, 1e-6);
            }
        }

        [TEST("BerconTexture", "TileChildrenSeeTheTile")]
        public static void TileChildrenSeeTheTile()
        {
            TileParameters t = new TileParameters();
            TilePattern pattern = new TilePattern();
            pattern.SetPreset(TileBond.Stretcher);
            t.pattern = pattern;
            t.mapUv = true;
            t.center = true;
            t.tileWidth = 2f;
            t.tileHeight = 1f;
            t.CheckValues();
            TileSettings settings = new TileSettings(Identity(), t, 1f, true, TileSettings.ChildCoordinates.TileUv, TileSettings.Output.Tile);
            TextureEvalContext ctx = ContextAt(0.8f, 0.5f, 0.2f);
            TilePoint tp = settings.Point(ctx);
            EXPECT_TRUE(tp.d > 0f);
            TextureEvalContext child = settings.ChildContext(ctx, tp);
            EXPECT_NEAR(child.uv.x, tp.uvw.x, 1e-6);
            EXPECT_NEAR(child.p.y, tp.uvw.y, 1e-6);

            // The whole of the grout is the grout, and a tile of a row is a tile of the same number everywhere in it
            TextureEvalContext other = ContextAt(0.85f, 0.52f, 0.2f);
            EXPECT_EQ(tp.id, settings.Point(other).id);
        }
    }
}
