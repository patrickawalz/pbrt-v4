// pbrt is Copyright(c) 1998-2020 Matt Pharr, Wenzel Jakob, and Greg Humphreys.
// The pbrt source code is licensed under the Apache License, Version 2.0.
// SPDX: Apache-2.0
// interaction.h, interaction.cpp
//
// Interaction / MediumInteraction / SurfaceInteraction keep pbrt's inheritance, so they are classes
// (C# structs cannot inherit); the C-style casts in AsSurface()/AsMedium() become reference casts.
// Where C++ copies one by value the code calls Clone().

using System;

namespace pbrt
{

    // Interaction Definition
    public unsafe class Interaction
    {
        // Interaction Public Methods
        public Interaction() { }

        public Interaction(Point3fi pi, Normal3f n, Point2f uv, Vector3f wo, Float time)
        {
            this.pi = pi;
            this.n = n;
            this.uv = uv;
            this.wo = pbrt.Normalize(wo);
            this.time = time;
        }

        // used by medium ctor
        public Interaction(Point3f p, Vector3f wo, Float time, Medium medium)
        {
            this.pi = new Point3fi(p);
            this.time = time;
            this.wo = wo;
            this.medium = medium;
        }
        public Interaction(Point3f p, Normal3f n, Float time, Medium medium)
        {
            this.pi = new Point3fi(p);
            this.n = n;
            this.time = time;
            this.medium = medium;
        }
        public Interaction(Point3f p, Point2f uv)
        {
            this.pi = new Point3fi(p);
            this.uv = uv;
        }

        public SurfaceInteraction AsSurface()
        {
            pbrt.CHECK(IsSurfaceInteraction());
            return (SurfaceInteraction)this;
        }
        public Interaction(Point3fi pi, Normal3f n, Float time = 0, Point2f uv = default)
        {
            this.pi = pi;
            this.n = n;
            this.uv = uv;
            this.time = time;
        }
        public Interaction(Point3fi pi, Normal3f n, Point2f uv)
        {
            this.pi = pi;
            this.n = n;
            this.uv = uv;
        }
        public Interaction(Point3f p, Float time, Medium medium)
        {
            this.pi = new Point3fi(p);
            this.time = time;
            this.medium = medium;
        }
        public Interaction(Point3f p, MediumInterface mediumInterface)
        {
            this.pi = new Point3fi(p);
            this.mediumInterface = mediumInterface;
        }
        public Interaction(Point3f p, Float time, MediumInterface mediumInterface)
        {
            this.pi = new Point3fi(p);
            this.time = time;
            this.mediumInterface = mediumInterface;
        }

        public Point3f p() { return (Point3f)pi; }

        public bool IsSurfaceInteraction() { return n != new Normal3f(0, 0, 0); }
        public bool IsMediumInteraction() { return !IsSurfaceInteraction(); }

        public MediumInteraction AsMedium()
        {
            pbrt.CHECK(IsMediumInteraction());
            return (MediumInteraction)this;
        }

        public Point3f OffsetRayOrigin(Vector3f w) { return pbrt.OffsetRayOrigin(pi, n, w); }

        // (C++ copies Interaction objects by value)
        public Interaction Clone() { return (Interaction)MemberwiseClone(); }

        public Point3f OffsetRayOrigin(Point3f pt) { return OffsetRayOrigin(pt - p()); }

        public RayDifferential SpawnRay(Vector3f d)
        {
            return new RayDifferential(OffsetRayOrigin(d), d, time);
        }

        public Ray SpawnRayTo(Point3f p2)
        {
            return pbrt.SpawnRayTo(pi, n, time, p2);
        }

        public Ray SpawnRayTo(Interaction it)
        {
            return pbrt.SpawnRayTo(pi, n, time, it.pi, it.n);
        }

        public Medium GetMedium(Vector3f w)
        {
            if (mediumInterface != null)
                return pbrt.Dot(w, n) > 0 ? mediumInterface.outside : mediumInterface.inside;
            return medium;
        }

        public Medium GetMedium()
        {
            if (mediumInterface != null)
                pbrt.DCHECK(mediumInterface.inside == mediumInterface.outside);
            return mediumInterface != null ? mediumInterface.inside : medium;
        }

        public override string ToString()
        {
            return pbrt.StringPrintf(
                "[ Interaction pi: %s n: %s uv: %s wo: %s time: %s " +
                "medium: %s mediumInterface: %s ]",
                pi, n, uv, wo, time, medium != null ? medium.ToString() : "(nullptr)",
                mediumInterface != null ? mediumInterface.ToString() : "(nullptr)");
        }

        // Interaction Public Members
        public Point3fi pi;
        public Float time = 0;
        public Vector3f wo;
        public Normal3f n;
        public Point2f uv;
        public MediumInterface mediumInterface = null;
        public Medium medium = null;
    }

    // MediumInteraction Definition
    public unsafe class MediumInteraction : Interaction
    {
        // MediumInteraction Public Methods
        public MediumInteraction() { phase = null; }
        public MediumInteraction(Point3f p, Vector3f wo, Float time, Medium medium, PhaseFunction phase)
            : base(p, wo, time, medium)
        {
            this.phase = phase;
        }

        public override string ToString()
        {
            return pbrt.StringPrintf(
                "[ MediumInteraction pi: %s n: %s uv: %s wo: %s time: %s " +
                "medium: %s mediumInterface: %s phase: %s ]",
                pi, n, uv, wo, time, medium != null ? medium.ToString() : "(nullptr)",
                mediumInterface != null ? mediumInterface.ToString() : "(nullptr)",
                phase != null ? phase.ToString() : "(nullptr)");
        }

        // (not in pbrt-v4) The scattering at the point as a BSDF, as for a SurfaceInteraction
        public BSDF GetBSDF()
        {
            return new BSDF(phase);
        }

        // MediumInteraction Public Members
        public PhaseFunction phase;
    }

    // SurfaceInteraction Definition
    public unsafe class SurfaceInteraction : Interaction
    {
        // SurfaceInteraction Public Types
        public struct Shading
        {
            public Normal3f n;
            public Vector3f dpdu, dpdv;
            public Normal3f dndu, dndv;
            // (not in pbrt-v4) The length of the vector m that the shading normal is the direction of, where dndu and dndv are the derivatives of m and not
            // of m / |m|: the normal interpolated between the corners of a triangle, a unit normal after a transformation that scales
            // (0: dndu and dndv are the derivatives of the unit normal). The specular manifold solver makes the derivatives of the unit
            // normal with it: (dm - n (n . dm)) / |m|.
            public Float interpolatedNormalLength;
            // (not in pbrt-v4) Whether dndu and dndv, with dpdu and dpdv of the surface, are the derivatives of the normal at the point (after the
            // division above): set by the shapes that have them in closed form. The specular manifold solver makes the geometric term of a
            // chain of them; for the other shapes it takes differences of traced points.
            public bool differentialsExact;
        }

        // SurfaceInteraction Public Methods
        public SurfaceInteraction() { }

        public SurfaceInteraction(Point3fi pi, Point2f uv, Vector3f wo, Vector3f dpdu, Vector3f dpdv, Normal3f dndu,
                                  Normal3f dndv, Float time, bool flipNormal)
            : base(pi, (Normal3f)pbrt.Normalize(pbrt.Cross(dpdu, dpdv)), uv, wo, time)
        {
            this.dpdu = dpdu;
            this.dpdv = dpdv;
            this.dndu = dndu;
            this.dndv = dndv;
            // Initialize shading geometry from true geometry
            shading.n = n;
            shading.dpdu = dpdu;
            shading.dpdv = dpdv;
            shading.dndu = dndu;
            shading.dndv = dndv;

            // Adjust normal based on orientation and handedness
            if (flipNormal)
            {
                n *= -1;
                shading.n *= -1;
            }
        }

        public SurfaceInteraction(Point3fi pi, Point2f uv, Vector3f wo, Vector3f dpdu, Vector3f dpdv, Normal3f dndu,
                                  Normal3f dndv, Float time, bool flipNormal, int faceIndex)
            : this(pi, uv, wo, dpdu, dpdv, dndu, dndv, time, flipNormal)
        {
            this.faceIndex = faceIndex;
        }

        // (not in pbrt-v4) The normal of the coat of the surface-gradient framework ("coat.normalmode" inherit or
        // independent); zero if there is none
        public Vector3f coatN;

        // (not in pbrt-v4) The variance that the LEAN map of the material adds to the roughness: 2 times the covariance of the
        // slopes of the normal map in the footprint of the pixel, along the shading tangent and across it (lean.cs); zero without
        public Float leanAlphaX2, leanAlphaY2;

        // (not in pbrt-v4) The ensemble of the gradient at a hit of a sparse convolution surface with a renewal memory (scensemble.cs); null otherwise
        public ScEnsembleHit gpisEnsemble;

        // (not in pbrt-v4) The width of the strand at the point, for the shapes that are strands (rocap, rocylinder, ribbon3);
        // zero if it is not known. A material of fibers compares it with the footprint of the pixel (FurMaterial, "field").
        public Float strandWidth;

        public void SetShadingGeometry(Normal3f ns, Vector3f dpdus, Vector3f dpdvs, Normal3f dndus, Normal3f dndvs,
                                       bool orientationIsAuthoritative)
        {
            // Compute _shading.n_ for _SurfaceInteraction_
            shading.n = ns;
            pbrt.DCHECK(shading.n != new Normal3f(0, 0, 0));
            if (orientationIsAuthoritative)
                n = pbrt.FaceForward(n, shading.n);
            else
                shading.n = pbrt.FaceForward(shading.n, n);

            // Initialize _shading_ partial derivative values
            shading.dpdu = dpdus;
            shading.dpdv = dpdvs;
            shading.dndu = dndus;
            shading.dndv = dndvs;
            while (pbrt.LengthSquared(shading.dpdu) > 1e16f || pbrt.LengthSquared(shading.dpdv) > 1e16f)
            {
                shading.dpdu /= 1e8f;
                shading.dpdv /= 1e8f;
            }
        }

        public void SetIntersectionProperties(Material mtl, Light area, MediumInterface primMediumInterface)
        {
            material = mtl;
            areaLight = area;
            pbrt.CHECK_GE(pbrt.Dot(n, shading.n), 0f);
            // Set medium properties at surface intersection
            if (primMediumInterface != null && (primMediumInterface.IsMediumTransition() || primMediumInterface.HasPriority()))
                mediumInterface = primMediumInterface;
        }

        // (not in pbrt-v4) The camera and the samples of a pixel that the differentials were computed with, for a material
        // that needs the footprint of the pixel as the camera alone gives it, whatever the ray that came here (glint.cs)
        public Camera differentialsCamera;
        public int differentialsSamples;

        public void ComputeDifferentials(RayDifferential ray, Camera camera, int samplesPerPixel)
        {
            differentialsCamera = camera;
            differentialsSamples = samplesPerPixel;
            if (pbrt.GetOptions().disableTextureFiltering)
            {
                dudx = dudy = dvdx = dvdy = 0;
                dpdx = dpdy = new Vector3f(0, 0, 0);
                return;
            }
            if (ray.hasDifferentials && pbrt.Dot(n, ray.rxDirection) != 0 && pbrt.Dot(n, ray.ryDirection) != 0)
            {
                // Estimate screen-space change in $\pt{}$ using ray differentials
                // Compute auxiliary intersection points with plane, _px_ and _py_
                Float d = -pbrt.Dot(n, (Vector3f)p());
                Float tx = (-pbrt.Dot(n, (Vector3f)ray.rxOrigin) - d) / pbrt.Dot(n, ray.rxDirection);
                pbrt.DCHECK(!pbrt.IsInf(tx) && !pbrt.IsNaN(tx));
                Point3f px = ray.rxOrigin + tx * ray.rxDirection;
                Float ty = (-pbrt.Dot(n, (Vector3f)ray.ryOrigin) - d) / pbrt.Dot(n, ray.ryDirection);
                pbrt.DCHECK(!pbrt.IsInf(ty) && !pbrt.IsNaN(ty));
                Point3f py = ray.ryOrigin + ty * ray.ryDirection;

                dpdx = px - p();
                dpdy = py - p();
            }
            else
            {
                // Approximate screen-space change in $\pt{}$ based on camera projection
                Vector3f ldpdx = default, ldpdy = default;
                camera.Approximate_dp_dxy(p(), n, time, samplesPerPixel, &ldpdx, &ldpdy);
                dpdx = ldpdx;
                dpdy = ldpdy;
            }
            // Estimate screen-space change in $(u,v)$
            // Compute $\transpose{\XFORM{A}} \XFORM{A}$ and its determinant
            Float ata00 = pbrt.Dot(dpdu, dpdu), ata01 = pbrt.Dot(dpdu, dpdv);
            Float ata11 = pbrt.Dot(dpdv, dpdv);
            Float invDet = 1 / pbrt.DifferenceOfProducts(ata00, ata11, ata01, ata01);
            invDet = pbrt.IsFinite(invDet) ? invDet : 0f;

            // Compute $\transpose{\XFORM{A}} \VEC{b}$ for $x$ and $y$
            Float atb0x = pbrt.Dot(dpdu, dpdx), atb1x = pbrt.Dot(dpdv, dpdx);
            Float atb0y = pbrt.Dot(dpdu, dpdy), atb1y = pbrt.Dot(dpdv, dpdy);

            // Compute $u$ and $v$ derivatives with respect to $x$ and $y$
            dudx = pbrt.DifferenceOfProducts(ata11, atb0x, ata01, atb1x) * invDet;
            dvdx = pbrt.DifferenceOfProducts(ata00, atb1x, ata01, atb0x) * invDet;
            dudy = pbrt.DifferenceOfProducts(ata11, atb0y, ata01, atb1y) * invDet;
            dvdy = pbrt.DifferenceOfProducts(ata00, atb1y, ata01, atb0y) * invDet;

            // Clamp derivatives of $u$ and $v$ to reasonable values
            dudx = pbrt.IsFinite(dudx) ? pbrt.Clamp(dudx, -1e8f, 1e8f) : 0f;
            dvdx = pbrt.IsFinite(dvdx) ? pbrt.Clamp(dvdx, -1e8f, 1e8f) : 0f;
            dudy = pbrt.IsFinite(dudy) ? pbrt.Clamp(dudy, -1e8f, 1e8f) : 0f;
            dvdy = pbrt.IsFinite(dvdy) ? pbrt.Clamp(dvdy, -1e8f, 1e8f) : 0f;
        }

        public void SkipIntersection(ref RayDifferential ray, Float t)
        {
            // *((Ray *)ray) = SpawnRay(ray->d);
            RayDifferential spawned = SpawnRay(ray.d);
            ray.o = spawned.o;
            ray.d = spawned.d;
            ray.time = spawned.time;
            if (ray.hasDifferentials)
            {
                ray.rxOrigin = ray.rxOrigin + t * ray.rxDirection;
                ray.ryOrigin = ray.ryOrigin + t * ray.ryDirection;
            }
        }

        public RayDifferential SpawnRay(RayDifferential rayi, BSDF bsdf, Vector3f wi, BxDFFlags flags, Float eta)
        {
            RayDifferential rd = SpawnRay(wi);
            if (rayi.hasDifferentials)
            {
                // Compute ray differentials for specular reflection or transmission
                // Compute common factors for specular ray differentials
                Normal3f n = shading.n;
                Normal3f dndx = shading.dndu * dudx + shading.dndv * dvdx;
                Normal3f dndy = shading.dndu * dudy + shading.dndv * dvdy;
                Vector3f dwodx = -rayi.rxDirection - wo, dwody = -rayi.ryDirection - wo;

                if (flags == BxDFFlags.SpecularReflection)
                {
                    // Initialize origins of specular differential rays
                    rd.hasDifferentials = true;
                    rd.rxOrigin = p() + dpdx;
                    rd.ryOrigin = p() + dpdy;

                    // Compute differential reflected directions
                    Float dwoDotn_dx = pbrt.Dot(dwodx, n) + pbrt.Dot(wo, dndx);
                    Float dwoDotn_dy = pbrt.Dot(dwody, n) + pbrt.Dot(wo, dndy);
                    rd.rxDirection = wi - dwodx + 2 * (Vector3f)(pbrt.Dot(wo, n) * dndx + dwoDotn_dx * n);
                    rd.ryDirection = wi - dwody + 2 * (Vector3f)(pbrt.Dot(wo, n) * dndy + dwoDotn_dy * n);
                }
                else if (flags == BxDFFlags.SpecularTransmission)
                {
                    // Initialize origins of specular differential rays
                    rd.hasDifferentials = true;
                    rd.rxOrigin = p() + dpdx;
                    rd.ryOrigin = p() + dpdy;

                    // Compute differential transmitted directions
                    // Find oriented surface normal for transmission
                    if (pbrt.Dot(wo, n) < 0)
                    {
                        n = -n;
                        dndx = -dndx;
                        dndy = -dndy;
                    }

                    // Compute partial derivatives of $\mu$
                    Float dwoDotn_dx = pbrt.Dot(dwodx, n) + pbrt.Dot(wo, dndx);
                    Float dwoDotn_dy = pbrt.Dot(dwody, n) + pbrt.Dot(wo, dndy);
                    Float mu = pbrt.Dot(wo, n) / eta - pbrt.AbsDot(wi, n);
                    Float dmudx = dwoDotn_dx * (1 / eta + 1 / pbrt.Sqr(eta) * pbrt.Dot(wo, n) / pbrt.Dot(wi, n));
                    Float dmudy = dwoDotn_dy * (1 / eta + 1 / pbrt.Sqr(eta) * pbrt.Dot(wo, n) / pbrt.Dot(wi, n));

                    rd.rxDirection = wi - eta * dwodx + (Vector3f)(mu * dndx + dmudx * n);
                    rd.ryDirection = wi - eta * dwody + (Vector3f)(mu * dndy + dmudy * n);
                }
            }
            // Squash potentially troublesome differentials
            if (pbrt.LengthSquared(rd.rxDirection) > 1e16f || pbrt.LengthSquared(rd.ryDirection) > 1e16f ||
                pbrt.LengthSquared((Vector3f)rd.rxOrigin) > 1e16f || pbrt.LengthSquared((Vector3f)rd.ryOrigin) > 1e16f)
                rd.hasDifferentials = false;

            return rd;
        }

        public BSDF GetBSDF(RayDifferential ray, ref SampledWavelengths lambda, Camera camera, ScratchBuffer scratchBuffer,
                            Sampler sampler)
        {
            // Estimate $(u,v)$ and position differentials at intersection point
            ComputeDifferentials(ray, camera, sampler.SamplesPerPixel());
            return ResolveBSDF(ray.d, ref lambda, scratchBuffer, sampler);
        }

        // (not in pbrt-v4) The BSDF of a point that no camera ray reached (the emission of a glowing surface asks for the
        // reflectance of its own material: see ThermalEmission): there are no differentials, and the textures are not filtered
        public BSDF GetBSDF(Vector3f rayDirection, ref SampledWavelengths lambda, ScratchBuffer scratchBuffer)
        {
            dudx = dudy = dvdx = dvdy = 0;
            dpdx = dpdy = new Vector3f(0, 0, 0);
            return ResolveBSDF(rayDirection, ref lambda, scratchBuffer, null);
        }

        private BSDF ResolveBSDF(Vector3f rayDirection, ref SampledWavelengths lambda, ScratchBuffer scratchBuffer, Sampler sampler)
        {
            // Resolve _MixMaterial_ if necessary
            // (not in pbrt-v4) The model of the normal map of a mix is the one of the materials in it that have none
            NormalMapParams mixNormalMapModel = null;
            // (not in pbrt-v4) A mix of two plain materials is one BxDF that is the mixture of both (see MixtureBxDF)
            BSDF mixtureBsdf = default;
            Material mixtureSource = material;
            if (material is MixMaterial && material.luxOpacity >= 1 && !pbrt.GetOptions().forceDiffuse)
            {
                mixtureBsdf = TryMixtureBSDF((MixMaterial)material, ref lambda, scratchBuffer);
            }
            while (material is MixMaterial || material is LuxTwoSidedMaterial)
            {
                // (not in pbrt-v4) The transparency of a LuxCore mix material, before it chooses
                if (material.luxOpacity < 1 && material.LuxPassesThrough(this, rayDirection))
                    return default;
                // (not in pbrt-v4) The twosided material of LuxCore: the front or the back material, by the side that the ray meets
                if (material is LuxTwoSidedMaterial)
                {
                    material = ((LuxTwoSidedMaterial)material).ChooseMaterial(this, rayDirection);
                    continue;
                }
                MixMaterial mix = (MixMaterial)material;
                if (mix.normalMapModel != null)
                    mixNormalMapModel = mix.normalMapModel;
                material = mix.ChooseMaterial(new UniversalTextureEvaluator(), this);
            }

            if (mixtureBsdf)
            {
                return mixtureBsdf;
            }

            // Return unset _BSDF_ if surface has a null material
            if (material == null)
                return default;
            // (not in pbrt-v4) A surface with a LuxCore transparency that the ray goes through is a null material for this ray
            if (material.luxOpacity < 1 && material.LuxPassesThrough(this, rayDirection))
                return default;
            // (not in pbrt-v4) A thin coat that the ray goes through is a null material for this ray
            ThinCoatMaterial coat = material as ThinCoatMaterial;
            if (coat != null && coat.PassesThrough(this, rayDirection))
                return default;

            Vector3f unperturbedN = (Vector3f)shading.n;
            // Evaluate normal or bump map, if present
            FloatTexture displacement = material.GetDisplacement();
            Image normalMap = material.GetNormalMap();
            SurfgradParams sgp = material.surfgrad;
            coatN = new Vector3f(0, 0, 0);
            leanAlphaX2 = 0;
            leanAlphaY2 = 0;
            if (material.lean != null && normalMap != null && sgp == null && displacement == null)
            {
                // (not in pbrt-v4) LEAN mapping (lean.cs): the mean normal of the footprint of the pixel is the shading
                // normal, and the spread of the normals of the footprint widens the roughness of the material
                LeanSample sample = material.lean.Lookup(uv, dudx, dudy, dvdx, dvdy);
                leanAlphaX2 = 2 * sample.sxx;
                leanAlphaY2 = 2 * sample.syy;
                Vector3f local = pbrt.Normalize(new Vector3f(sample.bx, sample.by, 1));
                Frame frame = Frame.FromXZ(pbrt.Normalize(shading.dpdu), (Vector3f)shading.n);
                Vector3f ns = frame.FromLocal(local);
                Float ulen = pbrt.Length(shading.dpdu), vlen = pbrt.Length(shading.dpdv);
                Vector3f dpdu = pbrt.Normalize(pbrt.GramSchmidt(shading.dpdu, ns)) * ulen;
                Vector3f dpdv = pbrt.Normalize(pbrt.Cross(ns, dpdu)) * vlen;
                SetShadingGeometry((Normal3f)ns, dpdu, dpdv, shading.dndu, shading.dndv, false);
            }
            else if (sgp != null && (displacement != null || normalMap != null || sgp.nm2 != null || sgp.coatNm != null))
            {
                // (not in pbrt-v4) Surface-gradient framework: every layer (base normal map, second normal map with a
                // Section 4.2 blend, bump texture) accumulates into one gradient, resolved once.
                NormalBumpEvalContext bctx = new NormalBumpEvalContext(this);
                BumpStack stack = sgp.stack;
                SurfgradUVSet* sets = stackalloc SurfgradUVSet[BumpStack.MaxUVSets];
                SurfgradFrame frame = pbrt.InitSurfgrad(bctx, stack, sets);
                Vector3f grad = pbrt.AccumulateSurfaceGradient(stack, frame, sets, (TextureEvalContext)bctx);
                if (sgp.coatStack != null)
                {
                    Vector3f cgrad = pbrt.AccumulateSurfaceGradient(sgp.coatStack, frame, sets, (TextureEvalContext)bctx);
                    if (sgp.coatMode == CoatNormalMode.Inherit)
                        cgrad += grad;
                    coatN = (Vector3f)pbrt.ResolveNormalFromSurfaceGradient(cgrad, frame);
                }
                if (!stack.empty())
                {
                    Normal3f ns = pbrt.ResolveNormalFromSurfaceGradient(grad, frame);
                    Vector3f dpdu, dpdv;
                    pbrt.ResolveShadingGeometry(ns, frame, &dpdu, &dpdv);
                    SetShadingGeometry(ns, dpdu, dpdv, shading.dndu, shading.dndv, false);
                }
            }
            else if (displacement != null || normalMap != null)
            {
                // Get shading $\dpdu$ and $\dpdv$ using normal or bump map
                Vector3f dpdu, dpdv;
                dpdu = default;
                dpdv = default;
                if (normalMap != null)
                    pbrt.NormalMap(normalMap, new NormalBumpEvalContext(this), &dpdu, &dpdv);
                else
                    pbrt.BumpMap(new UniversalTextureEvaluator(), displacement, new NormalBumpEvalContext(this), &dpdu, &dpdv);

                Normal3f ns = (Normal3f)pbrt.Normalize(pbrt.Cross(dpdu, dpdv));
                SetShadingGeometry(ns, dpdu, dpdv, shading.dndu, shading.dndv, false);
            }

            // Return BSDF for surface interaction
            BSDF bsdf = material.GetBSDF(new UniversalTextureEvaluator(), new MaterialEvalContext(this), ref lambda, scratchBuffer);
            NormalMapParams normalMapModel = material.normalMapModel != null ? material.normalMapModel : mixNormalMapModel;
            if (bsdf && normalMapModel != null)
            {
                // (not in pbrt-v4) Microfacet-based normal mapping: the BxDF of the material on the two facets under the mapped
                // normal, whose mean normal is the one from before the map
                Vector3f reference = normalMapModel.geometric ? (Vector3f)n : unperturbedN;
                MicrofacetNormalMapBxDF nm = new MicrofacetNormalMapBxDF(normalMapModel, bsdf.RenderToLocal(reference), bsdf.GetBxDF());
                if (nm.Valid())
                    bsdf = new BSDF(n, shading.n, shading.dpdu, scratchBuffer.Alloc(nm));
            }
            if (bsdf && sampler != null && pbrt.GetOptions().forceDiffuse)
            {
                // Override _bsdf_ with diffuse equivalent
                SampledSpectrum r = bsdf.rho(wo, new pstd.span<Float>(new Float[] { sampler.Get1D() }),
                                             new pstd.span<Point2f>(new Point2f[] { sampler.Get2D() }));
                bsdf = new BSDF(n, shading.n, shading.dpdu, scratchBuffer.Alloc(new DiffuseBxDF(r)));
            }
            return bsdf;
        }

        // (not in pbrt-v4) The BSDF of a mix of two plain materials (no maps, no volume, no subsurface, no delta lobe, no Mueller matrix)
        // as the mixture of the two BxDFs, or an unset BSDF when the mix does not qualify (it is then resolved to one material)
        private BSDF TryMixtureBSDF(MixMaterial mix, ref SampledWavelengths lambda, ScratchBuffer scratchBuffer)
        {
            Material first = mix.GetMaterial(0);
            Material second = mix.GetMaterial(1);
            if (!MixtureMaterialQualifies(first) || !MixtureMaterialQualifies(second) || mix.normalMapModel != null)
            {
                return default;
            }
            Float amount = new UniversalTextureEvaluator().Apply(mix.GetAmount(), new MaterialEvalContext(this));
            if (!(amount > 0 && amount < 1))
            {
                return default;
            }
            BSDF firstBsdf = first.GetBSDF(new UniversalTextureEvaluator(), new MaterialEvalContext(this), ref lambda, scratchBuffer);
            BSDF secondBsdf = second.GetBSDF(new UniversalTextureEvaluator(), new MaterialEvalContext(this), ref lambda, scratchBuffer);
            if (!firstBsdf || !secondBsdf || !MixBxDF.ExactPdf(firstBsdf.GetBxDF()) || !MixBxDF.ExactPdf(secondBsdf.GetBxDF()))
            {
                return default;
            }
            // (the same frame: neither material has a map that moves it)
            BxDF mixture = new MixBxDF(new BxDF[] { firstBsdf.GetBxDF(), secondBsdf.GetBxDF() }, new Float[] { 1 - amount, amount });
            return firstBsdf.WithBxDF(scratchBuffer.Alloc(mixture));
        }

        private static bool MixtureMaterialQualifies(Material candidate)
        {
            return candidate != null && !(candidate is MixMaterial) && !(candidate is LuxTwoSidedMaterial) && !(candidate is ThinCoatMaterial) &&
                   candidate.luxOpacity >= 1 && candidate.GetDisplacement() == null && candidate.GetNormalMap() == null &&
                   candidate.lean == null && candidate.surfgrad == null && candidate.normalMapModel == null &&
                   !candidate.HasSubsurfaceScattering() && !candidate.HasVolume();
        }

        public BSSRDF GetBSSRDF(RayDifferential ray, ref SampledWavelengths lambda, Camera camera, ScratchBuffer scratchBuffer)
        {
            // Resolve _MixMaterial_ if necessary
            while (material is MixMaterial || material is LuxTwoSidedMaterial)
            {
                if (material is LuxTwoSidedMaterial)
                {
                    material = ((LuxTwoSidedMaterial)material).ChooseMaterial(this, ray.d);
                    continue;
                }
                MixMaterial mix = (MixMaterial)material;
                material = mix.ChooseMaterial(new UniversalTextureEvaluator(), this);
            }

            return material.GetBSSRDF(new UniversalTextureEvaluator(), new MaterialEvalContext(this), ref lambda, scratchBuffer);
        }

        public SampledSpectrum Le(Vector3f w, SampledWavelengths lambda)
        {
            if (areaLight != null)
            {
                // (not in pbrt-v4) A glowing surface knows the whole surface at the hit, not only the point
                DiffuseAreaLight thermalLight = areaLight as DiffuseAreaLight;
                if (thermalLight != null && thermalLight.thermal != null)
                    return thermalLight.L(this, w, lambda);
                return areaLight.L(p(), n, uv, w, lambda, time);
            }
            // (not in pbrt-v4) A surface with an OSL shader emits what the emission closures of the shader say
            OSLMaterial oslMaterial = material as OSLMaterial;
            if (oslMaterial != null)
                return oslMaterial.Emission(this, lambda);
            return new SampledSpectrum(0f);
        }

        public override string ToString()
        {
            return pbrt.StringPrintf(
                "[ SurfaceInteraction pi: %s n: %s uv: %s wo: %s time: %s " +
                "medium: %s mediumInterface: %s dpdu: %s dpdv: %s dndu: %s dndv: %s " +
                "shading.n: %s shading.dpdu: %s shading.dpdv: %s " +
                "shading.dndu: %s shading.dndv: %s material: %s " +
                "areaLight: %s dpdx: %s dpdy: %s dudx: %f dvdx: %f " +
                "dudy: %f dvdy: %f faceIndex: %d ]",
                pi, n, uv, wo, time, medium != null ? medium.ToString() : "(nullptr)",
                mediumInterface != null ? mediumInterface.ToString() : "(nullptr)", dpdu, dpdv, dndu, dndv, shading.n,
                shading.dpdu, shading.dpdv, shading.dndu, shading.dndv,
                material != null ? material.ToString() : "(nullptr)",
                areaLight != null ? areaLight.ToString() : "(nullptr)", dpdx, dpdy, dudx, dvdx, dudy, dvdy, faceIndex);
        }

        // (C++ copies SurfaceInteraction objects by value)
        public new SurfaceInteraction Clone() { return (SurfaceInteraction)MemberwiseClone(); }

        // (not in pbrt-v4) The texture coordinates of a channel of the mesh (see uvchannels.cs) at the hit, and where
        // a pointer is given its tangents: the change of the point per unit of that channel's u and v. The channel is
        // the one with the name nameId, or without a name (nameId < 0) the one with the number `channel`. Channel 0, a
        // channel that the mesh does not have and a shape that is not a mesh give uv, dpdu and dpdv.
        //
        // On a triangle (and at a point of a bilinear patch) a channel is an affine function of channel 0, so its
        // tangents are those of channel 0 through the inverse of that function's matrix: nothing of the mesh but its
        // texture coordinates is read, and the tangents are in the space that dpdu and dpdv are in, whatever instance
        // transformation the interaction has gone through.
        public Point2f UVChannel(int channel, int nameId, Vector3f* dpduChannel, Vector3f* dpdvChannel)
        {
            if (dpduChannel != null)
            {
                *dpduChannel = dpdu;
            }
            if (dpdvChannel != null)
            {
                *dpdvChannel = dpdv;
            }
            if (channel == 0 && nameId < 0)
            {
                return uv;
            }
            // The texture coordinates of the channel, and the change of both sets along two directions of the primitive
            Point2f uvChannel;
            Vector2f d0a, d0b, dka, dkb;
            if (uvTriangleMesh != null)
            {
                Point2f[] values = uvTriangleMesh.uvChannels.Find(channel, nameId);
                if (values == null)
                {
                    return uv;
                }
                int v0 = uvTriangleMesh.vertexIndices[3 * uvPrimitive], v1 = uvTriangleMesh.vertexIndices[3 * uvPrimitive + 1],
                    v2 = uvTriangleMesh.vertexIndices[3 * uvPrimitive + 2];
                Float b0 = uvParameter[0], b1 = uvParameter[1], b2 = 1 - b0 - b1;
                uvChannel = b0 * values[v0] + b1 * values[v1] + b2 * values[v2];
                dka = values[v0] - values[v2];
                dkb = values[v1] - values[v2];
                if (uvTriangleMesh.uv != null)
                {
                    d0a = uvTriangleMesh.uv[v0] - uvTriangleMesh.uv[v2];
                    d0b = uvTriangleMesh.uv[v1] - uvTriangleMesh.uv[v2];
                }
                else
                {
                    // The coordinates that Triangle gives a mesh without any: (0, 0), (1, 0), (1, 1)
                    d0a = new Vector2f(-1, -1);
                    d0b = new Vector2f(0, -1);
                }
            }
            else if (uvPatchMesh != null)
            {
                Point2f[] values = uvPatchMesh.uvChannels.Find(channel, nameId);
                if (values == null)
                {
                    return uv;
                }
                int vi = 4 * uvPrimitive;
                int v00 = uvPatchMesh.vertexIndices[vi], v10 = uvPatchMesh.vertexIndices[vi + 1], v01 = uvPatchMesh.vertexIndices[vi + 2],
                    v11 = uvPatchMesh.vertexIndices[vi + 3];
                Float u = uvParameter[0], v = uvParameter[1];
                uvChannel = pbrt.Lerp(u, pbrt.Lerp(v, values[v00], values[v01]), pbrt.Lerp(v, values[v10], values[v11]));
                dka = pbrt.Lerp(v, values[v10], values[v11]) - pbrt.Lerp(v, values[v00], values[v01]);
                dkb = pbrt.Lerp(u, values[v01], values[v11]) - pbrt.Lerp(u, values[v00], values[v10]);
                if (uvPatchMesh.uv != null)
                {
                    Point2f[] first = uvPatchMesh.uv;
                    d0a = pbrt.Lerp(v, first[v10], first[v11]) - pbrt.Lerp(v, first[v00], first[v01]);
                    d0b = pbrt.Lerp(u, first[v01], first[v11]) - pbrt.Lerp(u, first[v00], first[v10]);
                }
                else
                {
                    d0a = new Vector2f(1, 0);
                    d0b = new Vector2f(0, 1);
                }
            }
            else
            {
                return uv;
            }
            if (dpduChannel == null && dpdvChannel == null)
            {
                return uvChannel;
            }
            // J = d(uv0) / d(uvk) = [d0a d0b] [dka dkb]^-1, and the tangents of the channel are [dpdu dpdv] J
            Float determinant = pbrt.DifferenceOfProducts(dka[0], dkb[1], dka[1], dkb[0]);
            if (std.abs(determinant) < 1e-12f)
            {
                // The channel does not change over the primitive (or along one direction of it): no tangents of its own
                return uvChannel;
            }
            Float inverse = 1 / determinant;
            Float j00 = pbrt.DifferenceOfProducts(d0a[0], dkb[1], d0b[0], dka[1]) * inverse;
            Float j01 = pbrt.DifferenceOfProducts(d0b[0], dka[0], d0a[0], dkb[0]) * inverse;
            Float j10 = pbrt.DifferenceOfProducts(d0a[1], dkb[1], d0b[1], dka[1]) * inverse;
            Float j11 = pbrt.DifferenceOfProducts(d0b[1], dka[0], d0a[1], dkb[0]) * inverse;
            Vector3f tangentU = j00 * dpdu + j10 * dpdv, tangentV = j01 * dpdu + j11 * dpdv;
            if (pbrt.LengthSquared(pbrt.Cross(tangentU, tangentV)) == 0)
            {
                return uvChannel;
            }
            if (dpduChannel != null)
            {
                *dpduChannel = tangentU;
            }
            if (dpdvChannel != null)
            {
                *dpdvChannel = tangentV;
            }
            return uvChannel;
        }

        // SurfaceInteraction Public Members
        public Vector3f dpdu, dpdv;
        public Normal3f dndu, dndv;
        public Shading shading;
        public int faceIndex = 0;
        // (not in pbrt-v4) The edges of the face that was hit, for the wireframe texture (wireframe.cs). edgeKind 1: a
        // triangle, the point is its first vertex + edgeCoordinates[0] edgeU + edgeCoordinates[1] edgeV with edgeU and edgeV
        // its two edges from that vertex; 2: a bilinear patch, the same with its coordinates in [0,1]^2 and the derivatives
        // of the point with respect to them; 0: a shape without edges.
        public int edgeKind = 0;
        public Point2f edgeCoordinates;
        public Vector3f edgeU, edgeV;
        // (not in pbrt-v4) The primitive of a mesh with more than one set of texture coordinates that the hit is on, and
        // where on it (the first two barycentric coordinates of a triangle, the (u, v) of a bilinear patch): UVChannel()
        public TriangleMesh uvTriangleMesh = null;
        public BilinearPatchMesh uvPatchMesh = null;
        public int uvPrimitive = 0;
        public Point2f uvParameter;
        // A number that identifies the object of the hit (the shape of the scene file, mixed with the instance): the seed of the variation of a texture by object
        public int objectId = 0;
        // (not in pbrt-v4) The primitive of the geometry sampler that the surface is (geometrysampling.cs), -1 if it is none
        public int geometryIndex = -1;
        // (not in pbrt-v4) The ray type of the ray that found the point (OSLRayType bits; 0: a camera ray), for the raytype() of OSL shaders
        public int rayType = 0;
        public Material material;
        public Light areaLight;
        public Vector3f dpdx, dpdy;
        public Float dudx = 0, dvdx = 0, dudy = 0, dvdy = 0;
    }

}  // namespace pbrt
