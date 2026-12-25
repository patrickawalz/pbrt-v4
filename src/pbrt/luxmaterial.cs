// (not in pbrt-v4) luxmaterial.cs
//
// The base of the materials ported from SuperLuxCore (src/slg/materials): the displacement and the normal map that every
// LuxCore material has, and the parameters that they read the same way.

using System;

namespace pbrt
{
    // LuxMaterial Definition
    public abstract unsafe class LuxMaterial : Material
    {
        // LuxMaterial Public Methods
        protected LuxMaterial(FloatTexture displacement, Image normalMap)
        {
            this.displacement = displacement;
            this.normalMap = normalMap;
        }

        public override FloatTexture GetDisplacement() { return displacement; }

        public override Image GetNormalMap() { return normalMap; }

        public override bool HasSubsurfaceScattering() { return false; }

        public override BSSRDF GetBSSRDF<TextureEvaluator>(TextureEvaluator texEval, MaterialEvalContext ctx, ref SampledWavelengths lambda,
                                                           ScratchBuffer buf)
        {
            return null;
        }

        // A spectrum parameter with the constant of LuxCore as its default (a "texture" or a "spectrum" or an "rgb" of the scene file)
        public static SpectrumTexture SpectrumParameter(TextureParameterDictionary parameters, string name, Float value, Allocator alloc)
        {
            SpectrumTexture texture = parameters.GetSpectrumTexture(name, null, SpectrumType.Albedo, alloc);
            return texture != null ? texture : new SpectrumConstantTexture(new ConstantSpectrum(value));
        }

        public static SpectrumTexture SpectrumParameter(TextureParameterDictionary parameters, string name, Float r, Float g, Float b,
                                                        Allocator alloc)
        {
            SpectrumTexture texture = parameters.GetSpectrumTexture(name, null, SpectrumType.Albedo, alloc);
            if (texture != null)
            {
                return texture;
            }
            return new SpectrumConstantTexture(new RGBAlbedoSpectrum(RGBColorSpace.sRGB, new RGB(r, g, b)));
        }

        // LuxMaterial Protected Data
        protected FloatTexture displacement;
        protected Image normalMap;
    }
}
