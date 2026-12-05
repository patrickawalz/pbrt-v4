// (not in pbrt-v4) texture_distort.cs
//
// LuxCore's distort texture (slg/textures/distort.cpp): a texture looked up at a point that another texture has moved.
//
//     Texture "warp" "spectrum" "blender_magic"
//     Texture "bricks" "spectrum" "brick"
//     Texture "wobbly" "spectrum" "distort" "texture tex" "bricks" "texture offset" "warp" "float strength" 0.2
//
// The point of the surface and its uv are moved by the offset times the strength before the texture is evaluated:
//
//     p'  = p + strength * (x, y, z)           uv' = uv + strength * (x, y)
//
// where (x, y, z) is the offset. LuxCore's offset is a colour, whose three channels are the three components of the vector, so
// here it is "texture offset", any texture of a colour that is an RGB texture (texture_rgb.cs: the Blender magic, the band, the
// ramp, the marble, ...), or it is a float texture for each component, "texture offsetx", "offsety" and "offsetz", each 0 where it
// is not given. Offsets of a colour are 0 to 1, so they move a point one way; a signed move is made from the float textures
// (or from "float strength" with a negative number, which moves the other way). "strength" is 1 by default.
//
// A texture of the points that are moved is moved with them, so whatever the texture does with a point (the mapping of a 3D texture, the
// uv mapping of a 2D one) is of the moved point. The value range of the texture is the range of what is distorted, whatever the offset.
//
//     DistortOffset           the offset of a point, from a colour texture or from three float textures, and the move of a context by it
//     FloatDistortTexture     Texture "name" "float" "distort"
//     SpectrumDistortTexture  Texture "name" "spectrum" "distort"

using System;

namespace pbrt
{
    using static pbrt;

    // DistortOffset Definition
    public sealed unsafe class DistortOffset
    {
        // DistortOffset Public Methods
        public DistortOffset(RGBTexture color, FloatTexture offsetX, FloatTexture offsetY, FloatTexture offsetZ, Float strength)
        {
            this.color = color;
            this.offsetX = offsetX;
            this.offsetY = offsetY;
            this.offsetZ = offsetZ;
            this.strength = strength;
        }

        // The context of the point after the move
        public TextureEvalContext Move(TextureEvalContext ctx)
        {
            Float x, y, z;
            if (color != null)
            {
                RGB rgb = color.Evaluate(ctx);
                x = rgb.r;
                y = rgb.g;
                z = rgb.b;
            }
            else
            {
                x = offsetX.Evaluate(ctx);
                y = offsetY.Evaluate(ctx);
                z = offsetZ.Evaluate(ctx);
            }
            x *= strength;
            y *= strength;
            z *= strength;

            TextureEvalContext moved = ctx;
            moved.p = new Point3f(ctx.p.x + x, ctx.p.y + y, ctx.p.z + z);
            moved.uv = new Point2f(ctx.uv.x + x, ctx.uv.y + y);
            return moved;
        }

        public override string ToString()
        {
            return StringPrintf("[ DistortOffset strength: %f ]", strength);
        }

        public static DistortOffset Read(TextureParameterDictionary parameters, SpectrumType spectrumType, FileLoc loc, Allocator alloc)
        {
            Float strength = parameters.GetOneFloat("strength", 1f);
            SpectrumTexture offset = parameters.GetSpectrumTextureOrNull("offset", spectrumType, alloc);
            if (offset != null)
            {
                SpectrumRGBTexture rgbOffset = offset as SpectrumRGBTexture;
                if (rgbOffset == null)
                {
                    ErrorExit(loc, "distort: \"offset\" is a texture that is not of a colour (an RGB texture such as \"blender_magic\", \"band\" or \"ramp\" is); " +
                                   "use \"offsetx\", \"offsety\" and \"offsetz\" for the components as float textures.");
                }
                return new DistortOffset(rgbOffset.RGB(), null, null, null, strength);
            }
            return new DistortOffset(null, parameters.GetFloatTexture("offsetx", 0f, alloc), parameters.GetFloatTexture("offsety", 0f, alloc),
                                     parameters.GetFloatTexture("offsetz", 0f, alloc), strength);
        }

        private RGBTexture color;
        private FloatTexture offsetX, offsetY, offsetZ;
        private Float strength;
    }

    // FloatDistortTexture Definition
    public sealed unsafe class FloatDistortTexture : FloatTexture
    {
        // FloatDistortTexture Public Methods
        public FloatDistortTexture(FloatTexture tex, DistortOffset offset)
        {
            this.tex = tex;
            this.offset = offset;
        }

        public override Float MinValue()
        {
            return tex.MinValue();
        }

        public override Float MaxValue()
        {
            return tex.MaxValue();
        }

        // Where the point goes is not known of a region, so the bounds are those of the texture
        public override void RegionBounds(Bounds3f region, out Float lo, out Float hi)
        {
            lo = tex.MinValue();
            hi = tex.MaxValue();
        }

        public override Float Evaluate(TextureEvalContext ctx)
        {
            return tex.Evaluate(offset.Move(ctx));
        }

        public override string ToString()
        {
            return StringPrintf("[ FloatDistortTexture tex: %s offset: %s ]", tex, offset);
        }

        public static FloatDistortTexture Create(Transform renderFromTexture, TextureParameterDictionary parameters, FileLoc loc, Allocator alloc)
        {
            return new FloatDistortTexture(parameters.GetFloatTexture("tex", 0f, alloc),
                                           DistortOffset.Read(parameters, SpectrumType.Unbounded, loc, alloc));
        }

        private FloatTexture tex;
        private DistortOffset offset;
    }

    // SpectrumDistortTexture Definition
    public sealed unsafe class SpectrumDistortTexture : SpectrumTexture
    {
        // SpectrumDistortTexture Public Methods
        public SpectrumDistortTexture(SpectrumTexture tex, DistortOffset offset)
        {
            this.tex = tex;
            this.offset = offset;
        }

        public override Float MaxValue()
        {
            return tex.MaxValue();
        }

        public override Float MinValue()
        {
            return tex.MinValue();
        }

        public override Float RegionMax(Bounds3f region)
        {
            return tex.MaxValue();
        }

        public override SampledSpectrum Evaluate(TextureEvalContext ctx, SampledWavelengths lambda)
        {
            return tex.Evaluate(offset.Move(ctx), lambda);
        }

        public override string ToString()
        {
            return StringPrintf("[ SpectrumDistortTexture tex: %s offset: %s ]", tex, offset);
        }

        public static SpectrumDistortTexture Create(Transform renderFromTexture, TextureParameterDictionary parameters, SpectrumType spectrumType,
                                                    FileLoc loc, Allocator alloc)
        {
            Spectrum one = new ConstantSpectrum(1f);
            return new SpectrumDistortTexture(parameters.GetSpectrumTexture("tex", one, spectrumType, alloc),
                                              DistortOffset.Read(parameters, SpectrumType.Unbounded, loc, alloc));
        }

        private SpectrumTexture tex;
        private DistortOffset offset;
    }
}
