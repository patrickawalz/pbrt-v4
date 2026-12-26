// (not in pbrt-v4) Chatoyant: the silky band of light of Tiger's Eye (and of every stone of parallel fibres: cat's eye, hawk's eye).
// Built from first principles, with the SGGX microflake distribution of Heitz et al. 2015 (sggxmedium.cs) for the fibres.
//
// What the stone is: quartz that has replaced the fibres of crocidolite, stained gold and brown by iron oxide. Under the polished
// surface there are millions of parallel fibres of microscopic width, all along one direction (the fibre axis). A fibre reflects
// light as a mirror whose normal is perpendicular to the axis, so the reflection of a ray off the bundle satisfies one condition:
// the ray and its reflection make the same angle with the fibre axis (the light is scattered on the cone of the fibre, as in
// hair). Seen from one direction, the light of a source is therefore a narrow band of the surface, perpendicular to the fibres,
// and the band moves across the stone as it is tilted: chatoyancy. Where the fibres change their orientation or their density
// (the bands of the stone) the band is found at other places, which gives the rolling shimmer.
//
// The model: the fibres are the flakes of a half-space of the SGGX distribution with the matrix S = across (I - a a^T) + along
// a a^T, a being the fibre axis (across 1, along = fibreroughness^2: the flake normals are perpendicular to the axis, spread by
// fibreroughness). A flake of the half-space reflects the share "reflectance" (the colour of the fibres) of the light. The light
// that is scattered once by the flakes and leaves the half-space (the integral over the depth of the extinction of the way in
// and the way out, with the extinction of the flakes, sigma(w) = sqrt(w^T S w) times the density) is
//
//     f(wo, wi) = reflectance D(h) / (4 (cos(theta_o) sigma(wi) + cos(theta_i) sigma(wo))),   h = normalised (wo + wi)
//
// (D is the SGGX distribution of the normals of the flakes). It does not depend on the density: it is symmetric (reciprocal),
// and the share of the light that it returns never exceeds "reflectance". The light that is scattered several times and the
// light of the unresolved fibres is "body": a diffuse lobe, the gold-brown glow of the stone.
//
// The material is a layered BxDF like labradorescence: a polished dielectric surface (Fresnel, polarised, the rough variants
// of the dielectric BxDF) over this half-space (StackBxDF, a bottom BxDF with no Mueller matrix of its own depolarises, as the
// repeated scattering by the fibres does), so the polarised, bidirectional and Metropolis integrators work as for the other
// layered materials.
//
//   Material "chatoyant" "rgb reflectance" [ 0.55 0.38 0.12 ] "rgb body" [ 0.05 0.03 0.008 ] "float fibre" [ 1 0 0 ]
//       "float fibreroughness" 0.12 "float fibreangle" 0 "float surfaceroughness" 0
//
//   eta                the index of the stone (quartz: 1.54)
//   reflectance        the colour of the light that the fibres reflect (spectrum texture)
//   body               the diffuse body of the stone (spectrum texture)
//   fibre              the direction of the fibres in the space of the scene; with none, the fibres follow the tangent dpdu
//   fibreangle         a float texture: the angle in degrees by which the fibres are turned about the normal of the surface (the
//                      bands of the stone where the fibres change their orientation: a zonemap texture of a noise)
//   fibreroughness     the spread of the normals of the flakes along the axis (0.02 very silky, 0.3 a broad glow); a float texture
//   surfaceroughness   the roughness of the polished surface (0: perfectly polished); a float texture
//   remaproughness     as for the other materials (default true)
//   families           the number of families of needles (default 1: the tiger's eye and the cat's eye); 3 gives the six-rayed star of a star
//                      sapphire or star ruby, the needles of rutile in three directions at 60 degrees in the plane of the base of the cabochon
//                      (asterism). Each family makes the band of its own, perpendicular to its needles, and the bands cross at the highlight:
//                      the flakes of the half-space are the mixture of the families (the density of the normals and the extinction are the
//                      means over the families, each by its share of the needles: "float familyweights", default equal)
//   familyspacing      the angle in degrees between one family and the next (default 180 / families: 60 for three, 90 for two)
//   maxdepth, nsamples the walk of the layered BxDF (10 and 1)
//   displacement, normalmap  as for the other materials

using System;
using System.Collections.Generic;

namespace pbrt
{
    // ChatoyantBottomBxDF Definition
    // What is under the surface of the stone for the light that is in it: the single scattering by the fibres, and the body.
    // It reflects only, and is evaluated for the light on the side of the surface that wo is.
    public sealed unsafe class ChatoyantBottomBxDF : BxDF
    {
        public ChatoyantBottomBxDF() { }
        public ChatoyantBottomBxDF(Vector3f axis, Float fibreRoughness, SampledSpectrum fibres, SampledSpectrum body)
            : this(new Vector3f[] { axis }, new Float[] { 1f }, fibreRoughness, fibres, body)
        {
        }

        // Needles in several directions (asterism): each family of the needles has its own axis and its share of the needles; the flakes of the
        // half-space are the mixture of the SGGX distributions of the families, so the density of the normals is the mean of theirs, and so is the
        // extinction: D(m) = sum w_i D_i(m), sigma(w) = sum w_i sigma_i(w) (the families scatter independently)
        public ChatoyantBottomBxDF(Vector3f[] axes, Float[] weights, Float fibreRoughness, SampledSpectrum fibres, SampledSpectrum body)
        {
            count = axes.Length;
            S = new SGGXMatrix[count];
            inverse = new SGGXMatrix[count];
            rootDeterminant = new Float[count];
            familyWeight = new Float[count];
            Float total = 0;
            for (int i = 0; i < count; ++i)
            {
                total += weights[i];
            }
            for (int i = 0; i < count; ++i)
            {
                // (the flakes cannot reflect more than the body leaves)
                S[i] = SGGXMatrix.Uniaxial(Normalize(axes[i]), 1, Math.Max(fibreRoughness * fibreRoughness, 1e-4f));
                inverse[i] = S[i].Inverse();
                rootDeterminant[i] = pbrt.SafeSqrt(S[i].Determinant());
                familyWeight[i] = weights[i] / total;
            }
            this.fibres = Clamp(fibres, 0, 1) * 1f;
            this.body = body;
            this.hasBody = (bool)body;
            SampledSpectrum room = Clamp(new SampledSpectrum(1f) - body, 0, 1);
            for (int i = 0; i < NSpectrumSamples; ++i)
            {
                this.fibres[i] = Math.Min(this.fibres[i], room[i]);
            }
        }

        public override BxDFFlags Flags()
        {
            BxDFFlags flags = BxDFFlags.GlossyReflection;
            if (hasBody)
            {
                flags = flags | BxDFFlags.DiffuseReflection;
            }
            return flags;
        }

        // The distribution of the normals of the flakes: 1 / (pi sqrt(det S) (m^T S^-1 m)^2)
        private Float D(Vector3f m)
        {
            Float sum = 0;
            for (int i = 0; i < count; ++i)
            {
                Float q = Dot(m, inverse[i].Times(m));
                sum += familyWeight[i] / (pbrt.Pi * rootDeterminant[i] * q * q);
            }
            return sum;
        }

        // The extinction of the families of flakes for the direction w: sum w_i sigma_i(w)
        private Float Sigma(Vector3f w)
        {
            Float sum = 0;
            for (int i = 0; i < count; ++i)
            {
                sum += familyWeight[i] * S[i].ProjectedArea(w);
            }
            return sum;
        }

        // The share of the light that the fibres' lobe is sampled with, from the direction of wo only
        private Float FibreShare()
        {
            if (!hasBody)
            {
                return 1;
            }
            Float R = fibres.Average();
            Float B = body.Average();
            return Clamp(R / (R + B + 1e-9f), 0.05f, 0.95f);
        }

        // The single scattering of the half-space of flakes: D(h) / (4 (cos o sigma(i) + cos i sigma(o))) times the reflectance
        private SampledSpectrum Fibre(Vector3f wo, Vector3f wi)
        {
            Vector3f h = wo + wi;
            Float length2 = LengthSquared(h);
            if (!(length2 > 0))
            {
                return new SampledSpectrum(0f);
            }
            Float denominator = 4 * (wo.z * Sigma(wi) + wi.z * Sigma(wo));
            if (!(denominator > 0))
            {
                return new SampledSpectrum(0f);
            }
            return fibres * (D(h / std.sqrt(length2)) / denominator);
        }

        // The density of sampling wi from wo by a visible flake normal: D(h) / (4 sigma(wo))
        private Float FibrePDF(Vector3f wo, Vector3f wi)
        {
            Vector3f h = wo + wi;
            Float length2 = LengthSquared(h);
            Float area = Sigma(wo);
            if (!(length2 > 0) || !(area > 0))
            {
                return 0;
            }
            return D(h / std.sqrt(length2)) / (4 * area);
        }

        // A normal of the flakes that wo sees, with the density D(m) <wo, m> / sigma(wo) (Heitz et al. 2015, their listing)
        private Vector3f SampleNormal(Vector3f wo, Point2f u, SGGXMatrix S)
        {
            Float r = pbrt.SafeSqrt(u.x), phi = 2 * pbrt.Pi * u.y;
            Float x = r * std.cos(phi), y = r * std.sin(phi), z = pbrt.SafeSqrt(1 - x * x - y * y);
            Vector3f wk, wj;
            pbrt.CoordinateSystem(wo, &wk, &wj);
            Vector3f sk = S.Times(wk), sj = S.Times(wj), si = S.Times(wo);
            Float skk = Dot(wk, sk), sjj = Dot(wj, sj), sii = Dot(wo, si);
            Float skj = Dot(wk, sj), ski = Dot(wk, si), sji = Dot(wj, si);
            Float determinant = std.abs(skk * sjj * sii - skj * skj * sii - ski * ski * sjj - sji * sji * skk + 2 * skj * ski * sji);
            Float root = pbrt.SafeSqrt(determinant), inverseRoot = 1 / pbrt.SafeSqrt(sii), part = pbrt.SafeSqrt(sjj * sii - sji * sji);
            Vector3f mk = new Vector3f(root / part, 0, 0);
            Vector3f mj = new Vector3f(-inverseRoot * (ski * sji - skj * sii) / part, inverseRoot * part, 0);
            Vector3f mi = new Vector3f(inverseRoot * ski, inverseRoot * sji, inverseRoot * sii);
            Vector3f local = Normalize(x * mk + y * mj + z * mi);
            return Normalize(local.x * wk + local.y * wj + local.z * wo);
        }

        public override SampledSpectrum f(Vector3f wo, Vector3f wi, TransportMode mode)
        {
            if (!(wo.z > 0) || !(wi.z > 0))
            {
                return default;
            }
            SampledSpectrum value = Fibre(wo, wi);
            if (hasBody)
            {
                value += body * InvPi;
            }
            return value;
        }

        public override pstd.optional<BSDFSample> Sample_f(Vector3f wo, Float uc, Point2f u, TransportMode mode, BxDFReflTransFlags sampleFlags)
        {
            if ((sampleFlags & BxDFReflTransFlags.Reflection) == 0 || !(wo.z > 0))
            {
                return default;
            }
            Float fibreShare = FibreShare();
            Vector3f wi;
            BxDFFlags flags;
            if (uc < fibreShare)
            {
                // The family: with the probability w_i sigma_i(wo) / sigma(wo), the visible normals of the mixture
                int family = 0;
                if (count > 1)
                {
                    Float pick = (uc / fibreShare) * Sigma(wo), running = 0;
                    for (family = 0; family < count - 1; ++family)
                    {
                        running += familyWeight[family] * S[family].ProjectedArea(wo);
                        if (pick < running)
                        {
                            break;
                        }
                    }
                }
                Vector3f m = SampleNormal(wo, u, S[family]);
                wi = Normalize(-wo + 2 * Dot(wo, m) * m);
                flags = BxDFFlags.GlossyReflection;
            }
            else
            {
                wi = SampleCosineHemisphere(u);
                flags = BxDFFlags.DiffuseReflection;
            }
            if (!(wi.z > 0))
            {
                return default;
            }
            Float pdf = fibreShare * FibrePDF(wo, wi);
            SampledSpectrum value = Fibre(wo, wi);
            if (hasBody)
            {
                pdf += (1 - fibreShare) * CosineHemispherePDF(wi.z);
                value += body * InvPi;
            }
            if (!(pdf > 0))
            {
                return default;
            }
            return new BSDFSample(value, wi, pdf, flags);
        }

        public override Float PDF(Vector3f wo, Vector3f wi, TransportMode mode, BxDFReflTransFlags sampleFlags)
        {
            if ((sampleFlags & BxDFReflTransFlags.Reflection) == 0 || !(wo.z > 0) || !(wi.z > 0))
            {
                return 0;
            }
            Float fibreShare = FibreShare();
            Float pdf = fibreShare * FibrePDF(wo, wi);
            if (hasBody)
            {
                pdf += (1 - fibreShare) * CosineHemispherePDF(wi.z);
            }
            return pdf;
        }

        public override void Regularize() { }

        public override string ToString()
        {
            return StringPrintf("[ ChatoyantBottomBxDF families: %d ]", count);
        }

        private int count;
        private SGGXMatrix[] S, inverse;
        private Float[] rootDeterminant, familyWeight;
        private SampledSpectrum fibres, body;
        private bool hasBody;
    }

    // ChatoyantMaterial Definition
    public sealed unsafe class ChatoyantMaterial : Material
    {
        public ChatoyantMaterial(Float eta, FloatTexture fibreRoughness, FloatTexture fibreAngle, FloatTexture surfaceRoughness, bool remapRoughness,
                                 SpectrumTexture reflectance, SpectrumTexture body, bool hasFibre, Vector3f fibre, int maxDepth, int nSamples,
                                 FloatTexture displacement, Image normalMap, int families = 1, Float familySpacing = 0, Float[] familyWeights = null)
        {
            this.families = families;
            this.familySpacing = familySpacing != 0 ? familySpacing : 180f / families;
            this.familyWeights = familyWeights;
            this.eta = eta;
            this.fibreRoughness = fibreRoughness;
            this.fibreAngle = fibreAngle;
            this.surfaceRoughness = surfaceRoughness;
            this.remapRoughness = remapRoughness;
            this.reflectance = reflectance;
            this.body = body;
            this.hasFibre = hasFibre;
            this.fibre = fibre;
            this.maxDepth = maxDepth;
            this.nSamples = nSamples;
            this.displacement = displacement;
            this.normalMap = normalMap;
        }

        public override bool CanEvaluateTextures<TextureEvaluator>(TextureEvaluator texEval)
        {
            return texEval.CanEvaluate(new FloatTexture[] { fibreRoughness, fibreAngle, surfaceRoughness }, new SpectrumTexture[] { reflectance, body });
        }

        public override BSDF GetBSDF<TextureEvaluator>(TextureEvaluator texEval, MaterialEvalContext ctx,
                                                       ref SampledWavelengths lambda, ScratchBuffer buf)
        {
            Float surfaceRough = texEval.Apply(surfaceRoughness, ctx);
            if (remapRoughness)
            {
                surfaceRough = TrowbridgeReitzDistribution.RoughnessToAlpha(surfaceRough);
            }
            // The fibres in the shading frame (x along dpdu), turned about the normal by the angle of the texture
            Vector3f axis = new Vector3f(1, 0, 0);
            if (hasFibre)
            {
                Frame frame = Frame.FromXZ(Normalize(ctx.dpdus), (Vector3f)ctx.ns);
                axis = frame.ToLocal(fibre);
            }
            Float angle = texEval.Apply(fibreAngle, ctx) * (Pi / 180);
            if (angle != 0)
            {
                Float c = std.cos(angle), s = std.sin(angle);
                axis = new Vector3f(c * axis.x - s * axis.y, s * axis.x + c * axis.y, axis.z);
            }
            SampledSpectrum fibres = texEval.Apply(reflectance, ctx, lambda);
            SampledSpectrum bodyColour = Clamp(texEval.Apply(body, ctx, lambda), 0, 1);
            Float needleRoughness = Math.Max(texEval.Apply(fibreRoughness, ctx), 0f);
            ChatoyantBottomBxDF bottom;
            if (families == 1)
            {
                bottom = new ChatoyantBottomBxDF(axis, needleRoughness, fibres, bodyColour);
            }
            else
            {
                // The families of needles: their axes are turned about the normal by the spacing, one from the next (asterism)
                Vector3f[] axes = new Vector3f[families];
                Float[] weights = new Float[families];
                for (int i = 0; i < families; ++i)
                {
                    Float turn = i * familySpacing * (Pi / 180);
                    Float c = std.cos(turn), s = std.sin(turn);
                    axes[i] = new Vector3f(c * axis.x - s * axis.y, s * axis.x + c * axis.y, axis.z);
                    weights[i] = familyWeights != null && i < familyWeights.Length ? familyWeights[i] : 1f;
                }
                bottom = new ChatoyantBottomBxDF(axes, weights, needleRoughness, fibres, bodyColour);
            }
            DielectricBxDF top = new DielectricBxDF(eta, new TrowbridgeReitzDistribution(surfaceRough, surfaceRough));
            StackBxDF stack = new StackBxDF(top, bottom, 1e-4f, new SampledSpectrum(0f), 0, maxDepth, nSamples, true);
            return new BSDF(ctx.n, ctx.ns, ctx.dpdus, buf.Alloc(stack));
        }

        public static string Name() { return "ChatoyantMaterial"; }

        public override FloatTexture GetDisplacement() { return displacement; }
        public override Image GetNormalMap() { return normalMap; }
        public override bool HasSubsurfaceScattering() { return false; }

        public override BSSRDF GetBSSRDF<TextureEvaluator>(TextureEvaluator texEval, MaterialEvalContext ctx,
                                                           ref SampledWavelengths lambda, ScratchBuffer buf)
        {
            return null;
        }

        public override string ToString()
        {
            return pbrt.StringPrintf("[ ChatoyantMaterial eta: %f ]", eta);
        }

        public static ChatoyantMaterial Create(TextureParameterDictionary parameters, Image normalMap, FileLoc loc, Allocator alloc)
        {
            Float eta = parameters.GetOneFloat("eta", 1.54f);
            if (!(eta >= 1))
            {
                pbrt.ErrorExit(loc, "\"chatoyant\": \"eta\" must be at least 1.");
            }
            SpectrumTexture reflectance = parameters.GetSpectrumTexture("reflectance", null, SpectrumType.Albedo, alloc);
            if (reflectance == null)
            {
                reflectance = new SpectrumConstantTexture(new ConstantSpectrum(0.5f));
            }
            SpectrumTexture body = parameters.GetSpectrumTexture("body", null, SpectrumType.Albedo, alloc);
            if (body == null)
            {
                body = new SpectrumConstantTexture(new ConstantSpectrum(0.04f));
            }
            List<Float> direction = parameters.GetFloatArray("fibre");
            bool hasFibre = direction.Count == 3;
            Vector3f fibre = hasFibre ? new Vector3f(direction[0], direction[1], direction[2]) : new Vector3f(1, 0, 0);
            if (hasFibre && LengthSquared(fibre) == 0)
            {
                pbrt.ErrorExit(loc, "\"fibre\" needs a direction.");
            }
            int families = parameters.GetOneInt("families", 1);
            if (families < 1 || families > 12)
            {
                pbrt.ErrorExit(loc, "\"chatoyant\": \"families\" is from 1 to 12.");
            }
            List<Float> weightList = parameters.GetFloatArray("familyweights");
            return new ChatoyantMaterial(eta, parameters.GetFloatTexture("fibreroughness", 0.12f, alloc), parameters.GetFloatTexture("fibreangle", 0f, alloc),
                                         parameters.GetFloatTexture("surfaceroughness", 0f, alloc), parameters.GetOneBool("remaproughness", true), reflectance, body,
                                         hasFibre, hasFibre ? Normalize(fibre) : fibre, parameters.GetOneInt("maxdepth", 10), parameters.GetOneInt("nsamples", 1),
                                         parameters.GetFloatTextureOrNull("displacement", alloc), normalMap, families,
                                         parameters.GetOneFloat("familyspacing", 0f), weightList.Count != 0 ? weightList.ToArray() : null);
        }

        private int families;
        private Float familySpacing;
        private Float[] familyWeights;
        private Float eta;
        private FloatTexture fibreRoughness, fibreAngle, surfaceRoughness;
        private bool remapRoughness, hasFibre;
        private SpectrumTexture reflectance, body;
        private Vector3f fibre;
        private int maxDepth, nSamples;
        private FloatTexture displacement;
        private Image normalMap;
    }
}
