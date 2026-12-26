// (not in pbrt-v4) opal.cs
//
// Precious opal: the play of colour of a close-packed lattice of silica spheres. The spheres (a diameter of 150 to 350 nm) are stacked
// in the planes of a face-centred cubic lattice, in domains of a few tens of microns whose planes each have their own direction. The
// planes (111) are a Bragg mirror: a cell of two films of the spacing d = 0.8165 D (D: the diameter), repeated for the planes of the
// domain. A domain reflects the wavelength 2 n d cos(theta) in the direction of the mirror of the ray about its planes, so that the
// colour changes with the angle (the "play") and from one domain to the next (the patchwork or harlequin pattern), with a width of a few
// percent of the wavelength and a saturated reflectance. What is not reflected goes on to the body of the stone.
//
//   Material "opal" "float spherediameter" 240          nm (default 240: green at the normal)
//        "float diametervariation" 0.12                 the domains' diameters differ by up to this share of the diameter
//        "float domainsize" 0.05                        the size of the domains in the units of the scene (cells of a 3D Voronoi diagram)
//        "float tilt" 35                                 degrees: the planes of a domain are turned from the surface by up to this angle (the
//                                                       axis of a domain is in a cone around the normal)
//        "float coverage" 0.85                          the share of the domains that have a lattice (the others are potch: the body)
//        "float sphereindex" 1.46  "float voidindex" 1.33   (1.0 for the air of a dry hydrophane)
//        "integer cells" 100                            the number of cells (pairs of planes) of a domain, shared by five mirrors in series
//        "float polydispersity" 0.03                    the spread of the size of the spheres inside a domain, as the share of the diameter over its
//                                                       length: the five mirrors have the spacings (1 +/- 0.03, +/- 0.015, 0) times the first one, so the
//                                                       band is 40 to 50 nm wide instead of 5 nm (0: the band of a perfect lattice)
//        "spectrum reflectance" 0.04                    the body of the stone (black opal: 0.04, white opal: 0.7)
//        "integer seed" 1                               the arrangement of the domains
//        "integer maxdepth" 100, "integer nsamples" 1   the random walk between the layers
//        "bool polarisedinside" false                   as in "bragg"
//
//   air | smooth surface of the stone (the mean index of the lattice) | the lattice of the domain (a Bragg mirror turned from the
//   surface, ballistic transmission) | the body (diffuse)
//
// The stack is put together by the random walk of the layered materials of the renderer (LayerStackBxDF), with the polarisation of the
// Bragg mirror (the reflectances and the phases of the two polarisations from FrBraggPolarised). The mirror reflects as a mirror, in the
// frame of the planes, so the layer is the one of "bragg" without roughness with the normal of the domain in the place of the normal of
// the surface: OpalDomainBxDF below. The reflected direction has to stay on the side of the light (a mirror that reflects below the
// stone is no mirror of the stone: it does not reflect); that holds for both ends of the path, so the layer stays reciprocal.

using System;
using System.Collections.Generic;
using static pbrt.pbrt;
using Attenuation = pbrt.PolarisedLightSystem.Attenuation;

namespace pbrt
{
    // The layer of one domain: a mirror about the planes of the lattice, whose normal is `axis`, with the reflectance of the Bragg
    // stack at the angle to this normal; what it does not reflect goes straight on.
    public sealed unsafe class OpalDomainBxDF : BxDF
    {
        public OpalDomainBxDF() { }

        // `films`: the mirrors of the domain, one behind the other (the spheres of a domain differ a little in size from one end to the other, so the
        // spacing of the planes does: the mirrors reflect the light in turn, each what the ones before it let through)
        public OpalDomainBxDF(ThinFilmStack[] films, Float hostEta, Vector3f axis, Float weight)
        {
            this.films = films;
            this.hostEta = hostEta;
            this.axis = axis;
            this.weight = weight;
        }

        public override BxDFFlags Flags() { return BxDFFlags.SpecularReflection | BxDFFlags.SpecularTransmission; }

        public override bool HasMuellerMatrix() { return true; }

        public override void Regularize() { }

        public override string ToString() { return StringPrintf("[ OpalDomainBxDF eta: %f weight: %f ]", hostEta, weight); }

        public override SampledSpectrum f(Vector3f wo, Vector3f wi, TransportMode mode) { return new SampledSpectrum(0f); }

        public override Float PDF(Vector3f wo, Vector3f wi, TransportMode mode, BxDFReflTransFlags sampleFlags) { return 0; }

        // The mirror of the ray about the planes; false where it leaves the side of the ray
        private bool Mirror(Vector3f wo, out Vector3f wr, out Float cosine)
        {
            Float c = Dot(wo, axis);
            cosine = std.abs(c);
            wr = new Vector3f(2 * c * axis.x - wo.x, 2 * c * axis.y - wo.y, 2 * c * axis.z - wo.z);
            return weight > 0 && cosine > 1e-4f && wo.z * wr.z > 0;
        }

        private void Lobes(Float cosine, bool reflects, out SampledSpectrum R, out SampledSpectrum T, out SampledSpectrum Fs, out SampledSpectrum Fp,
                           out SampledSpectrum Ds, out SampledSpectrum Dp, out SampledSpectrum Ts, out SampledSpectrum Tp, out SampledSpectrum DsT,
                           out SampledSpectrum DpT)
        {
            Fs = new SampledSpectrum(0f); Fp = new SampledSpectrum(0f); Ds = new SampledSpectrum(0f); Dp = new SampledSpectrum(0f);
            DsT = new SampledSpectrum(0f); DpT = new SampledSpectrum(0f);
            SampledSpectrum throughS = new SampledSpectrum(1f), throughP = new SampledSpectrum(1f), weightS = new SampledSpectrum(0f), weightP = new SampledSpectrum(0f);
            for (int k = 0; k < films.Length; ++k)
            {
                films[k].Embedded(cosine, hostEta, out SampledSpectrum fs, out SampledSpectrum fp, out SampledSpectrum ds, out SampledSpectrum dp, out SampledSpectrum dsT,
                                  out SampledSpectrum dpT, out SampledSpectrum _, out SampledSpectrum _);
                SampledSpectrum shareS = throughS * fs, shareP = throughP * fp;
                Fs += shareS;
                Fp += shareP;
                Ds += shareS * ds;
                Dp += shareP * dp;
                DsT += throughS * dsT;
                DpT += throughP * dpT;
                weightS += throughS;
                weightP += throughP;
                throughS *= new SampledSpectrum(1f) - fs;
                throughP *= new SampledSpectrum(1f) - fp;
            }
            for (int i = 0; i < NSpectrumSamples; ++i)
            {
                // (the phases: averaged by the share of the light that each mirror takes)
                Ds[i] = Fs[i] > 0 ? Ds[i] / Fs[i] : 0;
                Dp[i] = Fp[i] > 0 ? Dp[i] / Fp[i] : 0;
                DsT[i] = weightS[i] > 0 ? DsT[i] / weightS[i] : 0;
                DpT[i] = weightP[i] > 0 ? DpT[i] / weightP[i] : 0;
            }
            Ts = throughS;
            Tp = throughP;
            R = new SampledSpectrum(0f);
            T = new SampledSpectrum(1f);
            if (reflects)
            {
                R = 0.5f * (Fs + Fp) * weight;
                T = new SampledSpectrum(1f) - R;
            }
        }

        private bool Choose(Vector3f wo, Float uc, BxDFReflTransFlags sampleFlags, out bool reflect, out Float chosen, out Vector3f wi, out SampledSpectrum R,
                            out SampledSpectrum T, out SampledSpectrum Fs, out SampledSpectrum Fp, out SampledSpectrum Ds, out SampledSpectrum Dp,
                            out SampledSpectrum Ts, out SampledSpectrum Tp, out SampledSpectrum DsT, out SampledSpectrum DpT)
        {
            reflect = false;
            chosen = 0;
            Vector3f wr;
            Float cosine;
            bool reflects = Mirror(wo, out wr, out cosine);
            Lobes(cosine, reflects, out R, out T, out Fs, out Fp, out Ds, out Dp, out Ts, out Tp, out DsT, out DpT);
            wi = new Vector3f(-wo.x, -wo.y, -wo.z);
            Float pr = (sampleFlags & BxDFReflTransFlags.Reflection) != 0 && reflects ? R.Average() : 0;
            Float pt = (sampleFlags & BxDFReflTransFlags.Transmission) != 0 ? T.Average() : 0;
            if (wo.z == 0 || (pr == 0 && pt == 0))
            {
                return false;
            }
            reflect = uc < pr / (pr + pt);
            chosen = (reflect ? pr : pt) / (pr + pt);
            if (reflect)
            {
                wi = wr;
            }
            return true;
        }

        public override pstd.optional<BSDFSample> Sample_f(Vector3f wo, Float uc, Point2f u, TransportMode mode, BxDFReflTransFlags sampleFlags)
        {
            bool reflect;
            Float chosen;
            Vector3f wi;
            SampledSpectrum R, T, Fs, Fp, Ds, Dp, Ts, Tp, DsT, DpT;
            if (!Choose(wo, uc, sampleFlags, out reflect, out chosen, out wi, out R, out T, out Fs, out Fp, out Ds, out Dp, out Ts, out Tp, out DsT, out DpT))
            {
                return default;
            }
            return new BSDFSample((reflect ? R : T) / std.abs(wi.z), wi, chosen, reflect ? BxDFFlags.SpecularReflection : BxDFFlags.SpecularTransmission);
        }

        public override SampledSpectrum f(BSDF bsdf, Vector3f wo, Vector3f wi, TransportMode mode, out bool polarised, out Attenuation matrix)
        {
            polarised = false;
            matrix = default;
            return new SampledSpectrum(0f);
        }

        public override pstd.optional<BSDFSample> Sample_f(BSDF bsdf, Vector3f wo, Float uc, Point2f u, TransportMode mode, BxDFReflTransFlags sampleFlags,
                                                           out bool polarised, out Attenuation matrix)
        {
            polarised = false;
            matrix = default;
            bool reflect;
            Float chosen;
            Vector3f wi;
            SampledSpectrum R, T, Fs, Fp, Ds, Dp, Ts, Tp, DsT, DpT;
            if (!Choose(wo, uc, sampleFlags, out reflect, out chosen, out wi, out R, out T, out Fs, out Fp, out Ds, out Dp, out Ts, out Tp, out DsT, out DpT))
            {
                return default;
            }
            SampledSpectrum scale = new SampledSpectrum(0f);
            for (int i = 0; i < NSpectrumSamples; ++i)
            {
                Float norm = reflect ? 0.5f * (Fs[i] + Fp[i]) : 0.5f * (Ts[i] + Tp[i]);
                scale[i] = norm > 0 ? 1 / norm : 0;
            }
            // (the events of the planes in the frame of their normal, facing the light)
            Vector3f m = Dot(wo, axis) >= 0 ? axis : -axis;
            if (reflect)
            {
                matrix = Attenuation.Fresnel(scale, Fs, Fp, Ds, Dp);
            }
            else
            {
                // (what goes through the planes is polarised by their transmittances: the mean of the two, without a lattice)
                matrix = weight > 0 ? Attenuation.Fresnel(scale, Ts, Tp, DsT, DpT) : Attenuation.Fresnel(new SampledSpectrum(1f), new SampledSpectrum(1f), new SampledSpectrum(1f), new SampledSpectrum(0f), new SampledSpectrum(0f));
            }
            matrix = matrix.Scattered(bsdf.LocalToRender(wo), bsdf.LocalToRender(wi), bsdf.LocalToRender(m), mode == TransportMode.Radiance);
            polarised = !matrix.HasNaNs();
            return new BSDFSample((reflect ? R : T) / std.abs(wi.z), wi, chosen, reflect ? BxDFFlags.SpecularReflection : BxDFFlags.SpecularTransmission);
        }

        private ThinFilmStack[] films;
        private Float hostEta = 1.4f, weight = 1;
        private Vector3f axis = new Vector3f(0, 0, 1);
    }

    public sealed unsafe class OpalMaterial : Material
    {
        public override bool CanEvaluateTextures<TextureEvaluator>(TextureEvaluator texEval)
        {
            return texEval.CanEvaluate(new FloatTexture[] { }, new SpectrumTexture[] { reflectance });
        }

        // A hash of the cell of the lattice of the integers, in [0, 1)
        private static Float Hash(int x, int y, int z, int salt, int seed)
        {
            uint h = (uint)(x * 73856093) ^ (uint)(y * 19349663) ^ (uint)(z * 83492791) ^ (uint)(salt * 2654435761u) ^ (uint)(seed * 40503);
            h ^= h >> 16;
            h *= 0x7feb352du;
            h ^= h >> 15;
            h *= 0x846ca68bu;
            h ^= h >> 16;
            return (h & 0xffffff) / (Float)0x1000000;
        }

        // The domain (the cell of a 3D Voronoi diagram) of a point: its integer cell
        private void Domain(Point3f p, out int cx, out int cy, out int cz)
        {
            Float x = p.x / domainSize, y = p.y / domainSize, z = p.z / domainSize;
            int ix = (int)Math.Floor(x), iy = (int)Math.Floor(y), iz = (int)Math.Floor(z);
            Float best = Float.MaxValue;
            cx = ix;
            cy = iy;
            cz = iz;
            for (int dz = -1; dz <= 1; ++dz)
            {
                for (int dy = -1; dy <= 1; ++dy)
                {
                    for (int dx = -1; dx <= 1; ++dx)
                    {
                        int jx = ix + dx, jy = iy + dy, jz = iz + dz;
                        Float fx = jx + Hash(jx, jy, jz, 1, seed) - x, fy = jy + Hash(jx, jy, jz, 2, seed) - y, fz = jz + Hash(jx, jy, jz, 3, seed) - z;
                        Float d = fx * fx + fy * fy + fz * fz;
                        if (d < best)
                        {
                            best = d;
                            cx = jx;
                            cy = jy;
                            cz = jz;
                        }
                    }
                }
            }
        }

        public override BSDF GetBSDF<TextureEvaluator>(TextureEvaluator texEval, MaterialEvalContext ctx, ref SampledWavelengths lambda, ScratchBuffer buf)
        {
            int cx, cy, cz;
            Domain(ctx.p, out cx, out cy, out cz);
            // The axis of the lattice of the domain, in the frame of the surface (z: the normal): in a cone around it
            Float cosTilt = (Float)Math.Cos(tiltDegrees * Math.PI / 180);
            Float cosAlpha = 1 - Hash(cx, cy, cz, 4, seed) * (1 - cosTilt);
            Float sinAlpha = SafeSqrt(1 - cosAlpha * cosAlpha);
            Float phi = 2 * (Float)Math.PI * Hash(cx, cy, cz, 5, seed);
            Vector3f axis = new Vector3f(sinAlpha * (Float)Math.Cos(phi), sinAlpha * (Float)Math.Sin(phi), cosAlpha);
            Float weight = Hash(cx, cy, cz, 6, seed) < coverage ? 1 : 0;
            Float diameter = sphereDiameter * (1 + diameterVariation * (2 * Hash(cx, cy, cz, 7, seed) - 1));
            Float spacing = 0.8165f * diameter;
            // The films of a cell: the plane of the centres of the spheres (the denser one) and the plane between them
            Float nA = (Float)Math.Sqrt(0.90 * sphereIndex * sphereIndex + 0.10 * voidIndex * voidIndex);
            Float nB = (Float)Math.Sqrt(0.58 * sphereIndex * sphereIndex + 0.42 * voidIndex * voidIndex);
            Float hostEta = (Float)Math.Sqrt(0.74 * sphereIndex * sphereIndex + 0.26 * voidIndex * voidIndex);
            // (five mirrors of spacings that differ by the polydispersity of the spheres, from one end of the domain to the other)
            ThinFilmStack[] film = new ThinFilmStack[5];
            for (int k = 0; k < 5; ++k)
            {
                Float scale = 1 + polydispersity * (k - 2) * 0.5f;
                film[k] = new ThinFilmStack(lambda, new Float[] { nA, nB }, new Float[] { 0.5f * spacing * scale, 0.5f * spacing * scale });
                film[k].repeat = std.max(1, cells / 5);
            }
            List<BxDF> interfaces = new List<BxDF>();
            interfaces.Add(new DielectricBxDF(hostEta, new TrowbridgeReitzDistribution(0, 0)));
            interfaces.Add(new OpalDomainBxDF(film, hostEta, axis, weight));
            interfaces.Add(new DiffuseBxDF(Clamp(texEval.Apply(reflectance, ctx, lambda), 0, 1)));
            LayerMedium[] media = new LayerMedium[2];
            for (int i = 0; i < 2; ++i)
            {
                media[i].thickness = 1;
                media[i].albedo = new SampledSpectrum(0f);
                media[i].sigmaA = new SampledSpectrum(0f);
            }
            LayerStackBxDF stack = new LayerStackBxDF(interfaces.ToArray(), media, maxDepth, nSamples, true);
            stack.polarisedInside = polarisedInside;
            return new BSDF(ctx.n, ctx.ns, ctx.dpdus, buf.Alloc(stack));
        }

        public static string Name() { return "OpalMaterial"; }

        public override FloatTexture GetDisplacement() { return displacement; }
        public override Image GetNormalMap() { return normalMap; }
        public override bool HasSubsurfaceScattering() { return false; }

        public override BSSRDF GetBSSRDF<TextureEvaluator>(TextureEvaluator texEval, MaterialEvalContext ctx, ref SampledWavelengths lambda, ScratchBuffer buf)
        {
            return null;
        }

        public override string ToString() { return StringPrintf("[ OpalMaterial diameter: %f nm cells: %d ]", sphereDiameter, cells); }

        public static OpalMaterial Create(TextureParameterDictionary parameters, Image normalMap, FileLoc loc, Allocator alloc)
        {
            OpalMaterial m = new OpalMaterial();
            m.sphereDiameter = parameters.GetOneFloat("spherediameter", 240f);
            m.diameterVariation = parameters.GetOneFloat("diametervariation", 0.12f);
            m.domainSize = parameters.GetOneFloat("domainsize", 0.05f);
            m.tiltDegrees = parameters.GetOneFloat("tilt", 35f);
            m.coverage = parameters.GetOneFloat("coverage", 0.85f);
            m.sphereIndex = parameters.GetOneFloat("sphereindex", 1.46f);
            m.voidIndex = parameters.GetOneFloat("voidindex", 1.33f);
            m.cells = parameters.GetOneInt("cells", 100);
            m.polydispersity = parameters.GetOneFloat("polydispersity", 0.03f);
            m.seed = parameters.GetOneInt("seed", 1);
            m.maxDepth = parameters.GetOneInt("maxdepth", 100);
            m.nSamples = parameters.GetOneInt("nsamples", 1);
            m.polarisedInside = parameters.GetOneBool("polarisedinside", false);
            m.reflectance = parameters.GetSpectrumTexture("reflectance", null, SpectrumType.Albedo, alloc);
            if (m.reflectance == null)
            {
                m.reflectance = new SpectrumConstantTexture(new ConstantSpectrum(0.04f));
            }
            if (!(m.sphereDiameter > 0) || !(m.domainSize > 0) || m.cells < 1 || !(m.sphereIndex > 1) || !(m.voidIndex >= 1) || !(m.tiltDegrees >= 0) || !(m.tiltDegrees < 80))
            {
                ErrorExit(loc, "\"opal\": \"spherediameter\", \"domainsize\", \"cells\" and the indices have to be positive (\"tilt\" 0 to 80 degrees).");
            }
            m.displacement = parameters.GetFloatTextureOrNull("displacement", alloc);
            m.normalMap = normalMap;
            return m;
        }

        private Float polydispersity, sphereDiameter, diameterVariation, domainSize, tiltDegrees, coverage, sphereIndex, voidIndex;
        private int cells, seed, maxDepth, nSamples;
        private bool polarisedInside;
        private SpectrumTexture reflectance;
        private FloatTexture displacement;
        private Image normalMap;
    }
}
