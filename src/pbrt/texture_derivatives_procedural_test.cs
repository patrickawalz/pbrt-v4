// (not in pbrt-v4) texture_derivatives_procedural_test.cs
//
// The derivatives in closed form of the procedural textures (the gradient, the band, the brick, the Blender textures and the BerconMaps
// noise) against a central difference of the texture itself, over random contexts and directions, with the same comparison that
// texture_derivatives_test.cs makes of the others: where two differences of different steps disagree (a kink, a cell wall) there is no
// derivative to compare with, those points are left out and counted, and they must be fewer than the others.

using System;
using testing;

namespace pbrt
{
    using static pbrt;
    using static testing.Gtest;

    public static unsafe class TextureDerivativesProceduralTests
    {
        // A mapping that puts the unit cube of texture space over the region of the contexts of the comparison, turned and scaled
        private static TextureMapping3D UnitCubeMapping()
        {
            return new PointTransformMapping(Translate(new Vector3f(-1.8f, -1.7f, -1.9f)) * Rotate(35, new Vector3f(0.3f, 1f, 0.5f)) * Scale(4f, 3.5f, 4.5f));
        }

        // A mapping of a texture that is of a point further out, turned and scaled
        private static TextureMapping3D SolidMapping()
        {
            return new PointTransformMapping(Translate(new Vector3f(0.3f, -0.2f, 0.1f)) * Rotate(40, new Vector3f(0.2f, 1f, 0.4f)) * Scale(1.3f, 0.8f, 1.1f));
        }

        [TEST("TextureDerivativesProcedural", "BerconGradient")]
        public static void BerconGradient()
        {
            GradientSettings.Shape[] shapes = (GradientSettings.Shape[])Enum.GetValues(typeof(GradientSettings.Shape));
            GradientSettings.Loop[] loops = new GradientSettings.Loop[] { GradientSettings.Loop.Stretch, GradientSettings.Loop.Tile, GradientSettings.Loop.Mirror, GradientSettings.Loop.None };
            for (int s = 0; s < shapes.Length; ++s)
            {
                for (int l = 0; l < loops.Length; ++l)
                {
                    GradientSettings settings = new GradientSettings(UnitCubeMapping(), shapes[s], GradientSettings.Source.Uvw, 2, GradientSettings.NormalFunction.Perpendicular, 1.6f,
                                                                     -0.2f, 1.3f, loops[l], (s + l) % 2 == 1, null, 0.05f);
                    TextureDerivativesTests.Check("bercon_gradient " + shapes[s] + " " + loops[l], new FloatBerconGradientTexture(settings, 0.35f), false, allowedOff: 0.001);
                }
            }

            // Moved by a texture, and the normal (which does not move with the point)
            FloatTexture mover = new BlenderCloudsTexture(SolidMapping(), BlenderNoiseBasis.ImprovedPerlin, 1.5f, 2, false, 1f, 1f);
            GradientSettings distorted = new GradientSettings(UnitCubeMapping(), GradientSettings.Shape.Spherical, GradientSettings.Source.Uvw, 2,
                                                              GradientSettings.NormalFunction.Perpendicular, 1.6f, 0f, 1f, GradientSettings.Loop.Stretch, false, mover, 0.3f);
            TextureDerivativesTests.Check("bercon_gradient distorted", new FloatBerconGradientTexture(distorted, 0f), false);
            GradientSettings normal = new GradientSettings(UnitCubeMapping(), GradientSettings.Shape.Linear, GradientSettings.Source.Normal, 2,
                                                           GradientSettings.NormalFunction.Fresnel, 1.6f, 0f, 1f, GradientSettings.Loop.Stretch, false, null, 0.05f);
            TextureDerivativesTests.Check("bercon_gradient normal", new FloatBerconGradientTexture(normal, 0f), false);
        }

        [TEST("TextureDerivativesProcedural", "Band")]
        public static void Band()
        {
            GradientSettings settings = new GradientSettings(UnitCubeMapping(), GradientSettings.Shape.Spherical, GradientSettings.Source.Uvw, 2,
                                                             GradientSettings.NormalFunction.Perpendicular, 1.6f, 0f, 1f, GradientSettings.Loop.Stretch, false, null, 0.05f);
            RGB[] values = new RGB[] { new RGB(0.02f, 0f, 0.06f), new RGB(0.9f, 0.1f, 0.2f), new RGB(1f, 0.6f, 0f), new RGB(1f, 1f, 0.9f), new RGB(0.2f, 0.9f, 0.4f) };
            Float[] offsets = new Float[] { 0f, 0.2f, 0.45f, 0.7f, 1f };
            BandInterpolation[] interpolations = new BandInterpolation[] { BandInterpolation.None, BandInterpolation.Linear, BandInterpolation.Cubic };
            for (int i = 0; i < interpolations.Length; ++i)
            {
                BandTable table = new BandTable(offsets, interpolations[i]);
                FloatTexture amount = new BerconGradientAmount(settings);
                TextureDerivativesTests.Check("float band " + interpolations[i], new FloatBandTexture(amount, table, values), false);
                TextureDerivativesTests.Check("spectrum band " + interpolations[i], new SpectrumBandTexture(amount, table, values, SpectrumType.Unbounded), false);
            }
        }

        [TEST("TextureDerivativesProcedural", "Brick")]
        public static void Brick()
        {
            string[] bonds = new string[] { "running", "stacked", "flemish", "english", "herringbone", "basket", "chain link" };
            TextureMapping3D mapping = new PointTransformMapping(Scale(0.8f, 0.8f, 0.8f));
            FloatTexture brick = new BlenderBlendTexture(SolidMapping(), BlenderBlendTexture.Progression.Linear, false, 1f, 1f);
            FloatTexture mortar = new BlenderCloudsTexture(SolidMapping(), BlenderNoiseBasis.BlenderOriginal, 0.7f, 2, false, 1f, 1f);
            FloatTexture modulation = new BlenderBlendTexture(SolidMapping(), BlenderBlendTexture.Progression.Diagonal, true, 1f, 1f);
            for (int i = 0; i < bonds.Length; ++i)
            {
                BrickPattern pattern = new BrickPattern(bonds[i], 0.6f, 0.2f, 0.3f, 0.03f, 0.75f, out bool known);
                EXPECT_TRUE(known);
                TextureDerivativesTests.Check("float brick " + bonds[i], new FloatBrickTexture(mapping, pattern, brick, mortar, modulation, 0f), false);
            }
            BrickPattern running = new BrickPattern("running", 0.6f, 0.2f, 0.3f, 0.03f, 0.75f, out bool runningKnown);
            EXPECT_TRUE(runningKnown);
            TextureDerivativesTests.Check("float brick, no modulation", new FloatBrickTexture(mapping, running, brick, mortar, modulation, -1f), false);
            TextureDerivativesTests.Check("float brick, all modulation", new FloatBrickTexture(mapping, running, brick, mortar, modulation, 1f), false);

            // Grey children: the table that upsamples a colour has a part for each largest channel and its values do not quite meet where
            // they change over, which a spectrum compared by differences would count as a fault of the slope
            SpectrumTexture colorBrick = new BlenderSpectrumTexture(new BlenderBlendTexture(SolidMapping(), BlenderBlendTexture.Progression.Quadratic, false, 1f, 1f), SpectrumType.Unbounded);
            SpectrumTexture colorMortar = new BlenderSpectrumTexture(new BlenderBlendTexture(SolidMapping(), BlenderBlendTexture.Progression.Linear, true, 0.8f, 1.2f), SpectrumType.Unbounded);
            TextureDerivativesTests.Check("spectrum brick", new SpectrumBrickTexture(mapping, running, colorBrick, colorMortar, colorMortar, 0f), false);
        }

        [TEST("TextureDerivativesProcedural", "BlenderBlend")]
        public static void BlenderBlend()
        {
            BlenderBlendTexture.Progression[] progressions = (BlenderBlendTexture.Progression[])Enum.GetValues(typeof(BlenderBlendTexture.Progression));
            for (int i = 0; i < progressions.Length; ++i)
            {
                TextureDerivativesTests.Check("blender_blend " + progressions[i], new BlenderBlendTexture(SolidMapping(), progressions[i], false, 1f, 1f), false);
                TextureDerivativesTests.Check("blender_blend vertical " + progressions[i], new BlenderBlendTexture(SolidMapping(), progressions[i], true, 0.8f, 1.5f), false);
            }
        }

        // The original Perlin noise of Blender adds 10000 to the coordinate in float, which leaves about 1e-3 of resolution: a difference
        // with a step of 2e-3 has no digits left, so the reference takes a larger step for it
        static Float StepOf(BlenderNoiseBasis first, BlenderNoiseBasis second)
        {
            return (first == BlenderNoiseBasis.OriginalPerlin || second == BlenderNoiseBasis.OriginalPerlin) ? 0.03f : 2e-3f;
        }

        [TEST("TextureDerivativesProcedural", "BlenderNoiseBases")]
        public static void BlenderNoiseBases()
        {
            BlenderNoiseBasis[] bases = (BlenderNoiseBasis[])Enum.GetValues(typeof(BlenderNoiseBasis));
            for (int i = 0; i < bases.Length; ++i)
            {
                Float step = StepOf(bases[i], bases[(i + 1) % bases.Length]);
                TextureDerivativesTests.Check("blender_clouds " + bases[i], new BlenderCloudsTexture(SolidMapping(), bases[i], 1.2f, 2, false, 1f, 1f), false, step, allowedOff: step > 2e-3f ? 0.03 : 0, minimumCompared: step > 2e-3f ? 600 : 3000);
                TextureDerivativesTests.Check("blender_clouds hard " + bases[i], new BlenderCloudsTexture(SolidMapping(), bases[i], 1.2f, 1, true, 1f, 1.3f), false, step, allowedOff: step > 2e-3f ? 0.03 : 0, minimumCompared: step > 2e-3f ? 600 : 3000);
                TextureDerivativesTests.Check("blender_distortednoise " + bases[i], new BlenderDistortedNoiseTexture(SolidMapping(), bases[(i + 1) % bases.Length], bases[i], 0.5f, 1.4f, 1f, 1f), false, step, allowedOff: step > 2e-3f ? 0.03 : 0, minimumCompared: step > 2e-3f ? 600 : 3000);
                TextureDerivativesTests.Check("blender_stucci wall in " + bases[i], new BlenderStucciTexture(SolidMapping(), BlenderStucciTexture.StucciType.WallIn, bases[i], 1.2f, 5f, false, 1f, 1f), false, step, allowedOff: step > 2e-3f ? 0.03 : 0, minimumCompared: step > 2e-3f ? 600 : 3000);
            }
            TextureDerivativesTests.Check("blender_stucci plastic", new BlenderStucciTexture(SolidMapping(), BlenderStucciTexture.StucciType.Plastic, BlenderNoiseBasis.ImprovedPerlin, 1.2f, 5f, true, 1f, 1f), false);
            TextureDerivativesTests.Check("blender_stucci wall out", new BlenderStucciTexture(SolidMapping(), BlenderStucciTexture.StucciType.WallOut, BlenderNoiseBasis.OriginalPerlin, 1.2f, 40f, false, 1f, 1f), false, 0.03f, allowedOff: 0.03, minimumCompared: 600);
        }

        [TEST("TextureDerivativesProcedural", "BlenderPatterns")]
        public static void BlenderPatterns()
        {
            BlenderWave[] waves = (BlenderWave[])Enum.GetValues(typeof(BlenderWave));
            BlenderWoodTexture.WoodType[] woods = (BlenderWoodTexture.WoodType[])Enum.GetValues(typeof(BlenderWoodTexture.WoodType));
            for (int w = 0; w < waves.Length; ++w)
            {
                for (int t = 0; t < woods.Length; ++t)
                {
                    TextureDerivativesTests.Check("blender_wood " + woods[t] + " " + waves[w], new BlenderWoodTexture(SolidMapping(), woods[t], BlenderNoiseBasis.BlenderOriginal, waves[w], 1.3f, 3f, false, 1f, 1f), false);
                }
                BlenderMarbleTexture.Sharpness[] sharpnesses = (BlenderMarbleTexture.Sharpness[])Enum.GetValues(typeof(BlenderMarbleTexture.Sharpness));
                for (int s = 0; s < sharpnesses.Length; ++s)
                {
                    TextureDerivativesTests.Check("blender_marble " + sharpnesses[s] + " " + waves[w], new BlenderMarbleTexture(SolidMapping(), sharpnesses[s], BlenderNoiseBasis.ImprovedPerlin, waves[w], 1.3f, 2f, 2, false, 1f, 1f), false);
                }
            }
            for (int depth = 0; depth <= 10; depth += 2)
            {
                // The colour itself: the table that upsamples a colour to a spectrum has a part for each largest channel and its values do not
                // quite meet where they change over, which a spectrum compared by differences would count as a fault of the slope
                TextureDerivativesTests.Check("blender_magic depth " + depth, new BlenderSpectrumTexture(new BlenderMagicTexture(SolidMapping(), depth, 5f, 1f, 1f), SpectrumType.Unbounded).RGB(), false);
            }
            TextureDerivativesTests.Check("blender_magic luminance", new BlenderMagicTexture(SolidMapping(), 4, 3f, 0.9f, 1.2f), false);
        }

        [TEST("TextureDerivativesProcedural", "BlenderMusgraveAndVoronoi")]
        public static void BlenderMusgraveAndVoronoi()
        {
            BlenderMusgraveTexture.FractalType[] types = (BlenderMusgraveTexture.FractalType[])Enum.GetValues(typeof(BlenderMusgraveTexture.FractalType));
            BlenderNoiseBasis[] bases = new BlenderNoiseBasis[] { BlenderNoiseBasis.BlenderOriginal, BlenderNoiseBasis.ImprovedPerlin, BlenderNoiseBasis.OriginalPerlin, BlenderNoiseBasis.VoronoiF1 };
            for (int t = 0; t < types.Length; ++t)
            {
                for (int b = 0; b < bases.Length; ++b)
                {
                    TextureDerivativesTests.Check("blender_musgrave " + types[t] + " " + bases[b], new BlenderMusgraveTexture(SolidMapping(), types[t], bases[b], 0.8f, 0.4f, 2f, 0.7f, 1.5f, 2.5f, 1.2f, 1f, 1f), false, StepOf(bases[b], bases[b]), allowedOff: StepOf(bases[b], bases[b]) > 2e-3f ? 0.03 : 0, minimumCompared: StepOf(bases[b], bases[b]) > 2e-3f ? 600 : 3000);
                }
            }
            VoronoiDistanceMetric[] metrics = (VoronoiDistanceMetric[])Enum.GetValues(typeof(VoronoiDistanceMetric));
            for (int m = 0; m < metrics.Length; ++m)
            {
                TextureDerivativesTests.Check("blender_voronoi " + metrics[m], new BlenderVoronoiTexture(SolidMapping(), 1f, 2.5f, 1f, 0.5f, 0.25f, 0.1f, metrics[m], 1.1f, 1f, 1f), false);
            }
        }

        [TEST("TextureDerivativesProcedural", "BlenderNoiseTextureIsFlat")]
        public static void BlenderNoiseTextureIsFlat()
        {
            BlenderNoiseTexture texture = new BlenderNoiseTexture(2, 1f, 1f);
            EXPECT_TRUE(texture.HasAnalyticDerivatives());
            TextureEvalContext ctx = new TextureEvalContext();
            ctx.p = new Point3f(0.3f, 0.4f, 0.5f);
            Float du, dv;
            Float value = texture.Evaluate(ctx, new TextureDirections(new Vector3f(1, 0, 0), new Vector3f(0, 1, 0)), &du, &dv);
            EXPECT_EQ(0.0, (double)du);
            EXPECT_EQ(0.0, (double)dv);
            EXPECT_EQ((double)texture.Evaluate(ctx), (double)value);
        }

        // Perlin's noise of 1985 of Blender adds 10000 to the coordinate in float, which leaves 1/1024: a difference of the noise with
        // any step has the noise of that grid in it. At points of that grid and a step that is on it too, the sum is exact, and the
        // difference has only the error of its step, so the gradient written out is compared there, without the allowance of the
        // other tests.
        [TEST("TextureDerivativesProcedural", "BlenderOriginalPerlinDerivative")]
        public static void BlenderOriginalPerlinDerivative()
        {
            Random random = new Random(5);
            const float step = 1f / 512f;
            int compared = 0;
            int off = 0;
            for (int i = 0; i < 20000; ++i)
            {
                float x = random.Next(-8192, 8192) / 1024f, y = random.Next(-8192, 8192) / 1024f, z = random.Next(-8192, 8192) / 1024f;
                NoisePoint gradient = BlenderNoise.BasisDerivative(BlenderNoiseBasis.OriginalPerlin, BlenderNoiseForm.Signed, x, y, z);
                // The cell of the point and of both of its ends must be the same: the noise is smooth in a cell and has a kink between them
                if (MathF.Floor(x - step) != MathF.Floor(x + step) || MathF.Floor(y - step) != MathF.Floor(y + step) || MathF.Floor(z - step) != MathF.Floor(z + step))
                {
                    continue;
                }
                float differenceX = (BlenderNoise.Basis(BlenderNoiseBasis.OriginalPerlin, BlenderNoiseForm.Signed, x + step, y, z) - BlenderNoise.Basis(BlenderNoiseBasis.OriginalPerlin, BlenderNoiseForm.Signed, x - step, y, z)) / (2f * step);
                float differenceY = (BlenderNoise.Basis(BlenderNoiseBasis.OriginalPerlin, BlenderNoiseForm.Signed, x, y + step, z) - BlenderNoise.Basis(BlenderNoiseBasis.OriginalPerlin, BlenderNoiseForm.Signed, x, y - step, z)) / (2f * step);
                float differenceZ = (BlenderNoise.Basis(BlenderNoiseBasis.OriginalPerlin, BlenderNoiseForm.Signed, x, y, z + step) - BlenderNoise.Basis(BlenderNoiseBasis.OriginalPerlin, BlenderNoiseForm.Signed, x, y, z - step)) / (2f * step);
                ++compared;
                float scale = 0.01f * (1f + Math.Abs(differenceX) + Math.Abs(differenceY) + Math.Abs(differenceZ));
                if (Math.Abs(gradient.x - differenceX) > scale || Math.Abs(gradient.y - differenceY) > scale || Math.Abs(gradient.z - differenceZ) > scale)
                {
                    ++off;
                }
            }
            Console.Error.WriteLine(pbrt.StringPrintf("MEASURE derivative blender original Perlin on the grid: %d compared, %d off", compared, off));
            EXPECT_GT(compared, 10000);
            EXPECT_EQ(0, off);
        }

        [TEST("TextureDerivativesProcedural", "BerconNoise")]
        public static void BerconNoise()
        {
            NoiseParameters.NoiseFunction[] noises = (NoiseParameters.NoiseFunction[])Enum.GetValues(typeof(NoiseParameters.NoiseFunction));
            NoiseParameters.FractalFunction[] fractals = (NoiseParameters.FractalFunction[])Enum.GetValues(typeof(NoiseParameters.FractalFunction));
            for (int n = 0; n < noises.Length; ++n)
            {
                for (int f = 0; f < fractals.Length; ++f)
                {
                    NoiseParameters parameters = new NoiseParameters();
                    parameters.noiseFunction = noises[n];
                    parameters.fractalFunction = fractals[f];
                    parameters.phase = 0.37f;
                    parameters.levels = 2.5f;
                    parameters.offset = 0.6f;
                    parameters.gain = 2f;
                    parameters.low = 0.1f;
                    parameters.high = 0.9f;
                    TextureDerivativesTests.Check("bercon_noise " + noises[n] + " " + fractals[f], new FloatBerconNoiseTexture(new NoiseSettings(SolidMapping(), parameters, 1.2f, false, NoiseSettings.Coordinates.Xyz),
                                                                                                       new FloatConstantTexture(0f), new FloatConstantTexture(1f)), false);
                }
            }

            // Every distance and weights of the cellular noise, the filter, and the other coordinates
            NoiseParameters.WorleyDistance[] distances = (NoiseParameters.WorleyDistance[])Enum.GetValues(typeof(NoiseParameters.WorleyDistance));
            for (int d = 0; d < distances.Length; ++d)
            {
                NoiseParameters parameters = new NoiseParameters();
                parameters.noiseFunction = NoiseParameters.NoiseFunction.Worley;
                parameters.worleyDistance = distances[d];
                parameters.worleyWeight1 = 1f;
                parameters.worleyWeight2 = -0.5f;
                parameters.worleyWeight3 = 0.3f;
                parameters.worleyWeight4 = 0.2f;
                parameters.spread = 3f;
                TextureDerivativesTests.Check("bercon_noise worley " + distances[d], new FloatBerconNoiseTexture(new NoiseSettings(SolidMapping(), parameters, 0.9f, false, NoiseSettings.Coordinates.Xyz),
                                                                                         new FloatConstantTexture(0f), new FloatConstantTexture(1f)), false);
            }

            NoiseParameters filtered = new NoiseParameters();
            filtered.noiseFunction = NoiseParameters.NoiseFunction.Simplex3D;
            filtered.fractalFunction = NoiseParameters.FractalFunction.FractionalBrownianMotion;
            filtered.levels = 3f;
            TextureDerivativesTests.Check("bercon_noise filtered", new FloatBerconNoiseTexture(new NoiseSettings(SolidMapping(), filtered, 0.5f, true, NoiseSettings.Coordinates.Xyz),
                                                                       new FloatConstantTexture(0f), new FloatConstantTexture(1f)), true, allowedOff: 0.001, minimumCompared: 2500);
            TextureDerivativesTests.Check("bercon_noise radial", new FloatBerconNoiseTexture(new NoiseSettings(SolidMapping(), filtered, 0.7f, false, NoiseSettings.Coordinates.Radial),
                                                                     new FloatConstantTexture(0f), new FloatConstantTexture(1f)), false);
            TextureDerivativesTests.Check("bercon_noise spherical", new FloatBerconNoiseTexture(new NoiseSettings(SolidMapping(), filtered, 0.7f, false, NoiseSettings.Coordinates.Spherical),
                                                                        new FloatConstantTexture(0f), new FloatConstantTexture(1f)), false);

            SpectrumTexture black = new SpectrumConstantTexture(new ConstantSpectrum(0.1f));
            SpectrumTexture white = new SpectrumConstantTexture(new RGBAlbedoSpectrum(RGBColorSpace.sRGB, new RGB(0.7f, 0.3f, 0.1f)));
            TextureDerivativesTests.Check("spectrum bercon_noise", new SpectrumBerconNoiseTexture(new NoiseSettings(SolidMapping(), filtered, 0.8f, false, NoiseSettings.Coordinates.Xyz), black, white), false);
        }

        [TEST("TextureDerivativesProcedural", "BerconWood")]
        public static void BerconWood()
        {
            WoodParameters.WoodType[] types = (WoodParameters.WoodType[])Enum.GetValues(typeof(WoodParameters.WoodType));
            FloatTexture early = new FloatConstantTexture(0.2f);
            FloatTexture late = new FloatConstantTexture(0.9f);
            FloatTexture grain = new FloatConstantTexture(0.5f);
            for (int t = 0; t < types.Length; ++t)
            {
                WoodParameters wood = new WoodParameters();
                wood.woodType = types[t];
                TextureDerivativesTests.Check("bercon_wood " + types[t], new FloatBerconWoodTexture(new WoodSettings(SolidMapping(), wood, 1.5f, 0.2f, 5f, false, false), early, late, grain),
                                              false, allowedOff: 0.001);
            }

            // Without a grain, with the grain locked to the late wood, and with the colours that differ over the surface
            WoodParameters radial = new WoodParameters();
            TextureDerivativesTests.Check("bercon_wood no grain", new FloatBerconWoodTexture(new WoodSettings(SolidMapping(), radial, 1.5f, 0f, 5f, false, false), early, late, grain),
                                          false, allowedOff: 0.001);
            TextureDerivativesTests.Check("bercon_wood locked grain", new FloatBerconWoodTexture(new WoodSettings(SolidMapping(), radial, 1.5f, 0.6f, 5f, false, true), early, late, grain),
                                          false, allowedOff: 0.001, minimumCompared: 1500);
            FloatTexture varying = new BlenderCloudsTexture(SolidMapping(), BlenderNoiseBasis.BlenderOriginal, 0.7f, 2, false, 1f, 1f);
            TextureDerivativesTests.Check("bercon_wood varying colours", new FloatBerconWoodTexture(new WoodSettings(SolidMapping(), radial, 1.5f, 0.6f, 5f, false, false), varying, late, varying),
                                          false, allowedOff: 0.001);

            WoodParameters sampled = new WoodParameters();
            sampled.samples = 3;
            TextureDerivativesTests.Check("bercon_wood filtered", new FloatBerconWoodTexture(new WoodSettings(SolidMapping(), sampled, 1.5f, 0.2f, 5f, true, false), early, late, grain),
                                          true, allowedOff: 0.001, minimumCompared: 2000);

            SpectrumTexture dark = new SpectrumConstantTexture(new ConstantSpectrum(0.1f));
            SpectrumTexture light = new SpectrumConstantTexture(new RGBAlbedoSpectrum(RGBColorSpace.sRGB, new RGB(0.7f, 0.3f, 0.1f)));
            TextureDerivativesTests.Check("spectrum bercon_wood", new SpectrumBerconWoodTexture(new WoodSettings(SolidMapping(), radial, 1.5f, 0.2f, 5f, false, false), dark, light, dark),
                                          false, allowedOff: 0.001);
        }

        [TEST("TextureDerivativesProcedural", "Distort")]
        public static void Distort()
        {
            NoiseParameters parameters = new NoiseParameters();
            parameters.noiseFunction = NoiseParameters.NoiseFunction.Simplex3D;
            FloatTexture child = new FloatBerconNoiseTexture(new NoiseSettings(SolidMapping(), parameters, 1.2f, false, NoiseSettings.Coordinates.Xyz),
                                                             new FloatConstantTexture(0f), new FloatConstantTexture(1f));
            FloatTexture shiftX = new BlenderCloudsTexture(SolidMapping(), BlenderNoiseBasis.BlenderOriginal, 0.7f, 2, false, 1f, 1f);
            FloatTexture shiftY = new BlenderBlendTexture(SolidMapping(), BlenderBlendTexture.Progression.Linear, false, 1f, 1f);
            TextureDerivativesTests.Check("distort float offsets", new FloatDistortTexture(child, new DistortOffset(null, shiftX, shiftY, shiftX, 0.4f)), false);

            // A colour for the offset, and a child of the uv: it moves with the first two components
            BlenderSpectrumTexture colour = new BlenderSpectrumTexture(new BlenderBlendTexture(SolidMapping(), BlenderBlendTexture.Progression.Quadratic, false, 1f, 1f), SpectrumType.Unbounded);
            DistortOffset byColour = new DistortOffset(colour.RGB(), null, null, null, 0.3f);
            TextureDerivativesTests.Check("distort colour offset", new FloatDistortTexture(child, byColour), false);
            FloatTexture surface = new FloatBilerpTexture(new UVMapping(2f, 3f, 0f, 0f), 0f, 1f, 0.5f, 2f);
            TextureDerivativesTests.Check("distort of a uv texture", new FloatDistortTexture(surface, new DistortOffset(null, shiftX, shiftY, shiftX, 0.4f)), false);

            SpectrumTexture dark = new SpectrumConstantTexture(new ConstantSpectrum(0.1f));
            SpectrumTexture light = new SpectrumConstantTexture(new RGBAlbedoSpectrum(RGBColorSpace.sRGB, new RGB(0.7f, 0.3f, 0.1f)));
            SpectrumTexture inner = new SpectrumBerconNoiseTexture(new NoiseSettings(SolidMapping(), parameters, 1.2f, false, NoiseSettings.Coordinates.Xyz), dark, light);
            TextureDerivativesTests.Check("spectrum distort", new SpectrumDistortTexture(inner, new DistortOffset(null, shiftX, shiftY, shiftX, 0.4f)), false);
        }

        private static TileParameters TileParametersFor(int bond, int variant)
        {
            TileParameters t = new TileParameters();
            TilePattern pattern = new TilePattern();
            if (bond < 10)
            {
                t.bond = (TileBond)bond;
                pattern.SetPreset(t.bond);
            }
            else if (bond == 10)
            {
                t.bond = TileBond.Herringbone;
            }
            else
            {
                t.bond = TileBond.Custom;
                pattern.SetPattern("0, 1, 1, 0.5 / 0.3, 1.5, 1, 1 / -0.2, 0.5, 2");
            }
            t.pattern = pattern;
            t.tileWidth = 3f + (variant & 3);
            t.tileHeight = 1.5f + 0.5f * (variant & 3);
            t.edgeWidth = 0.2f;
            t.edgeHeight = 0.15f;
            t.tileWidthVariation = (variant & 1) != 0 ? 0.15f : 0f;
            t.tileHeightVariation = (variant & 2) != 0 ? 0.1f : 0f;
            t.edgeWidthVariation = variant == 3 ? 0.4f : 0f;
            t.edgeHeightVariation = variant == 3 ? 0.3f : 0f;
            t.round = (variant & 3) != 0;
            t.cornerRadius = 0.3f;
            t.soften = (TileSoften)(variant & 3);
            t.softenRadius = 0.25f;
            t.autoScale = (variant & 4) != 0 ? TileAutoScale.UvFitAspect : TileAutoScale.UvFit;
            t.mapUv = bond % 2 == 0 || variant >= 4;
            t.flipX = variant >= 4;
            t.flipY = variant >= 4;
            t.rotation = variant >= 4 ? TileRotation.Amount : TileRotation.None;
            t.rotationAmount = 0.6f;
            t.randomScaleX = variant >= 4 ? 0.3f : 0f;
            t.randomOffsetX = variant >= 4 ? 0.2f : 0f;
            t.lockScale = true;
            t.center = true;
            t.CheckValues();
            return t;
        }

        [TEST("TextureDerivativesProcedural", "BerconTile")]
        public static void BerconTile()
        {
            FloatTexture tile = new BlenderBlendTexture(SolidMapping(), BlenderBlendTexture.Progression.Linear, false, 1f, 1f);
            FloatTexture grout = new BlenderCloudsTexture(SolidMapping(), BlenderNoiseBasis.BlenderOriginal, 0.7f, 2, false, 1f, 1f);
            FloatTexture edge = new FloatConstantTexture(0.3f);
            TileSettings.ChildCoordinates[] coordinates = (TileSettings.ChildCoordinates[])Enum.GetValues(typeof(TileSettings.ChildCoordinates));
            for (int bond = 0; bond < 12; ++bond)
            {
                for (int variant = 0; variant < 8; variant += 1)
                {
                    TileSettings settings = new TileSettings(UnitCubeMapping(), TileParametersFor(bond, variant), 0.6f, false, coordinates[(bond + variant) % coordinates.Length],
                                                             TileSettings.Output.Tile);
                    TextureDerivativesTests.Check("bercon_tile bond " + bond + " variant " + variant, new FloatBerconTileTexture(settings, tile, grout, edge), false,
                                                  allowedOff: 0.001, minimumCompared: 4000);
                }
            }

            // The outputs that are a place in the tile, with the edge of the tile locked to the grout
            TileSettings.Output[] outputs = new TileSettings.Output[] { TileSettings.Output.U, TileSettings.Output.V, TileSettings.Output.Id };
            for (int o = 0; o < outputs.Length; ++o)
            {
                TileSettings settings = new TileSettings(UnitCubeMapping(), TileParametersFor(0, 4), 0.6f, true, TileSettings.ChildCoordinates.TileUv, outputs[o]);
                TextureDerivativesTests.Check("bercon_tile output " + outputs[o], new FloatBerconTileTexture(settings, tile, grout, edge), false, allowedOff: 0.001,
                                              minimumCompared: 4000);
            }

            SpectrumTexture dark = new SpectrumConstantTexture(new ConstantSpectrum(0.1f));
            SpectrumTexture light = new SpectrumConstantTexture(new RGBAlbedoSpectrum(RGBColorSpace.sRGB, new RGB(0.7f, 0.3f, 0.1f)));
            SpectrumTexture inner = new SpectrumBerconNoiseTexture(new NoiseSettings(SolidMapping(), new NoiseParameters(), 1.2f, false, NoiseSettings.Coordinates.Xyz), dark, light);
            TileSettings spectrumSettings = new TileSettings(UnitCubeMapping(), TileParametersFor(2, 5), 0.6f, false, TileSettings.ChildCoordinates.TileUv, TileSettings.Output.Tile);
            TextureDerivativesTests.Check("spectrum bercon_tile", new SpectrumBerconTileTexture(spectrumSettings, inner, dark, light), false, allowedOff: 0.001, minimumCompared: 4000);
        }

        [TEST("TextureDerivativesProcedural", "Cloud")]
        public static void Cloud()
        {
            // radius, noise scale, turbulence, sharpness, variability, base flatness, octaves, omega, offset, spheres, size
            Float[][] settings = new Float[][]
            {
                new Float[] { 0.5f, 0.5f, 0.01f, 6f, 0.9f, 0.8f, 1, 0.5f, 0f, 0, 0.15f },
                new Float[] { 0.5f, 0.3f, 0.2f, 1.5f, 0.9f, 0.8f, 3, 0.5f, 0.4f, 0, 0.15f },
                new Float[] { 0.45f, 0.4f, 0.15f, 2f, 1f, 0.5f, 2, 0.6f, 0f, 0, 0.15f },
                new Float[] { 0.5f, 0.35f, 0.3f, 3f, 0.3f, 0.9f, 2, 0.5f, 1.3f, 0, 0.15f },
                new Float[] { 0.5f, 0.5f, 0.1f, 6f, 0.9f, 0.8f, 2, 0.5f, 0f, 5, 0.15f }
            };
            for (int i = 0; i < settings.Length; ++i)
            {
                Float[] c = settings[i];
                // The region of the comparison (-2 to 2 each way) over the cube that the cloud is in
                TextureMapping3D mapping = new PointTransformMapping(Scale(0.25f, 0.25f, 0.25f) * Translate(new Vector3f(2f, 2f, 1.3f)));
                TextureDerivativesTests.Check("cloud " + i, new FloatCloudTexture(mapping, c[0], c[1], c[2], c[3], c[4], c[5], (int)c[6], c[7], c[8], (int)c[9], c[10]), false,
                                              allowedOff: 0.001, minimumCompared: 600);
            }
        }
    }
}
