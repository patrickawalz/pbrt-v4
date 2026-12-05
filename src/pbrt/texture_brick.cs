// (not in pbrt-v4) texture_brick.cs
//
// A wall of bricks, as LuxCore has it (slg/textures/brick.cpp, which is the brick texture of PBRT-v3 with more bonds):
//
//     Texture "wall" "spectrum" "brick" "string brickbond" "flemish" "spectrum bricktex" [ .55 .25 .2 ] "spectrum mortartex" [ .6 .6 .6 ]
//     Texture "wall" "float" "brick" "float bricktex" 0.7 "float mortartex" 0.2
//
// A point of texture space is a brick or the mortar between bricks, and a brick is one of its colour and a second one ("brickmodtex")
// by a number that only the brick has (the same everywhere in it, and different in the next). The pattern is a wall that is
// "brickwidth" long (x), "brickheight" high (z) and "brickdepth" deep (y), with "mortarsize" of mortar between all of them:
//
//     bricktex         what a brick is, 1 by default
//     mortartex        what the mortar is, 0.2 by default
//     brickmodtex      what a brick is modulated towards, 1 by default
//     brickmodbias     -1 to 1, 0 by default, the bias of the modulation: -1 is "bricktex" in all of them, 1 is "brickmodtex",
//                      in between is a number of each brick, from 0 to 1, plus the bias, kept in 0 to 1, that mixes the two
//     brickbond        how the bricks are laid (below), "running" by default
//     brickwidth, brickheight, brickdepth    0.3, 0.1 and 0.15 by default
//     mortarsize       0.01
//     brickrun         0.75, how far a course is shifted from the one before it, by the bonds that are
//
// The bonds, with what LuxCore does to the run and the shift of the wall for them:
//
//     running       each course half a brick from the one before, as in most walls; the shift of the wall is (0, -0.5, 0)
//     stacked       the running bond with no run, bricks in columns
//     flemish       the courses of a long face and a short one, one after the other (the run is as given)
//     english       courses of the long faces and of the short faces, one over the other; the run is 0.25
//     chain link    two long faces and a short, a run of 1.25 and the shift of the wall (0.25, -1, 0)
//     herringbone   bricks at right angles in a zigzag, each as long as it is wide times a whole number; the sizes of the bricks
//                   are taken so that the depth and the height are the width
//     basket        pairs of bricks laid in one direction and the next pair at right angles to it, the same sizes
//
// The number of a brick is a hash of its course and its place in it (BrickNoise, the hash of LuxCore), so the bricks of a wall
// are the same wherever the wall is seen from. A texture of the bricks is a texture of space, and has the mapping of every 3D texture.
//
// What LuxCore does that this does not: its float brick is the Y of the spectrum, and here the float brick is made of float
// textures (a "float bricktex" is a float, not a grey that is converted back); and a bond that it does not know it takes for the
// running bond, where here it is an error.
//
//     BrickPattern          the geometry of the wall: the brick or the mortar, and the number of the brick
//     FloatBrickTexture     Texture "name" "float" "brick"
//     SpectrumBrickTexture  Texture "name" "spectrum" "brick"

using System;

namespace pbrt
{
    using static pbrt;

    // BrickPattern Definition
    public sealed class BrickPattern
    {
        // How the bricks are laid
        public enum Bond
        {
            Running,
            Flemish,
            English,
            Herringbone,
            Basket,
            ChainLink
        }

        // BrickPattern Public Methods
        public BrickPattern(string bondName, float brickWidth, float brickHeight, float brickDepth, float mortarSize, float run, out bool known)
        {
            this.brickWidth = brickWidth;
            this.brickHeight = brickHeight;
            this.brickDepth = brickDepth;
            this.mortarSize = mortarSize;
            this.run = run;
            known = true;

            switch (bondName)
            {
                case "running":
                    bond = Bond.Running;
                    offsetY = -0.5f;
                    break;
                case "stacked":
                    bond = Bond.Running;
                    this.run = 0f;
                    break;
                case "flemish":
                    bond = Bond.Flemish;
                    break;
                case "english":
                    bond = Bond.English;
                    this.run = 0.25f;
                    break;
                case "herringbone":
                    bond = Bond.Herringbone;
                    break;
                case "basket":
                    bond = Bond.Basket;
                    break;
                case "chain link":
                    bond = Bond.ChainLink;
                    this.run = 1.25f;
                    offsetX = 0.25f;
                    offsetY = -1f;
                    break;
                default:
                    known = false;
                    bond = Bond.Running;
                    offsetY = -0.5f;
                    break;
            }
            if (bond == Bond.Herringbone || bond == Bond.Basket)
            {
                // The bricks are as long as a whole number of their widths, and as deep and as high as they are wide
                proportion = MathF.Floor(brickWidth / brickHeight);
                this.brickDepth = brickWidth;
                this.brickHeight = brickWidth;
                inverseProportion = 1f / proportion;
            }
            mortarWidth = mortarSize / this.brickWidth;
            mortarHeight = mortarSize / this.brickHeight;
            mortarDepth = mortarSize / this.brickDepth;
        }

        // Whether a point is on a brick and not on mortar; of a brick, the course it is in and its place in the course
        public bool Evaluate(float x, float y, float z, out int course, out int brickInCourse)
        {
            // The point in the units of the bricks, a little off the origin so that a brick is not cut on the planes of the axes
            const float epsilon = 1e-3f;
            float offset = epsilon + mortarSize;
            float pointX = (x + offset) / brickWidth + offsetX;
            float pointY = (y + offset) / brickDepth + offsetY;
            float pointZ = (z + offset) / brickHeight + offsetZ;

            float indexX, indexY;
            bool brick;
            switch (bond)
            {
                case Bond.Flemish:
                    brick = RunningAlternate(pointX, pointY, pointZ, 1, out indexX, out indexY);
                    break;
                case Bond.English:
                    brick = English(pointX, pointY, pointZ, out indexX, out indexY);
                    break;
                case Bond.Herringbone:
                    brick = Herringbone(pointX, pointY, pointZ, out indexX, out indexY);
                    break;
                case Bond.Basket:
                    brick = Basket(pointX, pointY, out indexX, out indexY);
                    break;
                case Bond.ChainLink:
                    brick = RunningAlternate(pointX, pointY, pointZ, 2, out indexX, out indexY);
                    break;
                default:
                    brick = Running(pointX, pointY, pointZ, out indexX, out indexY);
                    break;
            }
            course = (int)indexY;
            brickInCourse = (int)indexX;
            return brick;
        }

        // A number from 0 to 1 for a brick, from the hash of LuxCore, whose number is the course in the high half and the place in the
        // course in the low half
        public static float BrickNoise(int course, int brickInCourse)
        {
            unchecked
            {
                uint n = (uint)((course << 16) + (brickInCourse & 0xffff));
                n = (n + 1013u) & 0x7fffffffu;
                n = (n >> 13) ^ n;
                uint hashed = (n * (n * n * 60493u + 19990303u) + 1376312589u) & 0x7fffffffu;
                return 0.5f * ((float)hashed / 1073741824f);
            }
        }

        // BrickPattern Private Methods

        // The running bond: each course shifted by run from the one below, in x and (opposite) in y
        private bool Running(float x, float y, float z, out float indexX, out float indexY)
        {
            float indexZ = MathF.Floor(z);
            float brickX = x + indexZ * run;
            float brickY = y - indexZ * run;
            indexX = MathF.Floor(brickX);
            indexY = MathF.Floor(brickY);
            float brickZ = z - indexZ;
            brickX -= indexX;
            brickY -= indexY;
            return brickZ > mortarHeight && brickY > mortarDepth && brickX > mortarWidth;
        }

        // The English bond: the running bond with a course of bricks half the length, every other one
        private bool English(float x, float y, float z, out float indexX, out float indexY)
        {
            float indexZ = MathF.Floor(z);
            float brickX = x + indexZ * run;
            float brickY = y - indexZ * run;
            indexX = MathF.Floor(brickX);
            indexY = MathF.Floor(brickY);
            float brickZ = z - indexZ;
            float divider = MathF.Floor(MathF.Abs(indexZ) % 2f) + 1f;
            brickX = (divider * brickX - MathF.Floor(divider * brickX)) / divider;
            brickY = (divider * brickY - MathF.Floor(divider * brickY)) / divider;
            return brickZ > mortarHeight && brickY > mortarDepth && brickX > mortarWidth;
        }

        // The Flemish bond (wholeBricks 1) and the chain link bond (2): a number of whole bricks and a half in a row
        private bool RunningAlternate(float x, float y, float z, int wholeBricks, out float indexX, out float indexY)
        {
            float sub = wholeBricks + 0.5f;
            float roundedSub = MathF.Ceiling(sub);
            float indexZ = MathF.Floor(z);
            float brickX = (x + indexZ * run) / sub;
            float brickY = (y + indexZ * run) / sub;
            indexX = MathF.Floor(brickX);
            indexY = MathF.Floor(brickY);
            brickX = (brickX - indexX) * sub;
            brickY = (brickY - indexY) * sub;
            float brickZ = (z - indexZ) * sub;
            indexX += MathF.Floor(brickX) / roundedSub;
            indexY += MathF.Floor(brickY) / roundedSub;
            brickX -= MathF.Floor(brickX);
            brickY -= MathF.Floor(brickY);
            return brickZ > mortarHeight && brickY > mortarDepth && brickX > mortarWidth;
        }

        private bool Herringbone(float x, float y, float z, out float indexX, out float indexY)
        {
            indexY = MathF.Floor(proportion * y);
            float shiftedX = x + indexY * inverseProportion;
            indexX = MathF.Floor(shiftedX);
            float brickX = 0.5f * shiftedX - MathF.Floor(shiftedX * 0.5f);
            brickX *= 2f;
            float brickY = proportion * y - MathF.Floor(proportion * y);
            brickY *= inverseProportion;
            if (brickX > 1f + inverseProportion)
            {
                brickX = proportion * (brickX - 1f);
                indexY -= MathF.Floor(brickX - 1f);
                brickX -= MathF.Floor(brickX);
                brickX *= inverseProportion;
                brickY = 1f;
            }
            else if (brickX > 1f)
            {
                brickX = proportion * (brickX - 1f);
                indexY -= MathF.Floor(brickX - 1f);
                brickX -= MathF.Floor(brickX);
                brickX *= inverseProportion;
            }
            return brickY > mortarHeight && brickX > mortarWidth;
        }

        private bool Basket(float x, float y, out float indexX, out float indexY)
        {
            indexX = MathF.Floor(x);
            indexY = MathF.Floor(y);
            float brickX = x - indexX;
            float brickY = y - indexY;
            indexX += indexY - 2f * MathF.Floor(0.5f * indexY);
            bool split = (indexX - 2f * MathF.Floor(0.5f * indexX)) < 1f;
            if (split)
            {
                brickX %= inverseProportion;
                indexX = MathF.Floor(proportion * x) * inverseProportion;
            }
            else
            {
                brickY %= inverseProportion;
                indexY = MathF.Floor(proportion * y) * inverseProportion;
            }
            return brickY > mortarDepth && brickX > mortarWidth;
        }

        // BrickPattern Private Members
        private Bond bond;
        private float brickWidth, brickHeight, brickDepth, mortarSize, run;
        private float mortarWidth, mortarHeight, mortarDepth;
        private float proportion, inverseProportion;
        private float offsetX, offsetY, offsetZ;
    }

    // FloatBrickTexture Definition
    public sealed unsafe class FloatBrickTexture : FloatTexture
    {
        // FloatBrickTexture Public Methods
        public FloatBrickTexture(TextureMapping3D mapping, BrickPattern pattern, FloatTexture brick, FloatTexture mortar, FloatTexture brickModulation,
                                 Float modulationBias)
        {
            this.mapping = mapping;
            this.pattern = pattern;
            this.brick = brick;
            this.mortar = mortar;
            this.brickModulation = brickModulation;
            this.modulationBias = (float)modulationBias;
        }

        public override Float MinValue()
        {
            return std.min(mortar.MinValue(), std.min(UsesBrick() ? brick.MinValue() : Float.PositiveInfinity,
                                                      UsesModulation() ? brickModulation.MinValue() : Float.PositiveInfinity));
        }

        public override Float MaxValue()
        {
            return std.max(mortar.MaxValue(), std.max(UsesBrick() ? brick.MaxValue() : Float.NegativeInfinity,
                                                      UsesModulation() ? brickModulation.MaxValue() : Float.NegativeInfinity));
        }

        public override void RegionBounds(Bounds3f region, out Float lo, out Float hi)
        {
            mortar.RegionBounds(region, out lo, out hi);
            if (UsesBrick())
            {
                brick.RegionBounds(region, out Float brickLo, out Float brickHi);
                lo = std.min(lo, brickLo);
                hi = std.max(hi, brickHi);
            }
            if (UsesModulation())
            {
                brickModulation.RegionBounds(region, out Float modulationLo, out Float modulationHi);
                lo = std.min(lo, modulationLo);
                hi = std.max(hi, modulationHi);
            }
        }

        public override Float Evaluate(TextureEvalContext ctx)
        {
            TexCoord3D c = mapping.Map(ctx);
            if (!pattern.Evaluate((float)c.p.x, (float)c.p.y, (float)c.p.z, out int course, out int brickInCourse))
            {
                return mortar.Evaluate(ctx);
            }
            if (modulationBias == -1f)
            {
                return brick.Evaluate(ctx);
            }
            if (modulationBias == 1f)
            {
                return brickModulation.Evaluate(ctx);
            }
            float modulation = Math.Clamp(BrickPattern.BrickNoise(course, brickInCourse) + modulationBias, 0f, 1f);
            return (1 - modulation) * brick.Evaluate(ctx) + modulation * brickModulation.Evaluate(ctx);
        }

        public override bool HasAnalyticDerivatives()
        {
            return true;
        }

        // The wall has no slope of its own (a brick and the mortar are flat, and the step between them is not a slope): the slope of the
        // texture that the point is in, or of the mix of two by the number of the brick, which is the same all over the brick
        protected override Float ValueAndDerivatives(TextureEvalContext ctx, TextureDirections directions, Float* dfdu, Float* dfdv)
        {
            TexCoord3D c = mapping.Map(ctx);
            if (!pattern.Evaluate((float)c.p.x, (float)c.p.y, (float)c.p.z, out int course, out int brickInCourse))
            {
                return mortar.Evaluate(ctx, directions, dfdu, dfdv);
            }
            if (modulationBias == -1f)
            {
                return brick.Evaluate(ctx, directions, dfdu, dfdv);
            }
            if (modulationBias == 1f)
            {
                return brickModulation.Evaluate(ctx, directions, dfdu, dfdv);
            }
            float modulation = Math.Clamp(BrickPattern.BrickNoise(course, brickInCourse) + modulationBias, 0f, 1f);
            Slope first = default;
            Slope second = default;
            Float firstValue = brick.Evaluate(ctx, directions, dfdu != null ? &first.u : null, dfdv != null ? &first.v : null);
            Float secondValue = brickModulation.Evaluate(ctx, directions, dfdu != null ? &second.u : null, dfdv != null ? &second.v : null);
            if (dfdu != null)
            {
                *dfdu = (1 - modulation) * first.u + modulation * second.u;
            }
            if (dfdv != null)
            {
                *dfdv = (1 - modulation) * first.v + modulation * second.v;
            }
            return (1 - modulation) * firstValue + modulation * secondValue;
        }

        public override string ToString()
        {
            return StringPrintf("[ FloatBrickTexture mapping: %s brick: %s mortar: %s brickModulation: %s modulationBias: %f ]",
                                mapping, brick, mortar, brickModulation, modulationBias);
        }

        public static FloatBrickTexture Create(Transform renderFromTexture, TextureParameterDictionary parameters, FileLoc loc, Allocator alloc)
        {
            TextureMapping3D map = TextureMapping3D.Create(parameters, renderFromTexture, loc, alloc);
            return new FloatBrickTexture(map, ReadPattern(parameters, loc), parameters.GetFloatTexture("bricktex", 1f, alloc),
                                         parameters.GetFloatTexture("mortartex", 0.2f, alloc), parameters.GetFloatTexture("brickmodtex", 1f, alloc),
                                         ReadModulationBias(parameters));
        }

        // The parameters of the wall, which the float and the spectrum brick share
        public static BrickPattern ReadPattern(TextureParameterDictionary parameters, FileLoc loc)
        {
            string bondName = parameters.GetOneString("brickbond", "running");
            BrickPattern pattern = new BrickPattern(bondName, (float)parameters.GetOneFloat("brickwidth", 0.3f), (float)parameters.GetOneFloat("brickheight", 0.1f),
                                                    (float)parameters.GetOneFloat("brickdepth", 0.15f), (float)parameters.GetOneFloat("mortarsize", 0.01f),
                                                    (float)parameters.GetOneFloat("brickrun", 0.75f), out bool known);
            if (!known)
            {
                ErrorExit(loc, StringPrintf("\"brickbond\": unknown bond \"%s\".", bondName));
            }
            return pattern;
        }

        public static Float ReadModulationBias(TextureParameterDictionary parameters)
        {
            return Math.Clamp(parameters.GetOneFloat("brickmodbias", 0f), -1f, 1f);
        }

        // With a bias of 1 no brick has the colour of "bricktex", with -1 none has the modulation
        private bool UsesBrick()
        {
            return modulationBias != 1f;
        }

        private bool UsesModulation()
        {
            return modulationBias != -1f;
        }

        private TextureMapping3D mapping;
        private BrickPattern pattern;
        private FloatTexture brick, mortar, brickModulation;
        private float modulationBias;
    }

    // SpectrumBrickTexture Definition
    public sealed unsafe class SpectrumBrickTexture : SpectrumTexture
    {
        // SpectrumBrickTexture Public Methods
        public SpectrumBrickTexture(TextureMapping3D mapping, BrickPattern pattern, SpectrumTexture brick, SpectrumTexture mortar,
                                    SpectrumTexture brickModulation, Float modulationBias)
        {
            this.mapping = mapping;
            this.pattern = pattern;
            this.brick = brick;
            this.mortar = mortar;
            this.brickModulation = brickModulation;
            this.modulationBias = (float)modulationBias;
        }

        public override Float MaxValue()
        {
            return std.max(mortar.MaxValue(), std.max(UsesBrick() ? brick.MaxValue() : 0, UsesModulation() ? brickModulation.MaxValue() : 0));
        }

        public override Float MinValue()
        {
            return std.min(mortar.MinValue(), std.min(UsesBrick() ? brick.MinValue() : Float.PositiveInfinity,
                                                      UsesModulation() ? brickModulation.MinValue() : Float.PositiveInfinity));
        }

        public override Float RegionMax(Bounds3f region)
        {
            return std.max(mortar.RegionMax(region), std.max(UsesBrick() ? brick.RegionMax(region) : 0,
                                                             UsesModulation() ? brickModulation.RegionMax(region) : 0));
        }

        public override SampledSpectrum Evaluate(TextureEvalContext ctx, SampledWavelengths lambda)
        {
            TexCoord3D c = mapping.Map(ctx);
            if (!pattern.Evaluate((float)c.p.x, (float)c.p.y, (float)c.p.z, out int course, out int brickInCourse))
            {
                return mortar.Evaluate(ctx, lambda);
            }
            if (modulationBias == -1f)
            {
                return brick.Evaluate(ctx, lambda);
            }
            if (modulationBias == 1f)
            {
                return brickModulation.Evaluate(ctx, lambda);
            }
            float modulation = Math.Clamp(BrickPattern.BrickNoise(course, brickInCourse) + modulationBias, 0f, 1f);
            return (1 - modulation) * brick.Evaluate(ctx, lambda) + modulation * brickModulation.Evaluate(ctx, lambda);
        }

        public override bool HasAnalyticDerivatives()
        {
            return true;
        }

        // As the float brick: the slope of the texture that the point is in, or of the mix of the two by the number of the brick
        protected override SampledSpectrum ValueAndDerivatives(TextureEvalContext ctx, SampledWavelengths lambda, TextureDirections directions,
                                                               SampledSpectrum* dfdu, SampledSpectrum* dfdv)
        {
            TexCoord3D c = mapping.Map(ctx);
            if (!pattern.Evaluate((float)c.p.x, (float)c.p.y, (float)c.p.z, out int course, out int brickInCourse))
            {
                return mortar.Evaluate(ctx, lambda, directions, dfdu, dfdv);
            }
            if (modulationBias == -1f)
            {
                return brick.Evaluate(ctx, lambda, directions, dfdu, dfdv);
            }
            if (modulationBias == 1f)
            {
                return brickModulation.Evaluate(ctx, lambda, directions, dfdu, dfdv);
            }
            float modulation = Math.Clamp(BrickPattern.BrickNoise(course, brickInCourse) + modulationBias, 0f, 1f);
            SampledSpectrum firstU = new SampledSpectrum(0f);
            SampledSpectrum firstV = new SampledSpectrum(0f);
            SampledSpectrum secondU = new SampledSpectrum(0f);
            SampledSpectrum secondV = new SampledSpectrum(0f);
            SampledSpectrum first = brick.Evaluate(ctx, lambda, directions, dfdu != null ? &firstU : null, dfdv != null ? &firstV : null);
            SampledSpectrum second = brickModulation.Evaluate(ctx, lambda, directions, dfdu != null ? &secondU : null, dfdv != null ? &secondV : null);
            if (dfdu != null)
            {
                *dfdu = (1 - modulation) * firstU + modulation * secondU;
            }
            if (dfdv != null)
            {
                *dfdv = (1 - modulation) * firstV + modulation * secondV;
            }
            return (1 - modulation) * first + modulation * second;
        }

        public override string ToString()
        {
            return StringPrintf("[ SpectrumBrickTexture mapping: %s brick: %s mortar: %s brickModulation: %s modulationBias: %f ]",
                                mapping, brick, mortar, brickModulation, modulationBias);
        }

        public static SpectrumBrickTexture Create(Transform renderFromTexture, TextureParameterDictionary parameters, SpectrumType spectrumType,
                                                  FileLoc loc, Allocator alloc)
        {
            TextureMapping3D map = TextureMapping3D.Create(parameters, renderFromTexture, loc, alloc);
            Spectrum brickDefault = new ConstantSpectrum(1f);
            Spectrum mortarDefault = new ConstantSpectrum(0.2f);
            return new SpectrumBrickTexture(map, FloatBrickTexture.ReadPattern(parameters, loc),
                                            parameters.GetSpectrumTexture("bricktex", brickDefault, spectrumType, alloc),
                                            parameters.GetSpectrumTexture("mortartex", mortarDefault, spectrumType, alloc),
                                            parameters.GetSpectrumTexture("brickmodtex", brickDefault, spectrumType, alloc),
                                            FloatBrickTexture.ReadModulationBias(parameters));
        }

        private bool UsesBrick()
        {
            return modulationBias != 1f;
        }

        private bool UsesModulation()
        {
            return modulationBias != -1f;
        }

        private TextureMapping3D mapping;
        private BrickPattern pattern;
        private SpectrumTexture brick, mortar, brickModulation;
        private float modulationBias;
    }
}
