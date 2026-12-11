// pbrt is Copyright(c) 1998-2020 Matt Pharr, Wenzel Jakob, and Greg Humphreys.
// The pbrt source code is licensed under the Apache License, Version 2.0.
// SPDX: Apache-2.0
// base/shape.h

using System;

namespace pbrt
{

    // Shape Definition (TaggedPointer<Sphere, Cylinder, Disk, Triangle, BilinearPatch, Curve>)
    public abstract unsafe partial class Shape
    {
        // Shape Interface
        public abstract override string ToString();
        public abstract Bounds3f Bounds();
        public abstract DirectionCone NormalBounds();
        public abstract pstd.optional<ShapeIntersection> Intersect(Ray ray, Float tMax = Infinity);
        public abstract bool IntersectP(Ray ray, Float tMax = Infinity);
        public abstract Float Area();
        public abstract pstd.optional<ShapeSample> Sample(Point2f u);
        // (not in pbrt-v4) The area and a sampled point at a time, for a shape that deforms (a triangle of a mesh with "P1", ...);
        // every other shape is the same at every time
        public virtual Float Area(Float time) { return Area(); }
        public virtual pstd.optional<ShapeSample> Sample(Point2f u, Float time) { return Sample(u); }
        // (not in pbrt-v4) The corners, in order around it, of a shape that is a planar convex polygon that does not move (render space), for the line sampling of
        // lights and the visibility of lines (linesampling.cs); the number of corners, 0 for any other shape
        public virtual int PolygonCorners(Point3f[] corners) { return 0; }
        public abstract Float PDF(Interaction intr);
        public abstract pstd.optional<ShapeSample> Sample(ShapeSampleContext ctx, Point2f u);
        public abstract Float PDF(ShapeSampleContext ctx, Vector3f wi);
    }

}  // namespace pbrt
