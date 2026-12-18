// pbrt is Copyright(c) 1998-2020 Matt Pharr, Wenzel Jakob, and Greg Humphreys.
// The pbrt source code is licensed under the Apache License, Version 2.0.
// SPDX: Apache-2.0
// cpu/primitive.h / cpu/primitive.cpp

using System;

namespace pbrt
{

    // STAT_MEMORY_COUNTER("Memory/Primitives", primitiveMemory);
    // (not tracked: managed objects have no sizeof)

    // Primitive Definition
    // (TaggedPointer over SimplePrimitive, GeometricPrimitive, TransformedPrimitive,
    // AnimatedPrimitive, BVHAggregate, KdTreeAggregate)
    public abstract unsafe partial class Primitive
    {
        // Primitive Interface
        public abstract Bounds3f Bounds();

        public abstract pstd.optional<ShapeIntersection> Intersect(Ray r, Float tMax = Infinity);
        public abstract bool IntersectP(Ray r, Float tMax = Infinity);

        // (not in pbrt-v4) The intersection of the traversal of a BVH: where the ray meets the primitive nearer than tMax, tMax becomes the distance and hit
        // remembers the intersection, without the SurfaceInteraction of a triangle (built by ResolveDeferred, once, for the nearest of the hits: a traversal
        // finds several hits for a ray, and every one of them used to build one). Any other primitive keeps its whole intersection in hit.full.
        public virtual bool IntersectDeferred(in Ray r, ref Float tMax, ref DeferredHit hit)
        {
            pstd.optional<ShapeIntersection> si = Intersect(r, tMax);
            if (!si)
            {
                return false;
            }
            hit.primitive = null;
            hit.full = si.value();
            tMax = si.value().tHit;
            return true;
        }

        public virtual ShapeIntersection ResolveDeferred(in Ray r, in DeferredHit hit)
        {
            return hit.full;
        }

        // (not in pbrt-v4) The triangles that surely stop a shadow ray, for the visibility of lines (linesampling.cs): what is not collected is
        // not known to the lines, which only makes their visible parts longer. Nothing by default.
        public virtual void CollectLineOccluders(LineOccluderBuilder builder) { }

        // (not in pbrt-v4, "sms") The bounds of the surfaces of every object (the material and the area light that the specular manifold solver compares), in
        // render space: where the seeds of specular manifold sampling look for the caster (specularmanifoldsampling.cs). Nothing by default.
        public virtual void CollectCasterBounds(CasterBoundsBuilder builder) { }

        // (not in pbrt-v4) The shapes that the geometry sampler can take a point on (geometrysampling.cs): those with a material and no alpha
        // texture, that are not instanced and do not move
        public virtual void CollectGeometry(GeometryCollector collector) { }

        // (not in pbrt-v4) The triangle of a primitive that the unified BVH (ubvh.cs) can keep as a leaf: a triangle that does not deform and has no
        // alpha texture. The primitive is then fully described by the triangle and what it does after the intersection (IntersectionFromTriangle).
        public virtual bool TryGetUnifiedTriangle(out TriangleMesh mesh, out int triangleIndex)
        {
            mesh = null;
            triangleIndex = -1;
            return false;
        }

        // (not in pbrt-v4) What Intersect returns for a hit of the triangle at the barycentric coordinates and the distance that the unified BVH found
        public virtual ShapeIntersection IntersectionFromTriangle(Ray r, TriangleIntersection triangleIntersection)
        {
            throw new InvalidOperationException("the primitive is not a triangle that the unified BVH can hold");
        }
    }

    // (not in pbrt-v4) What Primitive.IntersectDeferred remembers of the nearest hit of a traversal
    public struct DeferredHit
    {
        public Primitive primitive;            // the primitive that has a triangle hit to resolve; null where full holds the intersection
        public Triangle triangle;
        public TriangleIntersection triangleHit;
        public ShapeIntersection full;
    }

    // GeometricPrimitive Definition
    public sealed unsafe class GeometricPrimitive : Primitive
    {
        // GeometricPrimitive Public Methods
        public GeometricPrimitive(Shape shape, Material material, Light areaLight,
                                  MediumInterface mediumInterface, FloatTexture alpha = null, int objectId = 0)
        {
            this.objectId = objectId;
            this.shape = shape;
            triangle = shape as Triangle;
            this.material = material;
            this.areaLight = areaLight;
            this.mediumInterface = new MediumInterface(mediumInterface.inside, mediumInterface.outside, mediumInterface.priority,
                                                       mediumInterface.canOverlap, mediumInterface.overlapPriority);
            this.mediumInterface.volumeMaterial = mediumInterface.volumeMaterial;
            this.alpha = alpha;
        }

        public override Bounds3f Bounds()
        {
            return shape.Bounds();
        }

        public override pstd.optional<ShapeIntersection> Intersect(Ray r, Float tMax = Infinity)
        {
            pstd.optional<ShapeIntersection> si = shape.Intersect(r, tMax);
            if (!si)
                return default;
            CHECK_LT(si.value().tHit, (Float)(1.001 * tMax));
            // (not in pbrt-v4) A shape with "bool cameravisible" false is not there for the rays of the camera (it still stops the others)
            if (cameraInvisible && r.cameraRay)
            {
                Ray rSkip = new Ray(si.value().intr.SpawnRay(r.d));
                rSkip.cameraRay = true;
                pstd.optional<ShapeIntersection> siSkip = Intersect(rSkip, tMax - si.value().tHit);
                if (siSkip)
                    siSkip.Ref().tHit += si.value().tHit;
                return siSkip;
            }
            // Test intersection against alpha texture, if present
            if (alpha != null)
            {
                Float a = alpha.Evaluate(new TextureEvalContext(si.value().intr));
                if (a < 1)
                {
                    // Possibly ignore intersection based on stochastic alpha test
                    // (pbrt-v4 hashes the ray. The point is hashed here, as DiffuseAreaLight.AlphaMasked does: whether a point of the
                    // surface is there is then one fact for the ray that meets it and for the light it emits. With two hashes a
                    // ray saw the light of a surface of presence a with the probability a squared.)
                    Float u = (a <= 0) ? 1.0f : HashFloat(si.value().intr.p());
                    if (u > a)
                    {
                        // Ignore this intersection and trace a new ray
                        Ray rNext = new Ray(si.value().intr.SpawnRay(r.d));
                        pstd.optional<ShapeIntersection> siNext =
                            Intersect(rNext, tMax - si.value().tHit);
                        if (siNext)
                            siNext.Ref().tHit += si.value().tHit;
                        return siNext;
                    }
                }
            }

            // Initialize _SurfaceInteraction_ after _Shape_ intersection
            si.value().intr.SetIntersectionProperties(material, areaLight, mediumInterface);
            si.value().intr.objectId = objectId;
            si.value().intr.geometryIndex = shape.geometryIndex;

            return si;
        }

        public override bool IntersectP(Ray r, Float tMax = Infinity)
        {
            if (alpha != null)
                return Intersect(r, tMax).has_value();
            else
                return shape.IntersectP(r, tMax);
        }

        public override bool TryGetUnifiedTriangle(out TriangleMesh mesh, out int triangleIndex)
        {
            if (alpha == null && shape is Triangle triangle)
            {
                return triangle.IsStatic(out mesh, out triangleIndex);
            }
            mesh = null;
            triangleIndex = -1;
            return false;
        }

        public override ShapeIntersection IntersectionFromTriangle(Ray r, TriangleIntersection triangleIntersection)
        {
            ShapeIntersection si = ((Triangle)shape).IntersectionFrom(r, triangleIntersection);
            si.intr.SetIntersectionProperties(material, areaLight, mediumInterface);
            si.intr.objectId = objectId;
            si.intr.geometryIndex = shape.geometryIndex;
            return si;
        }

        // (not in pbrt-v4) A triangle with no alpha texture that the ray does not skip is tested without its SurfaceInteraction
        public override bool IntersectDeferred(in Ray r, ref Float tMax, ref DeferredHit hit)
        {
            if (triangle != null && alpha == null && !(cameraInvisible && r.cameraRay))
            {
                if (!triangle.IntersectDeferred(r, tMax, out TriangleIntersection triangleHit))
                {
                    return false;
                }
                hit.primitive = this;
                hit.triangle = triangle;
                hit.triangleHit = triangleHit;
                tMax = triangleHit.t;
                return true;
            }
            return base.IntersectDeferred(r, ref tMax, ref hit);
        }

        public override ShapeIntersection ResolveDeferred(in Ray r, in DeferredHit hit)
        {
            ShapeIntersection si = hit.triangle.ResolveDeferred(r, hit.triangleHit);
            si.intr.SetIntersectionProperties(material, areaLight, mediumInterface);
            si.intr.objectId = objectId;
            si.intr.geometryIndex = shape.geometryIndex;
            return si;
        }

        // (not in pbrt-v4) What stops a shadow ray: a material that does not let it through (ShadowTransmittance), and no alpha texture
        public override void CollectLineOccluders(LineOccluderBuilder builder)
        {
            if (material == null || alpha != null || material is ThinCoatMaterial || material is ArchGlassMaterial)
            {
                return;
            }
            builder.AddShape(shape);
        }

        public override void CollectCasterBounds(CasterBoundsBuilder builder)
        {
            builder.AddBounds(material, areaLight, shape.Bounds());
            builder.AddAnalytic(material, areaLight, shape);
        }

        public override void CollectGeometry(GeometryCollector collector)
        {
            if (material != null && alpha == null)
            {
                collector.Add(shape, material);
            }
        }

        // GeometricPrimitive Private Members
        Shape shape;
        Triangle triangle;
        Material material;
        Light areaLight;
        MediumInterface mediumInterface;
        FloatTexture alpha;
        int objectId;
        public bool cameraInvisible = false;
    }

    // SimplePrimitive Definition
    public sealed unsafe class SimplePrimitive : Primitive
    {
        // SimplePrimitive Public Methods
        public SimplePrimitive(Shape shape, Material material, int objectId = 0)
        {
            this.objectId = objectId;
            this.shape = shape;
            triangle = shape as Triangle;
            this.material = material;
        }

        public override Bounds3f Bounds()
        {
            return shape.Bounds();
        }

        public override bool IntersectP(Ray r, Float tMax = Infinity)
        {
            return shape.IntersectP(r, tMax);
        }

        public override bool TryGetUnifiedTriangle(out TriangleMesh mesh, out int triangleIndex)
        {
            if (shape is Triangle triangle)
            {
                return triangle.IsStatic(out mesh, out triangleIndex);
            }
            mesh = null;
            triangleIndex = -1;
            return false;
        }

        public override ShapeIntersection IntersectionFromTriangle(Ray r, TriangleIntersection triangleIntersection)
        {
            ShapeIntersection si = ((Triangle)shape).IntersectionFrom(r, triangleIntersection);
            si.intr.SetIntersectionProperties(material, null, null);
            si.intr.objectId = objectId;
            si.intr.geometryIndex = shape.geometryIndex;
            return si;
        }

        // (not in pbrt-v4) A triangle is tested without its SurfaceInteraction (see Primitive.IntersectDeferred)
        public override bool IntersectDeferred(in Ray r, ref Float tMax, ref DeferredHit hit)
        {
            if (triangle != null)
            {
                if (!triangle.IntersectDeferred(r, tMax, out TriangleIntersection triangleHit))
                {
                    return false;
                }
                hit.primitive = this;
                hit.triangle = triangle;
                hit.triangleHit = triangleHit;
                tMax = triangleHit.t;
                return true;
            }
            return base.IntersectDeferred(r, ref tMax, ref hit);
        }

        public override ShapeIntersection ResolveDeferred(in Ray r, in DeferredHit hit)
        {
            ShapeIntersection si = hit.triangle.ResolveDeferred(r, hit.triangleHit);
            si.intr.SetIntersectionProperties(material, null, null);
            si.intr.objectId = objectId;
            si.intr.geometryIndex = shape.geometryIndex;
            return si;
        }

        public override pstd.optional<ShapeIntersection> Intersect(Ray r, Float tMax = Infinity)
        {
            pstd.optional<ShapeIntersection> si = shape.Intersect(r, tMax);
            if (!si)
                return default;

            si.value().intr.SetIntersectionProperties(material, null, null);
            si.value().intr.objectId = objectId;
            si.value().intr.geometryIndex = shape.geometryIndex;

            return si;
        }

        public override void CollectLineOccluders(LineOccluderBuilder builder)
        {
            if (material == null || material is ThinCoatMaterial || material is ArchGlassMaterial)
            {
                return;
            }
            builder.AddShape(shape);
        }

        public override void CollectCasterBounds(CasterBoundsBuilder builder)
        {
            builder.AddBounds(material, null, shape.Bounds());
            builder.AddAnalytic(material, null, shape);
        }

        public override void CollectGeometry(GeometryCollector collector)
        {
            if (material != null)
            {
                collector.Add(shape, material);
            }
        }

        // SimplePrimitive Private Members
        int objectId;
        Shape shape;
        Triangle triangle;
        Material material;
    }

    // TransformedPrimitive Definition
    public sealed unsafe class TransformedPrimitive : Primitive
    {
        // TransformedPrimitive Public Methods
        // (Transform is a struct here, so the transform is held by value rather than by pointer.)
        public TransformedPrimitive(Primitive primitive, Transform renderFromPrimitive)
        {
            this.primitive = primitive;
            this.renderFromPrimitive = renderFromPrimitive;
            // Each instance varies on its own: its position (the translation of the transform) is mixed into the number of the object of the hit
            Point3f origin = renderFromPrimitive.Apply(new Point3f(0, 0, 0));
            instanceId = ObjectIds.Mix(ObjectIds.Mix(BitConverter.SingleToInt32Bits(origin.x), BitConverter.SingleToInt32Bits(origin.y)), BitConverter.SingleToInt32Bits(origin.z));
        }

        public override Bounds3f Bounds() { return renderFromPrimitive.Apply(primitive.Bounds()); }

        public override pstd.optional<ShapeIntersection> Intersect(Ray r, Float tMax = Infinity)
        {
            // Transform ray to primitive-space and intersect with primitive
            Ray ray = renderFromPrimitive.ApplyInverse(r, &tMax);
            pstd.optional<ShapeIntersection> si = primitive.Intersect(ray, tMax);
            if (!si)
                return default;
            CHECK_LT(si.value().tHit, (Float)(1.001 * tMax));

            // Return transformed instance's intersection information
            si.Ref().intr = renderFromPrimitive.Apply(si.value().intr);
            si.Ref().intr.objectId = ObjectIds.Mix(si.value().intr.objectId, instanceId);
            si.Ref().intr.geometryIndex = -1;
            CHECK_GE(Dot(si.value().intr.n, si.value().intr.shading.n), (Float)0);
            return si;
        }

        public override bool IntersectP(Ray r, Float tMax = Infinity)
        {
            Ray ray = renderFromPrimitive.ApplyInverse(r, &tMax);
            return primitive.IntersectP(ray, tMax);
        }

        public override void CollectLineOccluders(LineOccluderBuilder builder)
        {
            builder.PushTransform(renderFromPrimitive);
            primitive.CollectLineOccluders(builder);
            builder.PopTransform();
        }

        public override void CollectCasterBounds(CasterBoundsBuilder builder)
        {
            builder.PushTransform(renderFromPrimitive);
            primitive.CollectCasterBounds(builder);
            builder.PopTransform();
        }

        // TransformedPrimitive Private Members
        Primitive primitive;
        Transform renderFromPrimitive;
        int instanceId;
    }

    // AnimatedPrimitive Definition
    public sealed unsafe class AnimatedPrimitive : Primitive
    {
        // The number of time slices of every segment of the animation (8 by default, 0: none): a ray first meets the box of the primitive at the time
        // of the ray, and a ray that misses it does not transform the ray or look into the primitive. The BVH still has the box of the
        // whole motion (it has no time dimension).
        public static int timeSlicesPerSegment = 8;

        // AnimatedPrimitive Public Methods
        public override Bounds3f Bounds()
        {
            return renderFromPrimitive.MotionBounds(primitive.Bounds());
        }

        public AnimatedPrimitive(Primitive p, AnimatedTransform renderFromPrimitive)
        {
            this.primitive = p;
            this.renderFromPrimitive = renderFromPrimitive;
            CHECK(renderFromPrimitive.IsAnimated());
            if (timeSlicesPerSegment > 0)
                BuildSlices(timeSlicesPerSegment);
        }

        private void BuildSlices(int perSegment)
        {
            Bounds3f box = primitive.Bounds();
            int nSegments = renderFromPrimitive.SegmentCount;
            int nSlices = nSegments * perSegment;
            sliceTimes = new Float[nSlices + 1];
            sliceBounds = new Bounds3f[nSlices];
            int n = 0;
            for (int k = 0; k < nSegments; ++k)
            {
                Float tStart = renderFromPrimitive.GetKeyTime(k);
                Float tEnd = renderFromPrimitive.GetKeyTime(k + 1);
                for (int j = 0; j < perSegment; ++j)
                {
                    Float t0 = j == 0 ? tStart : Lerp((Float)j / perSegment, tStart, tEnd);
                    Float t1 = j == perSegment - 1 ? tEnd : Lerp((Float)(j + 1) / perSegment, tStart, tEnd);
                    sliceTimes[n] = t0;
                    Bounds3f b = renderFromPrimitive.Slice(t0, t1).MotionBounds(box);
                    // A little room for the rounding of the interpolation of the slice (decomposed again)
                    Vector3f diagonal = b.pMax - b.pMin;
                    Float size = std.max(std.max(std.abs(b.pMin.x) + std.abs(b.pMax.x), std.abs(b.pMin.y) + std.abs(b.pMax.y)),
                                         std.abs(b.pMin.z) + std.abs(b.pMax.z));
                    Float pad = 1e-4f * std.max(diagonal.x, std.max(diagonal.y, diagonal.z)) + 1e-5f * size;
                    sliceBounds[n] = new Bounds3f(new Point3f(b.pMin.x - pad, b.pMin.y - pad, b.pMin.z - pad),
                                                  new Point3f(b.pMax.x + pad, b.pMax.y + pad, b.pMax.z + pad));
                    ++n;
                }
            }
            sliceTimes[nSlices] = renderFromPrimitive.GetKeyTime(nSegments);
        }

        // The slice of the time (the first and the last one hold for the times outside of the keys)
        private int SliceOf(Float time)
        {
            int lo = 0;
            int hi = sliceBounds.Length - 1;
            while (lo < hi)
            {
                int mid = (lo + hi + 1) >> 1;
                if (sliceTimes[mid] <= time)
                    lo = mid;
                else
                    hi = mid - 1;
            }
            return lo;
        }

        public override pstd.optional<ShapeIntersection> Intersect(Ray r, Float tMax = Infinity)
        {
            if (sliceBounds != null && !sliceBounds[SliceOf(r.time)].IntersectP(r.o, r.d, tMax))
                return default;

            // Compute _ray_ after transformation by _renderFromPrimitive_
            Transform interpRenderFromPrimitive = renderFromPrimitive.Interpolate(r.time);
            Ray ray = interpRenderFromPrimitive.ApplyInverse(r, &tMax);
            pstd.optional<ShapeIntersection> si = primitive.Intersect(ray, tMax);
            if (!si)
                return default;

            // Transform instance's intersection data to rendering space
            si.Ref().intr = interpRenderFromPrimitive.Apply(si.value().intr);
            si.Ref().intr.geometryIndex = -1;
            CHECK_GE(Dot(si.value().intr.n, si.value().intr.shading.n), (Float)0);
            return si;
        }

        public override bool IntersectP(Ray r, Float tMax = Infinity)
        {
            if (sliceBounds != null && !sliceBounds[SliceOf(r.time)].IntersectP(r.o, r.d, tMax))
                return false;
            Ray ray = renderFromPrimitive.ApplyInverse(r, &tMax);
            return primitive.IntersectP(ray, tMax);
        }

        // The box of an object over the whole motion (the inner primitive is collected apart, then its boxes swell by the motion)
        public override void CollectCasterBounds(CasterBoundsBuilder builder)
        {
            CasterBoundsBuilder inner = new CasterBoundsBuilder();
            primitive.CollectCasterBounds(inner);
            inner.AddMotionTo(builder, renderFromPrimitive);
        }

        // AnimatedPrimitive Private Members
        Primitive primitive;
        AnimatedTransform renderFromPrimitive;
        Float[] sliceTimes;
        Bounds3f[] sliceBounds;
    }

}  // namespace pbrt
