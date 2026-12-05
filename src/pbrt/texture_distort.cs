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

        // The context of the point after the move, and the directions that it is differentiated along: a step of the surface moves the
        // point by the step along dpdu and by the strength times the change of the offset, so the texture that is looked up at the
        // moved point is differentiated along the directions of the moved point (the chain rule of the point that the offset moves).
        // A direction that is not asked for (a null pointer) is left as it was.
        public TextureEvalContext Move(TextureEvalContext ctx, TextureDirections directions, bool wantU, bool wantV,
                                       out TextureDirections movedDirections)
        {
            RGB offsetU = new RGB(0, 0, 0), offsetV = new RGB(0, 0, 0);
            Float x, y, z;
            if (color != null)
            {
                RGB rgb = color.Evaluate(ctx, directions, wantU ? &offsetU : null, wantV ? &offsetV : null);
                x = rgb.r;
                y = rgb.g;
                z = rgb.b;
            }
            else
            {
                Float xu = 0, xv = 0, yu = 0, yv = 0, zu = 0, zv = 0;
                x = offsetX.Evaluate(ctx, directions, wantU ? &xu : null, wantV ? &xv : null);
                y = offsetY.Evaluate(ctx, directions, wantU ? &yu : null, wantV ? &yv : null);
                z = offsetZ.Evaluate(ctx, directions, wantU ? &zu : null, wantV ? &zv : null);
                offsetU = new RGB(xu, yu, zu);
                offsetV = new RGB(xv, yv, zv);
            }
            x *= strength;
            y *= strength;
            z *= strength;

            movedDirections = directions;
            movedDirections.dpdu = directions.dpdu + strength * new Vector3f(offsetU.r, offsetU.g, offsetU.b);
            movedDirections.dpdv = directions.dpdv + strength * new Vector3f(offsetV.r, offsetV.g, offsetV.b);
            movedDirections.duvdu = directions.duvdu + strength * new Vector2f(offsetU.r, offsetU.g);
            movedDirections.duvdv = directions.duvdv + strength * new Vector2f(offsetV.r, offsetV.g);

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
    public sealed unsafe partial class FloatDistortTexture : FloatTexture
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

        public override bool HasAnalyticDerivatives() { return true; }

        protected override Float ValueAndDerivatives(TextureEvalContext ctx, TextureDirections directions, Float* dfdu, Float* dfdv)
        {
            TextureEvalContext moved = offset.Move(ctx, directions, dfdu != null, dfdv != null, out TextureDirections movedDirections);
            return tex.Evaluate(moved, movedDirections, dfdu, dfdv);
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
    public sealed unsafe partial class SpectrumDistortTexture : SpectrumTexture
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

        public override bool HasAnalyticDerivatives() { return true; }

        protected override SampledSpectrum ValueAndDerivatives(TextureEvalContext ctx, SampledWavelengths lambda, TextureDirections directions,
                                                               SampledSpectrum* dfdu, SampledSpectrum* dfdv)
        {
            TextureEvalContext moved = offset.Move(ctx, directions, dfdu != null, dfdv != null, out TextureDirections movedDirections);
            return tex.Evaluate(moved, lambda, movedDirections, dfdu, dfdv);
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
