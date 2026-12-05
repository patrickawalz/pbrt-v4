// (not in pbrt-v4) texture_blender.cs
//
// The procedural textures of Blender, as LuxCore has them (slg/textures/blender_texture.cpp, from Blender's own texture code),
// ten of them, on the noise of blendernoise.cs. A scene names one the way it names any texture:
//
//     Texture "bark" "float" "blender_wood" "string woodtype" "ringnoise" "float turbulence" 8 "float noisesize" 0.5
//     Texture "bark" "spectrum" "blender_wood" ...
//
//     blender_blend             a gradient: linear, quadratic, easing, diagonal, spherical, halo, radial
//     blender_clouds            the turbulence of a noise basis, as it is or as |2 x - 1| ("hard")
//     blender_distortednoise    a noise basis at a point that another noise basis has moved
//     blender_magic             the psychedelic colours of nested sines and cosines (the one colour texture of them)
//     blender_marble            a wave of 5 (x + y + z) and a turbulence: soft, sharp or sharper
//     blender_musgrave          Musgrave's fractals: multifractal, ridged, hybrid, fBm, heterogeneous terrain
//     blender_noise             a different grey for every point, no pattern
//     blender_stucci            a turbulence on a surface noise: plastic, wall in, wall out
//     blender_voronoi           a weighted sum of the distances to the four nearest feature points of the cells
//     blender_wood              bands, rings and the two with noise, in a sine, saw or triangle wave
//
// What they have in common. All but "blender_noise" are of a point in texture space, with the mapping of every 3D texture
// ("string mapping", "point3 p0" and the rest, TextureMapping3D), so the size of the pattern is the size of the transform
// of the texture together with "noisesize" (the size of the cell of a noise, 0.25 by default) where a texture has one. All
// end in the same adjustment, Blender's brightness and contrast, and a clamp to 0 to 1:
//
//     value' = clamp((value - 0.5) * contrast + brightness - 0.5, 0, 1)         "float bright" 1, "float contrast" 1
//
// so the value is always 0 to 1, and is the bound of the texture too (no texture here needs a bound that depends on where it
// is). The noise textures take "string noisebasis" (blendernoise.cs has the ten names, "blender_original" being the default),
// "float noisesize", "integer noisedepth" (the octaves of the turbulence: 0 to 25, 2 by default) and "string noisetype", either
// "soft_noise" or "hard_noise".
//
// A float texture is the value, a spectrum texture is the grey of it (the colour of "blender_magic" is its own). The grey is
// an RGB texture upsampled as the spectrum of a colour is, as all colour textures are here (texture_rgb.cs).
//
// Where it is not LuxCore's:
//
//     blender_noise    LuxCore draws the random number from the path that hits the surface ("passThroughEvent"), a number
//                      that a texture of ours does not have; here it is a hash of the point, which makes the texture a
//                      function of the point, as every other texture is: the same point is the same grey whatever path it
//                      is seen by, and different points are independent of each other
//     musgrave         the default "lacunarity" is 2 (Blender's) and not LuxCore's 1, which stacks every octave on the same
//                      frequency
//
// The classes:
//
//     BlenderTexture             the float texture all ten are, with the adjustment, the bounds and the colour
//     BlenderMappedTexture       the eight that are a function of a point: the mapping, and the function
//     BlenderBlendTexture, BlenderCloudsTexture, BlenderDistortedNoiseTexture, BlenderMarbleTexture, BlenderMusgraveTexture,
//     BlenderStucciTexture, BlenderVoronoiTexture, BlenderWoodTexture
//     BlenderMagicTexture        a colour from the mapped point, which is why it is not one of them
//     BlenderNoiseTexture        no mapping at all
//     BlenderSpectrumTexture     the grey (or the colour) of any of them as a spectrum

using System;

namespace pbrt
{
    using static pbrt;

    // BlenderWave Definition
    public enum BlenderWave
    {
        Sine,
        Saw,
        Triangle
    }

    // BlenderTexture Definition
    public abstract unsafe class BlenderTexture : FloatTexture
    {
        // BlenderTexture Public Methods
        protected BlenderTexture(Float brightness, Float contrast)
        {
            this.brightness = (float)brightness;
            this.contrast = (float)contrast;
        }

        // The value is clamped to 0 to 1 by the adjustment
        public override Float MinValue()
        {
            return 0;
        }

        public override Float MaxValue()
        {
            return 1;
        }

        // The colour of the texture, a grey of its value unless it is "blender_magic"
        public virtual RGB Color(TextureEvalContext ctx)
        {
            Float value = Evaluate(ctx);
            return new RGB(value, value, value);
        }

        // One of the ten, by its name in the scene file
        public static BlenderTexture Create(string name, Transform renderFromTexture, TextureParameterDictionary parameters, FileLoc loc, Allocator alloc)
        {
            switch (name)
            {
                case "blender_blend":
                    return BlenderBlendTexture.Create(renderFromTexture, parameters, loc, alloc);
                case "blender_clouds":
                    return BlenderCloudsTexture.Create(renderFromTexture, parameters, loc, alloc);
                case "blender_distortednoise":
                    return BlenderDistortedNoiseTexture.Create(renderFromTexture, parameters, loc, alloc);
                case "blender_magic":
                    return BlenderMagicTexture.Create(renderFromTexture, parameters, loc, alloc);
                case "blender_marble":
                    return BlenderMarbleTexture.Create(renderFromTexture, parameters, loc, alloc);
                case "blender_musgrave":
                    return BlenderMusgraveTexture.Create(renderFromTexture, parameters, loc, alloc);
                case "blender_noise":
                    return BlenderNoiseTexture.Create(parameters);
                case "blender_stucci":
                    return BlenderStucciTexture.Create(renderFromTexture, parameters, loc, alloc);
                case "blender_voronoi":
                    return BlenderVoronoiTexture.Create(renderFromTexture, parameters, loc, alloc);
                case "blender_wood":
                    return BlenderWoodTexture.Create(renderFromTexture, parameters, loc, alloc);
            }
            ErrorExit(loc, StringPrintf("%s: Blender texture type unknown.", name));
            return null;
        }

        // The derivatives of the colour of the texture along the two directions of the surface (a grey of the value's, unless it is
        // "blender_magic")
        public virtual void ColorDerivatives(TextureEvalContext ctx, TextureDirections directions, RGB* dfdu, RGB* dfdv)
        {
            Float du = 0;
            Float dv = 0;
            EvaluateDerivatives(ctx, directions, dfdu != null ? &du : null, dfdv != null ? &dv : null);
            if (dfdu != null)
            {
                *dfdu = new RGB(du, du, du);
            }
            if (dfdv != null)
            {
                *dfdv = new RGB(dv, dv, dv);
            }
        }

        // BlenderTexture Protected Methods

        // The slope of the adjustment at a value before it: the contrast between its two clamps, and 0 where it clamps
        protected float AdjustSlope(float value)
        {
            float adjusted = (value - 0.5f) * contrast + brightness - 0.5f;
            return (adjusted < 0f || adjusted > 1f) ? 0f : contrast;
        }

        // The slope of the waveform by its angle
        protected static float WaveDerivative(BlenderWave wave, float angle)
        {
            switch (wave)
            {
                case BlenderWave.Saw:
                    return BlenderNoise.SawWaveDerivative(angle);
                case BlenderWave.Triangle:
                    return BlenderNoise.TriangleWaveDerivative(angle);
                default:
                    return BlenderNoise.SineWaveDerivative(angle);
            }
        }

        // Blender's brightness and contrast, and the clamp
        protected float Adjust(float value)
        {
            value = (value - 0.5f) * contrast + brightness - 0.5f;
            if (value < 0f)
            {
                return 0f;
            }
            if (value > 1f)
            {
                return 1f;
            }
            return value;
        }

        // The parameters the Blender textures have in common
        protected static float ReadBrightness(TextureParameterDictionary parameters)
        {
            return (float)parameters.GetOneFloat("bright", 1f);
        }

        protected static float ReadContrast(TextureParameterDictionary parameters)
        {
            return (float)parameters.GetOneFloat("contrast", 1f);
        }

        protected static float ReadNoiseSize(TextureParameterDictionary parameters)
        {
            return (float)parameters.GetOneFloat("noisesize", 0.25f);
        }

        // The octaves of a turbulence: 0 to 25, as Blender has them
        protected static int ReadNoiseDepth(TextureParameterDictionary parameters)
        {
            return Math.Clamp(parameters.GetOneInt("noisedepth", 2), 0, 25);
        }

        protected static bool ReadHard(TextureParameterDictionary parameters, FileLoc loc)
        {
            return ReadChoice(parameters, "noisetype", "soft_noise", new string[] { "soft_noise", "hard_noise" },
                              new bool[] { false, true }, loc);
        }

        protected static BlenderNoiseBasis ReadBasis(TextureParameterDictionary parameters, string parameter, FileLoc loc)
        {
            string name = parameters.GetOneString(parameter, "blender_original");
            if (!BlenderNoise.TryParseBasis(name, out BlenderNoiseBasis basis))
            {
                ErrorExit(loc, StringPrintf("\"%s\": unknown noise basis \"%s\".", parameter, name));
            }
            return basis;
        }

        protected static BlenderWave ReadWave(TextureParameterDictionary parameters, FileLoc loc)
        {
            return ReadChoice(parameters, "noisebasis2", "sin", new string[] { "sin", "saw", "tri" },
                              new BlenderWave[] { BlenderWave.Sine, BlenderWave.Saw, BlenderWave.Triangle }, loc);
        }

        // The string parameter that is one of a list of names, as the value of the same place in a list of values
        protected static T ReadChoice<T>(TextureParameterDictionary parameters, string parameter, string defaultName, string[] names, T[] values, FileLoc loc)
        {
            string name = parameters.GetOneString(parameter, defaultName);
            for (int i = 0; i < names.Length; ++i)
            {
                if (names[i] == name)
                {
                    return values[i];
                }
            }
            ErrorExit(loc, StringPrintf("\"%s\": unknown value \"%s\".", parameter, name));
            return values[0];
        }

        // The wave of an angle
        protected static float Wave(BlenderWave wave, float angle)
        {
            switch (wave)
            {
                case BlenderWave.Saw:
                    return BlenderNoise.SawWave(angle);
                case BlenderWave.Triangle:
                    return BlenderNoise.TriangleWave(angle);
                default:
                    return BlenderNoise.SineWave(angle);
            }
        }

        // BlenderTexture Private Members
        private float brightness, contrast;
    }

    // BlenderMappedTexture Definition
    // The Blender textures of a point of texture space
    public abstract unsafe class BlenderMappedTexture : BlenderTexture
    {
        // BlenderMappedTexture Public Methods
        protected BlenderMappedTexture(TextureMapping3D mapping, Float brightness, Float contrast) : base(brightness, contrast)
        {
            this.mapping = mapping;
        }

        public override Float Evaluate(TextureEvalContext ctx)
        {
            TexCoord3D c = mapping.Map(ctx);
            return Adjust(Value((float)c.p.x, (float)c.p.y, (float)c.p.z));
        }

        // The value at a point, before the brightness and the contrast
        protected abstract float Value(float x, float y, float z);

        // The gradient of the value by the point, before the brightness and the contrast
        protected abstract NoisePoint Gradient(float x, float y, float z);

        public override bool HasAnalyticDerivatives()
        {
            return true;
        }

        // The derivative by the mapped point, along the mapping's change of it with the two directions of the surface
        protected override Float ValueAndDerivatives(TextureEvalContext ctx, TextureDirections directions, Float* dfdu, Float* dfdv)
        {
            TexCoord3D c = mapping.Map(ctx);
            float x = (float)c.p.x;
            float y = (float)c.p.y;
            float z = (float)c.p.z;
            float value = Value(x, y, z);
            if (dfdu != null || dfdv != null)
            {
                NoisePoint gradient = Gradient(x, y, z) * AdjustSlope(value);
                Vector3f dpdu = default;
                Vector3f dpdv = default;
                mapping.MapDerivatives(ctx, directions, dfdu != null ? &dpdu : null, dfdv != null ? &dpdv : null);
                if (dfdu != null)
                {
                    *dfdu = gradient.x * dpdu.x + gradient.y * dpdu.y + gradient.z * dpdu.z;
                }
                if (dfdv != null)
                {
                    *dfdv = gradient.x * dpdv.x + gradient.y * dpdv.y + gradient.z * dpdv.z;
                }
            }
            return Adjust(value);
        }

        // BlenderMappedTexture Protected Members
        protected TextureMapping3D mapping;
    }

    // BlenderBlendTexture Definition
    public sealed unsafe class BlenderBlendTexture : BlenderMappedTexture
    {
        // The progression of the gradient from 0 to 1
        public enum Progression
        {
            Linear,
            Quadratic,
            Easing,
            Diagonal,
            Spherical,
            Halo,
            Radial
        }

        // BlenderBlendTexture Public Methods
        public BlenderBlendTexture(TextureMapping3D mapping, Progression progression, bool vertical, Float brightness, Float contrast)
            : base(mapping, brightness, contrast)
        {
            this.progression = progression;
            this.vertical = vertical;
        }

        public override string ToString()
        {
            return StringPrintf("[ BlenderBlendTexture mapping: %s progression: %s vertical: %s ]", mapping, progression, vertical);
        }

        public static BlenderBlendTexture Create(Transform renderFromTexture, TextureParameterDictionary parameters, FileLoc loc, Allocator alloc)
        {
            TextureMapping3D map = TextureMapping3D.Create(parameters, renderFromTexture, loc, alloc);
            Progression progression = ReadChoice(parameters, "progressiontype", "linear",
                new string[] { "linear", "quadratic", "easing", "diagonal", "spherical", "halo", "radial" },
                new Progression[] { Progression.Linear, Progression.Quadratic, Progression.Easing, Progression.Diagonal,
                                    Progression.Spherical, Progression.Halo, Progression.Radial }, loc);
            bool vertical = ReadChoice(parameters, "direction", "horizontal", new string[] { "horizontal", "vertical" },
                                       new bool[] { false, true }, loc);
            return new BlenderBlendTexture(map, progression, vertical, ReadBrightness(parameters), ReadContrast(parameters));
        }

        protected override float Value(float pointX, float pointY, float pointZ)
        {
            // The axes of the gradient: along x for horizontal, along y for vertical
            float x = vertical ? pointY : pointX;
            float y = vertical ? pointX : pointY;
            float result;
            switch (progression)
            {
                case Progression.Linear:
                    result = (1f + x) / 2f;
                    break;
                case Progression.Quadratic:
                    result = (1f + x) / 2f;
                    if (result < 0f)
                    {
                        result = 0f;
                    }
                    else
                    {
                        result *= result;
                    }
                    break;
                case Progression.Easing:
                    result = (1f + x) / 2f;
                    if (result <= 0f)
                    {
                        result = 0f;
                    }
                    else if (result >= 1f)
                    {
                        result = 1f;
                    }
                    else
                    {
                        float squared = result * result;
                        result = 3f * squared - 2f * squared * result;
                    }
                    break;
                case Progression.Diagonal:
                    result = (2f + x + y) / 4f;
                    break;
                case Progression.Radial:
                    // (a double: LuxCore divides by 2 pi in double precision)
                    result = (float)(MathF.Atan2(y, x) / (2.0 * Math.PI) + 0.5f);
                    break;
                default:
                    // Spherical and halo, the halo being the square of the sphere
                    result = 1f - MathF.Sqrt(x * x + y * y + pointZ * pointZ);
                    if (result < 0f)
                    {
                        result = 0f;
                    }
                    if (progression == Progression.Halo)
                    {
                        result *= result;
                    }
                    break;
            }
            return result;
        }

        protected override NoisePoint Gradient(float pointX, float pointY, float pointZ)
        {
            // The gradient by the axes of the progression (x along it, y across it), then back to the axes of space
            float x = vertical ? pointY : pointX;
            float y = vertical ? pointX : pointY;
            float slopeX = 0f;
            float slopeY = 0f;
            float slopeZ = 0f;
            switch (progression)
            {
                case Progression.Linear:
                    slopeX = 0.5f;
                    break;
                case Progression.Quadratic:
                    {
                        // (r)^2 with r = (1 + x) / 2 has the slope r, and none where r is below 0
                        float result = (1f + x) / 2f;
                        slopeX = result < 0f ? 0f : result;
                        break;
                    }
                case Progression.Easing:
                    {
                        // 3 r^2 - 2 r^3 has the slope 3 r (1 - r) in x, and none outside 0 to 1
                        float result = (1f + x) / 2f;
                        slopeX = (result <= 0f || result >= 1f) ? 0f : 3f * result * (1f - result);
                        break;
                    }
                case Progression.Diagonal:
                    slopeX = 0.25f;
                    slopeY = 0.25f;
                    break;
                case Progression.Radial:
                    {
                        // The angle of the point, atan2(y, x), has the slope (-y, x) / (x^2 + y^2), then over 2 pi
                        float lengthSquared = x * x + y * y;
                        if (lengthSquared > 0f)
                        {
                            float scale = (float)(1.0 / (2.0 * Math.PI)) / lengthSquared;
                            slopeX = -y * scale;
                            slopeY = x * scale;
                        }
                        break;
                    }
                default:
                    {
                        // 1 - |p| has the slope -p / |p| (0 at the origin), none where it is below 0, and the halo squares it
                        float length = MathF.Sqrt(x * x + y * y + pointZ * pointZ);
                        float result = 1f - length;
                        if (result >= 0f && length > 0f)
                        {
                            float factor = (progression == Progression.Halo) ? -2f * result / length : -1f / length;
                            slopeX = factor * x;
                            slopeY = factor * y;
                            slopeZ = factor * pointZ;
                        }
                        break;
                    }
            }
            return vertical ? new NoisePoint(slopeY, slopeX, slopeZ) : new NoisePoint(slopeX, slopeY, slopeZ);
        }

        private Progression progression;
        private bool vertical;
    }

    // BlenderCloudsTexture Definition
    public sealed unsafe class BlenderCloudsTexture : BlenderMappedTexture
    {
        // BlenderCloudsTexture Public Methods
        public BlenderCloudsTexture(TextureMapping3D mapping, BlenderNoiseBasis basis, Float noiseSize, int noiseDepth, bool hard, Float brightness, Float contrast)
            : base(mapping, brightness, contrast)
        {
            this.basis = basis;
            this.noiseSize = (float)noiseSize;
            this.noiseDepth = noiseDepth;
            this.hard = hard;
        }

        public override string ToString()
        {
            return StringPrintf("[ BlenderCloudsTexture mapping: %s basis: %s noiseSize: %f noiseDepth: %d hard: %s ]", mapping, basis, noiseSize, noiseDepth, hard);
        }

        public static BlenderCloudsTexture Create(Transform renderFromTexture, TextureParameterDictionary parameters, FileLoc loc, Allocator alloc)
        {
            TextureMapping3D map = TextureMapping3D.Create(parameters, renderFromTexture, loc, alloc);
            return new BlenderCloudsTexture(map, ReadBasis(parameters, "noisebasis", loc), ReadNoiseSize(parameters), ReadNoiseDepth(parameters),
                                            ReadHard(parameters, loc), ReadBrightness(parameters), ReadContrast(parameters));
        }

        protected override float Value(float x, float y, float z)
        {
            return BlenderNoise.Turbulence(noiseSize, x, y, z, noiseDepth, hard, basis);
        }

        protected override NoisePoint Gradient(float x, float y, float z)
        {
            return BlenderNoise.TurbulenceDerivative(noiseSize, x, y, z, noiseDepth, hard, basis);
        }

        private BlenderNoiseBasis basis;
        private float noiseSize;
        private int noiseDepth;
        private bool hard;
    }

    // BlenderDistortedNoiseTexture Definition
    public sealed unsafe class BlenderDistortedNoiseTexture : BlenderMappedTexture
    {
        // BlenderDistortedNoiseTexture Public Methods
        public BlenderDistortedNoiseTexture(TextureMapping3D mapping, BlenderNoiseBasis distortionBasis, BlenderNoiseBasis basis, Float distortion,
                                            Float noiseSize, Float brightness, Float contrast) : base(mapping, brightness, contrast)
        {
            this.distortionBasis = distortionBasis;
            this.basis = basis;
            this.distortion = (float)distortion;
            this.noiseSize = (float)noiseSize;
        }

        public override string ToString()
        {
            return StringPrintf("[ BlenderDistortedNoiseTexture mapping: %s distortionBasis: %s basis: %s distortion: %f noiseSize: %f ]",
                                mapping, distortionBasis, basis, distortion, noiseSize);
        }

        public static BlenderDistortedNoiseTexture Create(Transform renderFromTexture, TextureParameterDictionary parameters, FileLoc loc, Allocator alloc)
        {
            TextureMapping3D map = TextureMapping3D.Create(parameters, renderFromTexture, loc, alloc);
            return new BlenderDistortedNoiseTexture(map, ReadBasis(parameters, "noise_distortion", loc), ReadBasis(parameters, "noisebasis", loc),
                                                    parameters.GetOneFloat("distortion", 1f), ReadNoiseSize(parameters),
                                                    ReadBrightness(parameters), ReadContrast(parameters));
        }

        protected override float Value(float x, float y, float z)
        {
            // The point is scaled by the reciprocal of the size of the noise, unless it is 0
            float scale = (MathF.Abs(noiseSize) > 0.00001f) ? 1f / noiseSize : 1f;
            return BlenderNoise.DistortedNoise(x * scale, y * scale, z * scale, distortion, distortionBasis, basis);
        }

        protected override NoisePoint Gradient(float x, float y, float z)
        {
            float scale = (MathF.Abs(noiseSize) > 0.00001f) ? 1f / noiseSize : 1f;
            return BlenderNoise.DistortedNoiseDerivative(x * scale, y * scale, z * scale, distortion, distortionBasis, basis) * scale;
        }

        private BlenderNoiseBasis distortionBasis, basis;
        private float distortion, noiseSize;
    }

    // BlenderMagicTexture Definition
    // The colour of nested sines and cosines of the three sums of the coordinates, the nest as deep as "noisedepth" (0 to 10)
    // and each step of it scaled by turbulence / 5
    public sealed unsafe class BlenderMagicTexture : BlenderTexture
    {
        // BlenderMagicTexture Public Methods
        public BlenderMagicTexture(TextureMapping3D mapping, int noiseDepth, Float turbulence, Float brightness, Float contrast)
            : base(brightness, contrast)
        {
            this.mapping = mapping;
            this.noiseDepth = noiseDepth;
            this.turbulence = (float)turbulence;
        }

        // The value is the luminance of the colour, as LuxCore has it (its spectrum's Y)
        public override Float Evaluate(TextureEvalContext ctx)
        {
            RGB color = Color(ctx);
            return 0.212671f * color.r + 0.715160f * color.g + 0.072169f * color.b;
        }

        public override bool HasAnalyticDerivatives()
        {
            return true;
        }

        // The luminance of the colour, so its derivative is that of the colour's, weighted
        protected override Float ValueAndDerivatives(TextureEvalContext ctx, TextureDirections directions, Float* dfdu, Float* dfdv)
        {
            if (dfdu != null || dfdv != null)
            {
                RGB du = default;
                RGB dv = default;
                ColorDerivatives(ctx, directions, dfdu != null ? &du : null, dfdv != null ? &dv : null);
                if (dfdu != null)
                {
                    *dfdu = 0.212671f * du.r + 0.715160f * du.g + 0.072169f * du.b;
                }
                if (dfdv != null)
                {
                    *dfdv = 0.212671f * dv.r + 0.715160f * dv.g + 0.072169f * dv.b;
                }
            }
            return Evaluate(ctx);
        }

        // The nest of sines and cosines, each step with the gradient of its value by the point: a step that is f(a combination of the three
        // values so far) has the gradient of that combination times f'. The steps are the ones of Color(), each followed by its scale.
        public override void ColorDerivatives(TextureEvalContext ctx, TextureDirections directions, RGB* dfdu, RGB* dfdv)
        {
            TexCoord3D c = mapping.Map(ctx);
            float px = (float)c.p.x, py = (float)c.p.y, pz = (float)c.p.z;

            float turb = turbulence / 5f;
            float angleX = (px + py + pz) * 5f;
            float angleY = (-px + py - pz) * 5f;
            float angleZ = (-px - py + pz) * 5f;
            float x = MathF.Sin(angleX);
            float y = MathF.Cos(angleY);
            float z = -MathF.Cos(angleZ);
            NoisePoint gradientX = new NoisePoint(5f * MathF.Cos(angleX), 5f * MathF.Cos(angleX), 5f * MathF.Cos(angleX));
            NoisePoint gradientY = new NoisePoint(5f * MathF.Sin(angleY), -5f * MathF.Sin(angleY), 5f * MathF.Sin(angleY));
            NoisePoint gradientZ = new NoisePoint(-5f * MathF.Sin(angleZ), -5f * MathF.Sin(angleZ), 5f * MathF.Sin(angleZ));
            if (noiseDepth > 0)
            {
                x *= turb;
                y *= turb;
                z *= turb;
                gradientX = gradientX * turb;
                gradientY = gradientY * turb;
                gradientZ = gradientZ * turb;
                float argument = x - y + z;
                NoisePoint next = (gradientX + gradientY * -1f + gradientZ) * MathF.Sin(argument);
                y = -MathF.Cos(argument) * turb;
                gradientY = next * turb;
            }
            if (noiseDepth > 1)
            {
                float argument = x - y - z;
                NoisePoint next = (gradientX + gradientY * -1f + gradientZ * -1f) * -MathF.Sin(argument);
                x = MathF.Cos(argument) * turb;
                gradientX = next * turb;
            }
            if (noiseDepth > 2)
            {
                float argument = -x - y - z;
                NoisePoint next = (gradientX * -1f + gradientY * -1f + gradientZ * -1f) * MathF.Cos(argument);
                z = MathF.Sin(argument) * turb;
                gradientZ = next * turb;
            }
            if (noiseDepth > 3)
            {
                float argument = -x + y - z;
                NoisePoint next = (gradientX * -1f + gradientY + gradientZ * -1f) * MathF.Sin(argument);
                x = -MathF.Cos(argument) * turb;
                gradientX = next * turb;
            }
            if (noiseDepth > 4)
            {
                float argument = -x + y + z;
                NoisePoint next = (gradientX * -1f + gradientY + gradientZ) * -MathF.Cos(argument);
                y = -MathF.Sin(argument) * turb;
                gradientY = next * turb;
            }
            if (noiseDepth > 5)
            {
                float argument = -x + y + z;
                NoisePoint next = (gradientX * -1f + gradientY + gradientZ) * MathF.Sin(argument);
                y = -MathF.Cos(argument) * turb;
                gradientY = next * turb;
            }
            if (noiseDepth > 6)
            {
                float argument = x + y + z;
                NoisePoint next = (gradientX + gradientY + gradientZ) * -MathF.Sin(argument);
                x = MathF.Cos(argument) * turb;
                gradientX = next * turb;
            }
            if (noiseDepth > 7)
            {
                float argument = x + y - z;
                NoisePoint next = (gradientX + gradientY + gradientZ * -1f) * MathF.Cos(argument);
                z = MathF.Sin(argument) * turb;
                gradientZ = next * turb;
            }
            if (noiseDepth > 8)
            {
                float argument = -x - y + z;
                NoisePoint next = (gradientX * -1f + gradientY * -1f + gradientZ) * MathF.Sin(argument);
                x = -MathF.Cos(argument) * turb;
                gradientX = next * turb;
            }
            if (noiseDepth > 9)
            {
                float argument = x - y + z;
                NoisePoint next = (gradientX + gradientY * -1f + gradientZ) * -MathF.Cos(argument);
                y = -MathF.Sin(argument) * turb;
                gradientY = next * turb;
            }
            if (turb != 0f)
            {
                turb *= 2f;
                x /= turb;
                y /= turb;
                z /= turb;
                gradientX = gradientX * (1f / turb);
                gradientY = gradientY * (1f / turb);
                gradientZ = gradientZ * (1f / turb);
            }

            // The channels are 0.5 less each, adjusted: a slope of the contrast (and the minus of the one of the value) between the clamps
            NoisePoint red = gradientX * -AdjustSlope(0.5f - x);
            NoisePoint green = gradientY * -AdjustSlope(0.5f - y);
            NoisePoint blue = gradientZ * -AdjustSlope(0.5f - z);
            Vector3f dpdu = default;
            Vector3f dpdv = default;
            mapping.MapDerivatives(ctx, directions, dfdu != null ? &dpdu : null, dfdv != null ? &dpdv : null);
            if (dfdu != null)
            {
                *dfdu = new RGB(red.x * dpdu.x + red.y * dpdu.y + red.z * dpdu.z, green.x * dpdu.x + green.y * dpdu.y + green.z * dpdu.z,
                                blue.x * dpdu.x + blue.y * dpdu.y + blue.z * dpdu.z);
            }
            if (dfdv != null)
            {
                *dfdv = new RGB(red.x * dpdv.x + red.y * dpdv.y + red.z * dpdv.z, green.x * dpdv.x + green.y * dpdv.y + green.z * dpdv.z,
                                blue.x * dpdv.x + blue.y * dpdv.y + blue.z * dpdv.z);
            }
        }

        public override RGB Color(TextureEvalContext ctx)
        {
            TexCoord3D c = mapping.Map(ctx);
            float px = (float)c.p.x, py = (float)c.p.y, pz = (float)c.p.z;

            float turb = turbulence / 5f;
            float x = MathF.Sin((px + py + pz) * 5f);
            float y = MathF.Cos((-px + py - pz) * 5f);
            float z = -MathF.Cos((-px - py + pz) * 5f);
            // Each step of the nest is in the one before it, so a depth takes the steps up to it
            if (noiseDepth > 0)
            {
                x *= turb;
                y *= turb;
                z *= turb;
                y = -MathF.Cos(x - y + z);
                y *= turb;
            }
            if (noiseDepth > 1)
            {
                x = MathF.Cos(x - y - z);
                x *= turb;
            }
            if (noiseDepth > 2)
            {
                z = MathF.Sin(-x - y - z);
                z *= turb;
            }
            if (noiseDepth > 3)
            {
                x = -MathF.Cos(-x + y - z);
                x *= turb;
            }
            if (noiseDepth > 4)
            {
                y = -MathF.Sin(-x + y + z);
                y *= turb;
            }
            if (noiseDepth > 5)
            {
                y = -MathF.Cos(-x + y + z);
                y *= turb;
            }
            if (noiseDepth > 6)
            {
                x = MathF.Cos(x + y + z);
                x *= turb;
            }
            if (noiseDepth > 7)
            {
                z = MathF.Sin(x + y - z);
                z *= turb;
            }
            if (noiseDepth > 8)
            {
                x = -MathF.Cos(-x - y + z);
                x *= turb;
            }
            if (noiseDepth > 9)
            {
                y = -MathF.Sin(x - y + z);
                y *= turb;
            }
            if (turb != 0f)
            {
                turb *= 2f;
                x /= turb;
                y /= turb;
                z /= turb;
            }
            return new RGB(Adjust(0.5f - x), Adjust(0.5f - y), Adjust(0.5f - z));
        }

        public override string ToString()
        {
            return StringPrintf("[ BlenderMagicTexture mapping: %s noiseDepth: %d turbulence: %f ]", mapping, noiseDepth, turbulence);
        }

        public static BlenderMagicTexture Create(Transform renderFromTexture, TextureParameterDictionary parameters, FileLoc loc, Allocator alloc)
        {
            TextureMapping3D map = TextureMapping3D.Create(parameters, renderFromTexture, loc, alloc);
            return new BlenderMagicTexture(map, ReadNoiseDepth(parameters), parameters.GetOneFloat("turbulence", 5f),
                                           ReadBrightness(parameters), ReadContrast(parameters));
        }

        private TextureMapping3D mapping;
        private int noiseDepth;
        private float turbulence;
    }

    // BlenderMarbleTexture Definition
    public sealed unsafe class BlenderMarbleTexture : BlenderMappedTexture
    {
        // The sharpness of the bands: the wave, its square root, the square root of that
        public enum Sharpness
        {
            Soft,
            Sharp,
            Sharper
        }

        // BlenderMarbleTexture Public Methods
        public BlenderMarbleTexture(TextureMapping3D mapping, Sharpness sharpness, BlenderNoiseBasis basis, BlenderWave wave, Float noiseSize,
                                    Float turbulence, int noiseDepth, bool hard, Float brightness, Float contrast) : base(mapping, brightness, contrast)
        {
            this.sharpness = sharpness;
            this.basis = basis;
            this.wave = wave;
            this.noiseSize = (float)noiseSize;
            this.turbulence = (float)turbulence;
            this.noiseDepth = noiseDepth;
            this.hard = hard;
        }

        public override string ToString()
        {
            return StringPrintf("[ BlenderMarbleTexture mapping: %s sharpness: %s basis: %s wave: %s noiseSize: %f turbulence: %f noiseDepth: %d hard: %s ]",
                                mapping, sharpness, basis, wave, noiseSize, turbulence, noiseDepth, hard);
        }

        public static BlenderMarbleTexture Create(Transform renderFromTexture, TextureParameterDictionary parameters, FileLoc loc, Allocator alloc)
        {
            TextureMapping3D map = TextureMapping3D.Create(parameters, renderFromTexture, loc, alloc);
            Sharpness sharpness = ReadChoice(parameters, "marbletype", "soft", new string[] { "soft", "sharp", "sharper" },
                                             new Sharpness[] { Sharpness.Soft, Sharpness.Sharp, Sharpness.Sharper }, loc);
            return new BlenderMarbleTexture(map, sharpness, ReadBasis(parameters, "noisebasis", loc), ReadWave(parameters, loc), ReadNoiseSize(parameters),
                                            parameters.GetOneFloat("turbulence", 5f), ReadNoiseDepth(parameters), ReadHard(parameters, loc),
                                            ReadBrightness(parameters), ReadContrast(parameters));
        }

        protected override float Value(float x, float y, float z)
        {
            float angle = 5f * (x + y + z) + turbulence * BlenderNoise.Turbulence(noiseSize, x, y, z, noiseDepth, hard, basis);
            float result = Wave(wave, angle);
            if (sharpness == Sharpness.Sharp)
            {
                result = MathF.Sqrt(result);
            }
            else if (sharpness == Sharpness.Sharper)
            {
                result = MathF.Sqrt(MathF.Sqrt(result));
            }
            return result;
        }

        // The square roots of the sharper bands have an infinite slope where the wave is 0, which is given as 0
        protected override NoisePoint Gradient(float x, float y, float z)
        {
            float angle = 5f * (x + y + z) + turbulence * BlenderNoise.Turbulence(noiseSize, x, y, z, noiseDepth, hard, basis);
            NoisePoint turbulenceGradient = BlenderNoise.TurbulenceDerivative(noiseSize, x, y, z, noiseDepth, hard, basis);
            float result = Wave(wave, angle);
            float slope = WaveDerivative(wave, angle);
            if (sharpness == Sharpness.Sharp)
            {
                slope = result > 0f ? slope * 0.5f / MathF.Sqrt(result) : 0f;
            }
            else if (sharpness == Sharpness.Sharper)
            {
                float root = MathF.Sqrt(result);
                slope = (result > 0f && root > 0f) ? slope * 0.5f / root * 0.5f / MathF.Sqrt(root) : 0f;
            }
            return new NoisePoint(5f + turbulence * turbulenceGradient.x, 5f + turbulence * turbulenceGradient.y, 5f + turbulence * turbulenceGradient.z) * slope;
        }

        private Sharpness sharpness;
        private BlenderNoiseBasis basis;
        private BlenderWave wave;
        private float noiseSize, turbulence;
        private int noiseDepth;
        private bool hard;
    }

    // BlenderMusgraveTexture Definition
    public sealed unsafe class BlenderMusgraveTexture : BlenderMappedTexture
    {
        // The fractal, after Musgrave (blendernoise.cs has each)
        public enum FractalType
        {
            MultiFractal,
            RidgedMultiFractal,
            HybridMultiFractal,
            FBm,
            HeteroTerrain
        }

        // BlenderMusgraveTexture Public Methods
        public BlenderMusgraveTexture(TextureMapping3D mapping, FractalType type, BlenderNoiseBasis basis, Float dimension, Float intensity,
                                      Float lacunarity, Float offset, Float gain, Float octaves, Float noiseSize, Float brightness, Float contrast)
            : base(mapping, brightness, contrast)
        {
            this.type = type;
            this.basis = basis;
            this.dimension = (float)dimension;
            this.intensity = (float)intensity;
            this.lacunarity = (float)lacunarity;
            this.offset = (float)offset;
            this.gain = (float)gain;
            this.octaves = (float)octaves;
            this.noiseSize = (float)noiseSize;
        }

        public override string ToString()
        {
            return StringPrintf("[ BlenderMusgraveTexture mapping: %s type: %s basis: %s dimension: %f intensity: %f lacunarity: %f offset: %f gain: %f octaves: %f noiseSize: %f ]",
                                mapping, type, basis, dimension, intensity, lacunarity, offset, gain, octaves, noiseSize);
        }

        public static BlenderMusgraveTexture Create(Transform renderFromTexture, TextureParameterDictionary parameters, FileLoc loc, Allocator alloc)
        {
            TextureMapping3D map = TextureMapping3D.Create(parameters, renderFromTexture, loc, alloc);
            FractalType type = ReadChoice(parameters, "musgravetype", "multifractal",
                new string[] { "multifractal", "ridged_multifractal", "hybrid_multifractal", "fBM", "hetero_terrain" },
                new FractalType[] { FractalType.MultiFractal, FractalType.RidgedMultiFractal, FractalType.HybridMultiFractal,
                                    FractalType.FBm, FractalType.HeteroTerrain }, loc);
            return new BlenderMusgraveTexture(map, type, ReadBasis(parameters, "noisebasis", loc), parameters.GetOneFloat("dimension", 1f),
                                              parameters.GetOneFloat("intensity", 1f), parameters.GetOneFloat("lacunarity", 2f),
                                              parameters.GetOneFloat("offset", 1f), parameters.GetOneFloat("gain", 1f),
                                              parameters.GetOneFloat("octaves", 2f), ReadNoiseSize(parameters),
                                              ReadBrightness(parameters), ReadContrast(parameters));
        }

        protected override float Value(float x, float y, float z)
        {
            float scale = (MathF.Abs(noiseSize) > 0.00001f) ? 1f / noiseSize : 1f;
            x *= scale;
            y *= scale;
            z *= scale;
            float result;
            switch (type)
            {
                case FractalType.FBm:
                    result = BlenderNoise.FBm(x, y, z, dimension, lacunarity, octaves, basis);
                    break;
                case FractalType.RidgedMultiFractal:
                    result = BlenderNoise.RidgedMultiFractal(x, y, z, dimension, lacunarity, octaves, offset, gain, basis);
                    break;
                case FractalType.HybridMultiFractal:
                    result = BlenderNoise.HybridMultiFractal(x, y, z, dimension, lacunarity, octaves, offset, gain, basis);
                    break;
                case FractalType.HeteroTerrain:
                    result = BlenderNoise.HeteroTerrain(x, y, z, dimension, lacunarity, octaves, offset, basis);
                    break;
                default:
                    result = BlenderNoise.MultiFractal(x, y, z, dimension, lacunarity, octaves, basis);
                    break;
            }
            return result * intensity;
        }

        protected override NoisePoint Gradient(float x, float y, float z)
        {
            float scale = (MathF.Abs(noiseSize) > 0.00001f) ? 1f / noiseSize : 1f;
            x *= scale;
            y *= scale;
            z *= scale;
            NoisePoint result;
            switch (type)
            {
                case FractalType.FBm:
                    result = BlenderNoise.FBmDerivative(x, y, z, dimension, lacunarity, octaves, basis);
                    break;
                case FractalType.RidgedMultiFractal:
                    result = BlenderNoise.RidgedMultiFractalDerivative(x, y, z, dimension, lacunarity, octaves, offset, gain, basis);
                    break;
                case FractalType.HybridMultiFractal:
                    result = BlenderNoise.HybridMultiFractalDerivative(x, y, z, dimension, lacunarity, octaves, offset, gain, basis);
                    break;
                case FractalType.HeteroTerrain:
                    result = BlenderNoise.HeteroTerrainDerivative(x, y, z, dimension, lacunarity, octaves, offset, basis);
                    break;
                default:
                    result = BlenderNoise.MultiFractalDerivative(x, y, z, dimension, lacunarity, octaves, basis);
                    break;
            }
            return result * (intensity * scale);
        }

        private FractalType type;
        private BlenderNoiseBasis basis;
        private float dimension, intensity, lacunarity, offset, gain, octaves, noiseSize;
    }

    // BlenderNoiseTexture Definition
    // A grey at random for each point, from a product of "noisedepth" + 1 draws of 0 to 3 over 3 to the power of that
    public sealed unsafe class BlenderNoiseTexture : BlenderTexture
    {
        // BlenderNoiseTexture Public Methods
        public BlenderNoiseTexture(int noiseDepth, Float brightness, Float contrast) : base(brightness, contrast)
        {
            this.noiseDepth = noiseDepth;
        }

        public override Float Evaluate(TextureEvalContext ctx)
        {
            // The random number is a hash of the point (LuxCore's is the one of the path)
            float random = (float)HashFloat(ctx.p.x, ctx.p.y, ctx.p.z);
            float value = MathF.Floor(random * 4f);
            float divisor = 3f;
            for (int draw = 0; draw < noiseDepth; ++draw)
            {
                // The next number is made from the one before, as LuxCore does (and, as it says, with a correlation that it does not know)
                random = MathF.Abs(random - 0.5f) * 2f;
                value *= MathF.Floor(random * 4f);
                divisor *= 3f;
            }
            return Adjust(value / divisor);
        }

        public override bool HasAnalyticDerivatives()
        {
            return true;
        }

        // A different number at every point has no slope to give (and the difference of two of them would be the difference of two
        // random numbers, a bump of no size at all): the derivative is 0
        protected override Float ValueAndDerivatives(TextureEvalContext ctx, TextureDirections directions, Float* dfdu, Float* dfdv)
        {
            if (dfdu != null)
            {
                *dfdu = 0;
            }
            if (dfdv != null)
            {
                *dfdv = 0;
            }
            return Evaluate(ctx);
        }

        public override string ToString()
        {
            return StringPrintf("[ BlenderNoiseTexture noiseDepth: %d ]", noiseDepth);
        }

        public static BlenderNoiseTexture Create(TextureParameterDictionary parameters)
        {
            return new BlenderNoiseTexture(ReadNoiseDepth(parameters), ReadBrightness(parameters), ReadContrast(parameters));
        }

        private int noiseDepth;
    }

    // BlenderStucciTexture Definition
    public sealed unsafe class BlenderStucciTexture : BlenderMappedTexture
    {
        // The stucci of a plastic, or of a wall, inward or outward
        public enum StucciType
        {
            Plastic,
            WallIn,
            WallOut
        }

        // BlenderStucciTexture Public Methods
        public BlenderStucciTexture(TextureMapping3D mapping, StucciType type, BlenderNoiseBasis basis, Float noiseSize, Float turbulence, bool hard,
                                    Float brightness, Float contrast) : base(mapping, brightness, contrast)
        {
            this.type = type;
            this.basis = basis;
            this.noiseSize = (float)noiseSize;
            this.turbulence = (float)turbulence;
            this.hard = hard;
        }

        public override string ToString()
        {
            return StringPrintf("[ BlenderStucciTexture mapping: %s type: %s basis: %s noiseSize: %f turbulence: %f hard: %s ]",
                                mapping, type, basis, noiseSize, turbulence, hard);
        }

        public static BlenderStucciTexture Create(Transform renderFromTexture, TextureParameterDictionary parameters, FileLoc loc, Allocator alloc)
        {
            TextureMapping3D map = TextureMapping3D.Create(parameters, renderFromTexture, loc, alloc);
            StucciType type = ReadChoice(parameters, "stuccitype", "plastic", new string[] { "plastic", "wall_in", "wall_out" },
                                         new StucciType[] { StucciType.Plastic, StucciType.WallIn, StucciType.WallOut }, loc);
            return new BlenderStucciTexture(map, type, ReadBasis(parameters, "noisebasis", loc), ReadNoiseSize(parameters),
                                            parameters.GetOneFloat("turbulence", 5f), ReadHard(parameters, loc),
                                            ReadBrightness(parameters), ReadContrast(parameters));
        }

        protected override float Value(float x, float y, float z)
        {
            // The noise moves the point along z by turbulence / 200, and by the square of the noise as well unless it is plastic
            float noise = BlenderNoise.Noise(noiseSize, x, y, z, hard, basis);
            float shift = turbulence / 200f;
            if (type != StucciType.Plastic)
            {
                shift *= noise * noise;
            }
            float result = BlenderNoise.Noise(noiseSize, x, y, z + shift, hard, basis);
            return (type == StucciType.WallOut) ? 1f - result : result;
        }

        protected override NoisePoint Gradient(float x, float y, float z)
        {
            // The noise moves the point along z by turbulence / 200, and by the square of the noise as well unless it is plastic
            float shift = turbulence / 200f;
            NoisePoint shiftGradient = default;
            if (type != StucciType.Plastic)
            {
                float noise = BlenderNoise.Noise(noiseSize, x, y, z, hard, basis);
                shiftGradient = BlenderNoise.NoiseDerivative(noiseSize, x, y, z, hard, basis) * (shift * 2f * noise);
                shift *= noise * noise;
            }
            NoisePoint shifted = BlenderNoise.NoiseDerivative(noiseSize, x, y, z + shift, hard, basis);
            NoisePoint gradient = shifted + shiftGradient * shifted.z;
            return (type == StucciType.WallOut) ? gradient * -1f : gradient;
        }

        private StucciType type;
        private BlenderNoiseBasis basis;
        private float noiseSize, turbulence;
        private bool hard;
    }

    // BlenderVoronoiTexture Definition
    public sealed unsafe class BlenderVoronoiTexture : BlenderMappedTexture
    {
        // BlenderVoronoiTexture Public Methods
        public BlenderVoronoiTexture(TextureMapping3D mapping, Float intensity, Float exponent, Float weight1, Float weight2, Float weight3,
                                     Float weight4, VoronoiDistanceMetric metric, Float noiseSize, Float brightness, Float contrast)
            : base(mapping, brightness, contrast)
        {
            this.intensity = (float)intensity;
            this.exponent = (float)exponent;
            this.weight1 = (float)weight1;
            this.weight2 = (float)weight2;
            this.weight3 = (float)weight3;
            this.weight4 = (float)weight4;
            this.metric = metric;
            this.noiseSize = (float)noiseSize;
        }

        public override string ToString()
        {
            return StringPrintf("[ BlenderVoronoiTexture mapping: %s intensity: %f exponent: %f weights: %f %f %f %f metric: %s noiseSize: %f ]",
                                mapping, intensity, exponent, weight1, weight2, weight3, weight4, metric, noiseSize);
        }

        public static BlenderVoronoiTexture Create(Transform renderFromTexture, TextureParameterDictionary parameters, FileLoc loc, Allocator alloc)
        {
            TextureMapping3D map = TextureMapping3D.Create(parameters, renderFromTexture, loc, alloc);
            string metricName = parameters.GetOneString("distmetric", "actual_distance");
            if (!BlenderNoise.TryParseDistanceMetric(metricName, out VoronoiDistanceMetric metric))
            {
                ErrorExit(loc, StringPrintf("\"distmetric\": unknown distance metric \"%s\".", metricName));
            }
            return new BlenderVoronoiTexture(map, parameters.GetOneFloat("intensity", 1f), parameters.GetOneFloat("exponent", 2f),
                                             parameters.GetOneFloat("w1", 1f), parameters.GetOneFloat("w2", 0f), parameters.GetOneFloat("w3", 0f),
                                             parameters.GetOneFloat("w4", 0f), metric, ReadNoiseSize(parameters),
                                             ReadBrightness(parameters), ReadContrast(parameters));
        }

        protected override float Value(float x, float y, float z)
        {
            float scale = (MathF.Abs(noiseSize) > 0.00001f) ? 1f / noiseSize : 1f;
            VoronoiDistances distances = BlenderNoise.Voronoi(x * scale, y * scale, z * scale, metric, exponent);

            // The weights are normalized to the intensity, unless they are all 0
            float weightSum = MathF.Abs(weight1) + MathF.Abs(weight2) + MathF.Abs(weight3) + MathF.Abs(weight4);
            if (weightSum > 0.00001f)
            {
                weightSum = intensity / weightSum;
            }
            return weightSum * MathF.Abs(weight1 * distances.f1 + weight2 * distances.f2 + weight3 * distances.f3 + weight4 * distances.f4);
        }

        protected override NoisePoint Gradient(float x, float y, float z)
        {
            float scale = (MathF.Abs(noiseSize) > 0.00001f) ? 1f / noiseSize : 1f;
            VoronoiSlopes slopes = BlenderNoise.VoronoiDerivative(x * scale, y * scale, z * scale, metric, exponent, out VoronoiDistances distances);

            // The weights are normalized to the intensity, unless they are all 0
            float weightSum = MathF.Abs(weight1) + MathF.Abs(weight2) + MathF.Abs(weight3) + MathF.Abs(weight4);
            if (weightSum > 0.00001f)
            {
                weightSum = intensity / weightSum;
            }
            float sum = weight1 * distances.f1 + weight2 * distances.f2 + weight3 * distances.f3 + weight4 * distances.f4;
            NoisePoint gradient = slopes.f1 * weight1 + slopes.f2 * weight2 + slopes.f3 * weight3 + slopes.f4 * weight4;
            return gradient * (weightSum * MathF.Sign(sum) * scale);
        }

        private float intensity, exponent, weight1, weight2, weight3, weight4, noiseSize;
        private VoronoiDistanceMetric metric;
    }

    // BlenderWoodTexture Definition
    public sealed unsafe class BlenderWoodTexture : BlenderMappedTexture
    {
        // Bands along x + y + z, rings around the origin, and each with noise added to the angle of the wave
        public enum WoodType
        {
            Bands,
            Rings,
            BandNoise,
            RingNoise
        }

        // BlenderWoodTexture Public Methods
        public BlenderWoodTexture(TextureMapping3D mapping, WoodType type, BlenderNoiseBasis basis, BlenderWave wave, Float noiseSize, Float turbulence,
                                  bool hard, Float brightness, Float contrast) : base(mapping, brightness, contrast)
        {
            this.type = type;
            this.basis = basis;
            this.wave = wave;
            this.noiseSize = (float)noiseSize;
            this.turbulence = (float)turbulence;
            this.hard = hard;
        }

        public override string ToString()
        {
            return StringPrintf("[ BlenderWoodTexture mapping: %s type: %s basis: %s wave: %s noiseSize: %f turbulence: %f hard: %s ]",
                                mapping, type, basis, wave, noiseSize, turbulence, hard);
        }

        public static BlenderWoodTexture Create(Transform renderFromTexture, TextureParameterDictionary parameters, FileLoc loc, Allocator alloc)
        {
            TextureMapping3D map = TextureMapping3D.Create(parameters, renderFromTexture, loc, alloc);
            WoodType type = ReadChoice(parameters, "woodtype", "bands", new string[] { "bands", "rings", "bandnoise", "ringnoise" },
                                       new WoodType[] { WoodType.Bands, WoodType.Rings, WoodType.BandNoise, WoodType.RingNoise }, loc);
            return new BlenderWoodTexture(map, type, ReadBasis(parameters, "noisebasis", loc), ReadWave(parameters, loc), ReadNoiseSize(parameters),
                                          parameters.GetOneFloat("turbulence", 5f), ReadHard(parameters, loc),
                                          ReadBrightness(parameters), ReadContrast(parameters));
        }

        protected override float Value(float x, float y, float z)
        {
            float bands = (x + y + z) * 10f;
            float rings = MathF.Sqrt(x * x + y * y + z * z) * 20f;
            if (type == WoodType.Bands)
            {
                return Wave(wave, bands);
            }
            if (type == WoodType.Rings)
            {
                return Wave(wave, rings);
            }

            // The noise added to the angle. With "hard" the noise is |2 x - 1| already, and LuxCore takes the |2 x - 1| of that.
            float noise = BlenderNoise.Noise(noiseSize, x, y, z, hard, basis);
            if (hard)
            {
                noise = MathF.Abs(2f * noise - 1f);
            }
            return Wave(wave, ((type == WoodType.BandNoise) ? bands : rings) + turbulence * noise);
        }

        protected override NoisePoint Gradient(float x, float y, float z)
        {
            float length = MathF.Sqrt(x * x + y * y + z * z);
            float bands = (x + y + z) * 10f;
            float rings = length * 20f;
            // The rings have the slope of the length, 20 p / |p| (0 at the origin)
            NoisePoint bandsGradient = new NoisePoint(10f, 10f, 10f);
            NoisePoint ringsGradient = length > 0f ? new NoisePoint(20f * x / length, 20f * y / length, 20f * z / length) : default;
            if (type == WoodType.Bands)
            {
                return bandsGradient * WaveDerivative(wave, bands);
            }
            if (type == WoodType.Rings)
            {
                return ringsGradient * WaveDerivative(wave, rings);
            }

            // The noise added to the angle. With "hard" the noise is |2 x - 1| already, and LuxCore takes the |2 x - 1| of that.
            float noise = BlenderNoise.Noise(noiseSize, x, y, z, hard, basis);
            NoisePoint noiseGradient = BlenderNoise.NoiseDerivative(noiseSize, x, y, z, hard, basis);
            if (hard)
            {
                noiseGradient = noiseGradient * (2f * MathF.Sign(2f * noise - 1f));
                noise = MathF.Abs(2f * noise - 1f);
            }
            NoisePoint angleGradient = ((type == WoodType.BandNoise) ? bandsGradient : ringsGradient) + noiseGradient * turbulence;
            float angle = ((type == WoodType.BandNoise) ? bands : rings) + turbulence * noise;
            return angleGradient * WaveDerivative(wave, angle);
        }

        private WoodType type;
        private BlenderNoiseBasis basis;
        private BlenderWave wave;
        private float noiseSize, turbulence;
        private bool hard;
    }

    // BlenderSpectrumTexture Definition
    // The grey of a Blender texture (the colour of "blender_magic") as a spectrum
    public sealed unsafe class BlenderSpectrumTexture : SpectrumRGBTexture
    {
        // BlenderSpectrumTexture Public Methods
        public BlenderSpectrumTexture(BlenderTexture texture, SpectrumType spectrumType) : base(spectrumType)
        {
            this.texture = texture;
            rgbTexture = new BlenderRGB(texture);
        }

        // The colour is 0 to 1
        public override Float MaxValue()
        {
            return pbrt.RGBSpectrumBound(conversionType, RGBColorSpace.sRGB, 1);
        }

        public override string ToString()
        {
            return StringPrintf("[ BlenderSpectrumTexture texture: %s ]", texture);
        }

        public static BlenderSpectrumTexture Create(string name, Transform renderFromTexture, TextureParameterDictionary parameters,
                                                    SpectrumType spectrumType, FileLoc loc, Allocator alloc)
        {
            return new BlenderSpectrumTexture(BlenderTexture.Create(name, renderFromTexture, parameters, loc, alloc), spectrumType);
        }

        // The colour of the texture, in sRGB
        private sealed class BlenderRGB : RGBTexture
        {
            public BlenderRGB(BlenderTexture texture)
            {
                this.texture = texture;
            }

            public override RGB Evaluate(TextureEvalContext ctx)
            {
                return texture.Color(ctx);
            }

            public override RGBColorSpace ColorSpace()
            {
                return RGBColorSpace.sRGB;
            }

            public override bool HasAnalyticDerivatives()
            {
                return true;
            }

            protected override RGB ValueAndDerivatives(TextureEvalContext ctx, TextureDirections directions, RGB* dfdu, RGB* dfdv)
            {
                texture.ColorDerivatives(ctx, directions, dfdu, dfdv);
                return texture.Color(ctx);
            }

            public override string ToString()
            {
                return StringPrintf("[ BlenderRGB texture: %s ]", texture);
            }

            private BlenderTexture texture;
        }

        private BlenderTexture texture;
    }
}
