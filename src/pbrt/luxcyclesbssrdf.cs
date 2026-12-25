// (not in pbrt-v4) luxcyclesbssrdf.cs
//
// The cyclesbssrdf material of SuperLuxCore (src/slg/materials/cyclesbssrdf.cpp, cyclesbssrdf_boundary.cl): the random walk subsurface
// scattering of Cycles. A path that arrives at the surface refracts into it (the direction only: the entry of Cycles has no Fresnel
// weight, the glossy layer over the walk is the job of another material), and walks through the object by free flights of the mean free path
// "radius * scale" of each wavelength, scattering with the Henyey-Greenstein phase function of the anisotropy. The albedo of each scattering
// is not the "kd" but the single scattering albedo that the van de Hulst remapping gives for it, so that the multiple scattering albedo of
// the walk is the "kd" of the material. A free flight that crosses the surface of the object ends the walk: the light leaves there through
// a white Lambertian lobe. Where the radius of a wavelength is below 1e-8 the walk is skipped for it and the material is a Lambertian "kd"
// there, chosen with the share of the albedo of those wavelengths (the weights of the two cases divide by their probability).
//
// The walk is unbiased: the wavelength of each free flight is chosen by throughput times albedo (a multiple importance sampling of the
// wavelengths, as the single sample estimator of LuxCore's walk), the free flight is either of that distance or ends at the surface, and a
// Russian roulette on the throughput takes over after eight scatterings. The adjoint walk of LuxCore (the light subpaths of the
// bidirectional integrators through the object) is not done: as for the BSSRDFs of pbrt-v4 itself, a light subpath ends at the entry.
//
// How it fits in the integrators of Magi: a BSSRDF is asked for a probe segment, whose intersection with the object is the exit point. This
// one does the whole walk when asked for the segment (it needs the scene: LuxCyclesBSSRDF.aggregate, set when the integrator is made) and
// returns a segment of a tiny length across the surface at the exit point of the walk; ProbeIntersectionToSample then returns the walk's
// throughput as "Sp" and a density of one, so that the integrators (volpath, bdpt, mlt, ...) need no change. The BSDF of the entry is a
// specular transmission of weight one, which only tells them that the path goes into the object.
//
//   MakeNamedMaterial "skin" "string type" "cyclesbssrdf" "rgb kd" [.8 .6 .5] "rgb radius" [1 .2 .1] "float scale" .05 "float ior" 1.4
//                     "float roughness" 0 "float anisotropy" 0
//
// "ior" is clamped to [1.01, 3.8], "roughness" (the GGX alpha of the entry) to [0, 1] and "anisotropy" to [-.99, .99].

using System;

namespace pbrt
{
    // LuxCyclesBoundary Definition: the direction sampler of the entry (cyclesbssrdf_boundary.cl)
    public static class LuxCyclesBoundary
    {
        // The visible normal of a GGX of the width alpha, for the outside direction v (+z the normal)
        public static Vector3f GGX(Vector3f v, Float alpha, Float u0, Float u1)
        {
            if (alpha == 0f)
            {
                return new Vector3f(0f, 0f, 1f);
            }
            Vector3f vh = pbrt.Normalize(new Vector3f(alpha * v.x, alpha * v.y, v.z));
            Float l = vh.x * vh.x + vh.y * vh.y;
            Vector3f t1 = l > 0f ? new Vector3f(-vh.y, vh.x, 0f) / MathF.Sqrt(l) : new Vector3f(1f, 0f, 0f);
            Vector3f t2 = pbrt.Cross(vh, t1);
            Float r = MathF.Sqrt(u0);
            Float phi = (Float)(2.0 * Math.PI * u1);
            Float x = r * MathF.Cos(phi);
            Float mix = 0.5f * (1f + vh.z);
            Float y = (1f - mix) * MathF.Sqrt(Math.Max(0f, 1f - x * x)) + mix * r * MathF.Sin(phi);
            Vector3f n = t1 * x + t2 * y + vh * MathF.Sqrt(Math.Max(0f, 1f - x * x - y * y));
            return pbrt.Normalize(new Vector3f(alpha * n.x, alpha * n.y, Math.Max(0f, n.z)));
        }

        // The (unnormalised) direction into the object that the refraction of the outside direction at a GGX normal gives
        public static Vector3f SampleEntry(Vector3f outside, Float ior, Float alpha, Float u0, Float u1)
        {
            Vector3f h = GGX(outside, alpha, u0, u1);
            Float eta = 1f / ior;
            Float cosHI = pbrt.Dot(h, outside);
            Float cosHT = MathF.Sqrt(Math.Max(0f, 1f - eta * eta * (1f - cosHI * cosHI)));
            return outside * -eta + h * (eta * cosHI - cosHT);
        }
    }

    // LuxCyclesEntryBxDF Definition: a specular transmission of weight one straight through the surface
    public sealed unsafe class LuxCyclesEntryBxDF : BxDF
    {
        public LuxCyclesEntryBxDF() { }

        public override BxDFFlags Flags() { return BxDFFlags.SpecularTransmission; }

        public override SampledSpectrum f(Vector3f wo, Vector3f wi, TransportMode mode) { return new SampledSpectrum(0f); }

        public override Float PDF(Vector3f wo, Vector3f wi, TransportMode mode, BxDFReflTransFlags sampleFlags) { return 0; }

        public override pstd.optional<BSDFSample> Sample_f(Vector3f wo, Float uc, Point2f u, TransportMode mode, BxDFReflTransFlags sampleFlags)
        {
            if ((sampleFlags & BxDFReflTransFlags.Transmission) == 0 || wo.z == 0f)
            {
                return default;
            }
            Vector3f wi = -wo;
            return new BSDFSample(new SampledSpectrum(1f / MathF.Abs(wi.z)), wi, 1f, BxDFFlags.SpecularTransmission, 1f);
        }

        public static string Name() { return "LuxCyclesEntryBxDF"; }

        public override void Regularize() { }

        public override string ToString() { return "[ LuxCyclesEntryBxDF ]"; }
    }

    // LuxCyclesBSSRDF Definition
    public sealed unsafe class LuxCyclesBSSRDF : BSSRDF
    {
        // LuxCyclesBSSRDF Public Data: the geometry of the scene that the walk traces (set when the integrator is made)
        public static Primitive aggregate;

        // LuxCyclesBSSRDF Public Methods
        public LuxCyclesBSSRDF(Material material, Point3f p, Normal3f n, Normal3f ns, Vector3f dpdus, Vector3f wo, SampledSpectrum color,
                               SampledSpectrum radius, Float ior, Float roughness, Float anisotropy)
        {
            this.material = material;
            this.p = p;
            this.n = n;
            this.ns = ns;
            this.dpdus = dpdus;
            this.wo = wo;
            this.color = color;
            this.radius = radius;
            this.ior = ior;
            this.roughness = roughness;
            this.anisotropy = anisotropy;
        }

        // The single scattering albedo whose walk has the multiple scattering albedo "albedo" (van de Hulst, as Cycles remaps it)
        public static Float VanDeHulstAlpha(Float albedo, Float g)
        {
            Float s = 4.20863f * albedo + 4.09712f - MathF.Sqrt(9.59217f + 41.6808f * albedo + 17.7126f * albedo * albedo);
            Float s2 = s * s;
            return pbrt.Clamp((1f - s2) / (1f - g * s2), 0f, 0.999999f);
        }

        // The direction of a Henyey-Greenstein scattering of a ray that goes in "direction", the cosine of the deflection by inversion
        private static Vector3f SamplePhase(Vector3f direction, Float g, Float u0, Float u1)
        {
            Float c;
            if (MathF.Abs(g) < 1e-6f)
            {
                c = 1f - 2f * u0;
            }
            else
            {
                Float a = (1f - g * g) / (1f - g + 2f * g * u0);
                c = pbrt.Clamp((1f + g * g - a * a) / (2f * g), -1f, 1f);
            }
            Float s = MathF.Sqrt(Math.Max(0f, 1f - c * c));
            Float phi = (Float)(2.0 * Math.PI * u1);
            Vector3f x, y;
            pbrt.CoordinateSystem(direction, &x, &y);
            return pbrt.Normalize(x * (s * MathF.Cos(phi)) + y * (s * MathF.Sin(phi)) + direction * c);
        }

        // The first intersection of the segment from o of the length distance (along d) with the object, the surfaces of others are crossed
        private bool TraceBoundary(Point3f o, Vector3f d, Float distance, out ShapeIntersection exit, out Float t)
        {
            Interaction baseIntr = new Interaction(o, 0f, (Medium)null);
            Point3f target = o + d * distance;
            while (true)
            {
                Ray probeRay = baseIntr.SpawnRayTo(target);
                if (probeRay.d == new Vector3f(0, 0, 0))
                {
                    break;
                }
                pstd.optional<ShapeIntersection> hit = aggregate.Intersect(probeRay, 1);
                if (!hit)
                {
                    break;
                }
                baseIntr = hit.value().intr;
                if (hit.value().intr.material == material)
                {
                    exit = hit.value();
                    t = pbrt.Distance(o, (Point3f)hit.value().intr.p());
                    return true;
                }
            }
            exit = default;
            t = 0f;
            return false;
        }

        // The walk (cyclesbssrdf.cpp, SampleCyclesBSSRDFWalk): the exit point of the object, the direction that it goes out with and the weight
        private bool Walk(RNG rng, out ShapeIntersection exit, out Vector3f exitDirection, out SampledSpectrum weight)
        {
            exit = default;
            exitDirection = default;
            weight = new SampledSpectrum(0f);
            int count = pbrt.NSpectrumSamples;
            Float[] sigmaT = new Float[count];
            Float[] alpha = new Float[count];
            Float[] throughput = new Float[count];
            Float[] probabilities = new Float[count];
            for (int i = 0; i < count; ++i)
            {
                // (the colour of a wavelength is the albedo of its walk: a black wavelength gets no escape through a thin object)
                throughput[i] = color[i] > 0f ? 1f : 0f;
            }
            if (partialLocal)
            {
                Float localSum = 0f;
                Float totalSum = 0f;
                for (int i = 0; i < count; ++i)
                {
                    totalSum += color[i];
                    if (radius[i] < 1e-8f)
                    {
                        localSum += color[i];
                    }
                }
                Float localProbability = totalSum > 0f ? localSum / totalSum : 1f;
                if (rng.Uniform<Float>() < localProbability)
                {
                    // The Lambertian "kd" at the entry point, for the wavelengths without a radius
                    matteBranch = true;
                    SampledSpectrum masked = new SampledSpectrum(0f);
                    for (int i = 0; i < count; ++i)
                    {
                        masked[i] = radius[i] < 1e-8f ? 1f / localProbability : 0f;
                    }
                    weight = masked;
                    return true;
                }
                for (int i = 0; i < count; ++i)
                {
                    throughput[i] = radius[i] < 1e-8f || color[i] == 0f ? 0f : 1f / (1f - localProbability);
                }
            }
            for (int i = 0; i < count; ++i)
            {
                bool local = radius[i] < 1e-8f;
                sigmaT[i] = local ? 1f : 1f / Math.Max(radius[i], 1e-16f);
                alpha[i] = local ? 0f : VanDeHulstAlpha(color[i], anisotropy);
                if (!local && alpha[i] < 0.2f)
                {
                    // (the compensated closure of Cycles at a low albedo, with its endpoint of zero at a black colour)
                    throughput[i] *= alpha[i] / 0.2f;
                    alpha[i] = 0.2f;
                }
            }

            // The entry: the refraction of the outside direction (a face-forwarded frame, as Cycles has at a back-facing entry too)
            Frame frame = Frame.FromXZ(pbrt.Normalize(dpdus), (Vector3f)ns);
            Vector3f fixedLocal = frame.ToLocal(wo);
            Float side = fixedLocal.z < 0f ? -1f : 1f;
            Vector3f woLocal = fixedLocal * side;
            if (!(woLocal.z > 0f))
            {
                return false;
            }
            Vector3f boundary = LuxCyclesBoundary.SampleEntry(woLocal, ior, roughness, rng.Uniform<Float>(), rng.Uniform<Float>());
            Vector3f direction = pbrt.Normalize(frame.FromLocal(boundary * side));
            if (!(side * pbrt.Dot(direction, (Vector3f)n) < 0f))
            {
                return false;
            }
            Point3f origin;
            // (the origin goes in a little along the normal, to the side of the direction)
            origin = p + (Vector3f)n * (side * -1e-4f * Math.Max(1f, MathF.Max(MathF.Abs(p.x), MathF.Max(MathF.Abs(p.y), MathF.Abs(p.z)))));

            for (int bounce = 0; bounce < 256; ++bounce)
            {
                Float sum = 0f;
                for (int i = 0; i < count; ++i)
                {
                    probabilities[i] = Math.Max(throughput[i] * alpha[i], 0f);
                    sum += probabilities[i];
                }
                if (!(sum > 0f))
                {
                    break;
                }
                for (int i = 0; i < count; ++i)
                {
                    probabilities[i] /= sum;
                }
                // The wavelength of the free flight
                Float selector = rng.Uniform<Float>();
                int channel = count - 1;
                for (int i = 0; i + 1 < count; ++i)
                {
                    if (selector < probabilities[i])
                    {
                        channel = i;
                        break;
                    }
                    selector -= probabilities[i];
                }
                Float distance = -MathF.Log(1f - Math.Min(rng.Uniform<Float>(), 0.99999994f)) / sigmaT[channel];
                ShapeIntersection boundaryHit;
                Float hitDistance;
                bool escaped = TraceBoundary(origin, direction, distance, out boundaryHit, out hitDistance);
                Float t = escaped ? hitDistance : distance;
                Float pdf = 0f;
                Float[] transmittance = new Float[count];
                for (int i = 0; i < count; ++i)
                {
                    transmittance[i] = MathF.Exp(-sigmaT[i] * t);
                    pdf += probabilities[i] * transmittance[i] * (escaped ? 1f : sigmaT[i]);
                }
                if (!(pdf > 0f) || float.IsInfinity(pdf) || float.IsNaN(pdf))
                {
                    break;
                }
                for (int i = 0; i < count; ++i)
                {
                    throughput[i] *= transmittance[i] * (escaped ? 1f : sigmaT[i] * alpha[i]) / pdf;
                }
                if (escaped)
                {
                    SampledSpectrum result = new SampledSpectrum(0f);
                    for (int i = 0; i < count; ++i)
                    {
                        result[i] = throughput[i];
                    }
                    exit = boundaryHit;
                    exitDirection = direction;
                    weight = result;
                    return true;
                }
                origin = origin + direction * distance;
                direction = SamplePhase(direction, anisotropy, rng.Uniform<Float>(), rng.Uniform<Float>());
                if (bounce >= 8)
                {
                    Float maximum = 0f;
                    for (int i = 0; i < count; ++i)
                    {
                        maximum = Math.Max(maximum, throughput[i]);
                    }
                    Float survive = pbrt.Clamp(maximum, 0.05f, 0.95f);
                    if (rng.Uniform<Float>() >= survive)
                    {
                        break;
                    }
                    for (int i = 0; i < count; ++i)
                    {
                        throughput[i] /= survive;
                    }
                }
            }
            return false;
        }

        public override pstd.optional<BSSRDFProbeSegment> SampleSp(Float u1, Point2f u2)
        {
            walked = false;
            matteBranch = false;
            if (aggregate == null)
            {
                return default;
            }
            ulong seq = pbrt.MixBits(((ulong)pbrt.FloatToBits(u1) << 32) | pbrt.FloatToBits(u2.x));
            ulong off = pbrt.MixBits((ulong)pbrt.FloatToBits(u2.y) + 0x9e3779b97f4a7c15UL);
            RNG rng = new RNG(seq, off);
            ShapeIntersection exit;
            Vector3f exitDirection;
            SampledSpectrum weight;
            if (!Walk(rng, out exit, out exitDirection, out weight) || !(bool)weight)
            {
                return default;
            }
            walked = true;
            walkWeight = weight;
            Point3f at;
            Vector3f across;
            if (matteBranch)
            {
                at = p;
                across = (Vector3f)n;
            }
            else
            {
                walkExitDirection = exitDirection;
                at = (Point3f)exit.intr.p();
                across = (Vector3f)exit.intr.n;
            }
            // A segment across the surface at the exit point
            Float scale = Math.Max(1f, MathF.Max(MathF.Abs(at.x), MathF.Max(MathF.Abs(at.y), MathF.Abs(at.z))));
            Float half = 2e-5f * scale;
            return new BSSRDFProbeSegment(at + across * half, at - across * half);
        }

        public override BSSRDFSample ProbeIntersectionToSample(SubsurfaceInteraction si, ScratchBuffer scratchBuffer)
        {
            if (!walked)
            {
                return default;
            }
            BSSRDFSample sample = new BSSRDFSample();
            sample.Sp = walkWeight;
            sample.pdf = new SampledSpectrum(1f);
            if (matteBranch)
            {
                sample.Sw = new BSDF(si.n, si.ns, si.dpdus, scratchBuffer.Alloc(new DiffuseBxDF(color)));
                sample.wo = wo;
            }
            else
            {
                // White Lambertian light leaves on the side the walk crossed to
                Vector3f normal = (Vector3f)si.n;
                Float sign = pbrt.Dot(walkExitDirection, normal) < 0f ? -1f : 1f;
                sample.Sw = new BSDF(si.n, si.ns, si.dpdus, scratchBuffer.Alloc(new DiffuseBxDF(new SampledSpectrum(1f))));
                sample.wo = normal * sign;
            }
            return sample;
        }

        public bool partialLocal;

        // LuxCyclesBSSRDF Private Data
        private Material material;
        private Point3f p;
        private Normal3f n, ns;
        private Vector3f dpdus, wo;
        private SampledSpectrum color, radius;
        private Float ior, roughness, anisotropy;
        private bool walked, matteBranch;
        private SampledSpectrum walkWeight;
        private Vector3f walkExitDirection;
    }

    // LuxCyclesBSSRDFMaterial Definition: the cyclesbssrdf material of LuxCore
    public sealed unsafe class LuxCyclesBSSRDFMaterial : LuxMaterial
    {
        // LuxCyclesBSSRDFMaterial Public Methods
        public LuxCyclesBSSRDFMaterial(SpectrumTexture kd, SpectrumTexture radius, FloatTexture scale, FloatTexture ior, FloatTexture roughness,
                                       FloatTexture anisotropy, FloatTexture displacement, Image normalMap)
            : base(displacement, normalMap)
        {
            this.kd = kd;
            this.radius = radius;
            this.scale = scale;
            this.ior = ior;
            this.roughness = roughness;
            this.anisotropy = anisotropy;
        }

        public static string Name() { return "LuxCyclesBSSRDFMaterial"; }

        public override bool HasSubsurfaceScattering() { return true; }

        public override bool CanEvaluateTextures<TextureEvaluator>(TextureEvaluator texEval)
        {
            return texEval.CanEvaluate(new FloatTexture[] { scale, ior, roughness, anisotropy }, new SpectrumTexture[] { kd, radius });
        }

        private SampledSpectrum Radius<TextureEvaluator>(TextureEvaluator texEval, MaterialEvalContext ctx, SampledWavelengths lambda,
                                                         out bool anyLocal, out bool allLocal)
            where TextureEvaluator : ITextureEvaluator
        {
            SampledSpectrum r = texEval.Apply(radius, ctx, lambda) * texEval.Apply(scale, ctx);
            anyLocal = false;
            allLocal = true;
            for (int i = 0; i < pbrt.NSpectrumSamples; ++i)
            {
                r[i] = Math.Max(r[i], 0f);
                if (r[i] < 1e-8f)
                {
                    anyLocal = true;
                }
                else
                {
                    allLocal = false;
                }
            }
            return r;
        }

        public override BSDF GetBSDF<TextureEvaluator>(TextureEvaluator texEval, MaterialEvalContext ctx, ref SampledWavelengths lambda,
                                                       ScratchBuffer buf)
        {
            bool anyLocal, allLocal;
            Radius(texEval, ctx, lambda, out anyLocal, out allLocal);
            if (allLocal)
            {
                SampledSpectrum color = pbrt.Clamp(texEval.Apply(kd, ctx, lambda), 0, 1);
                return new BSDF(ctx.n, ctx.ns, ctx.dpdus, buf.Alloc(new DiffuseBxDF(color)));
            }
            return new BSDF(ctx.n, ctx.ns, ctx.dpdus, buf.Alloc(new LuxCyclesEntryBxDF()));
        }

        public override BSSRDF GetBSSRDF<TextureEvaluator>(TextureEvaluator texEval, MaterialEvalContext ctx, ref SampledWavelengths lambda,
                                                           ScratchBuffer buf)
        {
            bool anyLocal, allLocal;
            SampledSpectrum r = Radius(texEval, ctx, lambda, out anyLocal, out allLocal);
            if (allLocal)
            {
                return null;
            }
            SampledSpectrum color = pbrt.Clamp(texEval.Apply(kd, ctx, lambda), 0, 1);
            Float i = pbrt.Clamp(texEval.Apply(ior, ctx), 1.01f, 3.8f);
            Float rough = pbrt.Clamp(texEval.Apply(roughness, ctx), 0f, 1f);
            Float g = pbrt.Clamp(texEval.Apply(anisotropy, ctx), -0.99f, 0.99f);
            LuxCyclesBSSRDF bssrdf = new LuxCyclesBSSRDF(this, ctx.p, ctx.n, ctx.ns, ctx.dpdus, ctx.wo, color, r, i, rough, g);
            bssrdf.partialLocal = anyLocal;
            return bssrdf;
        }

        public override string ToString() { return "[ LuxCyclesBSSRDFMaterial ]"; }

        // The parameters of LuxCore: kd (0.8), radius (1 .2 .1), scale (0.05), ior (1.4), roughness (0) and anisotropy (0)
        public static LuxCyclesBSSRDFMaterial Create(TextureParameterDictionary parameters, Image normalMap, FileLoc loc, Allocator alloc)
        {
            SpectrumTexture radius = parameters.GetSpectrumTexture("radius", null, SpectrumType.Unbounded, alloc);
            if (radius == null)
            {
                radius = new SpectrumConstantTexture(new RGBUnboundedSpectrum(RGBColorSpace.sRGB, new RGB(1f, 0.2f, 0.1f)));
            }
            return new LuxCyclesBSSRDFMaterial(SpectrumParameter(parameters, "kd", 0.8f, alloc), radius,
                                               parameters.GetFloatTexture("scale", 0.05f, alloc), parameters.GetFloatTexture("ior", 1.4f, alloc),
                                               parameters.GetFloatTexture("roughness", 0f, alloc), parameters.GetFloatTexture("anisotropy", 0f, alloc),
                                               parameters.GetFloatTextureOrNull("displacement", alloc), normalMap);
        }

        // LuxCyclesBSSRDFMaterial Private Data
        private SpectrumTexture kd, radius;
        private FloatTexture scale, ior, roughness, anisotropy;
    }
}
