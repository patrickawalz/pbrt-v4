// pbrt is Copyright(c) 1998-2020 Matt Pharr, Wenzel Jakob, and Greg Humphreys.
// The pbrt source code is licensed under the Apache License, Version 2.0.
// SPDX: Apache-2.0
// shapes.h / shapes.cpp

using System;
using System.Collections.Generic;

namespace pbrt
{
    public static unsafe partial class pbrt
    {
        // Triangle Function Declarations
        public static pstd.optional<TriangleIntersection> IntersectTriangle(Ray ray, Float tMax, Point3f p0, Point3f p1,
                                                                             Point3f p2)
        {
            // Return no intersection if triangle is degenerate
            if (LengthSquared(Cross(p2 - p0, p1 - p0)) == 0)
                return default;

            // Transform triangle vertices to ray coordinate space
            // Translate vertices based on ray origin
            Point3f p0t = p0 - (Vector3f)ray.o;
            Point3f p1t = p1 - (Vector3f)ray.o;
            Point3f p2t = p2 - (Vector3f)ray.o;

            // Permute components of triangle vertices and ray direction
            int kz = MaxComponentIndex(Abs(ray.d));
            int kx = kz + 1;
            if (kx == 3)
                kx = 0;
            int ky = kx + 1;
            if (ky == 3)
                ky = 0;
            Vector3f d = Permute(ray.d, kx, ky, kz);
            p0t = Permute(p0t, kx, ky, kz);
            p1t = Permute(p1t, kx, ky, kz);
            p2t = Permute(p2t, kx, ky, kz);

            // Apply shear transformation to translated vertex positions
            Float Sx = -d.x / d.z;
            Float Sy = -d.y / d.z;
            Float Sz = 1 / d.z;
            p0t.x += Sx * p0t.z;
            p0t.y += Sy * p0t.z;
            p1t.x += Sx * p1t.z;
            p1t.y += Sy * p1t.z;
            p2t.x += Sx * p2t.z;
            p2t.y += Sy * p2t.z;

            // Compute edge function coefficients _e0_, _e1_, and _e2_
            // (not in pbrt-v4) The edge functions are evaluated in double precision: the product of two single precision numbers is exact in double precision,
            // so the sign of each difference is exact, and the function of an edge is exactly the negative of the function of the same edge in the other
            // direction. A ray cannot pass between two triangles (or a triangle and a Quad, see shapes_quad.cs) that share an edge. pbrt-v4 evaluates them in
            // single precision and falls back to double precision only when one is exactly zero.
            double e0Exact = (double)p1t.x * (double)p2t.y - (double)p1t.y * (double)p2t.x;
            double e1Exact = (double)p2t.x * (double)p0t.y - (double)p2t.y * (double)p0t.x;
            double e2Exact = (double)p0t.x * (double)p1t.y - (double)p0t.y * (double)p1t.x;
            Float e0 = (Float)e0Exact, e1 = (Float)e1Exact, e2 = (Float)e2Exact;

            // Perform triangle edge and determinant tests
            if ((e0Exact < 0 || e1Exact < 0 || e2Exact < 0) && (e0Exact > 0 || e1Exact > 0 || e2Exact > 0))
                return default;
            Float det = e0 + e1 + e2;
            if (det == 0)
                return default;

            // Compute scaled hit distance to triangle and test against ray $t$ range
            p0t.z *= Sz;
            p1t.z *= Sz;
            p2t.z *= Sz;
            Float tScaled = e0 * p0t.z + e1 * p1t.z + e2 * p2t.z;
            if (det < 0 && (tScaled >= 0 || tScaled < tMax * det))
                return default;
            else if (det > 0 && (tScaled <= 0 || tScaled > tMax * det))
                return default;

            // Compute barycentric coordinates and $t$ value for triangle intersection
            Float invDet = 1 / det;
            Float b0 = e0 * invDet, b1 = e1 * invDet, b2 = e2 * invDet;
            Float t = tScaled * invDet;
            DCHECK(!IsNaN(t));

            // Ensure that computed triangle $t$ is conservatively greater than zero
            // Compute $\delta_z$ term for triangle $t$ error bounds
            Float maxZt = MaxComponentValue(Abs(new Vector3f(p0t.z, p1t.z, p2t.z)));
            Float deltaZ = gamma(3) * maxZt;

            // Compute $\delta_x$ and $\delta_y$ terms for triangle $t$ error bounds
            Float maxXt = MaxComponentValue(Abs(new Vector3f(p0t.x, p1t.x, p2t.x)));
            Float maxYt = MaxComponentValue(Abs(new Vector3f(p0t.y, p1t.y, p2t.y)));
            Float deltaX = gamma(5) * (maxXt + maxZt);
            Float deltaY = gamma(5) * (maxYt + maxZt);

            // Compute $\delta_e$ term for triangle $t$ error bounds
            Float deltaE = 2 * (gamma(2) * maxXt * maxYt + deltaY * maxXt + deltaX * maxYt);

            // Compute $\delta_t$ term for triangle $t$ error bounds and check _t_
            Float maxE = MaxComponentValue(Abs(new Vector3f(e0, e1, e2)));
            Float deltaT = 3 * (gamma(3) * maxE * maxZt + deltaE * maxZt + deltaZ * maxE) * std.abs(invDet);
            if (t <= deltaT)
                return default;

            return new TriangleIntersection(b0, b1, b2, t);
        }

        // Bilinear Patch Inline Functions
        public static pstd.optional<BilinearIntersection> IntersectBilinearPatch(Ray ray, Float tMax, Point3f p00,
                                                                                 Point3f p10, Point3f p01, Point3f p11)
        {
            // Find quadratic coefficients for distance from ray to $u$ iso-lines
            Float a = Dot(Cross(p10 - p00, p01 - p11), ray.d);
            Float c = Dot(Cross(p00 - ray.o, ray.d), p01 - p00);
            Float b = Dot(Cross(p10 - ray.o, ray.d), p11 - p10) - (a + c);

            // Solve quadratic for bilinear patch $u$ intersection
            Float u1, u2;
            if (!Quadratic(a, b, c, &u1, &u2))
                return default;

            // Find epsilon _eps_ to ensure that candidate $t$ is greater than zero
            Float eps = gamma(30) * (MaxComponentValue(Abs(ray.o)) + MaxComponentValue(Abs(ray.d)) +
                                     MaxComponentValue(Abs(p00)) + MaxComponentValue(Abs(p10)) +
                                     MaxComponentValue(Abs(p01)) + MaxComponentValue(Abs(p11)));

            // Compute $v$ and $t$ for the first $u$ intersection
            Float t = tMax, u = 0, v = 0;
            if (0 <= u1 && u1 <= 1)
            {
                // Precompute common terms for $v$ and $t$ computation
                Point3f uo = Lerp(u1, p00, p10);
                Vector3f ud = Lerp(u1, p01, p11) - uo;
                Vector3f deltao = uo - ray.o;
                Vector3f perp = Cross(ray.d, ud);
                Float p2 = LengthSquared(perp);

                // Compute matrix determinants for $v$ and $t$ numerators
                Float v1 = Determinant(new SquareMatrix3(deltao.x, ray.d.x, perp.x, deltao.y, ray.d.y, perp.y,
                                                         deltao.z, ray.d.z, perp.z));
                Float t1 = Determinant(new SquareMatrix3(deltao.x, ud.x, perp.x, deltao.y, ud.y, perp.y, deltao.z,
                                                         ud.z, perp.z));

                // Set _u_, _v_, and _t_ if intersection is valid
                if (t1 > p2 * eps && 0 <= v1 && v1 <= p2)
                {
                    u = u1;
                    v = v1 / p2;
                    t = t1 / p2;
                }
            }

            // Compute $v$ and $t$ for the second $u$ intersection
            if (0 <= u2 && u2 <= 1 && u2 != u1)
            {
                // Precompute common terms for $v$ and $t$ computation
                Point3f uo = Lerp(u2, p00, p10);
                Vector3f ud = Lerp(u2, p01, p11) - uo;
                Vector3f deltao = uo - ray.o;
                Vector3f perp = Cross(ray.d, ud);
                Float p2 = LengthSquared(perp);

                // Compute matrix determinants for $v$ and $t$ numerators
                Float v2 = Determinant(new SquareMatrix3(deltao.x, ray.d.x, perp.x, deltao.y, ray.d.y, perp.y,
                                                         deltao.z, ray.d.z, perp.z));
                Float t2 = Determinant(new SquareMatrix3(deltao.x, ud.x, perp.x, deltao.y, ud.y, perp.y, deltao.z,
                                                         ud.z, perp.z));
                t2 /= p2;

                // Set _u_, _v_, and _t_ if intersection is valid
                if (0 <= v2 && v2 <= p2 && t > t2 && t2 > eps)
                {
                    t = t2;
                    u = u2;
                    v = v2 / p2;
                }
            }

            // TODO: reject hits with sufficiently small t that we're not sure.
            // Check intersection $t$ against _tMax_ and possibly return intersection
            if (t >= tMax)
                return default;

            return new BilinearIntersection(new Point2f(u, v), t);
        }
    }


    // ShapeSample Definition
    public unsafe struct ShapeSample
    {
        public ShapeSample(Interaction intr, Float pdf) { this.intr = intr; this.pdf = pdf; }
        public override string ToString()
        {
            return pbrt.StringPrintf("[ ShapeSample intr: %s pdf: %f ]", intr, pdf);
        }

        public Interaction intr;
        public Float pdf;
    }

    // ShapeSampleContext Definition
    public unsafe struct ShapeSampleContext
    {
        // ShapeSampleContext Public Methods
        public ShapeSampleContext(Point3fi pi, Normal3f n, Normal3f ns, Float time)
        {
            this.pi = pi; this.n = n; this.ns = ns; this.time = time;
        }
        public ShapeSampleContext(SurfaceInteraction si)
        {
            pi = si.pi; n = si.n; ns = si.shading.n; time = si.time;
        }
        public ShapeSampleContext(MediumInteraction mi)
        {
            pi = mi.pi; n = default; ns = default; time = mi.time;
        }

        public Point3f p() { return (Point3f)pi; }

        // ShapeSampleContext Inline Methods
        public Point3f OffsetRayOrigin(Vector3f w)
        {
            // Find vector _offset_ to corner of error bounds and compute initial _po_
            Float d = pbrt.Dot(pbrt.Abs(n), pi.Error());
            Vector3f offset = d * (Vector3f)n;
            if (pbrt.Dot(w, n) < 0)
                offset = -offset;
            Point3f po = (Point3f)pi + offset;

            // Round offset point _po_ away from _p_
            for (int i = 0; i < 3; ++i)
            {
                if (offset[i] > 0)
                    po[i] = pbrt.NextFloatUp(po[i]);
                else if (offset[i] < 0)
                    po[i] = pbrt.NextFloatDown(po[i]);
            }

            return po;
        }

        public Point3f OffsetRayOrigin(Point3f pt) { return OffsetRayOrigin(pt - p()); }

        public Ray SpawnRay(Vector3f w)
        {
            // Note: doesn't set medium, but that's fine, since this is only
            // used by shapes to see if ray would have intersected them
            return new Ray(OffsetRayOrigin(w), w, time);
        }

        public Point3fi pi;
        public Normal3f n, ns;
        public Float time;
    }

    // ShapeIntersection Definition
    public unsafe struct ShapeIntersection
    {
        public ShapeIntersection(SurfaceInteraction intr, Float tHit) { this.intr = intr; this.tHit = tHit; }
        public override string ToString()
        {
            return pbrt.StringPrintf("[ ShapeIntersection intr: %s tHit: %f ]", intr, tHit);
        }

        public SurfaceInteraction intr;
        public Float tHit;
    }

    // QuadricIntersection Definition
    public unsafe struct QuadricIntersection
    {
        public QuadricIntersection(Float tHit, Point3f pObj, Float phi) { this.tHit = tHit; this.pObj = pObj; this.phi = phi; }
        public Float tHit;
        public Point3f pObj;
        public Float phi;
    }

    // Sphere Definition: RenderMan's Sphere radius zmin zmax thetamax (phimax in pbrt); (u, v) = (phi / phimax, from zmin to zmax)
    public sealed unsafe class Sphere : QuadricBase
    {
        // Sphere Public Methods
        public Sphere(Transform renderFromObject, Transform objectFromRender, bool reverseOrientation, Float radius,
                      Float zMin, Float zMax, Float phiMax, bool solidAngleZone = false)
            : base(renderFromObject, objectFromRender, reverseOrientation)
        {
            this.radius = radius;
            this.zMin = Clamp(std.min(zMin, zMax), -radius, radius);
            this.zMax = Clamp(std.max(zMin, zMax), -radius, radius);
            this.thetaZMin = std.acos(Clamp(std.min(zMin, zMax) / radius, -1, 1));
            this.thetaZMax = std.acos(Clamp(std.max(zMin, zMax) / radius, -1, 1));
            this.phiMax = QuadricUtil.SweepRadians(phiMax);
            this.fullSphere = this.zMin <= -radius && this.zMax >= radius && this.phiMax >= 2 * Pi;

            // (not in pbrt-v4) How a point is sampled by solid angle: 0 by area, converted to solid angle (pbrt-v4 for a partial sphere or a transform that is
            // not a similarity); 1 inside the cone the sphere subtends (a whole sphere always; a partial one, with solidAngleZone, when it is at least half
            // of the sphere: the points of the cone outside the zone are rejected, which leaves the density of the points that remain unchanged); 2 the same
            // cone in the space of the unit-scale sphere of a transform that is an affine map (an ellipsoid), with the density of the directions mapped back
            Float zoneFraction = (this.zMax - this.zMin) / (2 * radius) * (this.phiMax / (2 * Pi));
            if (fullSphere && xform.isUniform)
            {
                coneMode = 1;
            }
            else if (solidAngleZone && xform.isUniform && zoneFraction >= 0.5f)
            {
                coneMode = 1;
            }
            else if (solidAngleZone && fullSphere && !xform.isUniform)
            {
                coneMode = 2;
            }
        }

        // (not in pbrt-v4, "sms") The sphere in render space where specular manifold sampling can solve a mirror on it exactly (analyticmirror.cs): a whole
        // sphere under a similarity
        public bool AnalyticMirror(out AnalyticMirrorShape shape)
        {
            shape = default(AnalyticMirrorShape);
            if (!fullSphere || !xform.isUniform)
            {
                return false;
            }
            shape.cylinder = false;
            shape.center = renderFromObject.Apply(new Point3f(0, 0, 0));
            shape.radius = radius * xform.scale;
            return true;
        }

        public override DirectionCone NormalBounds() { return DirectionCone.EntireSphere(); }

        protected override void EvaluateDiced(double u, double v, out SdfVector p, out SdfVector n)
        {
            double phi = u * phiMax, theta = thetaZMin + v * ((double)thetaZMax - thetaZMin);
            double st = Math.Sin(theta);
            n = new SdfVector(st * Math.Cos(phi), st * Math.Sin(phi), Math.Cos(theta));
            p = radius * n;
        }

        public override pstd.optional<QuadricIntersection> BasicIntersect(Ray r, Float tMax)
        {
            Float phi;
            Point3f pHit;
            // Transform _Ray_ origin and direction to object space
            Point3fi oi = objectFromRender.Apply(new Point3fi(r.o));
            Vector3fi di = objectFromRender.Apply(new Vector3fi(r.d));

            // Solve quadratic equation to compute sphere _t0_ and _t1_
            Interval t0, t1;
            // Compute sphere quadratic coefficients
            Interval a = Sqr(di.x) + Sqr(di.y) + Sqr(di.z);
            Interval b = 2 * (di.x * oi.x + di.y * oi.y + di.z * oi.z);
            Interval c = Sqr(oi.x) + Sqr(oi.y) + Sqr(oi.z) - Sqr(new Interval(radius));

            // Compute sphere quadratic discriminant _discrim_
            Interval f = b / (2 * a);
            Vector3fi v = new Vector3fi(oi.x - f * di.x, oi.y - f * di.y, oi.z - f * di.z);
            Interval length = Length(v);
            Interval discrim = 4 * a * (new Interval(radius) + length) * (new Interval(radius) - length);
            if (discrim.LowerBound() < 0)
                return default;

            // Compute quadratic $t$ values
            Interval rootDiscrim = Sqrt(discrim);
            Interval q;
            if ((Float)b < 0)
                q = -.5f * (b - rootDiscrim);
            else
                q = -.5f * (b + rootDiscrim);
            t0 = q / a;
            t1 = c / q;
            // Swap quadratic $t$ values so that _t0_ is the lesser
            if (t0.LowerBound() > t1.LowerBound())
            {
                Interval tmp = t0; t0 = t1; t1 = tmp;
            }

            // Check quadric shape _t0_ and _t1_ for nearest intersection
            if (t0.UpperBound() > tMax || t1.LowerBound() <= 0)
                return default;
            Interval tShapeHit = t0;
            if (tShapeHit.LowerBound() <= 0)
            {
                tShapeHit = t1;
                if (tShapeHit.UpperBound() > tMax)
                    return default;
            }

            // Compute sphere hit position and $\phi$, and test them against the clipping parameters
            if (!ClipHit(oi, di, tShapeHit, out pHit, out phi))
            {
                // The nearest root is clipped: the second root may be inside the partial sphere
                if (tShapeHit == t1)
                    return default;
                if (t1.UpperBound() > tMax)
                    return default;
                tShapeHit = t1;
                if (!ClipHit(oi, di, tShapeHit, out pHit, out phi))
                    return default;
            }

            // Return _QuadricIntersection_ for sphere intersection
            return new QuadricIntersection((Float)tShapeHit, pHit, phi);
        }

        // The refined hit point at the ray parameter t and its phi; false if it is clipped
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        bool ClipHit(Point3fi oi, Vector3fi di, Interval t, out Point3f pHit, out Float phi)
        {
            pHit = (Point3f)oi + (Float)t * (Vector3f)di;
            // Refine sphere intersection point
            pHit *= radius / Distance(pHit, new Point3f(0, 0, 0));

            if (pHit.x == 0 && pHit.y == 0)
                pHit.x = 1e-5f * radius;
            phi = std.atan2(pHit.y, pHit.x);
            if (phi < 0)
                phi += 2 * Pi;

            // Test sphere intersection against clipping parameters
            return !((zMin > -radius && pHit.z < zMin) || (zMax < radius && pHit.z > zMax) || phi > phiMax);
        }

        public override SurfaceInteraction InteractionFromIntersection(QuadricIntersection isect, Vector3f wo, Float time)
        {
            Point3f pHit = isect.pObj;
            Float phi = isect.phi;
            // Find parametric representation of sphere hit
            Float u = phi / phiMax;
            Float cosTheta = pHit.z / radius;
            Float theta = SafeACos(cosTheta);
            Float v = (theta - thetaZMin) / (thetaZMax - thetaZMin);
            // Compute sphere $\dpdu$ and $\dpdv$
            Float zRadius = std.sqrt(Sqr(pHit.x) + Sqr(pHit.y));
            Float cosPhi = pHit.x / zRadius, sinPhi = pHit.y / zRadius;
            Vector3f dpdu = new Vector3f(-phiMax * pHit.y, phiMax * pHit.x, 0);
            Float sinTheta = SafeSqrt(1 - Sqr(cosTheta));
            Vector3f dpdv = (thetaZMax - thetaZMin) *
                            new Vector3f(pHit.z * cosPhi, pHit.z * sinPhi, -radius * sinTheta);

            // Compute sphere $\dndu$ and $\dndv$
            Vector3f d2Pduu = -phiMax * phiMax * new Vector3f(pHit.x, pHit.y, 0);
            Vector3f d2Pduv = (thetaZMax - thetaZMin) * pHit.z * phiMax * new Vector3f(-sinPhi, cosPhi, 0.0f);
            Vector3f d2Pdvv = -Sqr(thetaZMax - thetaZMin) * new Vector3f(pHit.x, pHit.y, pHit.z);
            Normal3f dndu, dndv;
            QuadricUtil.NormalDerivatives(dpdu, dpdv, d2Pduu, d2Pduv, d2Pdvv, out dndu, out dndv);

            // Compute error bounds for sphere intersection
            Vector3f pError = gamma(5) * Abs((Vector3f)pHit);

            // Return _SurfaceInteraction_ for quadric intersection
            SurfaceInteraction made = MakeInteraction(pHit, pError, new Point2f(u, v), wo, dpdu, dpdv, dndu, dndv, time);
            made.shading.differentialsExact = true;
            return made;
        }

        protected override Float ComputeObjectArea() { return phiMax * radius * (zMax - zMin); }

        // Sampled uniformly by area: z is uniform on the sphere (Archimedes) and phi is uniform, so the partial sphere is sampled
        // without rejection
        protected override void SampleObject(Point2f u, out Point3f pObj, out Vector3f nObj, out Point2f uv)
        {
            Float z = Lerp(u[0], zMin, zMax);
            Float phi = u[1] * phiMax;
            Float rz = SafeSqrt(radius * radius - z * z);
            pObj = new Point3f(rz * std.cos(phi), rz * std.sin(phi), z);
            // Reproject _pObj_ to sphere surface
            pObj *= radius / Distance(pObj, new Point3f(0, 0, 0));
            nObj = new Vector3f(pObj.x, pObj.y, pObj.z);
            Float theta = SafeACos(pObj.z / radius);
            uv = new Point2f(u[1], (theta - thetaZMin) / (thetaZMax - thetaZMin));
        }

        protected override Vector3f ObjectNormal(Point3f pObj) { return new Vector3f(pObj.x, pObj.y, pObj.z); }

        public override pstd.optional<ShapeSample> Sample(ShapeSampleContext ctx, Point2f u)
        {
            // A partial sphere, or one whose transform is not a similarity, is sampled by area (unless coneMode says otherwise)
            if (coneMode == 0)
                return QuadricUtil.ToSolidAngle(ctx, Sample(u));
            if (coneMode == 2)
                return SampleAffine(ctx, u);

            // Sample uniformly on sphere if $\pt{}$ is inside it
            Float rr = xform.scale * radius;
            Point3f pCenter = renderFromObject.Apply(new Point3f(0, 0, 0));
            Point3f pOrigin = ctx.OffsetRayOrigin(pCenter);
            if (DistanceSquared(pOrigin, pCenter) <= Sqr(rr))
                return QuadricUtil.ToSolidAngle(ctx, Sample(u));

            // Sample sphere uniformly inside subtended cone
            // Compute quantities related to the $\theta_\roman{max}$ for cone
            Float sinThetaMax = rr / Distance(ctx.p(), pCenter);
            Float sin2ThetaMax = Sqr(sinThetaMax);
            Float cosThetaMax = SafeSqrt(1 - sin2ThetaMax);
            Float oneMinusCosThetaMax = 1 - cosThetaMax;

            // Compute $\theta$ and $\phi$ values for sample in cone
            // (not as in pbrt-v4) 1 - cos(theta_max) without cancellation, and with it sin^2(theta) and the square root of the edge of the cone as products
            // (pbrt-v4 forms 1 - sin^2(theta) / sin^2(theta_max) by a subtraction that loses all its digits near the edge of the cone: a sample in
            // about ten thousand then lands exactly on the limb of the sphere, where the cosine at the sampled point is zero; an estimate that divides by
            // that cosine, as the density per area of a connection through a specular surface does, gets its light many times over from those samples)
            oneMinusCosThetaMax = sin2ThetaMax / (1 + cosThetaMax);
            Float cosTheta = 1 - oneMinusCosThetaMax * u[0];
            Float sin2Theta = u[0] * oneMinusCosThetaMax * (2 - u[0] * oneMinusCosThetaMax);
            Float edge = (1 - u[0]) * (2 - oneMinusCosThetaMax * (1 + u[0])) / (2 - oneMinusCosThetaMax);

            // Compute angle $\alpha$ from center of sphere to sampled point on surface
            Float cosAlpha = sin2Theta / sinThetaMax + cosTheta * SafeSqrt(edge);
            Float sinAlpha = SafeSqrt(1 - Sqr(cosAlpha));

            // Compute surface normal and sampled point on sphere
            Float phi = u[1] * 2 * Pi;
            Vector3f w = SphericalDirection(sinAlpha, cosAlpha, phi);
            Frame samplingFrame = Frame.FromZ(Normalize(pCenter - ctx.p()));
            Normal3f n = (Normal3f)samplingFrame.FromLocal(-w);
            Point3f p = pCenter + rr * new Point3f(n.x, n.y, n.z);
            if (reverseOrientation ^ transformSwapsHandedness)
                n *= -1;

            // Return _ShapeSample_ for sampled point on sphere
            // Compute _pError_ for sampled point on sphere
            Vector3f pError = gamma(5) * Abs((Vector3f)p);

            // Compute $(u,v)$ coordinates for sampled point on sphere
            Point3f pObj = objectFromRender.Apply(p);
            Float theta = SafeACos(pObj.z / radius);
            Float spherePhi = std.atan2(pObj.y, pObj.x);
            if (spherePhi < 0)
                spherePhi += 2 * Pi;
            // (not in pbrt-v4) A point of the cone outside the zone of a partial sphere is rejected: no sample, and the density of the others stays that of the cone
            if (!fullSphere && (pObj.z < zMin || pObj.z > zMax || spherePhi > phiMax))
                return default;
            Point2f uv = new Point2f(spherePhi / phiMax, (theta - thetaZMin) / (thetaZMax - thetaZMin));

            DCHECK_NE(oneMinusCosThetaMax, 0);  // very small far away sphere
            return new ShapeSample(new Interaction(new Point3fi(p, pError), n, ctx.time, uv),
                                   1 / (2 * Pi * oneMinusCosThetaMax));
        }

        protected override Bounds3f ObjectBounds()
        {
            // The radius of the circle at height z is sqrt(radius^2 - z^2): its largest value is at the z closest to 0
            Float rLow = SafeSqrt(radius * radius - zMin * zMin), rHigh = SafeSqrt(radius * radius - zMax * zMax);
            Float rMax = (zMin <= 0 && zMax >= 0) ? radius : std.max(rLow, rHigh);
            Float xMin, xMax, yMin, yMax;
            QuadricUtil.SectorExtent(std.min(rLow, rHigh), rMax, phiMax, out xMin, out xMax, out yMin, out yMax);
            return new Bounds3f(new Point3f(xMin, yMin, zMin), new Point3f(xMax, yMax, zMax));
        }

        public override string ToString()
        {
            return StringPrintf("[ Sphere renderFromObject: %s " +
                                        "objectFromRender: %s reverseOrientation: %s " +
                                        "transformSwapsHandedness: %s radius: %f zMin: %f " +
                                        "zMax: %f thetaMin: %f " +
                                        "thetaMax: %f phiMax: %f ]",
                                        renderFromObject, objectFromRender, reverseOrientation,
                                        transformSwapsHandedness, radius, zMin, zMax, thetaZMin,
                                        thetaZMax, phiMax);
        }

        public static Sphere Create(Transform renderFromObject, Transform objectFromRender, bool reverseOrientation,
                                    ParameterDictionary parameters, FileLoc loc, Allocator alloc)
        {
            Float radius = parameters.GetOneFloat("radius", 1.0f);
            Float zmin = parameters.GetOneFloat("zmin", -radius);
            Float zmax = parameters.GetOneFloat("zmax", radius);
            // thetamax is RenderMan's name for phimax
            Float thetamax = parameters.GetOneFloat("thetamax", 360.0f);
            Float phimax = parameters.GetOneFloat("phimax", thetamax);
            return new Sphere(renderFromObject, objectFromRender, reverseOrientation, radius, zmin, zmax, phimax);
        }

        public override Float PDF(ShapeSampleContext ctx, Vector3f wi)
        {
            if (coneMode == 0)
                return base.PDF(ctx, wi);
            if (coneMode == 2)
                return PdfAffine(ctx, wi);

            Float rr = xform.scale * radius;
            Point3f pCenter = renderFromObject.Apply(new Point3f(0, 0, 0));
            Point3f pOrigin = ctx.OffsetRayOrigin(pCenter);
            if (DistanceSquared(pOrigin, pCenter) <= Sqr(rr))
                return base.PDF(ctx, wi);

            // Compute general solid angle sphere PDF
            Float sin2ThetaMax = rr * rr / DistanceSquared(ctx.p(), pCenter);
            Float cosThetaMax = SafeSqrt(1 - sin2ThetaMax);
            // (not as in pbrt-v4: without cancellation, as Sample forms it)
            Float oneMinusCosThetaMax = sin2ThetaMax / (1 + cosThetaMax);

            // The density is zero for directions outside the subtended cone
            Vector3f toCenter = Normalize(pCenter - ctx.p());
            Vector3f wn = Normalize(wi);
            Float sin2Between = LengthSquared(Cross(wn, toCenter));
            if (Dot(wn, toCenter) <= 0 || sin2Between > sin2ThetaMax * 1.001f + 1e-9f)
                return 0;

            // (not in pbrt-v4) A partial sphere is sampled only at the points of the near side of the cone that lie in its zone
            if (!fullSphere)
            {
                pstd.optional<ShapeIntersection> hit = Intersect(ctx.SpawnRay(wi));
                if (!hit || Dot(hit.value().intr.p() - pCenter, wn) >= 0)
                    return 0;
            }

            return 1 / (2 * Pi * oneMinusCosThetaMax);
        }

        // (not in pbrt-v4) The determinant of the linear part of objectFromRender, and the factor by which that map multiplies the solid angle of the
        // directions about the unit direction wi: |det M| / |M wi|^3
        Float DirectionJacobian(Vector3f wi)
        {
            SquareMatrix4 m = objectFromRender.GetMatrix();
            double determinant = (double)m[0][0] * ((double)m[1][1] * m[2][2] - (double)m[1][2] * m[2][1]) -
                                 (double)m[0][1] * ((double)m[1][0] * m[2][2] - (double)m[1][2] * m[2][0]) +
                                 (double)m[0][2] * ((double)m[1][0] * m[2][1] - (double)m[1][1] * m[2][0]);
            Vector3f mapped = objectFromRender.Apply(wi);
            double length = Math.Sqrt((double)mapped.x * mapped.x + (double)mapped.y * mapped.y + (double)mapped.z * mapped.z);
            return (Float)(Math.Abs(determinant) / (length * length * length));
        }

        // (not in pbrt-v4) Solid angle sampling of the whole sphere under an affine transform (an ellipsoid): the cone that the unit-scale sphere
        // subtends from the reference point in object space is sampled as for a sphere, and the density of the directions is carried back to render space
        // by the Jacobian of the linear map of directions. An affine map takes lines to lines and the near point of a line to the near point, so the sampled
        // points are the points of the ellipsoid that are visible.
        pstd.optional<ShapeSample> SampleAffine(ShapeSampleContext ctx, Point2f u)
        {
            Point3f pRefObj = objectFromRender.Apply(ctx.p());
            Float distance2 = pRefObj.x * pRefObj.x + pRefObj.y * pRefObj.y + pRefObj.z * pRefObj.z;
            if (distance2 <= Sqr(radius) * (1 + 1e-5f))
                return QuadricUtil.ToSolidAngle(ctx, Sample(u));

            Float sin2ThetaMax = Sqr(radius) / distance2;
            Float sinThetaMax = std.sqrt(sin2ThetaMax);
            Float cosThetaMax = SafeSqrt(1 - sin2ThetaMax);
            Float oneMinusCosThetaMax = sin2ThetaMax / (1 + cosThetaMax);
            Float cosTheta = 1 - oneMinusCosThetaMax * u[0];
            Float sin2Theta = u[0] * oneMinusCosThetaMax * (2 - u[0] * oneMinusCosThetaMax);
            Float edge = (1 - u[0]) * (2 - oneMinusCosThetaMax * (1 + u[0])) / (2 - oneMinusCosThetaMax);
            Float cosAlpha = sin2Theta / sinThetaMax + cosTheta * SafeSqrt(edge);
            Float sinAlpha = SafeSqrt(1 - Sqr(cosAlpha));

            Float phi = u[1] * 2 * Pi;
            Vector3f w = SphericalDirection(sinAlpha, cosAlpha, phi);
            Frame samplingFrame = Frame.FromZ(Normalize(new Vector3f(-pRefObj.x, -pRefObj.y, -pRefObj.z)));
            Vector3f nLocal = samplingFrame.FromLocal(-w);
            Point3f pObj = new Point3f(radius * nLocal.x, radius * nLocal.y, radius * nLocal.z);
            Normal3f nObj = new Normal3f(nLocal.x, nLocal.y, nLocal.z);

            Point3fi pi = renderFromObject.Apply(new Point3fi(pObj, ObjectPError(pObj)));
            Point3f p = (Point3f)pi;
            Vector3f wi = p - ctx.p();
            if (LengthSquared(wi) == 0)
                return default;
            wi = Normalize(wi);
            Normal3f n = Normalize(renderFromObject.Apply(nObj));
            if (reverseOrientation ^ transformSwapsHandedness)
                n *= -1;

            Float theta = SafeACos(pObj.z / radius);
            Float spherePhi = std.atan2(pObj.y, pObj.x);
            if (spherePhi < 0)
                spherePhi += 2 * Pi;
            Point2f uv = new Point2f(spherePhi / phiMax, (theta - thetaZMin) / (thetaZMax - thetaZMin));

            Float pdf = DirectionJacobian(wi) / (2 * Pi * oneMinusCosThetaMax);
            if (IsInf(pdf) || IsNaN(pdf))
                return default;
            return new ShapeSample(new Interaction(pi, n, ctx.time, uv), pdf);
        }

        Float PdfAffine(ShapeSampleContext ctx, Vector3f wi)
        {
            Point3f pRefObj = objectFromRender.Apply(ctx.p());
            Float distance2 = pRefObj.x * pRefObj.x + pRefObj.y * pRefObj.y + pRefObj.z * pRefObj.z;
            if (distance2 <= Sqr(radius) * (1 + 1e-5f))
                return base.PDF(ctx, wi);
            if (!Intersect(ctx.SpawnRay(wi)))
                return 0;
            Float sin2ThetaMax = Sqr(radius) / distance2;
            Float cosThetaMax = SafeSqrt(1 - sin2ThetaMax);
            Float oneMinusCosThetaMax = sin2ThetaMax / (1 + cosThetaMax);
            Float pdf = DirectionJacobian(Normalize(wi)) / (2 * Pi * oneMinusCosThetaMax);
            return (IsInf(pdf) || IsNaN(pdf)) ? 0 : pdf;
        }

        // Sphere Private Members
        Float radius;
        Float zMin, zMax;
        Float thetaZMin, thetaZMax, phiMax;
        bool fullSphere;
        int coneMode;
    }

    // Disk Definition: RenderMan's Disk height radius thetamax, extended with innerradius; v runs from the outer edge (0) to the inner
    public sealed unsafe class Disk : QuadricBase
    {
        // Disk Public Methods
        public Disk(Transform renderFromObject, Transform objectFromRender, bool reverseOrientation, Float height,
                    Float radius, Float innerRadius, Float phiMax, string sampling = "polar")
            : base(renderFromObject, objectFromRender, reverseOrientation)
        {
            this.solidAngleMapping = ParseSampling(sampling);
            this.height = height;
            this.radius = radius;
            this.innerRadius = Clamp(innerRadius, 0, radius);
            this.phiMax = QuadricUtil.SweepRadians(phiMax);
        }

        // "area" samples the disk uniformly by area; "polar", "concentric" and "cylindrical" are the solid angle mappings of the spherical ellipse that a
        // whole disk subtends (Guillen et al. 2017, shapes_disk_sampling.cs). Returns -1 for area sampling.
        static int ParseSampling(string sampling)
        {
            switch (sampling)
            {
                case "area":
                    return -1;
                case "polar":
                    return (int)DiskSolidAngleMapping.Polar;
                case "concentric":
                    return (int)DiskSolidAngleMapping.Concentric;
                case "cylindrical":
                    return (int)DiskSolidAngleMapping.Cylindrical;
                default:
                    throw new ArgumentException("Disk: unknown \"sampling\" \"" + sampling + "\", expected \"area\", \"polar\", \"concentric\" or \"cylindrical\"");
            }
        }

        // Sets up the solid angle sampling of a whole disk from pRef. False where the disk is sampled by area: the sampling "area", an annulus or a sector, a
        // transform that is not a similarity, a point in the plane of the disk, a disk that subtends a vanishing solid angle.
        // (not in pbrt-v4, "sms") The plane of the disk in render space (its center and the unit normal)
        public bool AnalyticPlane(out Point3f point, out Vector3f normal)
        {
            point = renderFromObject.Apply(new Point3f(0, 0, height));
            Normal3f n = Normalize(renderFromObject.Apply(new Normal3f(0, 0, 1)));
            normal = new Vector3f(n.x, n.y, n.z);
            return true;
        }

        public bool PrepareSolidAngleSampler(Point3f pRef, out DiskSolidAngleSampler sampler)
        {
            sampler = default(DiskSolidAngleSampler);
            if (solidAngleMapping < 0 || innerRadius != 0 || phiMax < 2 * Pi || !xform.isUniform)
            {
                return false;
            }
            Point3f center = renderFromObject.Apply(new Point3f(0, 0, height));
            Normal3f n = Normalize(renderFromObject.Apply(new Normal3f(0, 0, 1)));
            return sampler.Prepare((DiskSolidAngleMapping)solidAngleMapping, pRef.x, pRef.y, pRef.z, center.x, center.y, center.z, n.x, n.y, n.z,
                                   xform.scale * radius);
        }

        public override pstd.optional<ShapeSample> Sample(ShapeSampleContext ctx, Point2f u)
        {
            DiskSolidAngleSampler sampler;
            if (!PrepareSolidAngleSampler(ctx.p(), out sampler))
            {
                return QuadricUtil.ToSolidAngle(ctx, Sample(u));
            }
            double x, y, z;
            int iterations;
            sampler.Sample(u[0], u[1], out x, out y, out z, out iterations);
            if (double.IsNaN(x + y + z))
            {
                return default;
            }
            // The point is put exactly on the plane of the disk, in object space
            Point3f pObj = objectFromRender.Apply(new Point3f((Float)x, (Float)y, (Float)z));
            pObj.z = height;
            Point3fi pi = renderFromObject.Apply(new Point3fi(pObj, ObjectPError(pObj)));
            Normal3f n = Normalize(renderFromObject.Apply(new Normal3f(0, 0, 1)));
            if (reverseOrientation ^ transformSwapsHandedness)
            {
                n = -n;
            }
            Float phi = QuadricUtil.PhiOf(pObj.x, pObj.y);
            Float rSample = std.sqrt(Sqr(pObj.x) + Sqr(pObj.y));
            Point2f uv = new Point2f(phi / phiMax, (radius - rSample) / (radius - innerRadius));
            return new ShapeSample(new Interaction(pi, n, ctx.time, uv), (Float)(1.0 / sampler.SolidAngle));
        }

        public override Float PDF(ShapeSampleContext ctx, Vector3f wi)
        {
            DiskSolidAngleSampler sampler;
            if (!PrepareSolidAngleSampler(ctx.p(), out sampler))
            {
                return base.PDF(ctx, wi);
            }
            // The density is uniform over the solid angle of the disk, and zero for the directions that miss it
            pstd.optional<ShapeIntersection> isect = Intersect(ctx.SpawnRay(wi));
            return isect ? (Float)(1.0 / sampler.SolidAngle) : 0;
        }

        protected override Float ComputeObjectArea() { return phiMax * 0.5f * (Sqr(radius) - Sqr(innerRadius)); }

        protected override void EvaluateDiced(double u, double v, out SdfVector p, out SdfVector n)
        {
            double phi = u * phiMax, r = radius - v * ((double)radius - innerRadius);
            p = new SdfVector(r * Math.Cos(phi), r * Math.Sin(phi), height);
            n = new SdfVector(0, 0, 1);
        }

        public override pstd.optional<QuadricIntersection> BasicIntersect(Ray r, Float tMax)
        {
            // Transform _Ray_ origin and direction to object space
            Point3fi oi = objectFromRender.Apply(new Point3fi(r.o));
            Vector3fi di = objectFromRender.Apply(new Vector3fi(r.d));

            // Compute plane intersection for disk: reject rays parallel to the disk's plane (as in pbrt-v4; an interval t was measured slower with no accuracy gain)
            if ((Float)di.z == 0)
                return default;
            Float tShapeHit = (height - (Float)oi.z) / (Float)di.z;
            if (tShapeHit <= 0 || tShapeHit >= tMax)
                return default;

            // See if hit point is inside disk radii and $\phimax$
            Point3f pHit = (Point3f)oi + tShapeHit * (Vector3f)di;
            Float dist2 = Sqr(pHit.x) + Sqr(pHit.y);
            if (dist2 > Sqr(radius) || dist2 < Sqr(innerRadius))
                return default;
            if (dist2 == 0)
                pHit.x = 1e-5f * radius;
            // Test disk $\phi$ value against $\phimax$
            Float phi = QuadricUtil.PhiOf(pHit.x, pHit.y);
            if (phi > phiMax)
                return default;

            // Return _QuadricIntersection_ for disk intersection
            return new QuadricIntersection(tShapeHit, pHit, phi);
        }

        public override SurfaceInteraction InteractionFromIntersection(QuadricIntersection isect, Vector3f wo, Float time)
        {
            Point3f pHit = isect.pObj;
            Float phi = isect.phi;
            // Find parametric representation of disk hit
            Float u = phi / phiMax;
            Float rHit = std.sqrt(Sqr(pHit.x) + Sqr(pHit.y));
            Float v = (radius - rHit) / (radius - innerRadius);
            Vector3f dpdu = new Vector3f(-phiMax * pHit.y, phiMax * pHit.x, 0);
            Vector3f dpdv = new Vector3f(pHit.x, pHit.y, 0) * (innerRadius - radius) / rHit;
            Normal3f dndu = new Normal3f(0, 0, 0), dndv = new Normal3f(0, 0, 0);

            // Refine disk intersection point
            pHit.z = height;

            // Compute error bounds for disk intersection
            Vector3f pError = new Vector3f(0, 0, 0);

            // Return _SurfaceInteraction_ for quadric intersection
            SurfaceInteraction made = MakeInteraction(pHit, pError, new Point2f(u, v), wo, dpdu, dpdv, dndu, dndv, time);
            made.shading.differentialsExact = true;
            return made;
        }

        protected override Vector3f ObjectPError(Point3f pObj) { return new Vector3f(0, 0, 0); }

        // A whole disk is sampled with the concentric map; an annulus or a sector uniformly in r^2 and phi
        protected override void SampleObject(Point2f u, out Point3f pObj, out Vector3f nObj, out Point2f uv)
        {
            Float x, y;
            if (innerRadius == 0 && phiMax >= 2 * Pi)
            {
                Point2f pd = SampleUniformDiskConcentric(u);
                x = pd.x * radius;
                y = pd.y * radius;
            }
            else
            {
                Float r = std.sqrt(Lerp(u[0], Sqr(innerRadius), Sqr(radius)));
                Float phiSample = u[1] * phiMax;
                x = r * std.cos(phiSample);
                y = r * std.sin(phiSample);
            }
            pObj = new Point3f(x, y, height);
            nObj = new Vector3f(0, 0, 1);
            // Compute $(u,v)$ for sampled point on disk
            Float phi = QuadricUtil.PhiOf(x, y);
            Float radiusSample = std.sqrt(Sqr(x) + Sqr(y));
            uv = new Point2f(phi / phiMax, (radius - radiusSample) / (radius - innerRadius));
        }

        protected override Vector3f ObjectNormal(Point3f pObj) { return new Vector3f(0, 0, 1); }

        protected override Bounds3f ObjectBounds()
        {
            Float xMin, xMax, yMin, yMax;
            QuadricUtil.SectorExtent(innerRadius, radius, phiMax, out xMin, out xMax, out yMin, out yMax);
            return new Bounds3f(new Point3f(xMin, yMin, height), new Point3f(xMax, yMax, height));
        }

        public override DirectionCone NormalBounds()
        {
            Normal3f n = Normalize(renderFromObject.Apply(new Normal3f(0, 0, 1)));
            if (reverseOrientation ^ transformSwapsHandedness)
                n = -n;
            return new DirectionCone((Vector3f)n);
        }

        public override string ToString()
        {
            return StringPrintf(
                "[ Disk renderFromObject: %s objectFromRender: %s " +
                "reverseOrientation: %s " +
                "transformSwapsHandedness: %s height: %f radius: %f innerRadius: %f " +
                "phiMax: %f ]",
                renderFromObject, objectFromRender, reverseOrientation,
                transformSwapsHandedness, height, radius, innerRadius, phiMax);
        }

        public static Disk Create(Transform renderFromObject, Transform objectFromRender, bool reverseOrientation,
                                  ParameterDictionary parameters, FileLoc loc, Allocator alloc)
        {
            Float height = parameters.GetOneFloat("height", 0.0f);
            Float radius = parameters.GetOneFloat("radius", 1);
            Float innerRadius = parameters.GetOneFloat("innerradius", 0);
            Float thetamax = parameters.GetOneFloat("thetamax", 360);
            Float phimax = parameters.GetOneFloat("phimax", thetamax);
            return new Disk(renderFromObject, objectFromRender, reverseOrientation, height, radius, innerRadius, phimax,
                            parameters.GetOneString("sampling", "polar"));
        }

        // Disk Private Members
        Float height, radius, innerRadius, phiMax;
        int solidAngleMapping;
    }

    // Cylinder Definition: RenderMan's Cylinder radius zmin zmax thetamax; v runs from zmin to zmax
    public sealed unsafe class Cylinder : QuadricBase
    {
        // Sets up the solid angle sampling of a whole cylinder from pRef (shapes_cylinder_sampling.cs). False where the cylinder is sampled by area: the sampling
        // "area", a partial cylinder, a transform that is not a similarity, a point inside of (or too close to) the infinite cylinder.
        // With "sampling" "projected" and a shading normal within about 3 degrees of the axis of the cylinder (the check), the density is that of the projected solid angle.
        public bool PrepareSolidAngleSampler(Point3f pRef, Normal3f ns, out CylinderSolidAngleSampler sampler)
        {
            sampler = default(CylinderSolidAngleSampler);
            if (!solidAngleSampling || phiMax < 2 * Pi || !xform.isUniform)
            {
                return false;
            }
            Point3f pObjRef = objectFromRender.Apply(pRef);
            bool projected = false;
            double tiltSine = 0;
            if (projectedSampling)
            {
                double normalLength2 = (double)ns.x * ns.x + (double)ns.y * ns.y + (double)ns.z * ns.z;
                if (normalLength2 > 0)
                {
                    Vector3f axis = Normalize(renderFromObject.Apply(new Vector3f(0, 0, 1)));
                    double cosine = Math.Abs((double)ns.x * axis.x + (double)ns.y * axis.y + (double)ns.z * axis.z) / Math.Sqrt(normalLength2);
                    tiltSine = Math.Sqrt(Math.Max(0.0, 1.0 - Math.Min(1.0, cosine) * Math.Min(1.0, cosine)));
                    projected = tiltSine <= 0.05;
                }
            }
            return sampler.Prepare(pObjRef.x, pObjRef.y, pObjRef.z, radius, zMin, zMax, projected, projected ? tiltSine : 0.0);
        }

        public override pstd.optional<ShapeSample> Sample(ShapeSampleContext ctx, Point2f u)
        {
            CylinderSolidAngleSampler sampler;
            if (!PrepareSolidAngleSampler(ctx.p(), ctx.ns, out sampler))
            {
                return QuadricUtil.ToSolidAngle(ctx, Sample(u));
            }
            double x, y, z, pdf;
            sampler.Sample(u[0], u[1], out x, out y, out z, out pdf);
            if (!(pdf > 0) || double.IsNaN(x + y + z) || double.IsInfinity(pdf))
            {
                return default;
            }
            Point3f pObj = new Point3f((Float)x, (Float)y, (Float)z);
            Point3fi pi = renderFromObject.Apply(new Point3fi(pObj, ObjectPError(pObj)));
            Normal3f n = Normalize(renderFromObject.Apply(new Normal3f(pObj.x, pObj.y, 0)));
            if (reverseOrientation ^ transformSwapsHandedness)
            {
                n = -n;
            }
            Float phi = std.atan2(pObj.y, pObj.x);
            if (phi < 0)
            {
                phi += 2 * Pi;
            }
            Point2f uv = new Point2f(phi / phiMax, (pObj.z - zMin) / (zMax - zMin));
            return new ShapeSample(new Interaction(pi, n, ctx.time, uv), (Float)pdf);
        }

        public override Float PDF(ShapeSampleContext ctx, Vector3f wi)
        {
            CylinderSolidAngleSampler sampler;
            if (!PrepareSolidAngleSampler(ctx.p(), ctx.ns, out sampler))
            {
                return base.PDF(ctx, wi);
            }
            Vector3f wObj = Normalize(objectFromRender.Apply(wi));
            return (Float)sampler.Pdf(wObj.x, wObj.y, wObj.z);
        }

        protected override Float ComputeObjectArea() { return (zMax - zMin) * radius * phiMax; }

        public override pstd.optional<QuadricIntersection> BasicIntersect(Ray r, Float tMax)
        {
            Float phi;
            Point3f pHit;
            // Transform _Ray_ origin and direction to object space
            Point3fi oi = objectFromRender.Apply(new Point3fi(r.o));
            Vector3fi di = objectFromRender.Apply(new Vector3fi(r.d));

            // Solve quadratic equation to find cylinder _t0_ and _t1_ values
            Interval t0, t1;
            // Compute cylinder quadratic coefficients
            Interval a = Sqr(di.x) + Sqr(di.y);
            Interval b = 2 * (di.x * oi.x + di.y * oi.y);
            Interval c = Sqr(oi.x) + Sqr(oi.y) - Sqr(new Interval(radius));

            // A ray parallel to the axis never crosses the side of the cylinder
            if (a.LowerBound() <= 0)
                return default;

            // Compute cylinder quadratic discriminant _discrim_
            Interval f = b / (2 * a);
            Interval vx = oi.x - f * di.x, vy = oi.y - f * di.y;
            Interval length = Sqrt(Sqr(vx) + Sqr(vy));
            Interval discrim = 4 * a * (new Interval(radius) + length) * (new Interval(radius) - length);
            if (discrim.LowerBound() < 0)
                return default;

            // Compute quadratic $t$ values
            Interval rootDiscrim = Sqrt(discrim);
            Interval q;
            if ((Float)b < 0)
                q = -.5f * (b - rootDiscrim);
            else
                q = -.5f * (b + rootDiscrim);
            t0 = q / a;
            t1 = c / q;
            // Swap quadratic $t$ values so that _t0_ is the lesser
            if (t0.LowerBound() > t1.LowerBound())
            {
                Interval tmp = t0; t0 = t1; t1 = tmp;
            }

            // Check quadric shape _t0_ and _t1_ for nearest intersection
            if (t0.UpperBound() > tMax || t1.LowerBound() <= 0)
                return default;
            Interval tShapeHit = t0;
            if (tShapeHit.LowerBound() <= 0)
            {
                tShapeHit = t1;
                if (tShapeHit.UpperBound() > tMax)
                    return default;
            }

            // Compute cylinder hit point and $\phi$, and test them against the clipping parameters
            if (!ClipHit(oi, di, tShapeHit, out pHit, out phi))
            {
                // The nearest root is clipped: the second root may be inside the partial cylinder
                if (tShapeHit == t1)
                    return default;
                tShapeHit = t1;
                if (t1.UpperBound() > tMax)
                    return default;
                if (!ClipHit(oi, di, tShapeHit, out pHit, out phi))
                    return default;
            }

            // Return _QuadricIntersection_ for cylinder intersection
            return new QuadricIntersection((Float)tShapeHit, pHit, phi);
        }

        // The refined hit point at the ray parameter t and its phi; false if it is clipped
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        bool ClipHit(Point3fi oi, Vector3fi di, Interval t, out Point3f pHit, out Float phi)
        {
            pHit = (Point3f)oi + (Float)t * (Vector3f)di;
            // Refine cylinder intersection point
            Float hitRad = std.sqrt(Sqr(pHit.x) + Sqr(pHit.y));
            pHit.x *= radius / hitRad;
            pHit.y *= radius / hitRad;

            phi = std.atan2(pHit.y, pHit.x);
            if (phi < 0)
                phi += 2 * Pi;

            // Test cylinder intersection against clipping parameters
            return !(pHit.z < zMin || pHit.z > zMax || phi > phiMax);
        }

        public override SurfaceInteraction InteractionFromIntersection(QuadricIntersection isect, Vector3f wo, Float time)
        {
            Point3f pHit = isect.pObj;
            Float phi = isect.phi;
            // Find parametric representation of cylinder hit
            Float u = phi / phiMax;
            Float v = (pHit.z - zMin) / (zMax - zMin);
            // Compute cylinder $\dpdu$ and $\dpdv$
            Vector3f dpdu = new Vector3f(-phiMax * pHit.y, phiMax * pHit.x, 0);
            Vector3f dpdv = new Vector3f(0, 0, zMax - zMin);

            // Compute cylinder $\dndu$ and $\dndv$
            Vector3f d2Pduu = -phiMax * phiMax * new Vector3f(pHit.x, pHit.y, 0);
            Vector3f d2Pduv = new Vector3f(0, 0, 0), d2Pdvv = new Vector3f(0, 0, 0);
            Normal3f dndu, dndv;
            QuadricUtil.NormalDerivatives(dpdu, dpdv, d2Pduu, d2Pduv, d2Pdvv, out dndu, out dndv);

            // Compute error bounds for cylinder intersection
            Vector3f pError = gamma(3) * Abs(new Vector3f(pHit.x, pHit.y, 0));

            // Return _SurfaceInteraction_ for quadric intersection
            SurfaceInteraction made = MakeInteraction(pHit, pError, new Point2f(u, v), wo, dpdu, dpdv, dndu, dndv, time);
            made.shading.differentialsExact = true;
            return made;
        }

        protected override Vector3f ObjectPError(Point3f pObj) { return gamma(3) * Abs(new Vector3f(pObj.x, pObj.y, 0)); }

        protected override void SampleObject(Point2f u, out Point3f pObj, out Vector3f nObj, out Point2f uv)
        {
            Float z = Lerp(u[0], zMin, zMax);
            Float phi = u[1] * phiMax;
            // Compute cylinder sample position _pi_ and normal _n_ from $z$ and $\phi$
            pObj = new Point3f(radius * std.cos(phi), radius * std.sin(phi), z);
            // Reproject _pObj_ to cylinder surface
            Float hitRad = std.sqrt(Sqr(pObj.x) + Sqr(pObj.y));
            pObj.x *= radius / hitRad;
            pObj.y *= radius / hitRad;
            nObj = new Vector3f(pObj.x, pObj.y, 0);
            // Compute $(u,v)$ for cylinder sample
            uv = new Point2f(u[1], (pObj.z - zMin) / (zMax - zMin));
        }

        protected override Vector3f ObjectNormal(Point3f pObj) { return new Vector3f(pObj.x, pObj.y, 0); }

        // (not in pbrt-v4, "sms") The cylinder in render space where specular manifold sampling can solve a mirror on it exactly (analyticmirror.cs): a whole
        // turn under a similarity
        public bool AnalyticMirror(out AnalyticMirrorShape shape)
        {
            shape = default(AnalyticMirrorShape);
            if (phiMax < 2 * Pi || !xform.isUniform)
            {
                return false;
            }
            shape.cylinder = true;
            shape.center = renderFromObject.Apply(new Point3f(0, 0, 0));
            shape.axis = Normalize(renderFromObject.Apply(new Vector3f(0, 0, 1)));
            shape.radius = radius * xform.scale;
            shape.zLow = zMin * xform.scale;
            shape.zHigh = zMax * xform.scale;
            return true;
        }

        // Cylinder Public Methods
        public Cylinder(Transform renderFromObj, Transform objFromRender, bool reverseOrientation, Float radius,
                        Float zMin, Float zMax, Float phiMax, string sampling = "projected")
            : base(renderFromObj, objFromRender, reverseOrientation)
        {
            if (sampling != "projected" && sampling != "solidangle" && sampling != "area")
            {
                throw new ArgumentException("Cylinder: unknown \"sampling\" \"" + sampling + "\", expected \"projected\", \"solidangle\" or \"area\"");
            }
            this.solidAngleSampling = sampling != "area";
            this.projectedSampling = sampling == "projected";
            this.radius = radius;
            this.zMin = std.min(zMin, zMax);
            this.zMax = std.max(zMin, zMax);
            this.phiMax = QuadricUtil.SweepRadians(phiMax);
        }

        protected override void EvaluateDiced(double u, double v, out SdfVector p, out SdfVector n)
        {
            double phi = u * phiMax, c = Math.Cos(phi), s = Math.Sin(phi);
            p = new SdfVector(radius * c, radius * s, zMin + v * ((double)zMax - zMin));
            n = new SdfVector(c, s, 0);
        }

        protected override Bounds3f ObjectBounds()
        {
            Float xMin, xMax, yMin, yMax;
            QuadricUtil.SectorExtent(radius, radius, phiMax, out xMin, out xMax, out yMin, out yMax);
            return new Bounds3f(new Point3f(xMin, yMin, zMin), new Point3f(xMax, yMax, zMax));
        }

        public override DirectionCone NormalBounds()
        {
            // The normals (cos phi, sin phi, 0) of a sector of at most half a turn lie within phiMax / 2 of its middle
            if (phiMax > Pi)
                return DirectionCone.EntireSphere();
            Float half = phiMax / 2;
            return TransformNormalCone(new Vector3f(std.cos(half), std.sin(half), 0), std.cos(half) - 1e-5f);
        }

        public override string ToString()
        {
            return StringPrintf("[ Cylinder renderFromObject: %s objectFromRender: %s " +
                                        "reverseOrientation: %s " +
                                        "transformSwapsHandedness: %s radius: %f zMin: %f zMax: %f " +
                                        "phiMax: %f ]",
                                        renderFromObject, objectFromRender, reverseOrientation,
                                        transformSwapsHandedness, radius, zMin, zMax, phiMax);
        }

        public static Cylinder Create(Transform renderFromObject, Transform objectFromRender, bool reverseOrientation,
                                      ParameterDictionary parameters, FileLoc loc, Allocator alloc)
        {
            Float radius = parameters.GetOneFloat("radius", 1);
            Float zmin = parameters.GetOneFloat("zmin", -1);
            Float zmax = parameters.GetOneFloat("zmax", 1);
            Float thetamax = parameters.GetOneFloat("thetamax", 360);
            Float phimax = parameters.GetOneFloat("phimax", thetamax);
            return new Cylinder(renderFromObject, objectFromRender, reverseOrientation, radius, zmin, zmax, phimax,
                                parameters.GetOneString("sampling", "projected"));
        }

        // Cylinder Private Members
        Float radius, zMin, zMax, phiMax;
        bool solidAngleSampling, projectedSampling;
    }

    // TriangleIntersection Definition
    public unsafe struct TriangleIntersection
    {
        public TriangleIntersection(Float b0, Float b1, Float b2, Float t) { this.b0 = b0; this.b1 = b1; this.b2 = b2; this.t = t; }
        public override string ToString()
        {
            return pbrt.StringPrintf("[ TriangleIntersection b0: %f b1: %f b2: %f t: %f ]", b0, b1, b2, t);
        }

        public Float b0, b1, b2;
        public Float t;
    }

    // Triangle Definition
    public sealed unsafe class Triangle : Shape
    {
        // Triangle Public Methods
        public Triangle() { }
        public Triangle(int meshIndex, int triIndex) { this.meshIndex = meshIndex; this.triIndex = triIndex; }

        // STAT_PIXEL_RATIO("Intersections/Ray-Triangle intersection tests", nTriHits, nTriTests);
        [ThreadStatic] static long nTriHits, nTriTests;
        // STAT_MEMORY_COUNTER("Memory/Triangles", triangleBytes);
        [ThreadStatic] static long triangleBytes;
        static StatRegisterer STATS_REG = new StatRegisterer((StatsAccumulator accum) =>
        {
            accum.ReportRatio("Intersections/Ray-Triangle intersection tests", nTriHits, nTriTests);
            nTriHits = nTriTests = 0;
            accum.ReportMemoryCounter("Memory/Triangles", triangleBytes);
            triangleBytes = 0;
        });

        static List<TriangleMesh> allMeshes;
        const Float MinSphericalSampleArea = 3e-4f;
        const Float MaxSphericalSampleArea = 6.22f;

        // The area of the triangle at its first key (the area of the triangle when it does not deform)
        public override Float Area()
        {
            // Get triangle vertices in _p0_, _p1_, and _p2_
            TriangleMesh mesh = GetMesh();
            int v0 = mesh.vertexIndices[3 * triIndex], v1 = mesh.vertexIndices[3 * triIndex + 1],
                v2 = mesh.vertexIndices[3 * triIndex + 2];
            Point3f p0 = mesh.p[v0], p1 = mesh.p[v1], p2 = mesh.p[v2];
            return 0.5f * pbrt.Length(pbrt.Cross(p1 - p0, p2 - p0));
        }

        // (not in pbrt-v4) The area of a deforming triangle at a time
        public override Float Area(Float time)
        {
            TriangleMesh mesh = GetMesh();
            if (!mesh.Deforms)
                return Area();
            int v0 = mesh.vertexIndices[3 * triIndex], v1 = mesh.vertexIndices[3 * triIndex + 1],
                v2 = mesh.vertexIndices[3 * triIndex + 2];
            mesh.Points(v0, v1, v2, time, out Point3f p0, out Point3f p1, out Point3f p2);
            return 0.5f * pbrt.Length(pbrt.Cross(p1 - p0, p2 - p0));
        }

        // (not in pbrt-v4) The mean of the area over the keys of a deforming triangle (what the power of a light on it is measured with)
        public Float MeanArea()
        {
            TriangleMesh mesh = GetMesh();
            if (!mesh.Deforms)
                return Area();
            if (mesh.velocity != null)
                return (Area(mesh.shutterOpen) + Area(0.5f * (mesh.shutterOpen + mesh.shutterClose)) + Area(mesh.shutterClose)) / 3;
            Float sum = 0;
            for (int k = 0; k < mesh.motionTimes.Length; ++k)
                sum += Area(mesh.motionTimes[k]);
            return sum / mesh.motionTimes.Length;
        }

        public bool Deforms()
        {
            return GetMesh().Deforms;
        }

        public override int PolygonCorners(Point3f[] corners)
        {
            TriangleMesh mesh = GetMesh();
            if (mesh.Deforms)
            {
                return 0;
            }
            corners[0] = mesh.p[mesh.vertexIndices[3 * triIndex]];
            corners[1] = mesh.p[mesh.vertexIndices[3 * triIndex + 1]];
            corners[2] = mesh.p[mesh.vertexIndices[3 * triIndex + 2]];
            return 3;
        }

        public Float SolidAngle(Point3f p, Float time)
        {
            // Get triangle vertices in _p0_, _p1_, and _p2_
            TriangleMesh mesh = GetMesh();
            int v0 = mesh.vertexIndices[3 * triIndex], v1 = mesh.vertexIndices[3 * triIndex + 1],
                v2 = mesh.vertexIndices[3 * triIndex + 2];
            mesh.Points(v0, v1, v2, time, out Point3f p0, out Point3f p1, out Point3f p2);
            return pbrt.SphericalTriangleArea(pbrt.Normalize(p0 - p), pbrt.Normalize(p1 - p),
                                                 pbrt.Normalize(p2 - p));
        }
        static readonly object allMeshesLock = new object();

        public static SurfaceInteraction InteractionFromIntersection(TriangleMesh mesh, int triIndex,
                                                                     TriangleIntersection ti, Float time, Vector3f wo)
        {
            int v0 = mesh.vertexIndices[3 * triIndex], v1 = mesh.vertexIndices[3 * triIndex + 1],
                v2 = mesh.vertexIndices[3 * triIndex + 2];
            Point3f p0, p1, p2;
            mesh.Points(v0, v1, v2, time, out p0, out p1, out p2);
            // Compute triangle partial derivatives
            // Compute deltas and matrix determinant for triangle partial derivatives
            // Get triangle texture coordinates in _uv_ array
            pstd.array3<Point2f> uv = mesh.uv != null
                                          ? new pstd.array3<Point2f>(mesh.uv[v0], mesh.uv[v1], mesh.uv[v2])
                                          : new pstd.array3<Point2f>(new Point2f(0, 0), new Point2f(1, 0), new Point2f(1, 1));
            Vector2f duv02 = uv[0] - uv[2], duv12 = uv[1] - uv[2];
            Vector3f dp02 = p0 - p2, dp12 = p1 - p2;
            Float determinant = pbrt.DifferenceOfProducts(duv02[0], duv12[1], duv02[1], duv12[0]);

            Vector3f dpdu = default, dpdv = default;
            bool degenerateUV = std.abs(determinant) < 1e-9f;
            if (!degenerateUV)
            {
                // Compute triangle $\dpdu$ and $\dpdv$ via matrix inversion
                Float invdet = 1 / determinant;
                dpdu = pbrt.DifferenceOfProducts(duv12[1], dp02, duv02[1], dp12) * invdet;
                dpdv = pbrt.DifferenceOfProducts(duv02[0], dp12, duv12[0], dp02) * invdet;
            }
            // Handle degenerate triangle $(u,v)$ parameterization or partial derivatives
            if (degenerateUV || pbrt.LengthSquared(pbrt.Cross(dpdu, dpdv)) == 0)
            {
                Vector3f ng = pbrt.Cross(p2 - p0, p1 - p0);
                if (pbrt.LengthSquared(ng) == 0)
                {
                    // Vector3<double> fallback
                    double ax = (double)(p2.x - p0.x), ay = (double)(p2.y - p0.y), az = (double)(p2.z - p0.z);
                    double bx = (double)(p1.x - p0.x), by = (double)(p1.y - p0.y), bz = (double)(p1.z - p0.z);
                    ng = new Vector3f((Float)(ay * bz - az * by), (Float)(az * bx - ax * bz), (Float)(ax * by - ay * bx));
                    pbrt.CHECK_NE(pbrt.LengthSquared(ng), 0);
                }
                Vector3f a, b;
                pbrt.CoordinateSystem(pbrt.Normalize(ng), &a, &b);
                dpdu = a;
                dpdv = b;
            }

            // Interpolate $(u,v)$ parametric coordinates and hit point
            Point3f pHit = ti.b0 * p0 + ti.b1 * p1 + ti.b2 * p2;
            Point2f uvHit = ti.b0 * uv[0] + ti.b1 * uv[1] + ti.b2 * uv[2];

            // Return _SurfaceInteraction_ for triangle hit
            bool flipNormal = mesh.reverseOrientation ^ mesh.transformSwapsHandedness;
            // Compute error bounds _pError_ for triangle intersection
            Point3f pAbsSum = pbrt.Abs(ti.b0 * p0) + pbrt.Abs(ti.b1 * p1) + pbrt.Abs(ti.b2 * p2);
            Vector3f pError = pbrt.gamma(7) * (Vector3f)pAbsSum;
            SurfaceInteraction isect = new SurfaceInteraction(new Point3fi(pHit, pError), uvHit, wo, dpdu, dpdv,
                                                              new Normal3f(), new Normal3f(), time, flipNormal);
            // Compute norm of triangle...
            isect.faceIndex = mesh.faceIndices != null ? mesh.faceIndices[triIndex] : 0;
            // (not in pbrt-v4) The edges of the triangle, for the wireframe texture
            isect.edgeKind = 1;
            isect.edgeCoordinates = new Point2f(ti.b1, ti.b2);
            isect.edgeU = p1 - p0;
            isect.edgeV = p2 - p0;
            if (mesh.uvChannels != null)
            {
                // (not in pbrt-v4) Where the hit is, for the texture coordinate sets after the first
                isect.uvTriangleMesh = mesh;
                isect.uvPrimitive = triIndex;
                isect.uvParameter = new Point2f(ti.b0, ti.b1);
            }

            // Set final surface normal and shading geometry for triangle
            // Override surface normal in _isect_ for triangle
            isect.n = isect.shading.n = (Normal3f)pbrt.Normalize(pbrt.Cross(dp02, dp12));
            // (a flat triangle: its normal has no derivative)
            isect.shading.differentialsExact = true;
            if (mesh.reverseOrientation ^ mesh.transformSwapsHandedness)
                isect.n = isect.shading.n = -isect.n;

            if (mesh.n != null || mesh.s != null)
            {
                // (not in pbrt-v4) The normals and tangents of the vertices at the time of the ray (the same at every time unless
                // the mesh gives them at every key)
                Normal3f n0 = default, n1 = default, n2 = default;
                if (mesh.n != null)
                    mesh.Normals(v0, v1, v2, time, out n0, out n1, out n2);
                Vector3f s0 = default, s1 = default, s2 = default;
                if (mesh.s != null)
                    mesh.Tangents(v0, v1, v2, time, out s0, out s1, out s2);

                // Initialize _Triangle_ shading geometry
                // Compute shading normal _ns_ for triangle
                Normal3f ns;
                Float interpolatedLength = 0;
                if (mesh.n != null)
                {
                    ns = ti.b0 * n0 + ti.b1 * n1 + ti.b2 * n2;
                    interpolatedLength = pbrt.Length(ns);
                    ns = pbrt.LengthSquared(ns) > 0 ? pbrt.Normalize(ns) : isect.n;
                }
                else
                    ns = isect.n;

                // Compute shading tangent _ss_ for triangle
                Vector3f ss;
                if (mesh.s != null)
                {
                    ss = ti.b0 * s0 + ti.b1 * s1 + ti.b2 * s2;
                    if (pbrt.LengthSquared(ss) == 0)
                        ss = isect.dpdu;
                }
                else
                    ss = isect.dpdu;

                // Compute shading bitangent _ts_ for triangle and adjust _ss_
                Vector3f ts = pbrt.Cross(ns, ss);
                if (pbrt.LengthSquared(ts) > 0)
                    ss = pbrt.Cross(ts, ns);
                else
                {
                    Vector3f a, b;
                    pbrt.CoordinateSystem(ns, &a, &b);
                    ss = a;
                    ts = b;
                }

                // Compute $\dndu$ and $\dndv$ for triangle shading geometry
                Normal3f dndu, dndv;
                if (mesh.n != null)
                {
                    // Compute deltas for triangle partial derivatives of normal
                    Vector2f duv02b = uv[0] - uv[2];
                    Vector2f duv12b = uv[1] - uv[2];
                    Normal3f dn1 = n0 - n2;
                    Normal3f dn2 = n1 - n2;

                    Float determinantb = pbrt.DifferenceOfProducts(duv02b[0], duv12b[1], duv02b[1], duv12b[0]);
                    bool degenerateUVb = std.abs(determinantb) < 1e-9;
                    if (degenerateUVb)
                    {
                        // We can still compute dndu and dndv, with respect to the
                        // same arbitrary coordinate system we use to compute dpdu
                        // and dpdv when this happens. It's important to do this
                        // (rather than giving up) so that ray differentials for
                        // rays reflected from triangles with degenerate
                        // parameterizations are still reasonable.
                        Vector3f dn = pbrt.Cross((Vector3f)(n2 - n0),
                                                    (Vector3f)(n1 - n0));

                        if (pbrt.LengthSquared(dn) == 0)
                            dndu = dndv = new Normal3f(0, 0, 0);
                        else
                        {
                            Vector3f dnu, dnv;
                            pbrt.CoordinateSystem(dn, &dnu, &dnv);
                            dndu = (Normal3f)dnu;
                            dndv = (Normal3f)dnv;
                        }
                    }
                    else
                    {
                        Float invDet = 1 / determinantb;
                        dndu = pbrt.DifferenceOfProducts(duv12b[1], dn1, duv02b[1], dn2) * invDet;
                        dndv = pbrt.DifferenceOfProducts(duv02b[0], dn2, duv12b[0], dn1) * invDet;
                    }
                }
                else
                    dndu = dndv = new Normal3f(0, 0, 0);

                isect.SetShadingGeometry(ns, ss, ts, dndu, dndv, true);
                isect.shading.interpolatedNormalLength = interpolatedLength;
                // (with a degenerate parameterization dndu and dndv are arbitrary, see above)
                isect.shading.differentialsExact = mesh.n == null || !degenerateUV;
            }

            return isect;
        }

        public override pstd.optional<ShapeSample> Sample(Point2f u)
        {
            return SampleAt(u, -Infinity);
        }

        // (not in pbrt-v4) A point on a deforming triangle at a time, with the density by area at that time
        public override pstd.optional<ShapeSample> Sample(Point2f u, Float time)
        {
            pstd.optional<ShapeSample> ss = SampleAt(u, time);
            if (ss)
                ss.Ref().intr.time = time;
            return ss;
        }

        private pstd.optional<ShapeSample> SampleAt(Point2f u, Float time)
        {
            // Get triangle vertices in _p0_, _p1_, and _p2_
            TriangleMesh mesh = GetMesh();
            int v0 = mesh.vertexIndices[3 * triIndex], v1 = mesh.vertexIndices[3 * triIndex + 1],
                v2 = mesh.vertexIndices[3 * triIndex + 2];
            Point3f p0, p1, p2;
            mesh.Points(v0, v1, v2, time, out p0, out p1, out p2);

            // Sample point on triangle uniformly by area
            pstd.array3<Float> b = pbrt.SampleUniformTriangle(u);
            Point3f p = b[0] * p0 + b[1] * p1 + b[2] * p2;

            // Compute surface normal for sampled point on triangle
            Normal3f n = pbrt.Normalize((Normal3f)pbrt.Cross(p1 - p0, p2 - p0));
            if (mesh.n != null)
            {
                mesh.Normals(v0, v1, v2, time, out Normal3f n0, out Normal3f n1, out Normal3f n2);
                Normal3f ns = b[0] * n0 + b[1] * n1 + (1 - b[0] - b[1]) * n2;
                n = pbrt.FaceForward(n, ns);
            }
            else if (mesh.reverseOrientation ^ mesh.transformSwapsHandedness)
                n *= -1;

            // Compute $(u,v)$ for sampled point on triangle
            // Get triangle texture coordinates in _uv_ array
            pstd.array3<Point2f> uv = mesh.uv != null
                                          ? new pstd.array3<Point2f>(mesh.uv[v0], mesh.uv[v1], mesh.uv[v2])
                                          : new pstd.array3<Point2f>(new Point2f(0, 0), new Point2f(1, 0), new Point2f(1, 1));
            Point2f uvSample = b[0] * uv[0] + b[1] * uv[1] + b[2] * uv[2];

            // Compute error bounds _pError_ for sampled point on triangle
            Point3f pAbsSum = pbrt.Abs(b[0] * p0) + pbrt.Abs(b[1] * p1) + pbrt.Abs((1 - b[0] - b[1]) * p2);
            Vector3f pError = (Vector3f)(pbrt.gamma(6) * pAbsSum);

            return new ShapeSample(new Interaction(new Point3fi(p, pError), n, uvSample), 1 / Area(time));
        }

        public override pstd.optional<ShapeSample> Sample(ShapeSampleContext ctx, Point2f u)
        {
            // Get triangle vertices in _p0_, _p1_, and _p2_
            TriangleMesh mesh = GetMesh();
            int v0 = mesh.vertexIndices[3 * triIndex], v1 = mesh.vertexIndices[3 * triIndex + 1],
                v2 = mesh.vertexIndices[3 * triIndex + 2];
            Point3f p0, p1, p2;
            mesh.Points(v0, v1, v2, ctx.time, out p0, out p1, out p2);

            // Use uniform area sampling for numerically unstable cases
            Float solidAngle = SolidAngle(ctx.p(), ctx.time);
            if (solidAngle < MinSphericalSampleArea || solidAngle > MaxSphericalSampleArea)
            {
                // Sample shape by area and compute incident direction _wi_
                pstd.optional<ShapeSample> ss = SampleAt(u, ctx.time);
                pbrt.DCHECK(ss);
                ss.Ref().intr.time = ctx.time;
                Vector3f wi = ss.value().intr.p() - ctx.p();
                if (pbrt.LengthSquared(wi) == 0)
                    return default;
                wi = pbrt.Normalize(wi);

                // Convert area sampling PDF in _ss_ to solid angle measure
                ss.Ref().pdf /= pbrt.AbsDot(ss.value().intr.n, -wi) / pbrt.DistanceSquared(ctx.p(), ss.value().intr.p());
                if (pbrt.IsInf(ss.value().pdf))
                    return default;

                return ss;
            }

            // Sample spherical triangle from reference point
            // Apply warp product sampling for cosine factor at reference point
            Float pdf = 1;
            if (ctx.ns != new Normal3f(0, 0, 0))
            {
                // Compute $\cos\theta$-based weights _w_ at sample domain corners
                Point3f rp = ctx.p();
                Vector3f wi0 = pbrt.Normalize(p0 - rp), wi1 = pbrt.Normalize(p1 - rp),
                         wi2 = pbrt.Normalize(p2 - rp);
                Float w0 = std.max<Float>(0.01f, pbrt.AbsDot(ctx.ns, wi1));
                Float w1 = std.max<Float>(0.01f, pbrt.AbsDot(ctx.ns, wi1));
                Float w2 = std.max<Float>(0.01f, pbrt.AbsDot(ctx.ns, wi0));
                Float w3 = std.max<Float>(0.01f, pbrt.AbsDot(ctx.ns, wi2));
                u = pbrt.SampleBilinear(u, w0, w1, w2, w3);
                pbrt.DCHECK(u[0] >= 0 && u[0] < 1 && u[1] >= 0 && u[1] < 1);
                pdf = pbrt.BilinearPDF(u, w0, w1, w2, w3);
            }

            Float triPDF;
            pstd.array3<Float> b = pbrt.SampleSphericalTriangle(new pstd.array3<Point3f>(p0, p1, p2), ctx.p(), u,
                                                                   &triPDF);
            if (triPDF == 0)
                return default;
            pdf *= triPDF;

            // Compute error bounds _pError_ for sampled point on triangle
            Point3f pAbsSum = pbrt.Abs(b[0] * p0) + pbrt.Abs(b[1] * p1) + pbrt.Abs((1 - b[0] - b[1]) * p2);
            Vector3f pError = (Vector3f)(pbrt.gamma(6) * pAbsSum);

            // Return _ShapeSample_ for solid angle sampled point on triangle
            Point3f p = b[0] * p0 + b[1] * p1 + b[2] * p2;
            // Compute surface normal for sampled point on triangle
            Normal3f n = pbrt.Normalize((Normal3f)pbrt.Cross(p1 - p0, p2 - p0));
            if (mesh.n != null)
            {
                mesh.Normals(v0, v1, v2, ctx.time, out Normal3f n0, out Normal3f n1, out Normal3f n2);
                Normal3f ns = b[0] * n0 + b[1] * n1 + (1 - b[0] - b[1]) * n2;
                n = pbrt.FaceForward(n, ns);
            }
            else if (mesh.reverseOrientation ^ mesh.transformSwapsHandedness)
                n *= -1;

            // Compute $(u,v)$ for sampled point on triangle
            // Get triangle texture coordinates in _uv_ array
            pstd.array3<Point2f> uv = mesh.uv != null
                                          ? new pstd.array3<Point2f>(mesh.uv[v0], mesh.uv[v1], mesh.uv[v2])
                                          : new pstd.array3<Point2f>(new Point2f(0, 0), new Point2f(1, 0), new Point2f(1, 1));
            Point2f uvSample = b[0] * uv[0] + b[1] * uv[1] + b[2] * uv[2];

            return new ShapeSample(new Interaction(new Point3fi(p, pError), n, ctx.time, uvSample), pdf);
        }

        public static void Init(Allocator alloc)
        {
            allMeshes = new List<TriangleMesh>();
        }

        public static pstd.vector<Shape> CreateTriangles(TriangleMesh mesh, Allocator alloc)
        {
            int meshIndex;
            lock (allMeshesLock)
            {
                pbrt.CHECK_LT(allMeshes.Count, 1 << 30);
                meshIndex = allMeshes.Count;
                allMeshes.Add(mesh);
            }

            pstd.vector<Shape> tris = new pstd.vector<Shape>((ulong)mesh.nTriangles);
            for (int i = 0; i < mesh.nTriangles; ++i)
                tris[i] = new Triangle(meshIndex, i);

            triangleBytes += mesh.nTriangles * 16;  // sizeof(Triangle) in pbrt-v4
            return tris;
        }

        public override Bounds3f Bounds()
        {
            // Get triangle vertices in _p0_, _p1_, and _p2_
            TriangleMesh mesh = GetMesh();
            int v0 = mesh.vertexIndices[3 * triIndex], v1 = mesh.vertexIndices[3 * triIndex + 1],
                v2 = mesh.vertexIndices[3 * triIndex + 2];
            Point3f p0 = mesh.p[v0], p1 = mesh.p[v1], p2 = mesh.p[v2];
            Bounds3f bounds = pbrt.Union(new Bounds3f(p0, p1), p2);
            if (mesh.motionP != null)
            {
                // (not in pbrt-v4) A deforming triangle: its vertices move on straight lines between the keys, so the box of
                // the vertices at all the keys holds the triangle at every time
                for (int k = 1; k < mesh.motionP.Length; ++k)
                {
                    Point3f[] pk = mesh.motionP[k];
                    bounds = pbrt.Union(pbrt.Union(pbrt.Union(bounds, pk[v0]), pk[v1]), pk[v2]);
                }
            }
            else if (mesh.velocity != null)
            {
                // (not in pbrt-v4) By velocities: every vertex moves on a parabola, so the box of its positions at the ends of the
                // shutter and at the extreme of each of the axes holds the triangle at every time
                bounds = VelocityBounds(mesh, v0, new Bounds3f(mesh.VelocityPoint(v0, mesh.shutterOpen)));
                bounds = VelocityBounds(mesh, v1, bounds);
                bounds = VelocityBounds(mesh, v2, bounds);
            }
            return bounds;
        }

        public override DirectionCone NormalBounds()
        {
            // Get triangle vertices in _p0_, _p1_, and _p2_
            TriangleMesh mesh = GetMesh();
            int v0 = mesh.vertexIndices[3 * triIndex], v1 = mesh.vertexIndices[3 * triIndex + 1],
                v2 = mesh.vertexIndices[3 * triIndex + 2];
            Point3f p0 = mesh.p[v0], p1 = mesh.p[v1], p2 = mesh.p[v2];

            Normal3f n = pbrt.Normalize((Normal3f)pbrt.Cross(p1 - p0, p2 - p0));
            // Ensure correct orientation of geometric normal for normal bounds
            if (mesh.n != null)
            {
                Normal3f ns = mesh.n[v0] + mesh.n[v1] + mesh.n[v2];
                n = pbrt.FaceForward(n, ns);
            }
            else if (mesh.reverseOrientation ^ mesh.transformSwapsHandedness)
                n *= -1;

            if (mesh.motionP != null)
                return DeformingNormalBounds(mesh, v0, v1, v2, n);
            if (mesh.velocity != null)
                return VelocityNormalBounds(mesh, v0, v1, v2, n);
            return new DirectionCone((Vector3f)n);
        }

        private static Bounds3f VelocityBounds(TriangleMesh mesh, int v, Bounds3f bounds)
        {
            bounds = pbrt.Union(bounds, mesh.VelocityPoint(v, mesh.shutterOpen));
            bounds = pbrt.Union(bounds, mesh.VelocityPoint(v, mesh.shutterClose));
            if (mesh.acceleration != null)
            {
                // the extreme of an axis: the time at which that component of the velocity at the time is zero
                Vector3f velocity = mesh.velocity[v], acceleration = mesh.acceleration[v];
                for (int axis = 0; axis < 3; ++axis)
                {
                    if (acceleration[axis] == 0)
                        continue;
                    Float time = mesh.velocityTime - velocity[axis] / acceleration[axis];
                    if (time > mesh.shutterOpen && time < mesh.shutterClose)
                        bounds = pbrt.Union(bounds, mesh.VelocityPoint(v, time));
                }
            }
            return bounds;
        }

        // (not in pbrt-v4) A cone around the normal of a deforming triangle at every time. Between two keys the vertices move on
        // straight lines, so the (unnormalized) normal cross(p1 - p0, p2 - p0) is a quadratic function of the time: a Bezier curve
        // whose control points are the normals at the two keys and q1 = n(0) + (cross(a, d) + cross(b, c)) / 2, for p1 - p0 = a + t b
        // and p2 - p0 = c + t d. The curve is inside the convex hull of its control points, so a cone around the control points
        // (when they are all within a quarter of the sphere of its axis) holds the normal at every time. The sign is that of the
        // first key's orientation (flipped for the control points that point away from it, so a fold over of the triangle gives the
        // entire sphere).
        private DirectionCone DeformingNormalBounds(TriangleMesh mesh, int v0, int v1, int v2, Normal3f n)
        {
            int keys = mesh.motionP.Length;
            Vector3f[] controls = new Vector3f[2 * (keys - 1) + 1];
            Float sign = 1;
            {
                // (the orientation of the first key: the geometric normal that was made to point as the shading normal or as the flip says)
                Vector3f g0 = pbrt.Cross(mesh.p[v1] - mesh.p[v0], mesh.p[v2] - mesh.p[v0]);
                if (pbrt.Dot(g0, (Vector3f)n) < 0)
                    sign = -1;
            }
            int count = 0;
            for (int k = 0; k + 1 < keys; ++k)
            {
                Vector3f a = mesh.motionP[k][v1] - mesh.motionP[k][v0];
                Vector3f c = mesh.motionP[k][v2] - mesh.motionP[k][v0];
                Vector3f b = (mesh.motionP[k + 1][v1] - mesh.motionP[k + 1][v0]) - a;
                Vector3f d = (mesh.motionP[k + 1][v2] - mesh.motionP[k + 1][v0]) - c;
                Vector3f q0 = pbrt.Cross(a, c);
                Vector3f q1 = q0 + (pbrt.Cross(a, d) + pbrt.Cross(b, c)) * 0.5f;
                Vector3f q2 = pbrt.Cross(a + b, c + d);
                if (k == 0)
                    controls[count++] = q0 * sign;
                controls[count++] = q1 * sign;
                controls[count++] = q2 * sign;
            }
            return ConeOfControls(controls, count);
        }

        // (not in pbrt-v4) A cone around the normals of a triangle that moves by velocities. Each edge from the first vertex is a
        // quadratic function of the time (u from 0 at the opening of the shutter to 1 at its closing), so the unnormalized normal is a
        // polynomial of the fourth degree whose Bezier control points give the cone, as for the keys.
        private DirectionCone VelocityNormalBounds(TriangleMesh mesh, int v0, int v1, int v2, Normal3f n)
        {
            Float width = mesh.shutterClose - mesh.shutterOpen;
            Float s0 = mesh.shutterOpen - mesh.velocityTime;
            Vector3f[] edge0 = new Vector3f[3], edge1 = new Vector3f[3];
            for (int e = 0; e < 2; ++e)
            {
                int v = e == 0 ? v1 : v2;
                Vector3f[] coefficients = e == 0 ? edge0 : edge1;
                Vector3f dp = mesh.p[v] - mesh.p[v0];
                Vector3f dv = mesh.velocity[v] - mesh.velocity[v0];
                Vector3f da = mesh.acceleration != null ? mesh.acceleration[v] - mesh.acceleration[v0] : new Vector3f(0, 0, 0);
                coefficients[0] = dp + s0 * dv + (0.5f * s0 * s0) * da;
                coefficients[1] = width * dv + (s0 * width) * da;
                coefficients[2] = (0.5f * width * width) * da;
            }
            Vector3f[] k = new Vector3f[5];
            for (int i = 0; i < 5; ++i)
                k[i] = new Vector3f(0, 0, 0);
            for (int i = 0; i < 3; ++i)
                for (int j = 0; j < 3; ++j)
                    k[i + j] = k[i + j] + pbrt.Cross(edge0[i], edge1[j]);

            // the Bernstein form: b_i = sum over j <= i of C(i, j) / C(4, j) k_j
            Float[,] binomial = { { 1, 0, 0, 0, 0 }, { 1, 1, 0, 0, 0 }, { 1, 2, 1, 0, 0 }, { 1, 3, 3, 1, 0 }, { 1, 4, 6, 4, 1 } };
            Float sign = 1;
            if (pbrt.Dot(pbrt.Cross(mesh.p[v1] - mesh.p[v0], mesh.p[v2] - mesh.p[v0]), (Vector3f)n) < 0)
                sign = -1;
            Vector3f[] controls = new Vector3f[5];
            for (int i = 0; i < 5; ++i)
            {
                Vector3f b = new Vector3f(0, 0, 0);
                for (int j = 0; j <= i; ++j)
                    b = b + (binomial[i, j] / binomial[4, j]) * k[j];
                controls[i] = b * sign;
            }
            return ConeOfControls(controls, 5);
        }

        // A cone around the control points of a Bezier curve of normals, so around the normal at every parameter: it is within the
        // convex hull of the points, and the hull is within the cone around their directions while those are all within a quarter of
        // the sphere of their mean; otherwise the entire sphere
        private static DirectionCone ConeOfControls(Vector3f[] controls, int count)
        {
            Vector3f axis = new Vector3f(0, 0, 0);
            for (int i = 0; i < count; ++i)
            {
                Float length = pbrt.Length(controls[i]);
                if (!(length > 0))
                    return DirectionCone.EntireSphere();
                controls[i] = controls[i] / length;
                axis += controls[i];
            }
            if (!(pbrt.Length(axis) > 0))
                return DirectionCone.EntireSphere();
            axis = pbrt.Normalize(axis);
            Float cosTheta = 1;
            for (int i = 0; i < count; ++i)
                cosTheta = std.min(cosTheta, pbrt.Dot(axis, controls[i]));
            if (!(cosTheta > 0))
                return DirectionCone.EntireSphere();
            // (a little room for the rounding)
            return new DirectionCone(axis, std.max<Float>(-1, cosTheta - 1e-4f));
        }

        public override pstd.optional<ShapeIntersection> Intersect(Ray ray, Float tMax = Infinity)
        {
            ++nTriTests;
            // Get triangle vertices in _p0_, _p1_, and _p2_
            TriangleMesh mesh = GetMesh();
            int v0 = mesh.vertexIndices[3 * triIndex], v1 = mesh.vertexIndices[3 * triIndex + 1],
                v2 = mesh.vertexIndices[3 * triIndex + 2];
            Point3f p0, p1, p2;
            mesh.Points(v0, v1, v2, ray.time, out p0, out p1, out p2);

            pstd.optional<TriangleIntersection> triIsect = pbrt.IntersectTriangle(ray, tMax, p0, p1, p2);
            if (!triIsect)
                return default;
            SurfaceInteraction intr = InteractionFromIntersection(mesh, triIndex, triIsect.value(), ray.time, -ray.d);
            ++nTriHits;
            return new ShapeIntersection(intr, triIsect.value().t);
        }

        // (not in pbrt-v4) The test of Intersect without the SurfaceInteraction (built by ResolveDeferred)
        public bool IntersectDeferred(in Ray ray, Float tMax, out TriangleIntersection hit)
        {
            ++nTriTests;
            TriangleMesh mesh = GetMesh();
            int v0 = mesh.vertexIndices[3 * triIndex], v1 = mesh.vertexIndices[3 * triIndex + 1],
                v2 = mesh.vertexIndices[3 * triIndex + 2];
            Point3f p0, p1, p2;
            mesh.Points(v0, v1, v2, ray.time, out p0, out p1, out p2);
            pstd.optional<TriangleIntersection> triIsect = pbrt.IntersectTriangle(ray, tMax, p0, p1, p2);
            if (!triIsect)
            {
                hit = default;
                return false;
            }
            ++nTriHits;
            hit = triIsect.value();
            return true;
        }

        public ShapeIntersection ResolveDeferred(in Ray ray, TriangleIntersection hit)
        {
            SurfaceInteraction intr = InteractionFromIntersection(GetMesh(), triIndex, hit, ray.time, -ray.d);
            return new ShapeIntersection(intr, hit.t);
        }

        public override bool IntersectP(Ray ray, Float tMax = Infinity)
        {
            ++nTriTests;
            // Get triangle vertices in _p0_, _p1_, and _p2_
            TriangleMesh mesh = GetMesh();
            int v0 = mesh.vertexIndices[3 * triIndex], v1 = mesh.vertexIndices[3 * triIndex + 1],
                v2 = mesh.vertexIndices[3 * triIndex + 2];
            Point3f p0, p1, p2;
            mesh.Points(v0, v1, v2, ray.time, out p0, out p1, out p2);

            pstd.optional<TriangleIntersection> isect = pbrt.IntersectTriangle(ray, tMax, p0, p1, p2);
            if (isect)
            {
                ++nTriHits;
                return true;
            }
            else
                return false;
        }

        public override string ToString()
        {
            TriangleMesh mesh = GetMesh();
            int v0 = mesh.vertexIndices[3 * triIndex], v1 = mesh.vertexIndices[3 * triIndex + 1],
                v2 = mesh.vertexIndices[3 * triIndex + 2];
            Point3f p0 = mesh.p[v0];
            Point3f p1 = mesh.p[v1];
            Point3f p2 = mesh.p[v2];
            return pbrt.StringPrintf("[ Triangle meshIndex: %d triIndex: %d -> p [ %s %s %s ] ]", meshIndex,
                                        triIndex, p0, p1, p2);
        }

        public override Float PDF(Interaction intr) { return 1 / Area(intr.time); }

        public static TriangleMesh CreateMesh(Transform renderFromObject, bool reverseOrientation,
                                              ParameterDictionary parameters, FileLoc loc, Allocator alloc)
        {
            List<int> vi = parameters.GetIntArray("indices");
            List<Point3f> P = parameters.GetPoint3fArray("P");
            List<Point2f> uvs = parameters.GetPoint2fArray("uv");

            if (vi.Count == 0)
            {
                if (P.Count == 3)
                    vi = new List<int> { 0, 1, 2 };
                else
                {
                    pbrt.Error(loc, "Vertex indices \"indices\" must be provided with " +
                                       "triangle mesh.");
                    return null;
                }
            }
            else if ((vi.Count % 3) != 0)
            {
                pbrt.Error(loc, pbrt.StringPrintf("Number of vertex indices %d not a multiple of 3. Discarding %d " +
                                                        "excess.", vi.Count, vi.Count % 3));
                while ((vi.Count % 3) != 0)
                    vi.RemoveAt(vi.Count - 1);
            }

            if (P.Count == 0)
            {
                pbrt.Error(loc, "Vertex positions \"P\" must be provided with triangle mesh.");
                return null;
            }

            if (uvs.Count != 0 && uvs.Count != P.Count)
            {
                pbrt.Error(loc, "Number of \"uv\"s for triangle mesh must match \"P\"s. " +
                                   "Discarding uvs.");
                uvs = new List<Point2f>();
            }

            List<Vector3f> S = parameters.GetVector3fArray("S");
            if (S.Count != 0 && S.Count != P.Count)
            {
                pbrt.Error(loc, "Number of \"S\"s for triangle mesh must match \"P\"s. " +
                                   "Discarding \"S\"s.");
                S = new List<Vector3f>();
            }
            List<Normal3f> N = parameters.GetNormal3fArray("N");
            if (N.Count != 0 && N.Count != P.Count)
            {
                pbrt.Error(loc, "Number of \"N\"s for triangle mesh must match \"P\"s. " +
                                   "Discarding \"N\"s.");
                N = new List<Normal3f>();
            }

            for (int i = 0; i < vi.Count; ++i)
                if (vi[i] >= P.Count)
                {
                    pbrt.Error(loc, pbrt.StringPrintf("trianglemesh has out of-bounds vertex index %d (%d \"P\" " +
                                                            "values were given. Discarding this mesh.",
                                                            vi[i], P.Count));
                    return null;
                }

            List<int> faceIndices = parameters.GetIntArray("faceIndices");
            if (faceIndices.Count != 0 && faceIndices.Count != vi.Count / 3)
            {
                pbrt.Error(loc, pbrt.StringPrintf("Number of face indices %d does not match number of triangles %d. " +
                                                        "Discarding face indices.", faceIndices.Count, vi.Count / 3));
                faceIndices = new List<int>();
            }

            TriangleMesh mesh = new TriangleMesh(renderFromObject, reverseOrientation, new pstd.vector<int>(vi),
                                                 new pstd.vector<Point3f>(P), new pstd.vector<Vector3f>(S),
                                                 new pstd.vector<Normal3f>(N), new pstd.vector<Point2f>(uvs),
                                                 new pstd.vector<int>(faceIndices), alloc);
            mesh.uvChannels = UVChannels.Create(parameters, P.Count, "triangle mesh", loc);

            // (not in pbrt-v4) Deformation and velocity motion blur
            VertexMotion motion = VertexMotion.Read(parameters, mesh.p, renderFromObject, "triangle mesh", loc,
                                                    (int k) => { List<Point3f> Pk = parameters.GetPoint3fArray("P" + k); return Pk.Count == 0 ? null : Pk.ToArray(); });
            if (motion != null)
                ApplyMotion(mesh, motion, parameters, renderFromObject, reverseOrientation, loc);
            return mesh;
        }

        // (not in pbrt-v4) The motion of the vertices of a triangle mesh: by keys with the shading normals "N1", "N2", ... and tangents
        // "S1", "S2", ... at the later keys (all of them, or the normals and tangents stay as they are at every time), or by velocities
        // (the shading normals do not deform)
        public static void ApplyMotion(TriangleMesh mesh, VertexMotion motion, ParameterDictionary parameters, Transform renderFromObject,
                                       bool reverseOrientation, FileLoc loc)
        {
            mesh.motionP = motion.keys;
            mesh.motionTimes = motion.times;
            mesh.velocity = motion.velocity;
            mesh.acceleration = motion.acceleration;
            mesh.velocityTime = motion.velocityTime;
            mesh.shutterOpen = motion.shutterOpen;
            mesh.shutterClose = motion.shutterClose;
            if (motion.velocity != null)
            {
                if (mesh.n != null)
                    pbrt.Warning(loc, "A triangle mesh with \"N\" and \"V\": the shading normals do not deform.");
                return;
            }
            int keys = motion.keys.Length;
            List<Point3f> P = new List<Point3f>(motion.positions);
            // The shading normals "N1", "N2", ... and tangents "S1", "S2", ... at the later keys (all of them, or the normals
            // and tangents stay as they are at every time)
            if (mesh.n != null)
            {
                Normal3f[][] normalKeys = new Normal3f[keys][];
                normalKeys[0] = mesh.n;
                for (int k = 1; k < keys && normalKeys != null; ++k)
                {
                    List<Normal3f> Nk = parameters.GetNormal3fArray("N" + k);
                    if (Nk.Count == 0)
                    {
                        if (k == 1)
                            pbrt.Warning(loc, "A deforming triangle mesh with \"N\" but no \"N1\", ...: the shading normals do not deform.");
                        else
                            pbrt.Error(loc, pbrt.StringPrintf("\"N%d\" is missing: the shading normals do not deform.", k));
                        normalKeys = null;
                    }
                    else if (Nk.Count != P.Count)
                    {
                        pbrt.Error(loc, pbrt.StringPrintf("Number of \"N%d\"s for triangle mesh must match \"P\"s. The shading normals " +
                                                          "do not deform.", k));
                        normalKeys = null;
                    }
                    else
                    {
                        Normal3f[] transformed = Nk.ToArray();
                        for (int i = 0; i < transformed.Length; ++i)
                        {
                            transformed[i] = renderFromObject.Apply(transformed[i]);
                            if (reverseOrientation)
                                transformed[i] = -transformed[i];
                        }
                        normalKeys[k] = transformed;
                    }
                }
                mesh.motionN = normalKeys;
            }
            if (mesh.s != null)
            {
                Vector3f[][] tangentKeys = new Vector3f[keys][];
                tangentKeys[0] = mesh.s;
                for (int k = 1; k < keys && tangentKeys != null; ++k)
                {
                    List<Vector3f> Sk = parameters.GetVector3fArray("S" + k);
                    if (Sk.Count != P.Count)
                    {
                        if (Sk.Count == 0 && k == 1)
                            pbrt.Warning(loc, "A deforming triangle mesh with \"S\" but no \"S1\", ...: the shading tangents do not deform.");
                        else
                            pbrt.Error(loc, pbrt.StringPrintf("\"S%d\" is missing or its number does not match \"P\"s: the shading " +
                                                              "tangents do not deform.", k));
                        tangentKeys = null;
                    }
                    else
                    {
                        Vector3f[] transformed = Sk.ToArray();
                        for (int i = 0; i < transformed.Length; ++i)
                            transformed[i] = renderFromObject.Apply(transformed[i]);
                        tangentKeys[k] = transformed;
                    }
                }
                mesh.motionS = tangentKeys;
            }
        }

        public override Float PDF(ShapeSampleContext ctx, Vector3f wi)
        {
            Float solidAngle = SolidAngle(ctx.p(), ctx.time);
            // Return PDF based on uniform area sampling for challenging triangles
            if (solidAngle < MinSphericalSampleArea || solidAngle > MaxSphericalSampleArea)
            {
                // Intersect sample ray with shape geometry
                Ray ray = ctx.SpawnRay(wi);
                pstd.optional<ShapeIntersection> isect = Intersect(ray);
                if (!isect)
                    return 0;

                // Compute PDF in solid angle measure from shape intersection point
                Float areaPdf = (1 / Area(ctx.time)) / (pbrt.AbsDot(isect.value().intr.n, -wi) /
                                            pbrt.DistanceSquared(ctx.p(), isect.value().intr.p()));
                if (pbrt.IsInf(areaPdf))
                    areaPdf = 0;

                return areaPdf;  // (pdf in pbrt; C# disallows reusing the name of a later local of the enclosing scope)
            }

            Float pdf = 1 / solidAngle;
            // Adjust PDF for warp product sampling of triangle $\cos\theta$ factor
            if (ctx.ns != new Normal3f(0, 0, 0))
            {
                // Get triangle vertices in _p0_, _p1_, and _p2_
                TriangleMesh mesh = GetMesh();
                int v0 = mesh.vertexIndices[3 * triIndex], v1 = mesh.vertexIndices[3 * triIndex + 1],
                    v2 = mesh.vertexIndices[3 * triIndex + 2];
                Point3f p0, p1, p2;
                mesh.Points(v0, v1, v2, ctx.time, out p0, out p1, out p2);

                Point2f u = pbrt.InvertSphericalTriangleSample(new pstd.array3<Point3f>(p0, p1, p2), ctx.p(), wi);
                // Compute $\cos\theta$-based weights _w_ at sample domain corners
                Point3f rp = ctx.p();
                Vector3f wi0 = pbrt.Normalize(p0 - rp), wi1 = pbrt.Normalize(p1 - rp),
                         wi2 = pbrt.Normalize(p2 - rp);
                Float w0 = std.max<Float>(0.01f, pbrt.AbsDot(ctx.ns, wi1));
                Float w1 = std.max<Float>(0.01f, pbrt.AbsDot(ctx.ns, wi1));
                Float w2 = std.max<Float>(0.01f, pbrt.AbsDot(ctx.ns, wi0));
                Float w3 = std.max<Float>(0.01f, pbrt.AbsDot(ctx.ns, wi2));
                pdf *= pbrt.BilinearPDF(u, w0, w1, w2, w3);
            }

            return pdf;
        }

        // Triangle Private Methods
        TriangleMesh GetMesh() { return allMeshes[meshIndex]; }

        // (not in pbrt-v4) The mesh and the index of a triangle that does not deform: what the unified BVH (ubvh.cs) keeps as a leaf
        public bool IsStatic(out TriangleMesh mesh, out int index)
        {
            mesh = GetMesh();
            index = triIndex;
            return !mesh.Deforms;
        }

        // (not in pbrt-v4) The intersection of the ray with the triangle, from the barycentric coordinates and the distance that the unified BVH found
        public ShapeIntersection IntersectionFrom(Ray ray, TriangleIntersection triIsect)
        {
            TriangleMesh mesh = GetMesh();
            SurfaceInteraction intr = InteractionFromIntersection(mesh, triIndex, triIsect, ray.time, -ray.d);
            ++nTriHits;
            return new ShapeIntersection(intr, triIsect.t);
        }

        // (not in pbrt-v4, the Bernstein bounds for caustics) The corners of the triangle and the normals at them, in the space of the mesh; false where
        // the triangle deforms. Without normals of the mesh the three are the normal of the plane.
        public bool Corners(Point3f[] corners, Normal3f[] normals)
        {
            TriangleMesh mesh = GetMesh();
            if (mesh.Deforms)
            {
                return false;
            }
            for (int k = 0; k < 3; ++k)
            {
                corners[k] = mesh.p[mesh.vertexIndices[3 * triIndex + k]];
            }
            if (mesh.n != null)
            {
                for (int k = 0; k < 3; ++k)
                {
                    normals[k] = mesh.n[mesh.vertexIndices[3 * triIndex + k]];
                }
            }
            else
            {
                Vector3f cross = pbrt.Cross(corners[1] - corners[0], corners[2] - corners[0]);
                Float length = pbrt.Length(cross);
                if (!(length > 0))
                {
                    return false;
                }
                Normal3f flat = new Normal3f(cross.x / length, cross.y / length, cross.z / length);
                normals[0] = flat;
                normals[1] = flat;
                normals[2] = flat;
            }
            return true;
        }

        // (not in pbrt-v4, "sms") The plane of the triangle in render space (a point of it, its centroid, and the unit normal); false where the triangle deforms or
        // has no area
        public bool AnalyticPlane(out Point3f point, out Vector3f normal)
        {
            point = new Point3f(0, 0, 0);
            normal = new Vector3f(0, 0, 0);
            TriangleMesh mesh = GetMesh();
            if (mesh.Deforms)
            {
                return false;
            }
            int v0 = mesh.vertexIndices[3 * triIndex];
            int v1 = mesh.vertexIndices[3 * triIndex + 1];
            int v2 = mesh.vertexIndices[3 * triIndex + 2];
            Point3f p0 = mesh.p[v0];
            Point3f p1 = mesh.p[v1];
            Point3f p2 = mesh.p[v2];
            Vector3f cross = pbrt.Cross(p1 - p0, p2 - p0);
            Float length = pbrt.Length(cross);
            if (!(length > 0))
            {
                return false;
            }
            normal = cross / length;
            point = new Point3f((p0.x + p1.x + p2.x) / 3, (p0.y + p1.y + p2.y) / 3, (p0.z + p1.z + p2.z) / 3);
            return true;
        }

        // Triangle Private Members
        int meshIndex = -1, triIndex = -1;
    }

    // CurveType Definition
    public enum CurveType { Flat, Cylinder, Ribbon }

    // CurveCommon Definition
    public sealed unsafe class CurveCommon
    {
        // CurveCommon Public Methods
        public CurveCommon(pstd.span<Point3f> c, Float width0, Float width1, CurveType type, pstd.span<Normal3f> norm,
                           Transform renderFromObject, Transform objectFromRender, bool reverseOrientation, VertexMotion motion = null)
        {
            this.motion = motion;
            this.type = type;
            this.renderFromObject = renderFromObject;
            this.objectFromRender = objectFromRender;
            this.reverseOrientation = reverseOrientation;
            this.transformSwapsHandedness = renderFromObject.SwapsHandedness();
            width[0] = width0;
            width[1] = width1;
            pbrt.CHECK_EQ((int)c.size(), 4);
            for (int i = 0; i < 4; ++i)
                cpObj[i] = c[i];

            if (norm.size() == 2)
            {
                n[0] = pbrt.Normalize(norm[0]);
                n[1] = pbrt.Normalize(norm[1]);
                normalAngle = pbrt.AngleBetween(n[0], n[1]);
                invSinNormalAngle = 1 / std.sin(normalAngle);
            }
            ++Curve.nCurves;
        }

        // (not in pbrt-v4) The four control points at a time
        public Point3f[] ControlPoints(Float time)
        {
            if (motion == null)
                return cpObj;
            return new Point3f[4] { motion.Point(0, time), motion.Point(1, time), motion.Point(2, time), motion.Point(3, time) };
        }

        // (not in pbrt-v4) A box around the part of the curve from u0 to u1 at every time: the box of the part at every key, or for velocities
        // the box of the control points of the part at every time (the part is within their hull)
        public Bounds3f MotionBounds(Float u0, Float u1)
        {
            if (motion.velocity == null)
            {
                Bounds3f result = pbrt.BoundCubicBezier(new pstd.span<Point3f>(motion.keys[0]), u0, u1);
                for (int k = 1; k < motion.keys.Length; ++k)
                    result = pbrt.Union(result, pbrt.BoundCubicBezier(new pstd.span<Point3f>(motion.keys[k]), u0, u1));
                return result;
            }
            // The parts of the velocities and accelerations are the same combinations of the control points (they add up to one)
            VertexMotion part = new VertexMotion();
            pstd.array4<Point3f> partPositions = pbrt.CubicBezierControlPoints(new pstd.span<Point3f>(motion.positions), u0, u1);
            part.positions = new Point3f[4] { partPositions[0], partPositions[1], partPositions[2], partPositions[3] };
            part.velocity = PartOfVectors(motion.velocity, u0, u1);
            part.acceleration = motion.acceleration != null ? PartOfVectors(motion.acceleration, u0, u1) : null;
            part.velocityTime = motion.velocityTime;
            part.shutterOpen = motion.shutterOpen;
            part.shutterClose = motion.shutterClose;
            Bounds3f bounds = new Bounds3f(part.Point(0, motion.shutterOpen));
            for (int i = 0; i < 4; ++i)
                bounds = part.Union(bounds, i);
            return bounds;
        }

        private static Vector3f[] PartOfVectors(Vector3f[] vectors, Float u0, Float u1)
        {
            Point3f[] asPoints = new Point3f[4];
            for (int i = 0; i < 4; ++i)
                asPoints[i] = new Point3f(vectors[i].x, vectors[i].y, vectors[i].z);
            pstd.array4<Point3f> part = pbrt.CubicBezierControlPoints(new pstd.span<Point3f>(asPoints), u0, u1);
            Vector3f[] result = new Vector3f[4];
            for (int i = 0; i < 4; ++i)
                result[i] = new Vector3f(part[i].x, part[i].y, part[i].z);
            return result;
        }

        public override string ToString()
        {
            return pbrt.StringPrintf(
                "[ CurveCommon type: %s cpObj: [ %s %s %s %s ] width: [ %f %f ] n: [ %s %s ] normalAngle: %f " +
                "invSinNormalAngle: %f renderFromObject: %s " +
                "objectFromRender: %s " +
                "reverseOrientation: %s transformSwapsHandedness: %s ]",
                type.ToString(), cpObj[0], cpObj[1], cpObj[2], cpObj[3], width[0], width[1], n[0], n[1],
                normalAngle, invSinNormalAngle, renderFromObject, objectFromRender,
                reverseOrientation, transformSwapsHandedness);
        }

        // CurveCommon Public Members
        public CurveType type;
        public Point3f[] cpObj = new Point3f[4];
        // (not in pbrt-v4) The motion of the four control points, in object space (null for a curve that does not move); cpObj are those at the first key
        public VertexMotion motion = null;
        public Float[] width = new Float[2];
        public Normal3f[] n = new Normal3f[2];
        public Float normalAngle, invSinNormalAngle;
        public Transform renderFromObject, objectFromRender;
        public bool reverseOrientation, transformSwapsHandedness;
    }

    // Curve Definition
    public sealed unsafe class Curve : Shape
    {
        // STAT_PERCENT("Intersections/Ray-curve intersection tests", nCurveHits, nCurveTests);
        // STAT_COUNTER("Geometry/Curves", nCurves);
        // STAT_COUNTER("Geometry/Split curves", nSplitCurves);
        // STAT_MEMORY_COUNTER("Memory/Curves", curveBytes);
        [ThreadStatic] static long nCurveHits, nCurveTests;
        [ThreadStatic] internal static long nCurves;
        [ThreadStatic] static long nSplitCurves;
        [ThreadStatic] static long curveBytes;
        static StatRegisterer STATS_REG = new StatRegisterer((StatsAccumulator accum) =>
        {
            accum.ReportPercentage("Intersections/Ray-curve intersection tests", nCurveHits, nCurveTests);
            nCurveHits = nCurveTests = 0;
            accum.ReportCounter("Geometry/Curves", nCurves);
            nCurves = 0;
            accum.ReportCounter("Geometry/Split curves", nSplitCurves);
            nSplitCurves = 0;
            accum.ReportMemoryCounter("Memory/Curves", curveBytes);
            curveBytes = 0;
        });

        // Curve Public Methods
        public Curve(CurveCommon common, Float uMin, Float uMax)
        {
            this.common = common;
            this.uMin = uMin;
            this.uMax = uMax;
        }

        public static pstd.vector<Shape> CreateCurve(Transform renderFromObject, Transform objectFromRender,
                                                     bool reverseOrientation, pstd.span<Point3f> c, Float w0,
                                                     Float w1, CurveType type, pstd.span<Normal3f> norm,
                                                     int splitDepth, Allocator alloc, VertexMotion motion = null)
        {
            CurveCommon common = new CurveCommon(c, w0, w1, type, norm, renderFromObject, objectFromRender,
                                                 reverseOrientation, motion);
            int nSegments = 1 << splitDepth;
            pstd.vector<Shape> segments = new pstd.vector<Shape>((ulong)nSegments);
            for (int i = 0; i < nSegments; ++i)
            {
                Float uMin = i / (Float)nSegments;
                Float uMax = (i + 1) / (Float)nSegments;
                segments[i] = new Curve(common, uMin, uMax);
                ++nSplitCurves;
            }
            curveBytes += 144 + nSegments * 24;  // sizeof(CurveCommon) + nSegments * sizeof(Curve) in pbrt-v4
            return segments;
        }

        public override DirectionCone NormalBounds() { return DirectionCone.EntireSphere(); }

        public override Bounds3f Bounds()
        {
            pstd.span<Point3f> cpSpan = new pstd.span<Point3f>(common.cpObj);
            Bounds3f objBounds = common.motion != null ? common.MotionBounds(uMin, uMax) : pbrt.BoundCubicBezier(cpSpan, uMin, uMax);
            // Expand _objBounds_ by maximum curve width over $u$ range
            Float w0 = pbrt.Lerp(uMin, common.width[0], common.width[1]);
            Float w1 = pbrt.Lerp(uMax, common.width[0], common.width[1]);
            objBounds = pbrt.Expand(objBounds, std.max(w0, w1) * 0.5f);

            return common.renderFromObject.Apply(objBounds);
        }

        public override Float Area()
        {
            pstd.array4<Point3f> cpObj = pbrt.CubicBezierControlPoints(new pstd.span<Point3f>(common.cpObj), uMin, uMax);
            Float width0 = pbrt.Lerp(uMin, common.width[0], common.width[1]);
            Float width1 = pbrt.Lerp(uMax, common.width[0], common.width[1]);
            Float avgWidth = (width0 + width1) * 0.5f;
            Float approxLength = 0.0f;
            for (int i = 0; i < 3; ++i)
                approxLength += pbrt.Distance(cpObj[i], cpObj[i + 1]);
            return approxLength * avgWidth;
        }

        public override pstd.optional<ShapeIntersection> Intersect(Ray ray, Float tMax = Infinity)
        {
            pstd.optional<ShapeIntersection> si = default;
            IntersectRay(ray, tMax, &si);
            return si;
        }

        public override bool IntersectP(Ray ray, Float tMax = Infinity) { return IntersectRay(ray, tMax, null); }

        // Curve Private Methods
        bool IntersectRay(Ray r, Float tMax, pstd.optional<ShapeIntersection>* si)
        {
            ++nCurveTests;
            // Transform _Ray_ to curve's object space
            Ray ray = common.objectFromRender.Apply(r);

            // Get object-space control points for curve segment, _cpObj_
            pstd.array4<Point3f> cpObj = pbrt.CubicBezierControlPoints(new pstd.span<Point3f>(common.ControlPoints(r.time)), uMin, uMax);

            // Project curve control points to plane perpendicular to ray
            Vector3f dx = pbrt.Cross(ray.d, cpObj[3] - cpObj[0]);
            if (pbrt.LengthSquared(dx) == 0)
            {
                Vector3f dy;
                pbrt.CoordinateSystem(ray.d, &dx, &dy);
            }
            Transform rayFromObject = pbrt.LookAt(ray.o, ray.o + ray.d, dx);
            Point3f[] cp = new Point3f[4] { rayFromObject.Apply(cpObj[0]), rayFromObject.Apply(cpObj[1]),
                                            rayFromObject.Apply(cpObj[2]), rayFromObject.Apply(cpObj[3]) };

            // Test ray against bound of projected control points
            Float maxWidth = std.max(pbrt.Lerp(uMin, common.width[0], common.width[1]),
                                     pbrt.Lerp(uMax, common.width[0], common.width[1]));
            Bounds3f curveBounds = pbrt.Union(new Bounds3f(cp[0], cp[1]), new Bounds3f(cp[2], cp[3]));
            curveBounds = pbrt.Expand(curveBounds, 0.5f * maxWidth);
            Bounds3f rayBounds = new Bounds3f(new Point3f(0, 0, 0), new Point3f(0, 0, pbrt.Length(ray.d) * tMax));
            if (!pbrt.Overlaps(rayBounds, curveBounds))
                return false;

            // Compute refinement depth for curve, _maxDepth_
            Float L0 = 0;
            for (int i = 0; i < 2; ++i)
                L0 = std.max(L0, std.max(std.max(std.abs(cp[i].x - 2 * cp[i + 1].x + cp[i + 2].x),
                                                 std.abs(cp[i].y - 2 * cp[i + 1].y + cp[i + 2].y)),
                                         std.abs(cp[i].z - 2 * cp[i + 1].z + cp[i + 2].z)));

            int maxDepth = 0;
            if (L0 > 0)
            {
                // Compute log base 4 by dividing log2 in half.
                Float eps = std.max(common.width[0], common.width[1]) * .05f;  // width / 20
                int r0 = pbrt.Log2Int(1.41421356237f * 6.0f * L0 / (8.0f * eps)) / 2;
                maxDepth = pbrt.Clamp(r0, 0, 10);
            }

            // Recursively test for ray--curve intersection
            pstd.span<Point3f> cpSpan = new pstd.span<Point3f>(cp);
            return RecursiveIntersect(ray, tMax, cpSpan, pbrt.Inverse(rayFromObject), uMin, uMax, maxDepth, si);
        }

        bool RecursiveIntersect(Ray ray, Float tMax, pstd.span<Point3f> cp, Transform objectFromRay, Float u0,
                                Float u1, int depth, pstd.optional<ShapeIntersection>* si)
        {
            Float rayLength = pbrt.Length(ray.d);
            if (depth > 0)
            {
                // Split curve segment into sub-segments and test for intersection
                pstd.array7<Point3f> cpSplit = pbrt.SubdivideCubicBezier(cp);
                Float[] u = { u0, (u0 + u1) / 2, u1 };
                for (int seg = 0; seg < 2; ++seg)
                {
                    // Check ray against bounds of control points for segment
                    Float maxWidth = std.max(pbrt.Lerp(u[seg], common.width[0], common.width[1]),
                                             pbrt.Lerp(u[seg + 1], common.width[0], common.width[1]));
                    Point3f[] cpsArr = new Point3f[4] { cpSplit[3 * seg], cpSplit[3 * seg + 1], cpSplit[3 * seg + 2],
                                                        cpSplit[3 * seg + 3] };
                    pstd.span<Point3f> cps = new pstd.span<Point3f>(cpsArr);
                    Bounds3f curveBounds = pbrt.Union(new Bounds3f(cps[0], cps[1]), new Bounds3f(cps[2], cps[3]));
                    curveBounds = pbrt.Expand(curveBounds, 0.5f * maxWidth);
                    Bounds3f rayBounds = new Bounds3f(new Point3f(0, 0, 0),
                                                      new Point3f(0, 0, pbrt.Length(ray.d) * tMax));
                    if (!pbrt.Overlaps(rayBounds, curveBounds))
                        continue;

                    // Recursively test for ray--curve intersection
                    bool hit = RecursiveIntersect(ray, tMax, cps, objectFromRay, u[seg], u[seg + 1], depth - 1, si);
                    // If we found an intersection and this is a shadow ray, return
                    // true immediately.
                    if (hit && si == null)
                        return true;
                }
                return si != null ? (bool)(*si) : false;
            }
            else
            {
                // Intersect ray with curve segment
                // Test ray against segment endpoint boundaries
                // Test sample point against tangent perpendicular at curve start
                Float edge = (cp[1].y - cp[0].y) * -cp[0].y + cp[0].x * (cp[0].x - cp[1].x);
                if (edge < 0)
                    return false;

                // Test sample point against tangent perpendicular at curve end
                edge = (cp[2].y - cp[3].y) * -cp[3].y + cp[3].x * (cp[3].x - cp[2].x);
                if (edge < 0)
                    return false;

                // Find line $w$ that gives minimum distance to sample point
                Vector2f segmentDir = new Point2f(cp[3].x, cp[3].y) - new Point2f(cp[0].x, cp[0].y);
                Float denom = pbrt.LengthSquared(segmentDir);
                if (denom == 0)
                    return false;
                Float w = pbrt.Dot(-new Vector2f(cp[0].x, cp[0].y), segmentDir) / denom;

                // Compute $u$ coordinate of curve intersection point and _hitWidth_
                Float u = pbrt.Clamp(pbrt.Lerp(w, u0, u1), u0, u1);
                Float hitWidth = pbrt.Lerp(u, common.width[0], common.width[1]);
                Normal3f nHit = default;
                if (common.type == CurveType.Ribbon)
                {
                    // Scale _hitWidth_ based on ribbon orientation
                    if (common.normalAngle == 0)
                        nHit = common.n[0];
                    else
                    {
                        Float sin0 = std.sin((1 - u) * common.normalAngle) * common.invSinNormalAngle;
                        Float sin1 = std.sin(u * common.normalAngle) * common.invSinNormalAngle;
                        nHit = sin0 * common.n[0] + sin1 * common.n[1];
                    }
                    hitWidth *= pbrt.AbsDot(nHit, ray.d) / rayLength;
                }

                // Test intersection point against curve width
                Vector3f dpcdw;
                Point3f pc = pbrt.EvaluateCubicBezier(cp, pbrt.Clamp(w, 0, 1), &dpcdw);
                Float ptCurveDist2 = pbrt.Sqr(pc.x) + pbrt.Sqr(pc.y);
                if (ptCurveDist2 > pbrt.Sqr(hitWidth) * 0.25f)
                    return false;
                if (pc.z < 0 || pc.z > rayLength * tMax)
                    return false;

                if (si != null)
                {
                    // Initialize _ShapeIntersection_ for curve intersection
                    // Compute _tHit_ for curve intersection
                    Float tHit = pc.z / rayLength;

                    // Try to reject an intersection that doesn't have a closer t than the existing one
                    if ((bool)(*si) && tHit > si->value().tHit)
                        return false;

                    // Initialize _SurfaceInteraction_ _intr_ for curve intersection
                    // Compute $v$ coordinate of curve intersection point
                    Float ptCurveDist = std.sqrt(ptCurveDist2);
                    Float edgeFunc = dpcdw.x * -pc.y + pc.x * dpcdw.y;
                    Float v = (edgeFunc > 0) ? 0.5f + ptCurveDist / hitWidth : 0.5f - ptCurveDist / hitWidth;

                    // Compute hit position and partial derivatives for curve intersection
                    Vector3f dpdu, dpdv;
                    pbrt.EvaluateCubicBezier(new pstd.span<Point3f>(common.ControlPoints(ray.time)), u, &dpdu);
                    pbrt.CHECK_NE(new Vector3f(0, 0, 0), dpdu);
                    if (common.type == CurveType.Ribbon)
                        dpdv = pbrt.Normalize(pbrt.Cross(nHit, dpdu)) * hitWidth;
                    else
                    {
                        // Compute curve $\dpdv$ for flat and cylinder curves
                        Vector3f dpduPlane = objectFromRay.ApplyInverse(dpdu);
                        Vector3f dpdvPlane = pbrt.Normalize(new Vector3f(-dpduPlane.y, dpduPlane.x, 0)) * hitWidth;
                        if (common.type == CurveType.Cylinder)
                        {
                            // Rotate _dpdvPlane_ to give cylindrical appearance
                            Float theta = pbrt.Lerp(v, -90, 90);
                            Transform rot = pbrt.Rotate(-theta, dpduPlane);
                            dpdvPlane = rot.Apply(dpdvPlane);
                        }
                        dpdv = objectFromRay.Apply(dpdvPlane);
                    }

                    // Compute error bounds for curve intersection
                    Vector3f pError = new Vector3f(hitWidth, hitWidth, hitWidth);

                    bool flipNormal = common.reverseOrientation ^ common.transformSwapsHandedness;
                    Point3fi pi = new Point3fi(ray.Apply(tHit), pError);
                    SurfaceInteraction intr = new SurfaceInteraction(pi, new Point2f(u, v), -ray.d, dpdu, dpdv,
                                                                     new Normal3f(), new Normal3f(), ray.time,
                                                                     flipNormal);
                    intr = common.renderFromObject.Apply(intr);
                    *si = new ShapeIntersection(intr, tHit);
                }
                ++nCurveHits;
                return true;
            }
        }
        public override Float PDF(Interaction intr)
        {
            pbrt.LOG_FATAL("Curve::PDF not implemented.");
            return 0;
        }

        public override pstd.optional<ShapeSample> Sample(Point2f u)
        {
            pbrt.LOG_FATAL("Curve::Sample not implemented.");
            return default;
        }
        public override Float PDF(ShapeSampleContext ctx, Vector3f wi)
        {
            pbrt.LOG_FATAL("Curve::PDF not implemented.");
            return 0;
        }
        public override pstd.optional<ShapeSample> Sample(ShapeSampleContext ctx, Point2f u)
        {
            pbrt.LOG_FATAL("Curve::Sample not implemented.");
            return default;
        }

        public override string ToString()
        {
            return pbrt.StringPrintf("[ Curve common: %s uMin: %f uMax: %f ]", common, uMin, uMax);
        }

        public static pstd.vector<Shape> Create(Transform renderFromObject, Transform objectFromRender,
                                                bool reverseOrientation, ParameterDictionary parameters,
                                                FileLoc loc, Allocator alloc)
        {
            Float width = parameters.GetOneFloat("width", 1.0f);
            Float width0 = parameters.GetOneFloat("width0", width);
            Float width1 = parameters.GetOneFloat("width1", width);

            int degree = parameters.GetOneInt("degree", 3);
            if (degree != 2 && degree != 3)
            {
                pbrt.Error(loc, pbrt.StringPrintf("Invalid degree %d: only degree 2 and 3 curves are supported.",
                                                        degree));
                return new pstd.vector<Shape>();
            }

            string basis = parameters.GetOneString("basis", "bezier");
            if (basis != "bezier" && basis != "bspline")
            {
                pbrt.Error(loc, pbrt.StringPrintf("Invalid basis \"%s\": only \"bezier\" and \"bspline\" are " +
                                                        "supported.", basis));
                return new pstd.vector<Shape>();
            }

            int nSegments;
            List<Point3f> cp = parameters.GetPoint3fArray("P");
            if (basis == "bezier")
            {
                // After the first segment, which uses degree+1 control points,
                // subsequent segments reuse the last control point of the previous
                // one and then use degree more control points.
                if (((cp.Count - 1 - degree) % degree) != 0)
                {
                    pbrt.Error(loc, pbrt.StringPrintf("Invalid number of control points %d: for the degree %d " +
                                                            "Bezier basis %d + n * %d are required, for n >= 0.",
                                                            cp.Count, degree, degree + 1, degree));
                    return new pstd.vector<Shape>();
                }
                nSegments = (cp.Count - 1) / degree;
            }
            else
            {
                if (cp.Count < degree + 1)
                {
                    pbrt.Error(loc, pbrt.StringPrintf("Invalid number of control points %d: for the degree %d " +
                                                            "b-spline basis, must have >= %d.",
                                                            cp.Count, degree, degree + 1));
                    return new pstd.vector<Shape>();
                }
                nSegments = cp.Count - degree;
            }

            CurveType type;
            string curveType = parameters.GetOneString("type", "flat");
            if (curveType == "flat")
                type = CurveType.Flat;
            else if (curveType == "ribbon")
                type = CurveType.Ribbon;
            else if (curveType == "cylinder")
                type = CurveType.Cylinder;
            else
            {
                pbrt.Error(loc, pbrt.StringPrintf("Unknown curve type \"%s\".  Using \"cylinder\".", curveType));
                type = CurveType.Cylinder;
            }

            List<Normal3f> n = parameters.GetNormal3fArray("N");
            if (n.Count != 0)
            {
                if (type != CurveType.Ribbon)
                {
                    pbrt.Warning("Curve normals are only used with \"ribbon\" type curves.");
                    n = new List<Normal3f>();
                }
                else if (n.Count != nSegments + 1)
                {
                    pbrt.Error(loc, pbrt.StringPrintf("Invalid number of normals %d: must provide %d normals for " +
                                                            "ribbon curves with %d segments.",
                                                            n.Count, nSegments + 1, nSegments));
                    return new pstd.vector<Shape>();
                }
            }
            else if (type == CurveType.Ribbon)
            {
                pbrt.Error(loc, "Must provide normals \"N\" at curve endpoints with ribbon " +
                                   "curves.");
                return new pstd.vector<Shape>();
            }

            int sd = pbrt.Options.useGPU ? 0 : parameters.GetOneInt("splitdepth", 3);

            if (type == CurveType.Ribbon && n.Count == 0)
            {
                pbrt.Error(loc, "Must provide normals \"N\" at curve endpoints with ribbon " +
                                   "curves.");
                return new pstd.vector<Shape>();
            }

            pstd.vector<Shape> curves = new pstd.vector<Shape>();
            // (not in pbrt-v4) The segments as the strands "ribbon3" and "rocap", or as the Curve itself (strandcurves.cs)
            StrandCurveOptions strandOptions = StrandCurveOptions.Read(parameters, "curve", renderFromObject, objectFromRender, reverseOrientation, StrandCurves.Diagonal(cp), loc);
            Point3f[] cpArr = cp.ToArray();
            Normal3f[] nArr = n.ToArray();

            // The cubic Bezier control points of the segment that starts at the offset in an array of control points (or of vectors as
            // points: the conversions are affine)
            Func<Point3f[], int, pstd.array4<Point3f>> segmentControlPoints = (Point3f[] arr, int offset) =>
            {
                pstd.array4<Point3f> result;

                // Get control points for the current segment as a Bezier curve
                if (basis == "bezier")
                {
                    // Create elevated degree 3 Bezier from degree 2 control points
                    if (degree == 2)
                    {
                        result = pbrt.ElevateQuadraticBezierToCubic(new pstd.span<Point3f>(arr, offset, 3));
                    }
                    else
                    {
                        result = new pstd.array4<Point3f>();
                        for (int i = 0; i < 4; ++i)
                            result[i] = arr[offset + i];
                    }
                }
                else
                {
                    // Convert B-spline control points to Bezier
                    if (degree == 2)
                    {
                        pstd.array3<Point3f> bezCp =
                            pbrt.QuadraticBSplineToBezier(new pstd.span<Point3f>(arr, offset, 3));
                        result = pbrt.ElevateQuadraticBezierToCubic(
                            new pstd.span<Point3f>(new Point3f[] { bezCp[0], bezCp[1], bezCp[2] }));
                    }
                    else
                    {
                        result = pbrt.CubicBSplineToBezier(new pstd.span<Point3f>(arr, offset, 4));
                    }
                }
                return result;
            };

            // (not in pbrt-v4) The motion of the control points: "P1", ... or "V", ... (object space, as the control points are). Only
            // the Curve of pbrt-v4 follows it: the strands "ribbon3" and "rocap" take no time.
            VertexMotion motion = VertexMotion.Read(parameters, cpArr, new Transform(), "curve", loc, (int k) =>
            {
                List<Point3f> Pk = parameters.GetPoint3fArray("P" + k);
                return Pk.Count == 0 ? null : Pk.ToArray();
            });
            if (motion != null && !strandOptions.pbrtEngine)
            {
                pbrt.Warning(loc, "A curve that moves is made with the \"pbrt\" engine, not \"strands\".");
                strandOptions.pbrtEngine = true;
            }
            Point3f[] velocityPoints = null, accelerationPoints = null;
            if (motion != null && motion.velocity != null)
            {
                velocityPoints = new Point3f[cpArr.Length];
                for (int i = 0; i < cpArr.Length; ++i)
                    velocityPoints[i] = new Point3f(motion.velocity[i].x, motion.velocity[i].y, motion.velocity[i].z);
                if (motion.acceleration != null)
                {
                    accelerationPoints = new Point3f[cpArr.Length];
                    for (int i = 0; i < cpArr.Length; ++i)
                        accelerationPoints[i] = new Point3f(motion.acceleration[i].x, motion.acceleration[i].y, motion.acceleration[i].z);
                }
            }

            int cpOffset = 0;
            for (int seg = 0; seg < nSegments; ++seg)
            {
                pstd.array4<Point3f> segCpBezier = segmentControlPoints(cpArr, cpOffset);

                // The motion of the four control points of the segment
                VertexMotion segmentMotion = null;
                if (motion != null)
                {
                    segmentMotion = new VertexMotion();
                    segmentMotion.positions = new Point3f[4] { segCpBezier[0], segCpBezier[1], segCpBezier[2], segCpBezier[3] };
                    if (motion.velocity == null)
                    {
                        segmentMotion.times = motion.times;
                        segmentMotion.keys = new Point3f[motion.keys.Length][];
                        segmentMotion.keys[0] = segmentMotion.positions;
                        for (int k = 1; k < motion.keys.Length; ++k)
                        {
                            pstd.array4<Point3f> keyCp = segmentControlPoints(motion.keys[k], cpOffset);
                            segmentMotion.keys[k] = new Point3f[4] { keyCp[0], keyCp[1], keyCp[2], keyCp[3] };
                        }
                    }
                    else
                    {
                        pstd.array4<Point3f> v = segmentControlPoints(velocityPoints, cpOffset);
                        segmentMotion.velocity = new Vector3f[4];
                        for (int i = 0; i < 4; ++i)
                            segmentMotion.velocity[i] = new Vector3f(v[i].x, v[i].y, v[i].z);
                        if (accelerationPoints != null)
                        {
                            pstd.array4<Point3f> a = segmentControlPoints(accelerationPoints, cpOffset);
                            segmentMotion.acceleration = new Vector3f[4];
                            for (int i = 0; i < 4; ++i)
                                segmentMotion.acceleration[i] = new Vector3f(a[i].x, a[i].y, a[i].z);
                        }
                        segmentMotion.velocityTime = motion.velocityTime;
                        segmentMotion.shutterOpen = motion.shutterOpen;
                        segmentMotion.shutterClose = motion.shutterClose;
                    }
                }
                cpOffset += basis == "bezier" ? degree : 1;

                Normal3f[] ends = n.Count != 0 ? new Normal3f[] { nArr[seg], nArr[seg + 1] } : null;
                StrandCurves.Add(curves, strandOptions, new Point3f[] { segCpBezier[0], segCpBezier[1], segCpBezier[2], segCpBezier[3] },
                                 pbrt.Lerp((Float)seg / (Float)nSegments, width0, width1), pbrt.Lerp((Float)(seg + 1) / (Float)nSegments, width0, width1), type, ends, sd,
                                 alloc, segmentMotion);
            }
            return curves;
        }

        // Curve Private Members
        CurveCommon common;
        Float uMin, uMax;
    }

    // BilinearIntersection Definition
    public unsafe struct BilinearIntersection
    {
        public BilinearIntersection(Point2f uv, Float t) { this.uv = uv; this.t = t; }
        public override string ToString()
        {
            return pbrt.StringPrintf("[ BilinearIntersection uv: %s t: %f", uv, t);
        }

        public Point2f uv;
        public Float t;
    }

    // BilinearPatch Definition
    public sealed unsafe class BilinearPatch : Shape
    {
        // STAT_PIXEL_RATIO("Intersections/Ray-bilinear patch intersection tests", nBLPHits, nBLPTests);
        // STAT_MEMORY_COUNTER("Memory/Bilinear patches", blpBytes);
        [ThreadStatic] static long nBLPHits, nBLPTests, blpBytes;
        static StatRegisterer STATS_REG = new StatRegisterer((StatsAccumulator accum) =>
        {
            accum.ReportRatio("Intersections/Ray-bilinear patch intersection tests", nBLPHits, nBLPTests);
            nBLPHits = nBLPTests = 0;
            accum.ReportMemoryCounter("Memory/Bilinear patches", blpBytes);
            blpBytes = 0;
        });

        static List<BilinearPatchMesh> allMeshes;
        static readonly object allMeshesLock = new object();
        const Float MinSphericalSampleArea = 1e-4f;

        public override Float Area() { return area; }

        public static SurfaceInteraction InteractionFromIntersection(BilinearPatchMesh mesh, int blpIndex, Point2f uv,
                                                                     Float time, Vector3f wo)
        {
            // Compute bilinear patch point $\pt{}$, $\dpdu$, and $\dpdv$ for $(u,v)$
            // Get bilinear patch vertices in _p00_, _p01_, _p10_, and _p11_
            int vi = 4 * blpIndex;
            int[] v = { mesh.vertexIndices[vi], mesh.vertexIndices[vi + 1], mesh.vertexIndices[vi + 2], mesh.vertexIndices[vi + 3] };
            Point3f p00, p10, p01, p11;
            mesh.Points(v[0], v[1], v[2], v[3], time, out p00, out p10, out p01, out p11);

            Point3f p = pbrt.Lerp(uv[0], pbrt.Lerp(uv[1], p00, p01), pbrt.Lerp(uv[1], p10, p11));
            Vector3f dpdu = pbrt.Lerp(uv[1], p10, p11) - pbrt.Lerp(uv[1], p00, p01);
            Vector3f dpdv = pbrt.Lerp(uv[0], p01, p11) - pbrt.Lerp(uv[0], p00, p10);

            // Compute $(s,t)$ texture coordinates at bilinear patch $(u,v)$
            Point2f st = uv;
            Float duds = 1, dudt = 0, dvds = 0, dvdt = 1;
            if (mesh.uv != null)
            {
                // Compute texture coordinates for bilinear patch intersection point
                Point2f uv00 = mesh.uv[v[0]], uv10 = mesh.uv[v[1]];
                Point2f uv01 = mesh.uv[v[2]], uv11 = mesh.uv[v[3]];
                st = pbrt.Lerp(uv[0], pbrt.Lerp(uv[1], uv00, uv01), pbrt.Lerp(uv[1], uv10, uv11));

                // Update bilinear patch $\dpdu$ and $\dpdv$ accounting for $(s,t)$
                // Compute partial derivatives of $(u,v)$ with respect to $(s,t)$
                Vector2f dstdu = pbrt.Lerp(uv[1], uv10, uv11) - pbrt.Lerp(uv[1], uv00, uv01);
                Vector2f dstdv = pbrt.Lerp(uv[0], uv01, uv11) - pbrt.Lerp(uv[0], uv00, uv10);

                duds = std.abs(dstdu[0]) < 1e-8f ? 0 : 1 / dstdu[0];
                dvds = std.abs(dstdv[0]) < 1e-8f ? 0 : 1 / dstdv[0];
                dudt = std.abs(dstdu[1]) < 1e-8f ? 0 : 1 / dstdu[1];
                dvdt = std.abs(dstdv[1]) < 1e-8f ? 0 : 1 / dstdv[1];

                // Compute partial derivatives of $\pt{}$ with respect to $(s,t)$
                Vector3f dpds = dpdu * duds + dpdv * dvds;
                Vector3f dpdt = dpdu * dudt + dpdv * dvdt;

                // Set _dpdu_ and _dpdv_ to updated partial derivatives
                if (pbrt.Cross(dpds, dpdt) != new Vector3f(0, 0, 0))
                {
                    if (pbrt.Dot(pbrt.Cross(dpdu, dpdv), pbrt.Cross(dpds, dpdt)) < 0)
                        dpdt = -dpdt;

                    pbrt.DCHECK_GE(pbrt.Dot(pbrt.Normalize(pbrt.Cross(dpdu, dpdv)),
                                                  pbrt.Normalize(pbrt.Cross(dpds, dpdt))), -1e-3f);
                    dpdu = dpds;
                    dpdv = dpdt;
                }
            }

            // Find partial derivatives $\dndu$ and $\dndv$ for bilinear patch
            Vector3f d2Pduu = new Vector3f(0, 0, 0), d2Pdvv = new Vector3f(0, 0, 0);
            Vector3f d2Pduv = (p00 - p01) + (p11 - p10);
            // Compute coefficients for fundamental forms
            Float E = pbrt.Dot(dpdu, dpdu), F = pbrt.Dot(dpdu, dpdv), G = pbrt.Dot(dpdv, dpdv);
            Vector3f n = pbrt.Normalize(pbrt.Cross(dpdu, dpdv));
            Float e = pbrt.Dot(n, d2Pduu), f = pbrt.Dot(n, d2Pduv), g = pbrt.Dot(n, d2Pdvv);

            // Compute $\dndu$ and $\dndv$ from fundamental form coefficients
            Float EGF2 = pbrt.DifferenceOfProducts(E, G, F, F);
            Float invEGF2 = (EGF2 == 0) ? (Float)0 : 1 / EGF2;
            Normal3f dndu = (Normal3f)((f * F - e * G) * invEGF2 * dpdu + (e * F - f * E) * invEGF2 * dpdv);
            Normal3f dndv = (Normal3f)((g * F - f * G) * invEGF2 * dpdu + (f * F - g * E) * invEGF2 * dpdv);

            // Update $\dndu$ and $\dndv$ to account for $(s,t)$ parameterization
            Normal3f dnds = dndu * duds + dndv * dvds;
            Normal3f dndt = dndu * dudt + dndv * dvdt;
            dndu = dnds;
            dndv = dndt;

            // Initialize bilinear patch intersection point error _pError_
            Point3f pAbsSum = pbrt.Abs(p00) + pbrt.Abs(p01) + pbrt.Abs(p10) + pbrt.Abs(p11);
            Vector3f pError = pbrt.gamma(6) * (Vector3f)pAbsSum;

            // Initialize _SurfaceInteraction_ for bilinear patch intersection
            int faceIndex = mesh.faceIndices != null ? mesh.faceIndices[blpIndex] : 0;
            bool flipNormal = mesh.reverseOrientation ^ mesh.transformSwapsHandedness;
            SurfaceInteraction isect = new SurfaceInteraction(new Point3fi(p, pError), st, wo, dpdu, dpdv, dndu, dndv,
                                                              time, flipNormal, faceIndex);
            // (not in pbrt-v4) The edges of the patch, for the wireframe texture
            isect.edgeKind = 2;
            isect.edgeCoordinates = uv;
            isect.edgeU = pbrt.Lerp(uv[1], p10, p11) - pbrt.Lerp(uv[1], p00, p01);
            isect.edgeV = pbrt.Lerp(uv[0], p01, p11) - pbrt.Lerp(uv[0], p00, p10);
            if (mesh.uvChannels != null)
            {
                // (not in pbrt-v4) Where the hit is, for the texture coordinate sets after the first
                isect.uvPatchMesh = mesh;
                isect.uvPrimitive = blpIndex;
                isect.uvParameter = uv;
            }

            // Compute bilinear patch shading normal if necessary
            if (mesh.n != null)
            {
                // Compute shading normals for bilinear patch intersection point
                Normal3f n00 = mesh.n[v[0]], n10 = mesh.n[v[1]];
                Normal3f n01 = mesh.n[v[2]], n11 = mesh.n[v[3]];
                Normal3f ns = pbrt.Lerp(uv[0], pbrt.Lerp(uv[1], n00, n01), pbrt.Lerp(uv[1], n10, n11));
                if (pbrt.LengthSquared(ns) > 0)
                {
                    ns = pbrt.Normalize(ns);
                    // Set shading geometry for bilinear patch intersection
                    Normal3f dnduS = pbrt.Lerp(uv[1], n10, n11) - pbrt.Lerp(uv[1], n00, n01);
                    Normal3f dndvS = pbrt.Lerp(uv[0], n01, n11) - pbrt.Lerp(uv[0], n00, n10);
                    // Update $\dndu$ and $\dndv$ to account for $(s,t)$ parameterization
                    Normal3f dndsS = dnduS * duds + dndvS * dvds;
                    Normal3f dndtS = dnduS * dudt + dndvS * dvdt;
                    dnduS = dndsS;
                    dndvS = dndtS;

                    Transform r = pbrt.RotateFromTo((Vector3f)pbrt.Normalize(isect.n), (Vector3f)ns);
                    isect.SetShadingGeometry(ns, r.Apply(dpdu), r.Apply(dpdv), dnduS, dndvS, true);
                }
            }

            return isect;
        }

        // (not in pbrt-v4) Whether Sample(u) chooses points uniformly by area, with the density 1 / Area()
        public bool SamplesUniformArea()
        {
            BilinearPatchMesh mesh = GetMesh();
            return IsRectangle(mesh, -Infinity) && mesh.imageDistribution == null;
        }

        // Whether the patch is a rectangle at a time (the first key for -Infinity)
        bool IsRectangle(BilinearPatchMesh mesh, Float time)
        {
            // Get bilinear patch vertices in _p00_, _p01_, _p10_, and _p11_
            int vi = 4 * blpIndex;
            Point3f p00, p10, p01, p11;
            mesh.Points(mesh.vertexIndices[vi], mesh.vertexIndices[vi + 1], mesh.vertexIndices[vi + 2], mesh.vertexIndices[vi + 3], time,
                        out p00, out p10, out p01, out p11);

            if (p00 == p01 || p01 == p11 || p11 == p10 || p10 == p00)
                return false;
            // Check if bilinear patch vertices are coplanar
            Normal3f n = (Normal3f)pbrt.Normalize(pbrt.Cross(p10 - p00, p01 - p00));
            if (pbrt.AbsDot((Vector3f)pbrt.Normalize(p11 - p00), n) > 1e-5f)
                return false;

            // Check if planar vertices form a rectangle
            Point3f pCenter = (p00 + (Vector3f)p01 + (Vector3f)p10 + (Vector3f)p11) / 4;
            Float[] d2 = { pbrt.DistanceSquared(p00, pCenter), pbrt.DistanceSquared(p01, pCenter),
                           pbrt.DistanceSquared(p10, pCenter), pbrt.DistanceSquared(p11, pCenter) };
            for (int i = 1; i < 4; ++i)
                if (std.abs(d2[i] - d2[0]) / d2[0] > 1e-4f)
                    return false;
            return true;
        }

        public static BilinearPatchMesh CreateMesh(Transform renderFromObject, bool reverseOrientation,
                                                   ParameterDictionary parameters, FileLoc loc, Allocator alloc)
        {
            List<int> vertexIndices = parameters.GetIntArray("indices");
            List<Point3f> P = parameters.GetPoint3fArray("P");
            List<Point2f> uv = parameters.GetPoint2fArray("uv");

            if (vertexIndices.Count == 0)
            {
                if (P.Count == 4)
                    // single patch
                    vertexIndices = new List<int> { 0, 1, 2, 3 };
                else
                {
                    pbrt.Error(loc, "Vertex indices \"indices\" must be provided with " +
                                       "bilinear patch mesh shape.");
                    return null;
                }
            }
            else if ((vertexIndices.Count % 4) != 0)
            {
                pbrt.Error(loc, pbrt.StringPrintf("Number of vertex indices %d not a multiple of 4. Discarding %d " +
                                                        "excess.", vertexIndices.Count, vertexIndices.Count % 4));
                while ((vertexIndices.Count % 4) != 0)
                    vertexIndices.RemoveAt(vertexIndices.Count - 1);
            }

            if (P.Count == 0)
            {
                pbrt.Error(loc, "Vertex positions \"P\" must be provided with bilinear " +
                                   "patch mesh shape.");
                return null;
            }

            if (uv.Count != 0 && uv.Count != P.Count)
            {
                pbrt.Error(loc, "Number of \"uv\"s for bilinear patch mesh must match \"P\"s. " +
                                   "Discarding uvs.");
                uv = new List<Point2f>();
            }

            List<Normal3f> N = parameters.GetNormal3fArray("N");
            if (N.Count != 0 && N.Count != P.Count)
            {
                pbrt.Error(loc, "Number of \"N\"s for bilinear patch mesh must match \"P\"s. " +
                                   "Discarding \"N\"s.");
                N = new List<Normal3f>();
            }

            for (int i = 0; i < vertexIndices.Count; ++i)
                if (vertexIndices[i] >= P.Count)
                {
                    pbrt.Error(loc, pbrt.StringPrintf("Bilinear patch mesh has out of-bounds vertex index %d (%d " +
                                                            "\"P\" values were given. Discarding this mesh.",
                                                            vertexIndices[i], P.Count));
                    return null;
                }

            List<int> faceIndices = parameters.GetIntArray("faceIndices");
            if (faceIndices.Count != 0 && faceIndices.Count != vertexIndices.Count / 4)
            {
                pbrt.Error(loc, pbrt.StringPrintf("Number of face indices %d does not match number of bilinear " +
                                                        "patches %d. Discarding face indices.",
                                                        faceIndices.Count, vertexIndices.Count / 4));
                faceIndices = new List<int>();
            }

            // Bilinear patch emission image
            string filename = pbrt.ResolveFilename(parameters.GetOneString("emissionfilename", ""));
            PiecewiseConstant2D imageDist = null;
            if (filename.Length != 0)
            {
                if (uv.Count != 0)
                    pbrt.Error(loc, "\"emissionfilename\" is currently ignored for bilinear patches " +
                                       "if \"uv\" coordinates have been provided--sorry!");
                else
                {
                    ImageAndMetadata im = Image.Read(filename, alloc);

                    // Account for the fact that bilinear patch (u,v) maps (0,0) to the lower left
                    im.image.FlipY();

                    Bounds2f domain = new Bounds2f(new Point2f(0, 0), new Point2f(1, 1));
                    Array2D<Float> d = im.image.GetSamplingDistribution();
                    imageDist = new PiecewiseConstant2D(d, domain, alloc);
                }
            }

            BilinearPatchMesh mesh = new BilinearPatchMesh(renderFromObject, reverseOrientation, new pstd.vector<int>(vertexIndices),
                                                           new pstd.vector<Point3f>(P), new pstd.vector<Normal3f>(N),
                                                           new pstd.vector<Point2f>(uv), new pstd.vector<int>(faceIndices), imageDist,
                                                           alloc);
            mesh.uvChannels = UVChannels.Create(parameters, P.Count, "bilinear patch mesh", loc);
            // (not in pbrt-v4) The motion of the vertices: "P1", ... or "V", ...
            mesh.motion = VertexMotion.Read(parameters, mesh.p, renderFromObject, "bilinear patch mesh", loc, (int k) =>
            {
                List<Point3f> Pk = parameters.GetPoint3fArray("P" + k);
                return Pk.Count == 0 ? null : Pk.ToArray();
            });
            return mesh;
        }

        public static pstd.vector<Shape> CreatePatches(BilinearPatchMesh mesh, Allocator alloc)
        {
            int meshIndex;
            lock (allMeshesLock)
            {
                pbrt.CHECK_LT(allMeshes.Count, 1 << 30);
                meshIndex = allMeshes.Count;
                allMeshes.Add(mesh);
            }

            pstd.vector<Shape> blps = new pstd.vector<Shape>((ulong)mesh.nPatches);
            for (int i = 0; i < mesh.nPatches; ++i)
                blps[i] = new BilinearPatch(mesh, meshIndex, i);

            return blps;
        }

        public static void Init(Allocator alloc)
        {
            allMeshes = new List<BilinearPatchMesh>();
        }

        // BilinearPatch Public Methods
        public BilinearPatch(BilinearPatchMesh mesh, int meshIndex, int blpIndex)
        {
            this.meshIndex = meshIndex;
            this.blpIndex = blpIndex;
            blpBytes += 24;  // sizeof(*this) in pbrt-v4
            // Store area of bilinear patch in _area_
            // Get bilinear patch vertices in _p00_, _p01_, _p10_, and _p11_
            area = AreaAt(mesh, -Infinity);
        }

        // (not in pbrt-v4) The area at a time (the first key for -Infinity)
        private Float AreaAt(BilinearPatchMesh mesh, Float time)
        {
            Point3f p00, p10, p01, p11;
            mesh.Points(mesh.vertexIndices[4 * blpIndex], mesh.vertexIndices[4 * blpIndex + 1], mesh.vertexIndices[4 * blpIndex + 2],
                        mesh.vertexIndices[4 * blpIndex + 3], time, out p00, out p10, out p01, out p11);
            Float area;
            if (IsRectangle(mesh, time))
                area = pbrt.Distance(p00, p01) * pbrt.Distance(p00, p10);
            else
            {
                // Compute approximate area of bilinear patch
                // Compute vertex grid for patch area approximation
                const int na = 3;
                Point3f[,] p = new Point3f[na + 1, na + 1];
                for (int i = 0; i <= na; ++i)
                {
                    Float u = (Float)i / (Float)na;
                    for (int j = 0; j <= na; ++j)
                    {
                        Float v = (Float)j / (Float)na;
                        p[i, j] = pbrt.Lerp(u, pbrt.Lerp(v, p00, p01), pbrt.Lerp(v, p10, p11));
                    }
                }

                area = 0;
                for (int i = 0; i < na; ++i)
                    for (int j = 0; j < na; ++j)
                        area += 0.5f * pbrt.Length(pbrt.Cross(p[i + 1, j + 1] - p[i, j], p[i + 1, j] - p[i, j + 1]));
            }
            return area;
        }

        // (not in pbrt-v4) The area of a patch that deforms at a time
        public override Float Area(Float time)
        {
            BilinearPatchMesh mesh = GetMesh();
            return mesh.motion == null ? area : AreaAt(mesh, time);
        }

        // (not in pbrt-v4) The mean of the area over the keys of a patch that deforms (what the power of a light on it is measured with)
        public Float MeanArea()
        {
            BilinearPatchMesh mesh = GetMesh();
            if (mesh.motion == null)
                return area;
            Float[] times = mesh.motion.RepresentativeTimes();
            Float sum = 0;
            for (int k = 0; k < times.Length; ++k)
                sum += AreaAt(mesh, times[k]);
            return sum / times.Length;
        }

        public override Bounds3f Bounds()
        {
            // Get bilinear patch vertices in _p00_, _p01_, _p10_, and _p11_
            BilinearPatchMesh mesh = GetMesh();
            int vi = 4 * blpIndex;
            Point3f p00 = mesh.p[mesh.vertexIndices[vi]], p10 = mesh.p[mesh.vertexIndices[vi + 1]];
            Point3f p01 = mesh.p[mesh.vertexIndices[vi + 2]], p11 = mesh.p[mesh.vertexIndices[vi + 3]];
            Bounds3f bounds = pbrt.Union(new Bounds3f(p00, p01), new Bounds3f(p10, p11));
            if (mesh.motion != null)
            {
                // (not in pbrt-v4) The box of the vertices at every time holds the patch at every time (a bilinear patch is inside the hull of its vertices)
                for (int corner = 0; corner < 4; ++corner)
                    bounds = mesh.motion.Union(bounds, mesh.vertexIndices[vi + corner]);
            }
            return bounds;
        }

        // (not in pbrt-v4) Whether the vertices of the patch move
        public bool Deforms()
        {
            return GetMesh().motion != null;
        }

        // (not in pbrt-v4) A patch whose corners are those of a parallelogram is that parallelogram
        public override int PolygonCorners(Point3f[] corners)
        {
            BilinearPatchMesh mesh = GetMesh();
            if (mesh.motion != null)
            {
                return 0;
            }
            int vi = 4 * blpIndex;
            Point3f p00 = mesh.p[mesh.vertexIndices[vi]], p10 = mesh.p[mesh.vertexIndices[vi + 1]];
            Point3f p01 = mesh.p[mesh.vertexIndices[vi + 2]], p11 = mesh.p[mesh.vertexIndices[vi + 3]];
            Vector3f edgeU = p10 - p00, edgeV = p01 - p00;
            Float scale = std.max(pbrt.Length(edgeU), pbrt.Length(edgeV));
            if (!(scale > 0) || pbrt.Length(pbrt.Cross(edgeU, edgeV)) <= 1e-6f * scale * scale || pbrt.Length(p11 - (p10 + edgeV)) > 1e-5f * scale)
            {
                return 0;
            }
            corners[0] = p00;
            corners[1] = p10;
            corners[2] = p11;
            corners[3] = p01;
            return 4;
        }

        public override DirectionCone NormalBounds()
        {
            // (not in pbrt-v4) A patch that deforms can face any way
            if (GetMesh().motion != null)
                return DirectionCone.EntireSphere();

            // Get bilinear patch vertices in _p00_, _p01_, _p10_, and _p11_
            BilinearPatchMesh mesh = GetMesh();
            int vi = 4 * blpIndex;
            int[] v = { mesh.vertexIndices[vi], mesh.vertexIndices[vi + 1], mesh.vertexIndices[vi + 2], mesh.vertexIndices[vi + 3] };
            Point3f p00 = mesh.p[v[0]], p10 = mesh.p[v[1]];
            Point3f p01 = mesh.p[v[2]], p11 = mesh.p[v[3]];

            // If patch is a triangle, return bounds for single surface normal
            if (p00 == p10 || p10 == p11 || p11 == p01 || p01 == p00)
            {
                Vector3f dpdu = pbrt.Lerp(0.5f, p10, p11) - pbrt.Lerp(0.5f, p00, p01);
                Vector3f dpdv = pbrt.Lerp(0.5f, p01, p11) - pbrt.Lerp(0.5f, p00, p10);
                Vector3f nTri = pbrt.Normalize(pbrt.Cross(dpdu, dpdv));
                if (mesh.n != null)
                {
                    Normal3f ns = (mesh.n[v[0]] + mesh.n[v[1]] + mesh.n[v[2]] + mesh.n[v[3]]) / 4;
                    nTri = pbrt.FaceForward(nTri, ns);
                }
                else if (mesh.reverseOrientation ^ mesh.transformSwapsHandedness)
                    nTri = -nTri;

                return new DirectionCone(nTri);
            }

            // Compute bilinear patch normal _n00_ at $(0,0)$
            Vector3f n00 = pbrt.Normalize(pbrt.Cross(p10 - p00, p01 - p00));
            if (mesh.n != null)
                n00 = pbrt.FaceForward(n00, mesh.n[v[0]]);
            else if (mesh.reverseOrientation ^ mesh.transformSwapsHandedness)
                n00 = -n00;

            // Compute bilinear patch normals _n10_, _n01_, and _n11_
            Vector3f n10 = pbrt.Normalize(pbrt.Cross(p11 - p10, p00 - p10));
            Vector3f n01 = pbrt.Normalize(pbrt.Cross(p00 - p01, p11 - p01));
            Vector3f n11 = pbrt.Normalize(pbrt.Cross(p01 - p11, p10 - p11));
            if (mesh.n != null)
            {
                n10 = pbrt.FaceForward(n10, mesh.n[v[1]]);
                n01 = pbrt.FaceForward(n01, mesh.n[v[2]]);
                n11 = pbrt.FaceForward(n11, mesh.n[v[3]]);
            }
            else if (mesh.reverseOrientation ^ mesh.transformSwapsHandedness)
            {
                n10 = -n10;
                n01 = -n01;
                n11 = -n11;
            }

            // Compute average normal and return normal bounds for patch
            Vector3f n = pbrt.Normalize(n00 + n10 + n01 + n11);
            Float cosTheta = std.min(std.min(pbrt.Dot(n, n00), pbrt.Dot(n, n01)),
                                     std.min(pbrt.Dot(n, n10), pbrt.Dot(n, n11)));
            return new DirectionCone(n, pbrt.Clamp(cosTheta, -1, 1));
        }

        public override pstd.optional<ShapeIntersection> Intersect(Ray ray, Float tMax = Infinity)
        {
            BilinearPatchMesh mesh = GetMesh();
            int vi = 4 * blpIndex;
            Point3f p00, p10, p01, p11;
            mesh.Points(mesh.vertexIndices[vi], mesh.vertexIndices[vi + 1], mesh.vertexIndices[vi + 2], mesh.vertexIndices[vi + 3], ray.time,
                        out p00, out p10, out p01, out p11);
            pstd.optional<BilinearIntersection> blpIsect = pbrt.IntersectBilinearPatch(ray, tMax, p00, p10, p01, p11);
            if (!blpIsect)
                return default;
            SurfaceInteraction intr = InteractionFromIntersection(mesh, blpIndex, blpIsect.value().uv, ray.time, -ray.d);
            return new ShapeIntersection(intr, blpIsect.value().t);
        }

        public override bool IntersectP(Ray ray, Float tMax = Infinity)
        {
            BilinearPatchMesh mesh = GetMesh();
            int vi = 4 * blpIndex;
            Point3f p00, p10, p01, p11;
            mesh.Points(mesh.vertexIndices[vi], mesh.vertexIndices[vi + 1], mesh.vertexIndices[vi + 2], mesh.vertexIndices[vi + 3], ray.time,
                        out p00, out p10, out p01, out p11);
            return pbrt.IntersectBilinearPatch(ray, tMax, p00, p10, p01, p11);
        }

        public override Float PDF(Interaction intr)
        {
            // Get bilinear patch vertices in _p00_, _p01_, _p10_, and _p11_
            BilinearPatchMesh mesh = GetMesh();
            int vi = 4 * blpIndex;
            int[] v = { mesh.vertexIndices[vi], mesh.vertexIndices[vi + 1], mesh.vertexIndices[vi + 2], mesh.vertexIndices[vi + 3] };
            Point3f p00, p10, p01, p11;
            mesh.Points(v[0], v[1], v[2], v[3], intr.time, out p00, out p10, out p01, out p11);

            // Compute parametric $(u,v)$ of point on bilinear patch
            Point2f uv = intr.uv;
            if (mesh.uv != null)
            {
                // Compute texture coordinates for bilinear patch intersection point
                Point2f uv00 = mesh.uv[v[0]], uv10 = mesh.uv[v[1]];
                Point2f uv01 = mesh.uv[v[2]], uv11 = mesh.uv[v[3]];
                uv = pbrt.InvertBilinear(uv, new pstd.span<Point2f>(new Point2f[] { uv00, uv10, uv01, uv11 }));
            }

            // Compute PDF for sampling the $(u,v)$ coordinates given by _intr.uv_
            Float pdf;
            if (mesh.imageDistribution != null)
                // Return PDF for sampling $(u,v)$ from image distribution
                pdf = mesh.imageDistribution.PDF(uv);
            else if (!IsRectangle(mesh, intr.time))
            {
                // Return PDF for bilinear area sampling
                pstd.span<Float> w = new pstd.span<Float>(new Float[] {
                    pbrt.Length(pbrt.Cross(p10 - p00, p01 - p00)), pbrt.Length(pbrt.Cross(p10 - p00, p11 - p10)),
                    pbrt.Length(pbrt.Cross(p01 - p00, p11 - p01)), pbrt.Length(pbrt.Cross(p11 - p10, p11 - p01)) });
                pdf = pbrt.BilinearPDF(uv, w);
            }
            else
                pdf = 1;

            // Find $\dpdu$ and $\dpdv$ at bilinear patch $(u,v)$
            // Compute $\pt{}$, $\dpdu$, and $\dpdv$ for sampled $(u,v)$
            Point3f pu0 = pbrt.Lerp(uv[1], p00, p01), pu1 = pbrt.Lerp(uv[1], p10, p11);
            Vector3f dpdu = pu1 - pu0;
            Vector3f dpdv = pbrt.Lerp(uv[0], p01, p11) - pbrt.Lerp(uv[0], p00, p10);

            // Return final bilinear patch area sampling PDF
            return pdf / pbrt.Length(pbrt.Cross(dpdu, dpdv));
        }

        public override pstd.optional<ShapeSample> Sample(Point2f u)
        {
            return SampleAt(u, -Infinity);
        }

        // (not in pbrt-v4) A point on a patch that deforms at a time, with the density by area at that time
        public override pstd.optional<ShapeSample> Sample(Point2f u, Float time)
        {
            pstd.optional<ShapeSample> ss = SampleAt(u, time);
            if (ss)
                ss.Ref().intr.time = time;
            return ss;
        }

        private pstd.optional<ShapeSample> SampleAt(Point2f u, Float time)
        {
            BilinearPatchMesh mesh = GetMesh();
            int vi = 4 * blpIndex;
            int[] v = { mesh.vertexIndices[vi], mesh.vertexIndices[vi + 1], mesh.vertexIndices[vi + 2], mesh.vertexIndices[vi + 3] };
            Point3f p00, p10, p01, p11;
            mesh.Points(v[0], v[1], v[2], v[3], time, out p00, out p10, out p01, out p11);

            // Sample bilinear patch parametric $(u,v)$ coordinates
            Float pdf = 1;
            Point2f uv;
            if (mesh.imageDistribution != null)
                // Sample patch according to image distribution
                uv = mesh.imageDistribution.Sample(u, &pdf);
            else if (!IsRectangle(mesh, time))
            {
                // Sample patch $(u,v)$ with approximate uniform area sampling
                // Initialize _w_ array with differential area at bilinear patch corners
                pstd.span<Float> w = new pstd.span<Float>(new Float[] {
                    pbrt.Length(pbrt.Cross(p10 - p00, p01 - p00)), pbrt.Length(pbrt.Cross(p10 - p00, p11 - p10)),
                    pbrt.Length(pbrt.Cross(p01 - p00, p11 - p01)), pbrt.Length(pbrt.Cross(p11 - p10, p11 - p01)) });

                uv = pbrt.SampleBilinear(u, w);
                pdf = pbrt.BilinearPDF(uv, w);
            }
            else
                uv = u;

            // Compute bilinear patch geometric quantities at sampled $(u,v)$
            // Compute $\pt{}$, $\dpdu$, and $\dpdv$ for sampled $(u,v)$
            Point3f pu0 = pbrt.Lerp(uv[1], p00, p01), pu1 = pbrt.Lerp(uv[1], p10, p11);
            Point3f p = pbrt.Lerp(uv[0], pu0, pu1);
            Vector3f dpdu = pu1 - pu0;
            Vector3f dpdv = pbrt.Lerp(uv[0], p01, p11) - pbrt.Lerp(uv[0], p00, p10);
            if (pbrt.LengthSquared(dpdu) == 0 || pbrt.LengthSquared(dpdv) == 0)
                return default;

            // Compute $(s,t)$ coordinates at sampled $(u,v)$
            Point2f st = uv;
            if (mesh.uv != null)
            {
                // Compute texture coordinates for bilinear patch intersection point
                Point2f uv00 = mesh.uv[v[0]], uv10 = mesh.uv[v[1]];
                Point2f uv01 = mesh.uv[v[2]], uv11 = mesh.uv[v[3]];
                st = pbrt.Lerp(uv[0], pbrt.Lerp(uv[1], uv00, uv01), pbrt.Lerp(uv[1], uv10, uv11));
            }

            // Compute surface normal for sampled bilinear patch $(u,v)$
            Normal3f n = (Normal3f)pbrt.Normalize(pbrt.Cross(dpdu, dpdv));
            // Flip normal if necessary
            if (mesh.n != null)
            {
                // Compute shading normals for bilinear patch intersection point
                Normal3f n00 = mesh.n[v[0]], n10 = mesh.n[v[1]];
                Normal3f n01 = mesh.n[v[2]], n11 = mesh.n[v[3]];
                Normal3f ns = pbrt.Lerp(uv[0], pbrt.Lerp(uv[1], n00, n01), pbrt.Lerp(uv[1], n10, n11));
                n = pbrt.FaceForward(n, ns);
            }
            else if (mesh.reverseOrientation ^ mesh.transformSwapsHandedness)
                n = -n;

            // Compute _pError_ for sampled bilinear patch $(u,v)$
            Point3f pAbsSum = pbrt.Abs(p00) + pbrt.Abs(p01) + pbrt.Abs(p10) + pbrt.Abs(p11);
            Vector3f pError = pbrt.gamma(6) * (Vector3f)pAbsSum;

            // Return _ShapeSample_ for sampled bilinear patch point
            return new ShapeSample(new Interaction(new Point3fi(p, pError), n, st),
                                   pdf / pbrt.Length(pbrt.Cross(dpdu, dpdv)));
        }

        // (not in pbrt-v4) Whether the reference point is on the plane of the patch, within its error bounds and the rounding of this test. Sampling the spherical
        // rectangle from a point a hair above the patch is right (the patch fills the hemisphere seen from it), but pbrt-v4 also does it for a point on the
        // patch itself (where a ray hit an emitter that has a BSDF: that surface sees no light from its own plane), and the estimate of the light that the patch
        // sends to itself is then the one of the hemisphere (pi times the radiance) instead of 0. Such a point is sampled by area, as for the triangle
        // (whose solid angle from a point on its plane is 0): the cosine at the sampled point on the patch makes the density infinite, and the sample is dropped.
        internal static bool ReferencePointOnPlane(ShapeSampleContext ctx, Point3f p00, Point3f p10, Point3f p01)
        {
            const Float rounding = 4 * pbrt.MachineEpsilon;
            Vector3f planeNormal = pbrt.Cross(p10 - p00, p01 - p00);
            Vector3f toReference = ctx.p() - p00;
            Vector3f absoluteNormal = pbrt.Abs(planeNormal);
            Float bound = pbrt.Dot(absoluteNormal, ctx.pi.Error() + rounding * pbrt.Abs(toReference));
            return std.abs(pbrt.Dot(planeNormal, toReference)) <= bound;
        }

        public override Float PDF(ShapeSampleContext ctx, Vector3f wi)
        {
            // Get bilinear patch vertices in _p00_, _p01_, _p10_, and _p11_
            BilinearPatchMesh mesh = GetMesh();
            int vi = 4 * blpIndex;
            int[] v = { mesh.vertexIndices[vi], mesh.vertexIndices[vi + 1], mesh.vertexIndices[vi + 2], mesh.vertexIndices[vi + 3] };
            Point3f p00, p10, p01, p11;
            mesh.Points(v[0], v[1], v[2], v[3], ctx.time, out p00, out p10, out p01, out p11);

            // Compute solid angle PDF for sampling bilinear patch from _ctx_
            // Intersect sample ray with shape geometry
            Ray ray = ctx.SpawnRay(wi);
            pstd.optional<ShapeIntersection> isect = Intersect(ray);
            if (!isect)
                return 0;

            // Compute PDF for sampling the intersection point
            // Test for rectangle and compute solid angle
            Vector3f v00 = pbrt.Normalize(p00 - ctx.p()), v10 = pbrt.Normalize(p10 - ctx.p());
            Vector3f v01 = pbrt.Normalize(p01 - ctx.p()), v11 = pbrt.Normalize(p11 - ctx.p());
            if (!IsRectangle(mesh, ctx.time) || mesh.imageDistribution != null ||
                pbrt.SphericalQuadArea(v00, v10, v11, v01) <= MinSphericalSampleArea || ReferencePointOnPlane(ctx, p00, p10, p01))
            {
                // Return solid angle PDF for area-sampled bilinear patch
                Float pdf = PDF(isect.value().intr) * (pbrt.DistanceSquared(ctx.p(), isect.value().intr.p()) /
                                                       pbrt.AbsDot(isect.value().intr.n, -wi));
                return pbrt.IsInf(pdf) ? 0 : pdf;
            }
            else
            {
                // Return PDF for sampled bilinear patch
                Float pdf = 1 / pbrt.SphericalQuadArea(v00, v10, v11, v01);
                if (ctx.ns != new Normal3f(0, 0, 0))
                {
                    // Compute $\cos\theta$ weights for rectangle seen from reference point
                    pstd.span<Float> w = new pstd.span<Float>(new Float[] {
                        std.max<Float>(0.01f, pbrt.AbsDot(v00, ctx.ns)), std.max<Float>(0.01f, pbrt.AbsDot(v10, ctx.ns)),
                        std.max<Float>(0.01f, pbrt.AbsDot(v01, ctx.ns)), std.max<Float>(0.01f, pbrt.AbsDot(v11, ctx.ns)) });
                    Point2f u = pbrt.InvertSphericalRectangleSample(ctx.p(), p00, p10 - p00, p01 - p00,
                                                                       isect.value().intr.p());
                    return pbrt.BilinearPDF(u, w) * pdf;
                }
                else
                    return pdf;
            }
        }

        public override pstd.optional<ShapeSample> Sample(ShapeSampleContext ctx, Point2f u)
        {
            // Get bilinear patch vertices in _p00_, _p01_, _p10_, and _p11_
            BilinearPatchMesh mesh = GetMesh();
            int vi = 4 * blpIndex;
            int[] v = { mesh.vertexIndices[vi], mesh.vertexIndices[vi + 1], mesh.vertexIndices[vi + 2], mesh.vertexIndices[vi + 3] };
            Point3f p00, p10, p01, p11;
            mesh.Points(v[0], v[1], v[2], v[3], ctx.time, out p00, out p10, out p01, out p11);

            // Sample bilinear patch using uniform area sampling
            // Compute solid angle of bilinear patch and test against threshold
            Vector3f v00 = pbrt.Normalize(p00 - ctx.p()), v10 = pbrt.Normalize(p10 - ctx.p());
            Vector3f v01 = pbrt.Normalize(p01 - ctx.p()), v11 = pbrt.Normalize(p11 - ctx.p());
            if (!IsRectangle(mesh, ctx.time) || mesh.imageDistribution != null ||
                pbrt.SphericalQuadArea(v00, v10, v11, v01) <= MinSphericalSampleArea || ReferencePointOnPlane(ctx, p00, p10, p01))
            {
                // Sample shape by area and compute incident direction _wi_
                pstd.optional<ShapeSample> ss = SampleAt(u, ctx.time);
                pbrt.DCHECK(ss);
                ss.Ref().intr.time = ctx.time;
                Vector3f wi = ss.value().intr.p() - ctx.p();
                if (pbrt.LengthSquared(wi) == 0)
                    return default;
                wi = pbrt.Normalize(wi);

                // Convert area sampling PDF in _ss_ to solid angle measure
                ss.Ref().pdf /= pbrt.AbsDot(ss.value().intr.n, -wi) / pbrt.DistanceSquared(ctx.p(), ss.value().intr.p());
                if (pbrt.IsInf(ss.value().pdf))
                    return default;

                return ss;
            }

            // Sample spherical rectangle at reference point
            // Warp sample _u_ to account for incident $\cos\theta$ factor
            Float pdf = 1;
            if (ctx.ns != new Normal3f(0, 0, 0))
            {
                // Compute $\cos\theta$ weights for rectangle seen from reference point
                pstd.span<Float> w = new pstd.span<Float>(new Float[] {
                    std.max<Float>(0.01f, pbrt.AbsDot(v00, ctx.ns)), std.max<Float>(0.01f, pbrt.AbsDot(v10, ctx.ns)),
                    std.max<Float>(0.01f, pbrt.AbsDot(v01, ctx.ns)), std.max<Float>(0.01f, pbrt.AbsDot(v11, ctx.ns)) });
                u = pbrt.SampleBilinear(u, w);
                pdf *= pbrt.BilinearPDF(u, w);
            }

            Vector3f eu = p10 - p00, ev = p01 - p00;
            Float quadPDF;
            Point3f p = pbrt.SampleSphericalRectangle(ctx.p(), p00, eu, ev, u, &quadPDF);
            pdf *= quadPDF;

            // Compute $(u,v)$ and surface normal for sampled point on rectangle
            Point2f uv = new Point2f(pbrt.Dot(p - p00, eu) / pbrt.DistanceSquared(p10, p00),
                                     pbrt.Dot(p - p00, ev) / pbrt.DistanceSquared(p01, p00));
            Normal3f n = (Normal3f)pbrt.Normalize(pbrt.Cross(eu, ev));
            // Flip normal if necessary
            if (mesh.n != null)
            {
                // Compute shading normals for bilinear patch intersection point
                Normal3f n00 = mesh.n[v[0]], n10 = mesh.n[v[1]];
                Normal3f n01 = mesh.n[v[2]], n11 = mesh.n[v[3]];
                Normal3f ns = pbrt.Lerp(uv[0], pbrt.Lerp(uv[1], n00, n01), pbrt.Lerp(uv[1], n10, n11));
                n = pbrt.FaceForward(n, ns);
            }
            else if (mesh.reverseOrientation ^ mesh.transformSwapsHandedness)
                n = -n;

            // Compute $(s,t)$ texture coordinates for sampled $(u,v)$
            Point2f st = uv;
            if (mesh.uv != null)
            {
                // Compute texture coordinates for bilinear patch intersection point
                Point2f uv00 = mesh.uv[v[0]], uv10 = mesh.uv[v[1]];
                Point2f uv01 = mesh.uv[v[2]], uv11 = mesh.uv[v[3]];
                st = pbrt.Lerp(uv[0], pbrt.Lerp(uv[1], uv00, uv01), pbrt.Lerp(uv[1], uv10, uv11));
            }

            return new ShapeSample(new Interaction(p, n, ctx.time, st), pdf);
        }

        // (not in pbrt-v4) The corners (p00, p10, p01, p11, in render space), the texture coordinates at the corners (null without) and the face index,
        // for the diced displacement
        public void GetCorners(out Point3f[] p, out Point2f[] uv, out int faceIndex)
        {
            BilinearPatchMesh mesh = GetMesh();
            int vi = 4 * blpIndex;
            p = new Point3f[4];
            uv = mesh.uv != null ? new Point2f[4] : null;
            for (int i = 0; i < 4; ++i)
            {
                p[i] = mesh.p[mesh.vertexIndices[vi + i]];
                if (uv != null)
                {
                    uv[i] = mesh.uv[mesh.vertexIndices[vi + i]];
                }
            }
            faceIndex = mesh.faceIndices != null ? mesh.faceIndices[blpIndex] : 0;
        }

        // BilinearPatch Private Methods
        BilinearPatchMesh GetMesh() { return allMeshes[meshIndex]; }

        // (not in pbrt-v4, "sms") The plane of the patch in render space where its four corners are in one plane (a point of it, the mean of the corners, and
        // the unit normal); false where the patch is curved or deforms
        public bool AnalyticPlane(out Point3f point, out Vector3f normal)
        {
            point = new Point3f(0, 0, 0);
            normal = new Vector3f(0, 0, 0);
            BilinearPatchMesh mesh = GetMesh();
            if (mesh.motion != null)
            {
                return false;
            }
            int vi = 4 * blpIndex;
            Point3f p00 = mesh.p[mesh.vertexIndices[vi]];
            Point3f p10 = mesh.p[mesh.vertexIndices[vi + 1]];
            Point3f p01 = mesh.p[mesh.vertexIndices[vi + 2]];
            Point3f p11 = mesh.p[mesh.vertexIndices[vi + 3]];
            Vector3f cross = pbrt.Cross(p10 - p00, p01 - p00);
            Float length = pbrt.Length(cross);
            if (!(length > 0))
            {
                return false;
            }
            normal = cross / length;
            Float scale = length + pbrt.Length(p11 - p00);
            if (std.abs(pbrt.Dot(normal, p11 - p00)) > 1e-5f * scale)
            {
                return false;
            }
            point = new Point3f(0.25f * (p00.x + p10.x + p01.x + p11.x), 0.25f * (p00.y + p10.y + p01.y + p11.y), 0.25f * (p00.z + p10.z + p01.z + p11.z));
            return true;
        }

        public override string ToString()
        {
            return pbrt.StringPrintf("[ BilinearPatch meshIndex: %d blpIndex: %d area: %f ]", meshIndex, blpIndex,
                                        area);
        }

        // BilinearPatch Private Members
        int meshIndex, blpIndex;
        Float area;
    }

    // Shape factory (Shape::Create from shapes.cpp)
    public abstract unsafe partial class Shape
    {
        // STAT_COUNTER("Geometry/Spheres", nSpheres); etc.
        [ThreadStatic] static long nSpheres, nCylinders, nDisks, displacedTrisDelta;
        static StatRegisterer STATS_REG_SHAPE = new StatRegisterer((StatsAccumulator accum) =>
        {
            accum.ReportCounter("Geometry/Spheres", nSpheres);
            nSpheres = 0;
            accum.ReportCounter("Geometry/Cylinders", nCylinders);
            nCylinders = 0;
            accum.ReportCounter("Geometry/Disks", nDisks);
            nDisks = 0;
            accum.ReportCounter("Geometry/Triangles added from displacement mapping", displacedTrisDelta);
            displacedTrisDelta = 0;
        });

        // (not in pbrt-v4) "string displacementmode" of a triangle mesh with a "texture displacement": "tessellate" (the default, the edges are split to
        // "edgelength" and the vertices displaced) or "shell" (Shape "displacedmesh": no tessellation)
        static bool ShellModeRequested(string name, ParameterDictionary parameters, FileLoc loc)
        {
            string mode = parameters.GetOneString("displacementmode", "tessellate");
            if (mode != "tessellate" && mode != "shell")
                pbrt.ErrorExit(loc, name + ": \"displacementmode\" must be \"tessellate\" or \"shell\".");
            return mode == "shell" && parameters.GetTexture("displacement").Length != 0;
        }

        // The mesh of the parameters of a trianglemesh, for the displacement
        static TriQuadMesh TriangleMeshData(ParameterDictionary parameters, FileLoc loc)
        {
            TriQuadMesh result = new TriQuadMesh();
            List<int> indices = parameters.GetIntArray("indices");
            List<Point3f> points = parameters.GetPoint3fArray("P");
            if (indices.Count == 0 && points.Count == 3)
                indices = new List<int> { 0, 1, 2 };
            if (indices.Count == 0 || points.Count == 0 || indices.Count % 3 != 0)
                pbrt.ErrorExit(loc, "trianglemesh: \"indices\" (a multiple of 3) and \"P\" are required.");
            List<Point2f> uvs = parameters.GetPoint2fArray("uv");
            List<Normal3f> normals = parameters.GetNormal3fArray("N");
            foreach (int i in indices)
                if (i < 0 || i >= points.Count)
                    pbrt.ErrorExit(loc, "trianglemesh: vertex index out of range.");
            foreach (Point3f p in points)
                result.p.push_back(p);
            foreach (int i in indices)
                result.triIndices.push_back(i);
            if (uvs.Count == points.Count)
                foreach (Point2f uv in uvs)
                    result.uv.push_back(uv);
            if (normals.Count == points.Count)
                foreach (Normal3f n in normals)
                    result.n.push_back(n);
            return result;
        }

        // (not in pbrt-v4) The motion of the vertices of a "plymesh": "filename1", "filename2", ... are the files of the later keys (with
        // the same vertices), or "V", "A", ... as a "trianglemesh"
        static void ReadMeshMotion(TriangleMesh mesh, string filename, Transform renderFromObject, bool reverseOrientation,
                                   ParameterDictionary parameters, FileLoc loc)
        {
            VertexMotion motion = VertexMotion.Read(parameters, mesh.p, renderFromObject, "mesh \"" + filename + "\"", loc, (int k) =>
            {
                string keyFilename = parameters.GetOneString("filename" + k, "");
                if (keyFilename.Length == 0)
                    return null;
                return TriQuadMesh.ReadPLY(pbrt.ResolveFilename(keyFilename)).p.ToArray();
            });
            if (motion != null)
                Triangle.ApplyMotion(mesh, motion, parameters, renderFromObject, reverseOrientation, loc);
        }

        // The displacement of a triangle and quad mesh by tessellation ("texture displacement", "vectormap"), and its shapes
        static pstd.vector<Shape> TriQuadShapes(TriQuadMesh plyMesh, string filename, Transform renderFromObject, bool reverseOrientation,
                                                ParameterDictionary parameters, IDictionary<string, FloatTexture> floatTextures, FileLoc loc,
                                                Allocator alloc)
        {
            pstd.vector<Shape> shapes = new pstd.vector<Shape>();
            Float edgeLength = parameters.GetOneFloat("edgelength", 1.0f);
            edgeLength *= pbrt.Options.displacementEdgeScale;

            string vectorMapName = parameters.GetOneString("vectormap", "");
            string displacementTexName = parameters.GetTexture("displacement");
            // (not in pbrt-v4) A displaced mesh is tessellated, so its vertices are not those of the keys or the velocities
            bool displaced = vectorMapName.Length != 0 || displacementTexName.Length != 0;
            if (displaced && (parameters.GetVector3fArray("V").Count != 0 || parameters.GetPoint3fArray("P1").Count != 0 ||
                              parameters.GetOneString("filename1", "").Length != 0))
                pbrt.Warning(loc, "A displaced mesh does not deform (\"P1\", ..., \"filename1\", ... or \"V\" are ignored).");
            if (vectorMapName.Length != 0)
            {
                if (displacementTexName.Length != 0)
                    pbrt.ErrorExit(loc, "plymesh: \"displacement\" and \"vectormap\" cannot both be given.");
                string vectorSpace = parameters.GetOneString("vectorspace", "tangent");
                if (vectorSpace != "tangent" && vectorSpace != "object")
                    pbrt.ErrorExit(loc, "plymesh: \"vectorspace\" must be \"tangent\" or \"object\".");
                VectorMapImage vectorImage = new VectorMapImage(pbrt.ResolveFilename(vectorMapName),
                                                                parameters.GetOneFloat("vectorscale", 1),
                                                                parameters.GetOneFloat("vectorbias", 0));
                pbrt.LOG_VERBOSE("Starting to vector displace mesh \"%s\" with \"%s\"", filename, vectorMapName);
                int origVectorTriCount = (int)(plyMesh.triIndices.size() / 3);
                Transform vectorRfo = renderFromObject;
                plyMesh = plyMesh.Displace(
                    (Point3f v0, Point3f v1) => pbrt.Distance(vectorRfo.Apply(v0), vectorRfo.Apply(v1)), edgeLength,
                    (TriQuadMesh refined) => VectorTessellation.Apply(refined, vectorImage, vectorSpace == "tangent"), loc);
                displacedTrisDelta += (long)(plyMesh.triIndices.size() / 3) - origVectorTriCount;
            }
            else if (displacementTexName.Length != 0)
            {
                if (!floatTextures.TryGetValue(displacementTexName, out FloatTexture displacement))
                    pbrt.ErrorExit(loc, pbrt.StringPrintf("%s: no such texture defined.", displacementTexName));

                pbrt.LOG_VERBOSE("Starting to displace mesh \"%s\" with \"%s\"", filename, displacementTexName);

                int origTriCount = (int)(plyMesh.triIndices.size() / 3);
                Transform rfo = renderFromObject;
                Float displacementScale = parameters.GetOneFloat("displacementscale", 1), displacementOffset = parameters.GetOneFloat("displacementoffset", 0);
                plyMesh = plyMesh.Displace(
                    (Point3f v0, Point3f v1) =>
                    {
                        v0 = rfo.Apply(v0);
                        v1 = rfo.Apply(v1);
                        return pbrt.Distance(v0, v1);
                    },
                    edgeLength,
                    (Point3f[] p, Normal3f[] n, Point2f[] uv, int nVertices) =>
                    {
                        pbrt.ParallelFor(0, nVertices, (int i) =>
                        {
                            TextureEvalContext ctx = default;
                            ctx.p = p[i];
                            ctx.uv = uv[i];
                            Float d = displacementScale * new UniversalTextureEvaluator().Apply(displacement, ctx) + displacementOffset;
                            p[i] += (Vector3f)(d * n[i]);
                        });
                    },
                    loc);

                pbrt.LOG_VERBOSE("Finished displacing mesh \"%s\" with \"%s\" -> %d tris", filename,
                                    displacementTexName, plyMesh.triIndices.size() / 3);
                displacedTrisDelta += (long)(plyMesh.triIndices.size() / 3) - origTriCount;
            }

            if (!plyMesh.triIndices.empty())
            {
                TriangleMesh mesh = new TriangleMesh(renderFromObject, reverseOrientation, plyMesh.triIndices,
                                                     plyMesh.p, new pstd.vector<Vector3f>(), plyMesh.n,
                                                     plyMesh.uv, plyMesh.faceIndices, alloc);
                if (!displaced)
                    ReadMeshMotion(mesh, filename, renderFromObject, reverseOrientation, parameters, loc);
                shapes = Triangle.CreateTriangles(mesh, alloc);
            }

            // (not in pbrt-v4) "string quads": "bilinear" (the default, as pbrt-v4), "quad" (Quad shapes, see shapes_quad.cs) or "triangles"
            string quadMode = parameters.GetOneString("quads", "bilinear");
            if (quadMode != "bilinear" && quadMode != "quad" && quadMode != "triangles")
                pbrt.ErrorExit(loc, "\"quads\" must be \"bilinear\", \"quad\" or \"triangles\".");
            if (!plyMesh.quadIndices.empty() && quadMode == "quad")
            {
                // The quads of a TriQuadMesh are in the order of a bilinear patch (p00, p10, p01, p11); a Quad takes them in order around the quad
                List<int> around = new List<int>();
                for (int i = 0; i < (int)plyMesh.quadIndices.size(); i += 4)
                {
                    around.Add(plyMesh.quadIndices[i]);
                    around.Add(plyMesh.quadIndices[i + 1]);
                    around.Add(plyMesh.quadIndices[i + 3]);
                    around.Add(plyMesh.quadIndices[i + 2]);
                }
                pstd.vector<Shape> quads = Quad.CreateShapes(renderFromObject, reverseOrientation, around, new List<Point3f>(plyMesh.p.ToArray()),
                                                             new List<Normal3f>(plyMesh.n.ToArray()), new List<Point2f>(plyMesh.uv.ToArray()),
                                                             plyMesh.faceIndices.size() == plyMesh.quadIndices.size() / 4 ? new List<int>(plyMesh.faceIndices.ToArray()) : new List<int>(),
                                                             Quad.ParseSampling(parameters.GetOneString("sampling", "solidangle"), loc), alloc);
                for (int i = 0; i < (int)quads.size(); ++i)
                    shapes.push_back(quads[i]);
            }
            else if (!plyMesh.quadIndices.empty() && quadMode == "triangles")
            {
                TriQuadMesh converted = plyMesh.Clone();
                converted.triIndices = new pstd.vector<int>();
                converted.faceIndices = new pstd.vector<int>();
                converted.ConvertToOnlyTriangles();
                TriangleMesh quadTriangles = new TriangleMesh(renderFromObject, reverseOrientation, converted.triIndices, converted.p,
                                                              new pstd.vector<Vector3f>(), converted.n, converted.uv, converted.faceIndices, alloc);
                if (!displaced)
                    ReadMeshMotion(quadTriangles, filename, renderFromObject, reverseOrientation, parameters, loc);
                pstd.vector<Shape> quadTris = Triangle.CreateTriangles(quadTriangles, alloc);
                for (int i = 0; i < (int)quadTris.size(); ++i)
                    shapes.push_back(quadTris[i]);
            }
            else if (!plyMesh.quadIndices.empty())
            {
                BilinearPatchMesh mesh = new BilinearPatchMesh(renderFromObject, reverseOrientation,
                                                               plyMesh.quadIndices, plyMesh.p, plyMesh.n,
                                                               plyMesh.uv, plyMesh.faceIndices,
                                                               null /* image dist */, alloc);
                if (!displaced)
                    mesh.motion = VertexMotion.Read(parameters, mesh.p, renderFromObject, "mesh \"" + filename + "\"", loc, (int k) =>
                    {
                        string keyFilename = parameters.GetOneString("filename" + k, "");
                        return keyFilename.Length == 0 ? null : TriQuadMesh.ReadPLY(pbrt.ResolveFilename(keyFilename)).p.ToArray();
                    });
                pstd.vector<Shape> quadMesh = BilinearPatch.CreatePatches(mesh, alloc);
                for (int i = 0; i < (int)quadMesh.size(); ++i)
                    shapes.push_back(quadMesh[i]);
            }

            return shapes;
        }

        public static pstd.vector<Shape> Create(string name, Transform renderFromObject, Transform objectFromRender,
                                                bool reverseOrientation, ParameterDictionary parameters,
                                                IDictionary<string, FloatTexture> floatTextures, FileLoc loc,
                                                Allocator alloc)
        {
            // (not in pbrt-v4) A shape with a "texture displacement" is diced (dicing.cs); every other shape is created exactly as before
            if (DicedShapes.TryCreate(name, renderFromObject, objectFromRender, reverseOrientation, parameters, floatTextures, loc, alloc,
                                      out pstd.vector<Shape> diced))
            {
                if (diced.empty())
                    pbrt.ErrorExit(loc, pbrt.StringPrintf("%s: unable to create shape.", name));
                return diced;
            }
            return CreateExact(name, renderFromObject, objectFromRender, reverseOrientation, parameters, floatTextures, loc, alloc);
        }

        // The shape without dicing
        public static pstd.vector<Shape> CreateExact(string name, Transform renderFromObject, Transform objectFromRender,
                                                     bool reverseOrientation, ParameterDictionary parameters,
                                                     IDictionary<string, FloatTexture> floatTextures, FileLoc loc,
                                                     Allocator alloc)
        {
            pstd.vector<Shape> shapes = new pstd.vector<Shape>();
            if (name == "planet")
            {
                shapes.push_back(PlanetShape.Create(renderFromObject, reverseOrientation, parameters, loc));
            }
            else if (name == "sphere")
            {
                shapes.push_back(Sphere.Create(renderFromObject, objectFromRender, reverseOrientation, parameters, loc, alloc));
                ++nSpheres;
            }
            // Create remaining quadrics
            else if (name == "cylinder")
            {
                shapes.push_back(Cylinder.Create(renderFromObject, objectFromRender, reverseOrientation, parameters, loc, alloc));
                ++nCylinders;
            }
            else if (name == "disk")
            {
                shapes.push_back(Disk.Create(renderFromObject, objectFromRender, reverseOrientation, parameters, loc, alloc));
                ++nDisks;
            }
            else if (name == "cone")
            {
                shapes.push_back(Cone.Create(renderFromObject, objectFromRender, reverseOrientation, parameters, loc, alloc));
            }
            else if (name == "paraboloid")
            {
                shapes.push_back(Paraboloid.Create(renderFromObject, objectFromRender, reverseOrientation, parameters, loc, alloc));
            }
            else if (name == "hyperboloid")
            {
                shapes.push_back(Hyperboloid.Create(renderFromObject, objectFromRender, reverseOrientation, parameters, loc, alloc));
            }
            else if (name == "torus")
            {
                shapes.push_back(Torus.Create(renderFromObject, objectFromRender, reverseOrientation, parameters, loc, alloc));
            }
            else if (ClosedSolid.IsSolid(name))
            {
                shapes.push_back(ClosedSolid.Create(name, renderFromObject, objectFromRender, reverseOrientation, parameters, loc, alloc));
            }
            else if (name == "sdf")
            {
                shapes.push_back(SdfShape.Create(renderFromObject, objectFromRender, reverseOrientation, parameters, loc, alloc));
            }
            else if (name == "catmarksubdiv")
            {
                shapes = SubdivisionSurface.Create(renderFromObject, objectFromRender, reverseOrientation, parameters, loc);
            }
            else if (name == "subdivisionmesh")
            {
                shapes = SubdivisionMeshes.Create(renderFromObject, objectFromRender, reverseOrientation, parameters, loc, alloc);
            }
            else if (name == "curvedpatches")
            {
                shapes = CurvedPatches.Create(renderFromObject, objectFromRender, reverseOrientation, parameters, loc);
            }
            else if (name == "ribbon")
            {
                shapes = Ribbons.Create(renderFromObject, objectFromRender, reverseOrientation, parameters, loc);
            }
            else if (name == "ribbon3")
            {
                shapes = Ribbons3.Create(renderFromObject, objectFromRender, reverseOrientation, parameters, loc);
            }
            else if (name == "ribbon2")
            {
                shapes = Ribbons2.Create(renderFromObject, objectFromRender, reverseOrientation, parameters, loc);
            }
            else if (name == "rocap")
            {
                shapes = Rocaps.Create(renderFromObject, objectFromRender, reverseOrientation, parameters, loc, false);
            }
            else if (name == "hairfile")
            {
                // ("shape" "mesh": the strands as the triangles of one mesh)
                shapes = parameters.GetOneString("shape", "rocap") == "mesh"
                             ? CreateExact("trianglemesh", renderFromObject, objectFromRender, reverseOrientation, HairFile.Mesh(parameters, loc), floatTextures, loc, alloc)
                             : HairFile.Create(renderFromObject, objectFromRender, reverseOrientation, parameters, loc, alloc);
            }
            else if (name == "rocylinder")
            {
                shapes = Rocaps.Create(renderFromObject, objectFromRender, reverseOrientation, parameters, loc, true);
            }
            else if (name == "sweep")
            {
                // (not in pbrt-v4) A cross section that is a Bezier curve, carried along a cubic Bezier curve (sweep.cs)
                shapes = Sweeps.Create(renderFromObject, objectFromRender, reverseOrientation, parameters, loc);
            }
            else if (name == "displacedmesh")
            {
                shapes = DisplacedTriangle.Create(renderFromObject, reverseOrientation, parameters, floatTextures, loc);
            }
            else if (name == "polygon" || name == "generalpolygon" || name == "pointspolygons" || name == "pointsgeneralpolygons")
            {
                shapes = Polygons.Create(name, renderFromObject, reverseOrientation, parameters, loc, alloc);
            }
            else if (name == "points")
            {
                shapes = Points.Create(renderFromObject, objectFromRender, reverseOrientation, parameters, loc, alloc);
            }
            else if (name == "teapot" || (name == "geometry" && parameters.GetOneString("type", "teapot") == "teapot"))
            {
                shapes = Teapot.Create(renderFromObject, objectFromRender, reverseOrientation, parameters, loc, alloc);
            }
            else if (name == "volume")
            {
                shapes = Volumes.Create(renderFromObject, objectFromRender, reverseOrientation, parameters, loc, alloc);
            }
            else if (name == "curves")
            {
                shapes = RenderManCurves.Create(renderFromObject, objectFromRender, reverseOrientation, parameters, loc, alloc);
            }
            else if (name == "gpis")
            {
                // (not in pbrt-v4) Gaussian process implicit surfaces (gpisshape.cs)
                shapes = Gpis.Create(renderFromObject, objectFromRender, reverseOrientation, parameters, loc, alloc);
            }
            else if (name == "fieldmesh")
            {
                // (not in pbrt-v4) a triangle mesh of an implicit field by dual contouring (fieldmesh.cs)
                shapes = FieldMesh.Create(renderFromObject, objectFromRender, reverseOrientation, parameters, loc, alloc);
            }
            else if (name == "scgpis")
            {
                // (not in pbrt-v4) sparse convolution Gaussian process implicit surfaces (scgpis.cs)
                shapes = ScGpis.Create(renderFromObject, objectFromRender, reverseOrientation, parameters, loc, alloc);
            }
            else if (name == "blobby")
            {
                shapes = Blobbies.Create(renderFromObject, objectFromRender, reverseOrientation, parameters, loc, alloc);
            }
            else if (name == "procedural")
            {
                shapes = Procedurals.Create(renderFromObject, objectFromRender, reverseOrientation, parameters, loc, alloc);
            }
            else if (name == "nupatch")
            {
                shapes = NurbsPatch.Create(renderFromObject, objectFromRender, reverseOrientation, parameters, loc, alloc);
            }
            else if (name == "patch" || name == "patchmesh")
            {
                shapes = Patches.CreateMesh(name, renderFromObject, objectFromRender, reverseOrientation, parameters, loc, alloc);
            }
            else if (name == "bilinearmesh")
            {
                BilinearPatchMesh mesh = BilinearPatch.CreateMesh(renderFromObject, reverseOrientation, parameters, loc, alloc);
                if (mesh != null)
                    shapes = BilinearPatch.CreatePatches(mesh, alloc);
            }
            else if (name == "quadmesh")
            {
                shapes = Quad.Create(renderFromObject, reverseOrientation, parameters, loc, alloc);
            }
            else if (name == "quadmesh2")
            {
                shapes = Quad.Create(renderFromObject, reverseOrientation, parameters, loc, alloc, true);
            }
            else if (name == "ngonmesh2")
            {
                shapes = Ngon.Create(renderFromObject, reverseOrientation, parameters, loc, alloc, true);
            }
            else if (name == "rectanglemesh")
            {
                shapes = Rectangle.Create(renderFromObject, reverseOrientation, parameters, loc, alloc);
            }
            else if (name == "rectanglemesh2")
            {
                shapes = Rectangle.Create(renderFromObject, reverseOrientation, parameters, loc, alloc, true);
            }
            else if (name == "ngonmesh")
            {
                shapes = Ngon.Create(renderFromObject, reverseOrientation, parameters, loc, alloc);
            }
            // Create multiple-_Shape_ types
            else if (name == "curve")
                shapes = Curve.Create(renderFromObject, objectFromRender, reverseOrientation, parameters, loc, alloc);
            else if (name == "trianglemesh")
            {
                // (not in pbrt-v4) with a "texture displacement" the mesh is displaced as a plymesh is (see docs/displacement.md)
                if (parameters.GetTexture("displacement").Length != 0)
                {
                    if (ShellModeRequested(name, parameters, loc))
                    {
                        shapes = DisplacedTriangle.Create(renderFromObject, reverseOrientation, parameters, floatTextures, loc);
                    }
                    else
                    {
                        shapes = TriQuadShapes(TriangleMeshData(parameters, loc), "trianglemesh", renderFromObject, reverseOrientation, parameters, floatTextures, loc, alloc);
                    }
                }
                else
                {
                    TriangleMesh mesh = Triangle.CreateMesh(renderFromObject, reverseOrientation, parameters, loc, alloc);
                    if (mesh != null)
                        shapes = Triangle.CreateTriangles(mesh, alloc);
                }
            }
            else if (name == "plymesh")
            {
                string filename = pbrt.ResolveFilename(parameters.GetOneString("filename", ""));
                if (ShellModeRequested(name, parameters, loc))
                {
                    shapes = DisplacedTriangle.Create(renderFromObject, reverseOrientation, parameters, floatTextures, loc);
                }
                else
                {
                    shapes = TriQuadShapes(TriQuadMesh.ReadPLY(filename), filename, renderFromObject, reverseOrientation, parameters, floatTextures, loc, alloc);
                }
            }
            else if (name == "loopsubdiv")
            {
                int nLevels = parameters.GetOneInt("levels", 3);
                List<int> vertexIndices = parameters.GetIntArray("indices");
                if (vertexIndices.Count == 0)
                    pbrt.ErrorExit(loc, "Vertex indices \"indices\" not provided for " +
                                           "LoopSubdiv shape.");
                List<Point3f> P = parameters.GetPoint3fArray("P");
                if (P.Count == 0)
                    pbrt.ErrorExit(loc, "Vertex positions \"P\" not provided for LoopSubdiv shape.");

                string scheme = parameters.GetOneString("scheme", "loop");

                Transform rfo = renderFromObject;
                TriangleMesh mesh = pbrt.LoopSubdivide(&rfo, reverseOrientation, nLevels,
                                                          new pstd.span<int>(vertexIndices.ToArray()),
                                                          new pstd.span<Point3f>(P.ToArray()), alloc);
                shapes = Triangle.CreateTriangles(mesh, alloc);
            }
            else
                pbrt.ErrorExit(loc, pbrt.StringPrintf("%s: shape type unknown.", name));

            if (shapes.empty())
                pbrt.ErrorExit(loc, pbrt.StringPrintf("%s: unable to create shape.", name));
            return shapes;
        }
    }

}  // namespace pbrt
