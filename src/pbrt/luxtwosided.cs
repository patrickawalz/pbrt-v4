// (not in pbrt-v4) luxtwosided.cs
//
// The twosided material of SuperLuxCore (src/slg/materials/twosided.cpp): one material for the front of a surface and another for
// its back. A ray that meets the surface against its geometric normal ("into the object", the front) is scattered by the
// "frontmaterial", one that meets it from behind by the "backmaterial". As with the mix material the choice is made where the
// material of the interaction is resolved (interaction.cs), so the material that scatters is the front or the back material
// whole: its bump or normal map, its own transparency and its BSDF.
//
//   MakeNamedMaterial "two" "string type" "twosided" "string frontmaterial" "a" "string backmaterial" "b"

using System;

namespace pbrt
{
    // LuxTwoSidedMaterial Definition
    public sealed unsafe class LuxTwoSidedMaterial : Material
    {
        // LuxTwoSidedMaterial Public Methods
        public LuxTwoSidedMaterial(Material front, Material back)
        {
            this.front = front;
            this.back = back;
        }

        public Material GetFront() { return front; }

        public Material GetBack() { return back; }

        // The material of the side that the ray meets: the front if the ray goes against the geometric normal
        public Material ChooseMaterial(SurfaceInteraction intr, Vector3f rayDirection)
        {
            return pbrt.Dot((Vector3f)intr.n, rayDirection) < 0 ? front : back;
        }

        // The same for the side that wo (the direction from the surface to where the ray came from) is on
        public Material ChooseMaterial(Normal3f n, Vector3f wo)
        {
            return pbrt.Dot((Vector3f)n, wo) > 0 ? front : back;
        }

        public static string Name() { return "LuxTwoSidedMaterial"; }

        public override FloatTexture GetDisplacement()
        {
            pbrt.LOG_FATAL("Shouldn't be called");
            return null;
        }

        public override Image GetNormalMap()
        {
            pbrt.LOG_FATAL("Shouldn't be called");
            return null;
        }

        public override bool HasSubsurfaceScattering() { return false; }

        public override BSSRDF GetBSSRDF<TextureEvaluator>(TextureEvaluator texEval, MaterialEvalContext ctx, ref SampledWavelengths lambda,
                                                           ScratchBuffer buf)
        {
            pbrt.LOG_FATAL("Shouldn't be called");
            return null;
        }

        public override bool CanEvaluateTextures<TextureEvaluator>(TextureEvaluator texEval)
        {
            return true;
        }

        public override BSDF GetBSDF<TextureEvaluator>(TextureEvaluator texEval, MaterialEvalContext ctx, ref SampledWavelengths lambda,
                                                       ScratchBuffer buf)
        {
            pbrt.LOG_FATAL("LuxTwoSidedMaterial::GetBSDF() shouldn't be called");
            return default;
        }

        public override string ToString()
        {
            return pbrt.StringPrintf("[ LuxTwoSidedMaterial front: %s back: %s ]", front, back);
        }

        public static LuxTwoSidedMaterial Create(System.Collections.Generic.IDictionary<string, Material> namedMaterials,
                                                 TextureParameterDictionary parameters, FileLoc loc)
        {
            Material[] sides = new Material[2];
            string[] keys = new string[] { "frontmaterial", "backmaterial" };
            for (int i = 0; i < 2; ++i)
            {
                string materialName = parameters.GetOneString(keys[i], "");
                if (materialName.Length == 0)
                {
                    pbrt.ErrorExit(loc, pbrt.StringPrintf("The twosided material needs a \"string %s\".", keys[i]));
                }
                Material m;
                if (!namedMaterials.TryGetValue(materialName, out m))
                {
                    pbrt.ErrorExit(loc, pbrt.StringPrintf("%s: named material not found.", materialName));
                }
                if (m == null)
                {
                    pbrt.ErrorExit(loc, pbrt.StringPrintf("%s: an \"interface\" material cannot be a side of the \"twosided\" material.", materialName));
                }
                sides[i] = m;
            }
            return new LuxTwoSidedMaterial(sides[0], sides[1]);
        }

        // LuxTwoSidedMaterial Private Members
        private Material front, back;
    }
}
