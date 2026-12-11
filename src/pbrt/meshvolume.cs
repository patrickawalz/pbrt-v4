// (not in pbrt-v4) meshvolume.cs
//
// Volumes defined by a mesh (Kulla, "Volume Rendering Techniques at Imageworks", volume primitives). A volume primitive has no
// boundary: it does not change the medium of a path by being crossed, and overlapping volumes add up (the aggregate). A mesh
// defines such a volume by counting the intersections of a ray with it: an odd number of intersections before a point means the
// point is inside, so the hits of the ray pair up into intervals. Every ray finds its intervals from scratch, with no history.
// Any medium can be given a mesh:
//
//     MakeNamedMedium "smoke" "string type" "uniformgrid" ... "point3 meshvolumeP" [ ... ] "integer meshvolumeindices" [ ... ]
//
// (in the coordinates of the medium), and then exists only inside the mesh. The mesh should be closed. Where a ray starts is
// decided by a point test (the intersections along a fixed direction), the bounding box of the mesh being the sanity check of the
// ambiguous cases: nothing outside of it is inside.

using System;
using System.Collections.Generic;

namespace pbrt
{

    // VolumeMeshRegion Definition
    public sealed unsafe class VolumeMeshRegion
    {
        // VolumeMeshRegion Public Methods
        public VolumeMeshRegion(List<Point3f> points, List<int> indices, Transform renderFromMedium)
        {
            TriangleMesh mesh = new TriangleMesh(renderFromMedium, false, new pstd.vector<int>(indices.ToArray()),
                                                 new pstd.vector<Point3f>(points.ToArray()), new pstd.vector<Vector3f>(),
                                                 new pstd.vector<Normal3f>(), new pstd.vector<Point2f>(), new pstd.vector<int>(),
                                                 new Allocator());
            pstd.vector<Shape> triangles = Triangle.CreateTriangles(mesh, new Allocator());
            List<Primitive> primitives = new List<Primitive>();
            bounds = new Bounds3f();
            for (ulong i = 0; i < triangles.size(); ++i)
            {
                primitives.Add(new SimplePrimitive(triangles[i], null));
                bounds = pbrt.Union(bounds, triangles[i].Bounds());
            }
            aggregate = new BVHAggregate(primitives);
        }

        // Reads "meshvolumeP" and "meshvolumeindices"; null where the medium has no mesh
        public static VolumeMeshRegion Create(ParameterDictionary parameters, Transform renderFromMedium, FileLoc loc)
        {
            List<Point3f> points = parameters.GetPoint3fArray("meshvolumeP");
            List<int> indices = parameters.GetIntArray("meshvolumeindices");
            if (points.Count == 0 && indices.Count == 0)
                return null;
            if (points.Count < 3 || indices.Count < 3 || indices.Count % 3 != 0)
                pbrt.ErrorExit(loc, "\"meshvolumeP\" and \"meshvolumeindices\" (triangles) must both be given.");
            for (int i = 0; i < indices.Count; ++i)
            {
                if (indices[i] < 0 || indices[i] >= points.Count)
                    pbrt.ErrorExit(loc, "\"meshvolumeindices\" refers to a point that \"meshvolumeP\" does not have.");
            }
            return new VolumeMeshRegion(points, indices, renderFromMedium);
        }

        // Whether the point is inside: the intersections along a fixed direction are counted
        public bool Inside(Point3f p)
        {
            if (!pbrt.Inside(p, bounds))
                return false;
            Vector3f direction = pbrt.Normalize(new Vector3f(0.5773f, 0.3123f, 0.7547f));
            Float diagonal = 2 * pbrt.Length(bounds.Diagonal());
            List<Float> hits = new List<Float>();
            Intersections(new Ray(p, direction), diagonal, hits);
            return hits.Count % 2 == 1;
        }

        // The intervals of the ray inside of the mesh, between 0 and tMax, as pairs of parameters in the units of the ray
        public void Intervals(Ray ray, Float tMax, List<Float> intervals)
        {
            intervals.Clear();
            List<Float> hits = new List<Float>();
            Intersections(ray, tMax, hits);
            bool inside = Inside(ray.o);
            Float start = 0;
            for (int i = 0; i < hits.Count; ++i)
            {
                if (inside)
                {
                    intervals.Add(start);
                    intervals.Add(hits[i]);
                }
                else
                {
                    start = hits[i];
                }
                inside = !inside;
            }
            if (inside)
            {
                intervals.Add(start);
                intervals.Add(tMax);
            }
        }

        // The parameters of every intersection of the ray with the mesh up to tMax, in order
        void Intersections(Ray ray, Float tMax, List<Float> hits)
        {
            Float lengthSquared = pbrt.LengthSquared(ray.d);
            Ray current = ray;
            for (int count = 0; count < 100000; ++count)
            {
                pstd.optional<ShapeIntersection> si = aggregate.Intersect(current, pbrt.Infinity);
                if (!si)
                    break;
                SurfaceInteraction intr = si.value().intr;
                Float t = pbrt.Dot(intr.p() - ray.o, ray.d) / lengthSquared;
                if (t > tMax)
                    break;
                hits.Add(t);
                current = new Ray(intr.SpawnRay(ray.d));
            }
        }

        Primitive aggregate;
        Bounds3f bounds;
    }

    // MeshMaskedMedium Definition: a medium that exists inside a mesh only
    public sealed unsafe class MeshMaskedMedium : Medium, IMajorantMedium<RayMajorantIterator>
    {
        public MeshMaskedMedium(Medium inner, VolumeMeshRegion region)
        {
            this.inner = inner;
            this.region = region;
            volumeIntegrator = inner.volumeIntegrator;
        }

        public static Medium Wrap(Medium medium, ParameterDictionary parameters, Transform renderFromMedium, FileLoc loc)
        {
            VolumeMeshRegion region = VolumeMeshRegion.Create(parameters, renderFromMedium, loc);
            if (region == null)
                return medium;
            if (medium.IsEmissive())
                pbrt.ErrorExit(loc, "A medium that emits cannot be given a mesh (\"meshvolumeP\"): its emission is sampled from its own box.");
            return new MeshMaskedMedium(medium, region);
        }

        public override string ToString() { return pbrt.StringPrintf("[ MeshMaskedMedium medium: %s ]", inner); }

        public override bool IsEmissive() { return false; }

        public override MediumProperties SamplePoint(Point3f p, SampledWavelengths lambda)
        {
            return SamplePoint(p, lambda, 0);
        }

        public override MediumProperties SamplePoint(Point3f p, SampledWavelengths lambda, Float time)
        {
            return Mask(inner.SamplePoint(p, lambda, time), p);
        }

        public override MediumProperties SamplePoint(Point3f p, Vector3f w, SampledWavelengths lambda, Float time)
        {
            return Mask(inner.SamplePoint(p, w, lambda, time), p);
        }

        MediumProperties Mask(MediumProperties properties, Point3f p)
        {
            if (!region.Inside(p))
            {
                properties.sigma_a = new SampledSpectrum(0f);
                properties.sigma_s = new SampledSpectrum(0f);
                properties.Le = new SampledSpectrum(0f);
            }
            return properties;
        }

        public RayMajorantIterator SampleRay(Ray ray, Float tMax, SampledWavelengths lambda)
        {
            return SampleRay(ray, tMax, lambda, new ScratchBuffer());
        }

        public override RayMajorantIterator SampleRay(Ray ray, Float tMax, SampledWavelengths lambda, ScratchBuffer buf)
        {
            List<Float> intervals = new List<Float>();
            region.Intervals(ray, tMax, intervals);
            return new MeshMaskedIterator(inner.SampleRay(ray, tMax, lambda, buf), intervals);
        }

        // What the aggregate asks of a member: the box of the medium inside is the box of the member
        public override bool AggregateRegion(out Bounds3f mediumBounds, out Transform renderFromMedium, out MajorantGrid grid)
        {
            return inner.AggregateRegion(out mediumBounds, out renderFromMedium, out grid);
        }

        public override SampledSpectrum AggregateExtinction(SampledWavelengths lambda)
        {
            return inner.AggregateExtinction(lambda);
        }

        Medium inner;
        VolumeMeshRegion region;
    }

    // MeshMaskedIterator Definition: the majorant segments of the medium, cut to the intervals inside of the mesh
    public sealed unsafe class MeshMaskedIterator : RayMajorantIterator
    {
        public MeshMaskedIterator(RayMajorantIterator inner, List<Float> intervals)
        {
            this.inner = inner;
            this.intervals = intervals;
        }

        public override string ToString() { return "[ MeshMaskedIterator ]"; }

        public override pstd.optional<RayMajorantSegment> Next()
        {
            while (true)
            {
                if (!haveSegment)
                {
                    pstd.optional<RayMajorantSegment> next = inner.Next();
                    if (!next)
                        return default;
                    segment = next.value();
                    haveSegment = true;
                }
                // The first interval that does not end before the segment starts
                while (index < intervals.Count && intervals[index + 1] <= segment.tMin)
                    index += 2;
                if (index >= intervals.Count)
                {
                    haveSegment = false;
                    // No later segment is inside either
                    return default;
                }
                Float lo = Math.Max(segment.tMin, intervals[index]);
                Float hi = Math.Min(segment.tMax, intervals[index + 1]);
                if (lo >= segment.tMax)
                {
                    // The next interval is beyond the segment
                    haveSegment = false;
                    continue;
                }
                RayMajorantSegment cut = segment;
                cut.tMin = lo;
                cut.tMax = hi;
                if (intervals[index + 1] >= segment.tMax)
                    haveSegment = false;
                else
                    index += 2;
                if (hi > lo)
                    return cut;
            }
        }

        RayMajorantIterator inner;
        List<Float> intervals;
        RayMajorantSegment segment;
        bool haveSegment;
        int index;
    }

}  // namespace pbrt
