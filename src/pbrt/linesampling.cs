// (not in pbrt-v4) linesampling.cs
//
// Line sampling for the direct lighting of planar area lights: Salesin and Jarosz, "Combining Point and Line Samples for Direct Illumination",
// Eurographics Symposium on Rendering 2019, and, for the distance along a ray in a medium, Cheng, "Line sampling in participating media", Dartmouth
// College master's thesis, 2020.
//
// A line sample is a point sample with the joint density p(u, v) = p(v) p(u | v): the line is chosen by its offset v, and the point on it by u within the
// parts of the line that the light can be seen from (the shadow triangle of the reference point and the line, intersected with the scene). Since the
// sample is a point of the light, any scattering function or phase function is evaluated there, and the density of any point can be found, so lines
// are weighed against the other strategies and against each other by the heuristics that the integrators already use.
//
//  * "area": the offset by the length of the line (Eq. 14), the point uniformly in the visible parts (Eq. 15). The density by area is
//    1 / (A S), with A the area of the light and S the fraction of the line that is visible.
//  * "solidangle": the lines of the spherical rectangle sampling of Urena, Fajardo and King 2013 (Eq. 16 - 19). The offset is the one of their
//    sampling, the point is uniform in h = cos(angle to the pivot of the lines) over the visible parts. The density by solid angle is
//    (h1 - h0) / (Omega Sum_r (h_r1 - h_r0)). For a triangle (the paper leaves it to future work: "using Arvo's algorithm instead") the lines are
//    those through a vertex, which Arvo's sampling of the spherical triangle chooses its point on, and h is the cosine of the angle to the vertex; the
//    density has the same form.
//  * Two orientations of lines (along the two edges of a rectangle; for a triangle, parallel to two edges, or through two vertices) are chosen with equal
//    probability. The density of a point is the mean of the densities of the two, each from the line of its orientation through the point.
//  * The weights against the scattering strategy are smoothed (section 4.3): the density of the scattering strategy is multiplied by m(u) m(v), the
//    quadratic ease-out of the distances to the ends of the visible region that the point is in, on its line of each orientation, with the distance
//    shrunk where an occluder neighbours the region. It changes the weights only, which are functions of the point that still add to one. The light
//    reports it through its density and radiance (as "thermal2" does for its resampling): the density that an integrator weighs with is p / m, and the sample
//    has L / m, so that L / p is the estimate that the line sample is.
//
// The visibility of a line comes from LineOccluders, the opaque triangles of the scene (the shapes that expose their polygons). A surface that is not
// in it is a surface that the line does not know: the line is longer than the visible part, and the shadow ray of the sample finds the shadow, so that
// what is not known only costs variance. What is in it blocks the shadow rays too (the same test as ShadowTransmittance: a material that does not
// let them through, no alpha texture, no motion), so the visible parts are never smaller than the parts that a shadow ray reaches.
//
//  * "linerotation" (the lines of "area", and those that "solidangle" falls back to): the two orientations are a perpendicular pair that is turned
//    by an angle, instead of the pair along the edges. A fixed pair gains nothing from an edge of an occluder that is parallel to one of its
//    orientations (blinds, a wall square to a ceiling light), and the continuum of orientations of West et al., "Continuous Multiple Importance
//    Sampling" (SIGGRAPH 2020, section 6) has no orientation that every occluder defeats. The angle is a hash of the reference point, so the
//    density of a point of the light is still a function of the reference point and the point alone, and the weights of every integrator are the
//    ones they were. A line is then a chord of the light: its offset is drawn by the length of the chord, so that the density by area is
//    1 / (A S) as before.
//
// Parameters of every integrator: "string linesampling" "none" | "area" | "solidangle", "bool linesmoothing" (true), "float linesmoothingdistance"
// (half the smallest altitude of the light), "bool linerotation" (false), "bool lineequiangular" (false: the equiangular distance of a medium
// among the visible parts of the ray).

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace pbrt
{
    public enum LineSamplingMode
    {
        Off,
        SurfaceArea,
        SolidAngle
    }

    // The settings of the line sampling of a render
    public static class LineSamplingOptions
    {
        public static LineOccluders occluders;
        public static bool equiangular;

        private static Primitive builtFor;
        private static LineOccluders built;
        private static readonly object buildLock = new object();

        public static void Configure(ParameterDictionary parameters, Primitive aggregate, List<Light> lights, FileLoc loc)
        {
            string name = parameters.GetOneString("linesampling", "none");
            LineSamplingMode mode;
            if (name == "none")
            {
                mode = LineSamplingMode.Off;
            }
            else if (name == "area")
            {
                mode = LineSamplingMode.SurfaceArea;
            }
            else if (name == "solidangle")
            {
                mode = LineSamplingMode.SolidAngle;
            }
            else
            {
                pbrt.ErrorExit(loc, name + ": \"linesampling\" must be \"none\", \"area\" or \"solidangle\".");
                return;
            }
            bool smoothing = parameters.GetOneBool("linesmoothing", true);
            Float smoothingDistance = parameters.GetOneFloat("linesmoothingdistance", 0);
            bool rotation = parameters.GetOneBool("linerotation", false);
            bool lineEquiangular = parameters.GetOneBool("lineequiangular", false);
            occluders = null;
            equiangular = false;
            if (mode == LineSamplingMode.Off && !lineEquiangular)
            {
                return;
            }
            occluders = BuildFor(aggregate);
            equiangular = lineEquiangular;
            if (mode == LineSamplingMode.Off)
            {
                return;
            }
            int supported = 0;
            int total = 0;
            foreach (Light light in lights)
            {
                DiffuseAreaLight area = light as DiffuseAreaLight;
                if (area == null)
                {
                    continue;
                }
                ++total;
                if (area.SetLineSampling(mode, occluders, smoothing, smoothingDistance, rotation))
                {
                    ++supported;
                }
            }
            pbrt.Warning("linesampling \"" + name + "\": " + supported + " of " + total + " area lights are triangles or rectangles that can be line sampled; " +
                         occluders.TriangleCount + " occluding triangles.");
        }

        private static LineOccluders BuildFor(Primitive aggregate)
        {
            lock (buildLock)
            {
                if (builtFor != aggregate || built == null)
                {
                    LineOccluderBuilder builder = new LineOccluderBuilder();
                    aggregate.CollectLineOccluders(builder);
                    built = builder.Build();
                    builtFor = aggregate;
                }
                return built;
            }
        }
    }

    // The triangles that a scene collects for the visibility of lines, in render space
    public sealed class LineOccluderBuilder
    {
        public const int MaxTriangles = 12000000;

        internal List<float> vertices = new List<float>();
        private readonly List<Transform> transforms = new List<Transform>();
        private readonly Point3f[] scratch = new Point3f[Ngon.MaxCornerCount];

        public int Count
        {
            get
            {
                return vertices.Count / 9;
            }
        }

        public void PushTransform(Transform renderFromPrimitive)
        {
            transforms.Add(renderFromPrimitive);
        }

        public void PopTransform()
        {
            transforms.RemoveAt(transforms.Count - 1);
        }

        public void AddShape(Shape shape)
        {
            if (Count >= MaxTriangles)
            {
                return;
            }
            int cornerCount = shape.PolygonCorners(scratch);
            for (int corner = 1; corner + 1 < cornerCount; ++corner)
            {
                AddTriangle(scratch[0], scratch[corner], scratch[corner + 1]);
            }
        }

        internal void AddTriangle(Point3f a, Point3f b, Point3f c)
        {
            for (int i = transforms.Count - 1; i >= 0; --i)
            {
                a = transforms[i].Apply(a);
                b = transforms[i].Apply(b);
                c = transforms[i].Apply(c);
            }
            vertices.Add(a.x);
            vertices.Add(a.y);
            vertices.Add(a.z);
            vertices.Add(b.x);
            vertices.Add(b.y);
            vertices.Add(b.z);
            vertices.Add(c.x);
            vertices.Add(c.y);
            vertices.Add(c.z);
        }

        public LineOccluders Build()
        {
            return new LineOccluders(vertices);
        }
    }

    internal struct LineVector
    {
        public double x;
        public double y;
        public double z;

        public LineVector(double x, double y, double z)
        {
            this.x = x;
            this.y = y;
            this.z = z;
        }

        public static LineVector FromPoint(Point3f p)
        {
            return new LineVector(p.x, p.y, p.z);
        }

        public Point3f ToPoint()
        {
            return new Point3f((Float)x, (Float)y, (Float)z);
        }

        public static LineVector operator +(LineVector a, LineVector b)
        {
            return new LineVector(a.x + b.x, a.y + b.y, a.z + b.z);
        }

        public static LineVector operator -(LineVector a, LineVector b)
        {
            return new LineVector(a.x - b.x, a.y - b.y, a.z - b.z);
        }

        public static LineVector operator *(LineVector a, double s)
        {
            return new LineVector(a.x * s, a.y * s, a.z * s);
        }

        public static double Dot(LineVector a, LineVector b)
        {
            return a.x * b.x + a.y * b.y + a.z * b.z;
        }

        public static LineVector Cross(LineVector a, LineVector b)
        {
            return new LineVector(a.y * b.z - a.z * b.y, a.z * b.x - a.x * b.z, a.x * b.y - a.y * b.x);
        }

        public double LengthSquared()
        {
            return x * x + y * y + z * z;
        }

        public double Length()
        {
            return Math.Sqrt(x * x + y * y + z * z);
        }

        public LineVector Normalized()
        {
            double length = Length();
            return length > 0 ? new LineVector(x / length, y / length, z / length) : this;
        }
    }

    // The parts of a line that can be seen from the apex of its shadow triangle: [lower, upper] in the fraction s of the line from its start to its end
    internal unsafe struct VisibleIntervals
    {
        public const int Capacity = 32;

        public int count;
        public fixed double lower[Capacity];
        public fixed double upper[Capacity];
    }

    // The opaque triangles of a scene, and the intersection of their shadow with a line
    public sealed unsafe class LineOccluders
    {
        // The fractions of the distance from the apex to the line, within which an occluder is not counted: the surface that the apex is on, and
        // the surface that the line is on (the light itself)
        private const double NearFraction = 1e-4;
        private const double FarFraction = 1 - 1e-4;
        // The occluded intervals are shortened by this on each side: what a shadow ray finds at the very edge of an occluder is the shadow ray's
        private const double Padding = 2e-4;
        // Occluded intervals that touch up to the rounding of the shared edge of two triangles are one (else the padding would open a visible sliver)
        private const double MergeTolerance = 1e-9;
        private const int LeafSize = 4;

        private struct Node
        {
            public float minX;
            public float minY;
            public float minZ;
            public float maxX;
            public float maxY;
            public float maxZ;
            // an inner node: the index of the second child (the first follows it); a leaf: the first triangle
            public int secondChildOrFirst;
            // zero for an inner node
            public int count;
        }

        private readonly float[] triangles;
        private readonly Node[] nodes;
        private readonly int triangleCount;
        private int nodeCount;

        [ThreadStatic]
        private static Scratch scratch;

        private sealed class Scratch
        {
            public double[] lower = new double[256];
            public double[] upper = new double[256];
            public int count;
            public int[] stack = new int[128];
        }

        public int TriangleCount
        {
            get
            {
                return triangleCount;
            }
        }

        internal LineOccluders(List<float> vertices)
        {
            triangleCount = vertices.Count / 9;
            triangles = new float[vertices.Count];
            nodes = new Node[Math.Max(1, 2 * triangleCount)];
            if (triangleCount == 0)
            {
                return;
            }
            int[] order = new int[triangleCount];
            float[] centroid = new float[3 * triangleCount];
            for (int i = 0; i < triangleCount; ++i)
            {
                order[i] = i;
                for (int axis = 0; axis < 3; ++axis)
                {
                    centroid[3 * i + axis] = (vertices[9 * i + axis] + vertices[9 * i + 3 + axis] + vertices[9 * i + 6 + axis]) / 3;
                }
            }
            nodeCount = 0;
            int[] leafOrder = new int[triangleCount];
            int placed = 0;
            BuildNode(vertices, centroid, order, 0, triangleCount, leafOrder, ref placed);
            for (int i = 0; i < triangleCount; ++i)
            {
                for (int k = 0; k < 9; ++k)
                {
                    triangles[9 * i + k] = vertices[9 * leafOrder[i] + k];
                }
            }
        }

        private int BuildNode(List<float> vertices, float[] centroid, int[] order, int begin, int end, int[] leafOrder, ref int placed)
        {
            int index = nodeCount++;
            float minX = float.MaxValue, minY = float.MaxValue, minZ = float.MaxValue;
            float maxX = float.MinValue, maxY = float.MinValue, maxZ = float.MinValue;
            float centroidMin0 = float.MaxValue, centroidMin1 = float.MaxValue, centroidMin2 = float.MaxValue;
            float centroidMax0 = float.MinValue, centroidMax1 = float.MinValue, centroidMax2 = float.MinValue;
            for (int i = begin; i < end; ++i)
            {
                int t = order[i];
                for (int v = 0; v < 3; ++v)
                {
                    float px = vertices[9 * t + 3 * v], py = vertices[9 * t + 3 * v + 1], pz = vertices[9 * t + 3 * v + 2];
                    minX = Math.Min(minX, px);
                    minY = Math.Min(minY, py);
                    minZ = Math.Min(minZ, pz);
                    maxX = Math.Max(maxX, px);
                    maxY = Math.Max(maxY, py);
                    maxZ = Math.Max(maxZ, pz);
                }
                centroidMin0 = Math.Min(centroidMin0, centroid[3 * t]);
                centroidMax0 = Math.Max(centroidMax0, centroid[3 * t]);
                centroidMin1 = Math.Min(centroidMin1, centroid[3 * t + 1]);
                centroidMax1 = Math.Max(centroidMax1, centroid[3 * t + 1]);
                centroidMin2 = Math.Min(centroidMin2, centroid[3 * t + 2]);
                centroidMax2 = Math.Max(centroidMax2, centroid[3 * t + 2]);
            }
            nodes[index].minX = minX;
            nodes[index].minY = minY;
            nodes[index].minZ = minZ;
            nodes[index].maxX = maxX;
            nodes[index].maxY = maxY;
            nodes[index].maxZ = maxZ;
            int count = end - begin;
            float extent0 = centroidMax0 - centroidMin0, extent1 = centroidMax1 - centroidMin1, extent2 = centroidMax2 - centroidMin2;
            float widest = Math.Max(extent0, Math.Max(extent1, extent2));
            if (count <= LeafSize || !(widest > 0))
            {
                nodes[index].secondChildOrFirst = placed;
                nodes[index].count = count;
                for (int i = begin; i < end; ++i)
                {
                    leafOrder[placed++] = order[i];
                }
                return index;
            }
            int axisOfSplit = extent0 >= extent1 && extent0 >= extent2 ? 0 : extent1 >= extent2 ? 1 : 2;
            float[] keys = new float[count];
            int[] items = new int[count];
            for (int i = 0; i < count; ++i)
            {
                items[i] = order[begin + i];
                keys[i] = centroid[3 * items[i] + axisOfSplit];
            }
            Array.Sort(keys, items);
            for (int i = 0; i < count; ++i)
            {
                order[begin + i] = items[i];
            }
            int middle = begin + count / 2;
            BuildNode(vertices, centroid, order, begin, middle, leafOrder, ref placed);
            nodes[index].secondChildOrFirst = BuildNode(vertices, centroid, order, middle, end, leafOrder, ref placed);
            nodes[index].count = 0;
            return index;
        }

        // The shadow triangle of an apex and a line: the apex, the two edges to the ends of the line, and what solves a point of its plane for
        // (alpha, beta) in apex + alpha e1 + beta e2
        private struct ShadowTriangle
        {
            public LineVector apex;
            public LineVector start;
            public LineVector end;
            public LineVector e1;
            public LineVector e2;
            public LineVector normal;
            public double g11;
            public double g12;
            public double g22;
            public double inverseDeterminant;

            public static bool Create(LineVector apex, LineVector start, LineVector end, out ShadowTriangle shadow)
            {
                shadow = default;
                shadow.apex = apex;
                shadow.start = start;
                shadow.end = end;
                shadow.e1 = start - apex;
                shadow.e2 = end - apex;
                shadow.normal = LineVector.Cross(shadow.e1, shadow.e2);
                shadow.g11 = LineVector.Dot(shadow.e1, shadow.e1);
                shadow.g12 = LineVector.Dot(shadow.e1, shadow.e2);
                shadow.g22 = LineVector.Dot(shadow.e2, shadow.e2);
                double determinant = shadow.g11 * shadow.g22 - shadow.g12 * shadow.g12;
                if (!(determinant > 1e-24 * shadow.g11 * shadow.g22))
                {
                    return false;
                }
                shadow.inverseDeterminant = 1 / determinant;
                return true;
            }

            public void Coordinates(LineVector p, out double alpha, out double beta)
            {
                LineVector w = p - apex;
                double r1 = LineVector.Dot(w, e1);
                double r2 = LineVector.Dot(w, e2);
                alpha = (r1 * g22 - r2 * g12) * inverseDeterminant;
                beta = (r2 * g11 - r1 * g12) * inverseDeterminant;
            }
        }

        // The parts of the line from start to end that are seen from the apex. Without occluders, or with a degenerate shadow triangle, all of it.
        internal void VisibleAlong(LineVector apex, LineVector start, LineVector end, ref VisibleIntervals visible)
        {
            visible.count = 1;
            visible.lower[0] = 0;
            visible.upper[0] = 1;
            if (triangleCount == 0 || !ShadowTriangle.Create(apex, start, end, out ShadowTriangle shadow))
            {
                return;
            }
            Scratch local = scratch;
            if (local == null)
            {
                local = new Scratch();
                scratch = local;
            }
            local.count = 0;
            int stackSize = 0;
            local.stack[stackSize++] = 0;
            while (stackSize > 0)
            {
                int index = local.stack[--stackSize];
                if (!BoxOverlapsShadow(nodes[index], shadow))
                {
                    continue;
                }
                if (nodes[index].count == 0)
                {
                    local.stack[stackSize++] = nodes[index].secondChildOrFirst;
                    local.stack[stackSize++] = index + 1;
                    continue;
                }
                int first = nodes[index].secondChildOrFirst;
                for (int t = first; t < first + nodes[index].count; ++t)
                {
                    ClipTriangle(t, shadow, local);
                }
            }
            Complement(local, ref visible);
        }

        private static bool BoxOverlapsShadow(Node node, in ShadowTriangle shadow)
        {
            double centerX = 0.5 * ((double)node.minX + node.maxX), centerY = 0.5 * ((double)node.minY + node.maxY), centerZ = 0.5 * ((double)node.minZ + node.maxZ);
            double halfX = 0.5 * ((double)node.maxX - node.minX), halfY = 0.5 * ((double)node.maxY - node.minY), halfZ = 0.5 * ((double)node.maxZ - node.minZ);
            LineVector center = new LineVector(centerX, centerY, centerZ);
            LineVector v0 = shadow.apex - center;
            LineVector v1 = shadow.start - center;
            LineVector v2 = shadow.end - center;
            if (Math.Min(v0.x, Math.Min(v1.x, v2.x)) > halfX || Math.Max(v0.x, Math.Max(v1.x, v2.x)) < -halfX)
            {
                return false;
            }
            if (Math.Min(v0.y, Math.Min(v1.y, v2.y)) > halfY || Math.Max(v0.y, Math.Max(v1.y, v2.y)) < -halfY)
            {
                return false;
            }
            if (Math.Min(v0.z, Math.Min(v1.z, v2.z)) > halfZ || Math.Max(v0.z, Math.Max(v1.z, v2.z)) < -halfZ)
            {
                return false;
            }
            double planeDistance = LineVector.Dot(shadow.normal, v0);
            double planeRadius = halfX * Math.Abs(shadow.normal.x) + halfY * Math.Abs(shadow.normal.y) + halfZ * Math.Abs(shadow.normal.z);
            if (Math.Abs(planeDistance) > planeRadius)
            {
                return false;
            }
            LineVector edge0 = v1 - v0;
            LineVector edge1 = v2 - v1;
            LineVector edge2 = v0 - v2;
            if (AxisSeparates(0, -edge0.z, edge0.y, v0, v1, v2, halfX, halfY, halfZ) || AxisSeparates(edge0.z, 0, -edge0.x, v0, v1, v2, halfX, halfY, halfZ) ||
                AxisSeparates(-edge0.y, edge0.x, 0, v0, v1, v2, halfX, halfY, halfZ))
            {
                return false;
            }
            if (AxisSeparates(0, -edge1.z, edge1.y, v0, v1, v2, halfX, halfY, halfZ) || AxisSeparates(edge1.z, 0, -edge1.x, v0, v1, v2, halfX, halfY, halfZ) ||
                AxisSeparates(-edge1.y, edge1.x, 0, v0, v1, v2, halfX, halfY, halfZ))
            {
                return false;
            }
            if (AxisSeparates(0, -edge2.z, edge2.y, v0, v1, v2, halfX, halfY, halfZ) || AxisSeparates(edge2.z, 0, -edge2.x, v0, v1, v2, halfX, halfY, halfZ) ||
                AxisSeparates(-edge2.y, edge2.x, 0, v0, v1, v2, halfX, halfY, halfZ))
            {
                return false;
            }
            return true;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool AxisSeparates(double ax, double ay, double az, LineVector v0, LineVector v1, LineVector v2, double halfX, double halfY, double halfZ)
        {
            double p0 = ax * v0.x + ay * v0.y + az * v0.z;
            double p1 = ax * v1.x + ay * v1.y + az * v1.z;
            double p2 = ax * v2.x + ay * v2.y + az * v2.z;
            double radius = halfX * Math.Abs(ax) + halfY * Math.Abs(ay) + halfZ * Math.Abs(az);
            return Math.Min(p0, Math.Min(p1, p2)) > radius || Math.Max(p0, Math.Max(p1, p2)) < -radius;
        }

        // The interval of the line that the triangle t hides from the apex: the part of the triangle inside the shadow triangle, seen from the apex
        private void ClipTriangle(int t, in ShadowTriangle shadow, Scratch local)
        {
            LineVector v0 = new LineVector(triangles[9 * t], triangles[9 * t + 1], triangles[9 * t + 2]);
            LineVector v1 = new LineVector(triangles[9 * t + 3], triangles[9 * t + 4], triangles[9 * t + 5]);
            LineVector v2 = new LineVector(triangles[9 * t + 6], triangles[9 * t + 7], triangles[9 * t + 8]);
            double d0 = LineVector.Dot(shadow.normal, v0 - shadow.apex);
            double d1 = LineVector.Dot(shadow.normal, v1 - shadow.apex);
            double d2 = LineVector.Dot(shadow.normal, v2 - shadow.apex);
            if ((d0 > 0 && d1 > 0 && d2 > 0) || (d0 < 0 && d1 < 0 && d2 < 0))
            {
                return;
            }
            LineVector first = default;
            LineVector second = default;
            int found = 0;
            Cut(v0, v1, d0, d1, ref found, ref first, ref second);
            Cut(v1, v2, d1, d2, ref found, ref first, ref second);
            Cut(v2, v0, d2, d0, ref found, ref first, ref second);
            if (found != 2)
            {
                // (touching, or in the plane of the shadow triangle: it hides a set of directions of no measure)
                return;
            }
            shadow.Coordinates(first, out double alpha0, out double beta0);
            shadow.Coordinates(second, out double alpha1, out double beta1);
            // The segment from (alpha0, beta0) to (alpha1, beta1) inside alpha >= 0, beta >= 0, near <= alpha + beta <= far
            double enter = 0;
            double leave = 1;
            if (!ClipHalfPlane(alpha0, alpha1 - alpha0, ref enter, ref leave) || !ClipHalfPlane(beta0, beta1 - beta0, ref enter, ref leave) ||
                !ClipHalfPlane(alpha0 + beta0 - NearFraction, alpha1 + beta1 - alpha0 - beta0, ref enter, ref leave) ||
                !ClipHalfPlane(FarFraction - alpha0 - beta0, alpha0 + beta0 - alpha1 - beta1, ref enter, ref leave))
            {
                return;
            }
            double aEnter = alpha0 + enter * (alpha1 - alpha0), bEnter = beta0 + enter * (beta1 - beta0);
            double aLeave = alpha0 + leave * (alpha1 - alpha0), bLeave = beta0 + leave * (beta1 - beta0);
            double sEnter = bEnter / (aEnter + bEnter), sLeave = bLeave / (aLeave + bLeave);
            double low = Math.Max(0, Math.Min(sEnter, sLeave)), high = Math.Min(1, Math.Max(sEnter, sLeave));
            if (!(high > low))
            {
                return;
            }
            if (local.count == local.lower.Length)
            {
                Array.Resize(ref local.lower, 2 * local.count);
                Array.Resize(ref local.upper, 2 * local.count);
            }
            local.lower[local.count] = low;
            local.upper[local.count] = high;
            ++local.count;
        }

        // A vertex in the plane, or the crossing of an edge with it (the edge a to b, with the signed distances da and db)
        private static void Cut(LineVector a, LineVector b, double da, double db, ref int found, ref LineVector first, ref LineVector second)
        {
            LineVector point;
            if (da == 0)
            {
                point = a;
            }
            else if ((da < 0 && db > 0) || (da > 0 && db < 0))
            {
                point = a + (b - a) * (da / (da - db));
            }
            else
            {
                return;
            }
            if (found == 0)
            {
                first = point;
            }
            else if (found == 1)
            {
                second = point;
            }
            ++found;
        }

        // Clips the parameter range [enter, leave] of a segment by c0 + tau c1 >= 0; false if nothing is left
        private static bool ClipHalfPlane(double c0, double c1, ref double enter, ref double leave)
        {
            if (c1 == 0)
            {
                return c0 >= 0;
            }
            double tau = -c0 / c1;
            if (c1 > 0)
            {
                enter = Math.Max(enter, tau);
            }
            else
            {
                leave = Math.Min(leave, tau);
            }
            return enter < leave;
        }

        // The visible intervals from the occluded ones: sorted, merged, shortened by the padding, and the gaps between them
        private static void Complement(Scratch local, ref VisibleIntervals visible)
        {
            int count = local.count;
            if (count == 0)
            {
                return;
            }
            Array.Sort(local.lower, local.upper, 0, count);
            int merged = 0;
            for (int i = 0; i < count; ++i)
            {
                if (merged > 0 && local.lower[i] <= local.upper[merged - 1] + MergeTolerance)
                {
                    local.upper[merged - 1] = Math.Max(local.upper[merged - 1], local.upper[i]);
                }
                else
                {
                    local.lower[merged] = local.lower[i];
                    local.upper[merged] = local.upper[i];
                    ++merged;
                }
            }
            int kept = 0;
            for (int i = 0; i < merged; ++i)
            {
                double low = local.lower[i] + Padding, high = local.upper[i] - Padding;
                if (high > low)
                {
                    local.lower[kept] = low;
                    local.upper[kept] = high;
                    ++kept;
                }
            }
            if (kept >= VisibleIntervals.Capacity)
            {
                // (more shadows than room: the shortest are left out, which only makes the visible parts longer)
                double[] lengths = new double[kept];
                for (int i = 0; i < kept; ++i)
                {
                    lengths[i] = -(local.upper[i] - local.lower[i]);
                }
                int[] byLength = new int[kept];
                for (int i = 0; i < kept; ++i)
                {
                    byLength[i] = i;
                }
                Array.Sort(lengths, byLength);
                int limit = VisibleIntervals.Capacity - 1;
                double[] keptLower = new double[limit];
                double[] keptUpper = new double[limit];
                for (int i = 0; i < limit; ++i)
                {
                    keptLower[i] = local.lower[byLength[i]];
                    keptUpper[i] = local.upper[byLength[i]];
                }
                Array.Sort(keptLower, keptUpper);
                for (int i = 0; i < limit; ++i)
                {
                    local.lower[i] = keptLower[i];
                    local.upper[i] = keptUpper[i];
                }
                kept = limit;
            }
            visible.count = 0;
            double cursor = 0;
            for (int i = 0; i < kept; ++i)
            {
                if (local.lower[i] > cursor)
                {
                    visible.lower[visible.count] = cursor;
                    visible.upper[visible.count] = local.lower[i];
                    ++visible.count;
                }
                cursor = local.upper[i];
            }
            if (cursor < 1)
            {
                visible.lower[visible.count] = cursor;
                visible.upper[visible.count] = 1;
                ++visible.count;
            }
        }
    }

    // A planar light, a triangle or a rectangle, that is sampled by lines
    internal sealed unsafe class LineLight
    {
        private const double SolidAngleMinimum = 1e-3;
        private const double SolidAngleMaximum = 6;
        private const double SmoothingFloor = 1e-3;

        private readonly LineOccluders occluders;
        private readonly LineSamplingMode mode;
        private readonly bool smoothing;
        private readonly bool rectangle;
        private readonly LineVector[] corner = new LineVector[4];
        private readonly Point3f[] cornerPoints = new Point3f[4];
        private readonly double area;
        private readonly LineVector normal;
        private readonly double smoothingDistance;
        // (the turned pair of orientations) The light in its own plane: two axes, and the corners by them, counterclockwise
        private readonly bool rotation;
        private readonly int cornerCount;
        private readonly LineVector axisU;
        private readonly LineVector axisV;
        private readonly double[] cornerU = new double[4];
        private readonly double[] cornerV = new double[4];

        // The geometry of a line: its ends, and the pivot of the solid angle sampling on it
        internal struct Line
        {
            public LineVector start;
            public LineVector end;
            public VisibleIntervals visible;
        }

        public static LineLight Create(Shape shape, LineSamplingMode mode, LineOccluders occluders, bool smoothing, Float smoothingDistance, bool rotation)
        {
            Point3f[] c = new Point3f[Ngon.MaxCornerCount];
            int cornerCount = shape.PolygonCorners(c);
            return FromCorners(c, cornerCount, mode, occluders, smoothing, smoothingDistance, rotation);
        }

        public static LineLight FromCorners(Point3f[] c, int cornerCount, LineSamplingMode mode, LineOccluders occluders, bool smoothing, Float smoothingDistance,
                                            bool rotation)
        {
            if (cornerCount == 3 || (cornerCount == 4 && Rectangle.IsRectangle(c)))
            {
                return new LineLight(c, cornerCount, mode, occluders, smoothing, smoothingDistance, rotation);
            }
            return null;
        }

        private LineLight(Point3f[] c, int cornerCount, LineSamplingMode mode, LineOccluders occluders, bool smoothing, Float smoothingDistance, bool rotation)
        {
            this.mode = mode;
            this.occluders = occluders;
            this.smoothing = smoothing;
            this.rotation = rotation;
            this.cornerCount = cornerCount;
            rectangle = cornerCount == 4;
            for (int i = 0; i < cornerCount; ++i)
            {
                corner[i] = LineVector.FromPoint(c[i]);
                cornerPoints[i] = c[i];
            }
            LineVector cross = rectangle ? LineVector.Cross(corner[1] - corner[0], corner[3] - corner[0]) : LineVector.Cross(corner[1] - corner[0], corner[2] - corner[0]);
            area = (rectangle ? 1.0 : 0.5) * cross.Length();
            normal = cross.Normalized();
            double smallestAltitude;
            if (rectangle)
            {
                smallestAltitude = Math.Min((corner[1] - corner[0]).Length(), (corner[3] - corner[0]).Length());
            }
            else
            {
                double longest = Math.Max((corner[1] - corner[0]).Length(), Math.Max((corner[2] - corner[1]).Length(), (corner[0] - corner[2]).Length()));
                smallestAltitude = 2 * area / longest;
            }
            this.smoothingDistance = smoothingDistance > 0 ? smoothingDistance : 0.5 * smallestAltitude;
            if (area > 0)
            {
                axisU = (corner[1] - corner[0]).Normalized();
                axisV = LineVector.Cross(normal, axisU);
                for (int i = 0; i < cornerCount; ++i)
                {
                    cornerU[i] = LineVector.Dot(corner[i] - corner[0], axisU);
                    cornerV[i] = LineVector.Dot(corner[i] - corner[0], axisV);
                }
            }
        }

        // The angle that the pair of orientations of a reference point is turned by, in [0, pi / 2): a hash of the point, so that every
        // evaluation for the point has the same pair
        private static double RotationAngle(Point3f reference)
        {
            ulong hash = pbrt.Hash(reference);
            return (hash >> 11) * (1.0 / 9007199254740992.0) * (0.5 * Math.PI);
        }

        // The part of the line of the points (u0, v0) + t (du, dv) of the plane of the light that is in the light: the range of t (false:
        // none of it)
        private bool ClipToLight(double u0, double v0, double du, double dv, out double tStart, out double tEnd)
        {
            tStart = double.NegativeInfinity;
            tEnd = double.PositiveInfinity;
            for (int i = 0; i < cornerCount; ++i)
            {
                int next = (i + 1) % cornerCount;
                double edgeU = cornerU[next] - cornerU[i];
                double edgeV = cornerV[next] - cornerV[i];
                // (inside: to the left of every edge)
                double side = edgeU * (v0 - cornerV[i]) - edgeV * (u0 - cornerU[i]);
                double change = edgeU * dv - edgeV * du;
                if (Math.Abs(change) < 1e-300)
                {
                    if (side < 0)
                    {
                        return false;
                    }
                    continue;
                }
                double t = -side / change;
                if (change > 0)
                {
                    tStart = Math.Max(tStart, t);
                }
                else
                {
                    tEnd = Math.Min(tEnd, t);
                }
            }
            return tEnd > tStart;
        }

        // The chord of the light on the line of the angle through the point (u0, v0) of its plane; false if the line misses the light
        private bool Chord(double angle, double u0, double v0, ref Line line)
        {
            double du = Math.Cos(angle);
            double dv = Math.Sin(angle);
            if (!ClipToLight(u0, v0, du, dv, out double tStart, out double tEnd))
            {
                return false;
            }
            line.start = corner[0] + axisU * (u0 + tStart * du) + axisV * (v0 + tStart * dv);
            line.end = corner[0] + axisU * (u0 + tEnd * du) + axisV * (v0 + tEnd * dv);
            return true;
        }

        // The length of the chord of the angle at the offset w across the lines (zero where the line misses the light)
        private double ChordLength(double angle, double w)
        {
            double du = Math.Cos(angle);
            double dv = Math.Sin(angle);
            if (!ClipToLight(-dv * w, du * w, du, dv, out double tStart, out double tEnd))
            {
                return 0;
            }
            return tEnd - tStart;
        }

        // The chord of the angle that the random number chooses: its offset across the lines has the density of the length of the chord over
        // the area. The length is linear between the offsets of the corners, so the offset is found by inverting a quadratic there.
        private bool ChooseChord(double angle, double u0, ref Line line)
        {
            double du = Math.Cos(angle);
            double dv = Math.Sin(angle);
            Span<double> offset = stackalloc double[4];
            for (int i = 0; i < cornerCount; ++i)
            {
                offset[i] = -dv * cornerU[i] + du * cornerV[i];
            }
            for (int i = 1; i < cornerCount; ++i)
            {
                double value = offset[i];
                int j = i - 1;
                while (j >= 0 && offset[j] > value)
                {
                    offset[j + 1] = offset[j];
                    --j;
                }
                offset[j + 1] = value;
            }
            Span<double> lengthStart = stackalloc double[3];
            Span<double> lengthEnd = stackalloc double[3];
            Span<double> share = stackalloc double[3];
            double total = 0;
            for (int i = 0; i + 1 < cornerCount; ++i)
            {
                double width = offset[i + 1] - offset[i];
                share[i] = 0;
                if (!(width > 0))
                {
                    continue;
                }
                // (the length at the two ends of the piece, from two offsets inside it: at a corner an edge along the lines makes it jump)
                double quarter = ChordLength(angle, offset[i] + 0.25 * width);
                double threeQuarters = ChordLength(angle, offset[i] + 0.75 * width);
                lengthStart[i] = Math.Max(0, 1.5 * quarter - 0.5 * threeQuarters);
                lengthEnd[i] = Math.Max(0, 1.5 * threeQuarters - 0.5 * quarter);
                share[i] = 0.5 * (lengthStart[i] + lengthEnd[i]) * width;
                total += share[i];
            }
            if (!(total > 0))
            {
                return false;
            }
            double target = u0 * total;
            int piece = -1;
            for (int i = 0; i + 1 < cornerCount; ++i)
            {
                if (!(share[i] > 0))
                {
                    continue;
                }
                piece = i;
                if (target <= share[i])
                {
                    break;
                }
                target -= share[i];
            }
            if (piece < 0)
            {
                return false;
            }
            target = Math.Min(target, share[piece]);
            double pieceWidth = offset[piece + 1] - offset[piece];
            double slope = lengthEnd[piece] - lengthStart[piece];
            double scaled = target / pieceWidth;
            double fraction;
            if (Math.Abs(slope) < 1e-12 * (lengthStart[piece] + lengthEnd[piece]))
            {
                fraction = scaled / lengthStart[piece];
            }
            else
            {
                double root = Math.Sqrt(Math.Max(0, lengthStart[piece] * lengthStart[piece] + 2 * slope * scaled));
                fraction = (root - lengthStart[piece]) / slope;
            }
            fraction = Math.Min(1 - 1e-12, Math.Max(1e-12, fraction));
            double w = offset[piece] + fraction * pieceWidth;
            return Chord(angle, -dv * w, du * w, ref line);
        }

        public bool Usable
        {
            get
            {
                return area > 0;
            }
        }

        // Whether the lines of the reference point are those of the solid angle sampling, and the solid angle of the light from it
        private bool UsesSolidAngle(LineVector x, out double omega)
        {
            omega = 0;
            if (mode != LineSamplingMode.SolidAngle)
            {
                return false;
            }
            LineVector a = (corner[0] - x).Normalized(), b = (corner[1] - x).Normalized(), c = (corner[2] - x).Normalized();
            if (rectangle)
            {
                LineVector d = (corner[3] - x).Normalized();
                omega = pbrt.SphericalQuadArea(ToVector(a), ToVector(b), ToVector(c), ToVector(d));
            }
            else
            {
                omega = pbrt.SphericalTriangleArea(ToVector(a), ToVector(b), ToVector(c));
            }
            return omega > SolidAngleMinimum && omega < SolidAngleMaximum;
        }

        private static Vector3f ToVector(LineVector v)
        {
            return new Vector3f((Float)v.x, (Float)v.y, (Float)v.z);
        }

        // The point of the light from which the line of the orientation through q has its offset: its barycentric coordinates (a triangle)
        private void Barycentric(LineVector q, out double lambda0, out double lambda1, out double lambda2)
        {
            LineVector e1 = corner[1] - corner[0];
            LineVector e2 = corner[2] - corner[0];
            LineVector n = LineVector.Cross(e1, e2);
            double nn = LineVector.Dot(n, n);
            LineVector w = q - corner[0];
            lambda1 = LineVector.Dot(LineVector.Cross(w, e2), n) / nn;
            lambda2 = LineVector.Dot(LineVector.Cross(e1, w), n) / nn;
            lambda0 = 1 - lambda1 - lambda2;
        }

        // The line of an orientation (0 or 1) through the point q of the light, in the lines of the sampling that the reference point uses
        private bool LineThrough(int orientation, bool solid, bool turned, double angle, LineVector q, out Line line)
        {
            line = default;
            if (turned)
            {
                return Chord(angle + orientation * (0.5 * Math.PI), LineVector.Dot(q - corner[0], axisU), LineVector.Dot(q - corner[0], axisV), ref line);
            }
            if (rectangle)
            {
                LineVector eu = corner[1] - corner[0];
                LineVector ev = corner[3] - corner[0];
                if (orientation == 0)
                {
                    double t = LineVector.Dot(q - corner[0], ev) / LineVector.Dot(ev, ev);
                    line.start = corner[0] + ev * t;
                    line.end = line.start + eu;
                }
                else
                {
                    double s = LineVector.Dot(q - corner[0], eu) / LineVector.Dot(eu, eu);
                    line.start = corner[0] + eu * s;
                    line.end = line.start + ev;
                }
                return true;
            }
            Barycentric(q, out double lambda0, out double lambda1, out double lambda2);
            if (solid)
            {
                if (orientation == 0)
                {
                    double sum = lambda1 + lambda2;
                    line.start = corner[0];
                    line.end = (corner[1] * lambda1 + corner[2] * lambda2) * (1 / sum);
                }
                else
                {
                    double sum = lambda2 + lambda0;
                    line.start = corner[1];
                    line.end = (corner[2] * lambda2 + corner[0] * lambda0) * (1 / sum);
                }
                return true;
            }
            if (orientation == 0)
            {
                double t = lambda2;
                line.start = corner[0] + (corner[2] - corner[0]) * t;
                line.end = corner[1] + (corner[2] - corner[1]) * t;
            }
            else
            {
                double t = lambda0;
                line.start = corner[1] + (corner[0] - corner[1]) * t;
                line.end = corner[2] + (corner[0] - corner[2]) * t;
            }
            return true;
        }

        // The cosine of the angle between the pivot of the lines and the direction of the point, from the reference point x
        private LineVector Pivot(LineVector x, Line line)
        {
            return rectangle ? (line.end - line.start).Normalized() : (line.start - x).Normalized();
        }

        private static double HOf(LineVector x, LineVector pivot, LineVector p)
        {
            return LineVector.Dot(pivot, (p - x).Normalized());
        }

        // The density by solid angle of the point at the fraction s of the line, for the orientation of the line: zero where the line is not seen
        private double LineDensity(LineVector x, bool solid, double omega, Line line, double s, LineVector q)
        {
            int region = -1;
            double visibleFraction = 0;
            for (int i = 0; i < line.visible.count; ++i)
            {
                visibleFraction += line.visible.upper[i] - line.visible.lower[i];
                if (s >= line.visible.lower[i] && s <= line.visible.upper[i])
                {
                    region = i;
                }
            }
            if (region < 0 || !(visibleFraction > 0))
            {
                return 0;
            }
            if (!solid)
            {
                double densityByArea = 1 / (area * visibleFraction);
                LineVector toLight = x - q;
                double distanceSquared = toLight.LengthSquared();
                double cosine = Math.Abs(LineVector.Dot(normal, toLight)) / Math.Sqrt(distanceSquared);
                return cosine > 0 ? densityByArea * distanceSquared / cosine : 0;
            }
            LineVector pivot = Pivot(x, line);
            double hStart = HOf(x, pivot, line.start);
            double hEnd = HOf(x, pivot, line.end);
            double visibleHeight = 0;
            for (int i = 0; i < line.visible.count; ++i)
            {
                LineVector a = line.start + (line.end - line.start) * line.visible.lower[i];
                LineVector b = line.start + (line.end - line.start) * line.visible.upper[i];
                visibleHeight += Math.Abs(HOf(x, pivot, b) - HOf(x, pivot, a));
            }
            if (!(visibleHeight > 0))
            {
                return 0;
            }
            return Math.Abs(hEnd - hStart) / (omega * visibleHeight);
        }

        private static double Ease(double t)
        {
            double clamped = Math.Min(1, Math.Max(0, t));
            return -clamped * clamped + 2 * clamped;
        }

        // The factor m(u) of the smoothing at the fraction s of a line: the distances to the ends of the line, and to the ends of the visible region of s,
        // the latter over a distance that shrinks with the length of the occluded region that neighbours it
        private double LineSmoothing(Line line, double s)
        {
            double length = (line.end - line.start).Length();
            double position = s * length;
            double factor = Ease(position / smoothingDistance) * Ease((length - position) / smoothingDistance);
            for (int i = 0; i < line.visible.count; ++i)
            {
                if (s < line.visible.lower[i] || s > line.visible.upper[i])
                {
                    continue;
                }
                double before = i > 0 ? line.visible.upper[i - 1] : 0;
                double after = i + 1 < line.visible.count ? line.visible.lower[i + 1] : 1;
                if (line.visible.lower[i] > 0)
                {
                    double gap = (line.visible.lower[i] - before) * length;
                    double shrunk = smoothingDistance * Ease(gap / smoothingDistance);
                    factor *= shrunk > 0 ? Ease((position - line.visible.lower[i] * length) / shrunk) : (position > line.visible.lower[i] * length ? 1 : 0);
                }
                if (line.visible.upper[i] < 1)
                {
                    double gap = (after - line.visible.upper[i]) * length;
                    double shrunk = smoothingDistance * Ease(gap / smoothingDistance);
                    factor *= shrunk > 0 ? Ease((line.visible.upper[i] * length - position) / shrunk) : (position < line.visible.upper[i] * length ? 1 : 0);
                }
                break;
            }
            return factor;
        }

        // The point at the fraction s of the line, and the position of the point q on the line
        private static double Fraction(Line line, LineVector q)
        {
            LineVector f = line.end - line.start;
            return LineVector.Dot(q - line.start, f) / LineVector.Dot(f, f);
        }

        // The density by solid angle, of the mixture of the two orientations, at the point q of the light seen from x; the smoothing of the weight of
        // another strategy at the point (1 where it is off). `sampled`: an orientation whose line is known already (-1: none)
        public double Density(Point3f reference, Point3f point, out double smoothingFactor, int sampled = -1, Line known = default)
        {
            LineVector x = LineVector.FromPoint(reference);
            LineVector q = LineVector.FromPoint(point);
            bool solid = UsesSolidAngle(x, out double omega);
            bool turned = rotation && !solid;
            double angle = turned ? RotationAngle(reference) : 0;
            double sum = 0;
            double smooth = 1;
            for (int orientation = 0; orientation < 2; ++orientation)
            {
                Line line;
                if (orientation == sampled)
                {
                    line = known;
                }
                else
                {
                    // (a turned line that only touches the light at the point has no length: the orientation has no density there)
                    if (!LineThrough(orientation, solid, turned, angle, q, out line))
                    {
                        continue;
                    }
                    occluders.VisibleAlong(x, line.start, line.end, ref line.visible);
                }
                double s = Fraction(line, q);
                sum += LineDensity(x, solid, omega, line, s, q);
                if (smoothing)
                {
                    smooth *= LineSmoothing(line, s);
                }
            }
            smoothingFactor = smoothing ? Math.Max(SmoothingFloor, smooth) : 1;
            return 0.5 * sum;
        }

        // A point of the light from x for the two random numbers; false if there is none (the line is hidden). `density` is the density by
        // solid angle of the point, `smoothingFactor` the factor of the smoothing of the weights at it.
        public bool Sample(Point3f reference, Point2f u, out Point3f point, out double density, out double smoothingFactor)
        {
            point = default;
            density = 0;
            smoothingFactor = 1;
            LineVector x = LineVector.FromPoint(reference);
            bool solid = UsesSolidAngle(x, out double omega);
            int orientation = u[0] < 0.5f ? 0 : 1;
            double u0 = Math.Min(0.999999, orientation == 0 ? 2.0 * u[0] : 2.0 * u[0] - 1);
            double u1 = u[1];
            Line line = default;
            if (rotation && !solid)
            {
                if (!ChooseChord(RotationAngle(reference) + orientation * (0.5 * Math.PI), u0, ref line))
                {
                    return false;
                }
            }
            else if (!ChooseLine(x, solid, orientation, u0, ref line))
            {
                return false;
            }
            occluders.VisibleAlong(x, line.start, line.end, ref line.visible);
            double s;
            if (!solid)
            {
                double total = 0;
                for (int i = 0; i < line.visible.count; ++i)
                {
                    total += line.visible.upper[i] - line.visible.lower[i];
                }
                if (!(total > 0))
                {
                    return false;
                }
                double target = u1 * total;
                s = line.visible.upper[line.visible.count - 1];
                for (int i = 0; i < line.visible.count; ++i)
                {
                    double length = line.visible.upper[i] - line.visible.lower[i];
                    if (target <= length || i == line.visible.count - 1)
                    {
                        s = line.visible.lower[i] + Math.Min(target, length);
                        break;
                    }
                    target -= length;
                }
            }
            else if (!SampleHeight(x, line, u1, out s))
            {
                return false;
            }
            LineVector q = line.start + (line.end - line.start) * s;
            point = q.ToPoint();
            density = Density(reference, point, out smoothingFactor, orientation, line);
            return density > 0;
        }

        // The line of an orientation that the first random number chooses
        private bool ChooseLine(LineVector x, bool solid, int orientation, double u0, ref Line line)
        {
            if (!solid)
            {
                if (rectangle)
                {
                    LineVector eu = corner[1] - corner[0];
                    LineVector ev = corner[3] - corner[0];
                    if (orientation == 0)
                    {
                        line.start = corner[0] + ev * u0;
                        line.end = line.start + eu;
                    }
                    else
                    {
                        line.start = corner[0] + eu * u0;
                        line.end = line.start + ev;
                    }
                    return true;
                }
                // (the length of the lines falls linearly to the vertex that they are parallel to the opposite edge of: the offset is drawn by it)
                double t = 1 - Math.Sqrt(1 - u0);
                if (orientation == 0)
                {
                    line.start = corner[0] + (corner[2] - corner[0]) * t;
                    line.end = corner[1] + (corner[2] - corner[1]) * t;
                }
                else
                {
                    line.start = corner[1] + (corner[0] - corner[1]) * t;
                    line.end = corner[2] + (corner[0] - corner[2]) * t;
                }
                return true;
            }
            Point3f reference = x.ToPoint();
            Float pdf;
            if (rectangle)
            {
                // The line of the offset that Urena's sampling finds: the point at the start of the line (the second number is zero)
                Point3f origin = cornerPoints[0];
                Vector3f eu = cornerPoints[1] - cornerPoints[0];
                Vector3f ev = cornerPoints[3] - cornerPoints[0];
                Point3f p;
                if (orientation == 0)
                {
                    // lines along eu, offset along ev
                    p = pbrt.SampleSphericalRectangle(reference, origin, ev, eu, new Point2f((Float)u0, 0), &pdf);
                    double t = LineVector.Dot(LineVector.FromPoint(p) - corner[0], corner[3] - corner[0]) / LineVector.Dot(corner[3] - corner[0], corner[3] - corner[0]);
                    line.start = corner[0] + (corner[3] - corner[0]) * t;
                    line.end = line.start + (corner[1] - corner[0]);
                }
                else
                {
                    p = pbrt.SampleSphericalRectangle(reference, origin, eu, ev, new Point2f((Float)u0, 0), &pdf);
                    double s = LineVector.Dot(LineVector.FromPoint(p) - corner[0], corner[1] - corner[0]) / LineVector.Dot(corner[1] - corner[0], corner[1] - corner[0]);
                    line.start = corner[0] + (corner[1] - corner[0]) * s;
                    line.end = line.start + (corner[3] - corner[0]);
                }
                return pdf > 0;
            }
            // Arvo's sampling of the spherical triangle, with the vertex of the orientation as the second vertex: the first number chooses the
            // point c' on the opposite side, the second the point on the arc to it (here: its end)
            Point3f first = orientation == 0 ? cornerPoints[2] : cornerPoints[0];
            Point3f pivot = orientation == 0 ? cornerPoints[0] : cornerPoints[1];
            Point3f last = orientation == 0 ? cornerPoints[1] : cornerPoints[2];
            pstd.array3<Float> bary = pbrt.SampleSphericalTriangle(new pstd.array3<Point3f>(first, pivot, last), reference, new Point2f((Float)u0, 1), &pdf);
            if (!(pdf > 0))
            {
                return false;
            }
            double weightFirst = bary[0], weightLast = bary[2];
            double sumOfWeights = weightFirst + weightLast;
            if (!(sumOfWeights > 0))
            {
                return false;
            }
            LineVector firstCorner = LineVector.FromPoint(first), lastCorner = LineVector.FromPoint(last);
            line.start = LineVector.FromPoint(pivot);
            line.end = (firstCorner * weightFirst + lastCorner * weightLast) * (1 / sumOfWeights);
            return true;
        }

        // The point of a line for the second number: uniform in h over the visible parts
        private bool SampleHeight(LineVector x, Line line, double u1, out double s)
        {
            s = 0;
            LineVector pivot = Pivot(x, line);
            double total = 0;
            double[] heights = new double[VisibleIntervals.Capacity + 1];
            double[] lowers = new double[VisibleIntervals.Capacity];
            double[] uppers = new double[VisibleIntervals.Capacity];
            for (int i = 0; i < line.visible.count; ++i)
            {
                LineVector a = line.start + (line.end - line.start) * line.visible.lower[i];
                LineVector b = line.start + (line.end - line.start) * line.visible.upper[i];
                lowers[i] = HOf(x, pivot, a);
                uppers[i] = HOf(x, pivot, b);
                heights[i] = Math.Abs(uppers[i] - lowers[i]);
                total += heights[i];
            }
            if (!(total > 0))
            {
                return false;
            }
            double target = u1 * total;
            int chosen = line.visible.count - 1;
            for (int i = 0; i < line.visible.count; ++i)
            {
                if (target <= heights[i] || i == line.visible.count - 1)
                {
                    chosen = i;
                    break;
                }
                target -= heights[i];
            }
            double fraction = heights[chosen] > 0 ? Math.Min(1, target / heights[chosen]) : 0;
            double h = lowers[chosen] + fraction * (uppers[chosen] - lowers[chosen]);
            h = Math.Max(-1 + 1e-12, Math.Min(1 - 1e-12, h));
            // The direction in the plane of the reference point and the line, whose cosine to the pivot is h; where it meets the line
            LineVector towardsEnd = (line.end - x).Normalized();
            LineVector perpendicular = towardsEnd - pivot * LineVector.Dot(towardsEnd, pivot);
            if (!(perpendicular.LengthSquared() > 1e-24))
            {
                return false;
            }
            perpendicular = perpendicular.Normalized();
            LineVector w = pivot * h + perpendicular * Math.Sqrt(1 - h * h);
            LineVector f = line.end - line.start;
            LineVector fw = LineVector.Cross(f, w);
            double denominator = LineVector.Dot(fw, fw);
            if (!(denominator > 0))
            {
                return false;
            }
            s = LineVector.Dot(LineVector.Cross(x - line.start, w), fw) / denominator;
            double lowest = line.visible.lower[chosen], highest = line.visible.upper[chosen];
            s = Math.Min(highest, Math.Max(lowest, s));
            return true;
        }
    }
}
