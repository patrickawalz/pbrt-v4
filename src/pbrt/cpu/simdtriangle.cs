// (not in pbrt-v4) simdtriangle.cs
//
// SimdTriangleMesh: a triangle mesh whose triangles are kept in packets of 4 and tested 4 at a time, after the Triangle4 of Intel
// Embree (Wald, Woop, Benthin, Johnson and Ernst, "Embree: A Kernel Framework for Efficient CPU Ray Tracing", SIGGRAPH 2014): the
// triangles of a leaf of the hierarchy are not objects that the ray visits one by one, but blocks of memory in which the 4 vertices'
// x coordinates, then the y, then the z (structure of arrays) lie side by side, so that one ray is tested against 4 triangles with 4-wide
// instructions, from one place in memory, with no virtual call, no mesh to look up and no vertex to fetch by index. Written from the
// papers and the published design, not from Embree's source.
//
// A scene takes it with the shapes
//
//     Shape "simdtrianglemesh"   (the parameters of "trianglemesh")
//     Shape "simdplymesh"        (the parameters of "plymesh": "string filename", ...)
//
// which read the mesh exactly as the shapes of the same names do (a "texture displacement" is diced as there; what that makes is not a
// triangle mesh and is left as it is), and then group its triangles in packets of 4 that lie near each other (by splitting the
// triangles at the middle of their centroids along the longest axis, until a part has 4). A packet is one Shape and one primitive.
// The material, the alpha texture, the medium interface and the object number are those of the shape, as for a "trianglemesh".
// A shape with an area light is not possible (the light of a packet would have to sample a triangle of it): use "trianglemesh".
//
// The test is that of pbrt.IntersectTriangle of this port (shapes.cs), operation by operation: the vertices are translated to the ray's
// origin, permuted, and sheared; the edge functions are evaluated in double precision, which is the width of 4 doubles in one AVX register,
// so a ray cannot pass between two triangles that share an edge; and the conservative bound of the hit distance is applied. The result of
// the packet is the result of the 4 triangles one by one: the same hits, with the same barycentric coordinates and the same distance.
// (The test is scalar without AVX.)
//
// With Accelerator "simdbvh" (simdbvh.cs) the packets are walked without a surface interaction for every candidate: the walk keeps the
// nearest hit as a lane, three barycentric coordinates and a distance, and makes the surface interaction of that one hit at the end. A
// packet with an alpha texture does make them (the alpha of a hit is a function of its surface point), as pbrt does for every triangle.

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace pbrt
{
    // The ray, prepared once for all the packets it meets: the permutation of the axes that puts the largest component of its
    // direction last, the shear that makes the direction (0, 0, 1), and its origin and direction (for the test without AVX)
    public readonly struct SimdTriangleRay
    {
        public SimdTriangleRay(Ray ray)
        {
            int kz = pbrt.MaxComponentIndex(pbrt.Abs(ray.d));
            int kx = kz + 1;
            if (kx == 3)
            {
                kx = 0;
            }
            int ky = kx + 1;
            if (ky == 3)
            {
                ky = 0;
            }
            Vector3f d = pbrt.Permute(ray.d, kx, ky, kz);
            Point3f o = pbrt.Permute(ray.o, kx, ky, kz);
            offsetX = kx * 4;
            offsetY = ky * 4;
            offsetZ = kz * 4;
            Float shearX = -d.x / d.z;
            Float shearY = -d.y / d.z;
            Float shearZ = 1 / d.z;
            originX = Vector128.Create(o.x);
            originY = Vector128.Create(o.y);
            originZ = Vector128.Create(o.z);
            this.shearX = Vector128.Create(shearX);
            this.shearY = Vector128.Create(shearY);
            this.shearZ = Vector128.Create(shearZ);
            originRay = ray.o;
            directionRay = ray.d;
        }

        public readonly int offsetX, offsetY, offsetZ;
        public readonly Vector128<Float> originX, originY, originZ, shearX, shearY, shearZ;
        public readonly Point3f originRay;
        public readonly Vector3f directionRay;
    }

    // The nearest hit of a walk: the primitive, the lane of its packet, the barycentric coordinates and the distance
    public struct SimdTriangleHit
    {
        public SimdTrianglePrimitive primitive;
        public int lane;
        public Float b0, b1, b2, t;
    }

    // The memory of the packets of one mesh: 40 floats a packet (the 4 x coordinates of the first vertices, their 4 y, their 4 z, then the same
    // of the second and the third vertices, then the numbers of the 4 triangles in the mesh: -1 for a lane that holds no triangle)
    public sealed unsafe class SimdTriangleBlock : IDisposable
    {
        public const int PacketFloats = 40;

        public SimdTriangleBlock(int packetCount)
        {
            nuint bytes = (nuint)((long)Math.Max(1, packetCount) * PacketFloats * sizeof(Float));
            allocation = HugePages.Allocate(bytes, out pooled);
            NativeMemory.Clear(allocation, bytes);
        }

        public Float* Packet(int index)
        {
            return (Float*)allocation + (long)index * PacketFloats;
        }

        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        ~SimdTriangleBlock()
        {
            Dispose(false);
        }

        private void Dispose(bool disposing)
        {
            if (allocation != null)
            {
                if (!pooled)
                {
                    NativeMemory.AlignedFree(allocation);
                }
                allocation = null;
            }
        }

        void* allocation;
        bool pooled;
    }

    // A packet of up to 4 triangles of one mesh
    public sealed unsafe class SimdTrianglePacket : Shape
    {
        public SimdTrianglePacket(SimdTriangleBlock block, int index, TriangleMesh mesh, int meshIndex, Bounds3f bounds)
        {
            this.block = block;
            this.packet = block.Packet(index);
            this.mesh = mesh;
            this.meshIndex = meshIndex;
            this.bounds = bounds;
        }

        public override string ToString()
        {
            return pbrt.StringPrintf("[ SimdTrianglePacket meshIndex: %d triangles: %d %d %d %d ]", meshIndex, TriangleIndex(0), TriangleIndex(1),
                                     TriangleIndex(2), TriangleIndex(3));
        }

        public override Bounds3f Bounds()
        {
            return bounds;
        }

        // The number of the triangle of a lane in the mesh, or -1
        public int TriangleIndex(int lane)
        {
            return ((int*)(packet + 36))[lane];
        }

        public TriangleMesh Mesh
        {
            get { return mesh; }
        }

        public override DirectionCone NormalBounds()
        {
            pbrt.ErrorExit("simdtrianglemesh: a packet of triangles has no light to sample; use \"trianglemesh\" for a shape with an area light.");
            return default;
        }

        public override Float Area()
        {
            Float area = 0;
            for (int lane = 0; lane < 4; ++lane)
            {
                if (TriangleIndex(lane) >= 0)
                {
                    area += new Triangle(meshIndex, TriangleIndex(lane)).Area();
                }
            }
            return area;
        }

        public override pstd.optional<ShapeSample> Sample(Point2f u)
        {
            pbrt.ErrorExit("simdtrianglemesh: a packet of triangles has no light to sample; use \"trianglemesh\" for a shape with an area light.");
            return default;
        }

        public override Float PDF(Interaction intr)
        {
            pbrt.ErrorExit("simdtrianglemesh: a packet of triangles has no light to sample; use \"trianglemesh\" for a shape with an area light.");
            return 0;
        }

        public override pstd.optional<ShapeSample> Sample(ShapeSampleContext ctx, Point2f u)
        {
            pbrt.ErrorExit("simdtrianglemesh: a packet of triangles has no light to sample; use \"trianglemesh\" for a shape with an area light.");
            return default;
        }

        public override Float PDF(ShapeSampleContext ctx, Vector3f wi)
        {
            pbrt.ErrorExit("simdtrianglemesh: a packet of triangles has no light to sample; use \"trianglemesh\" for a shape with an area light.");
            return 0;
        }

        public override pstd.optional<ShapeIntersection> Intersect(Ray ray, Float tMax = Infinity)
        {
            SimdTriangleRay prepared = new SimdTriangleRay(ray);
            int bits = Test(in prepared, tMax, out Vector128<Float> t, out Vector128<Float> b0, out Vector128<Float> b1, out Vector128<Float> b2);
            if (bits == 0)
            {
                return default;
            }
            int lane = Nearest(bits, t);
            return new ShapeIntersection(Surface(lane, b0.GetElement(lane), b1.GetElement(lane), b2.GetElement(lane), t.GetElement(lane), ray),
                                         t.GetElement(lane));
        }

        public override bool IntersectP(Ray ray, Float tMax = Infinity)
        {
            SimdTriangleRay prepared = new SimdTriangleRay(ray);
            return Test(in prepared, tMax, out Vector128<Float> t, out Vector128<Float> b0, out Vector128<Float> b1, out Vector128<Float> b2) != 0;
        }

        // The surface interaction of a hit of a lane
        public SurfaceInteraction Surface(int lane, Float b0, Float b1, Float b2, Float t, Ray ray)
        {
            return Triangle.InteractionFromIntersection(mesh, TriangleIndex(lane), new TriangleIntersection(b0, b1, b2, t), ray.time, -ray.d);
        }

        // The texture context of a hit for an alpha test, without the surface interaction: the point and the texture coordinates are
        // those that Triangle.InteractionFromIntersection makes (the same expressions), and the rest is as a ray without differentials has it
        public TextureEvalContext AlphaContext(int lane, Float b0, Float b1, Float b2)
        {
            int triangle = TriangleIndex(lane);
            int v0 = mesh.vertexIndices[3 * triangle], v1 = mesh.vertexIndices[3 * triangle + 1], v2 = mesh.vertexIndices[3 * triangle + 2];
            Point3f p0 = mesh.p[v0], p1 = mesh.p[v1], p2 = mesh.p[v2];
            Point3f pHit = b0 * p0 + b1 * p1 + b2 * p2;
            Point2f uvHit = mesh.uv != null ? b0 * mesh.uv[v0] + b1 * mesh.uv[v1] + b2 * mesh.uv[v2]
                                            : b0 * new Point2f(0, 0) + b1 * new Point2f(1, 0) + b2 * new Point2f(1, 1);
            return new TextureEvalContext(pHit, default, default, default, uvHit, 0, 0, 0, 0, mesh.faceIndices != null ? mesh.faceIndices[triangle] : 0);
        }

        public bool HasUVChannels
        {
            get { return mesh.uvChannels != null; }
        }

        // Which of the lanes that are in `bits` has the least distance
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int Nearest(int bits, Vector128<Float> t)
        {
            int nearest = -1;
            Float least = Infinity;
            for (int lane = 0; lane < 4; ++lane)
            {
                if ((bits & (1 << lane)) != 0 && (nearest < 0 || t.GetElement(lane) < least))
                {
                    nearest = lane;
                    least = t.GetElement(lane);
                }
            }
            return nearest;
        }

        // The lanes (as bits) whose triangle the ray meets before tMax, with their distances and barycentric coordinates
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int Test(in SimdTriangleRay ray, Float tMax, out Vector128<Float> tHit, out Vector128<Float> b0, out Vector128<Float> b1, out Vector128<Float> b2)
        {
            return Test(packet, in ray, tMax, out tHit, out b0, out b1, out b2);
        }

        // The memory of the packet: a hierarchy that keeps the pointers of its packets tests them without the objects
        public Float* Data
        {
            get { return packet; }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int Test(Float* packet, in SimdTriangleRay ray, Float tMax, out Vector128<Float> tHit, out Vector128<Float> b0, out Vector128<Float> b1, out Vector128<Float> b2)
        {
            if (RenderProfile.Enabled)
            {
                System.Threading.Interlocked.Increment(ref RenderProfile.packetTests);
            }
            if (Avx.IsSupported)
            {
                return TestAvx(packet, in ray, tMax, out tHit, out b0, out b1, out b2);
            }
            return TestScalar(packet, in ray, tMax, out tHit, out b0, out b1, out b2);
        }

        // pbrt.IntersectTriangle of shapes.cs, for 4 triangles: the same operations in the same order
        private static int TestAvx(Float* packet, in SimdTriangleRay ray, Float tMax, out Vector128<Float> tHit, out Vector128<Float> b0Out, out Vector128<Float> b1Out,
                            out Vector128<Float> b2Out)
        {
            Vector128<int> present = Sse2.CompareGreaterThan(Sse2.LoadVector128((int*)(packet + 36)), Vector128.Create(-1));
            int validBits = Sse.MoveMask(present.AsSingle());

            // Translate the vertices to the ray's origin and permute them (the translation is by component, so the origin is permuted instead)
            Vector128<Float> p0x = Sse.Subtract(Sse.LoadVector128(packet + ray.offsetX), ray.originX);
            Vector128<Float> p0y = Sse.Subtract(Sse.LoadVector128(packet + ray.offsetY), ray.originY);
            Vector128<Float> p0z = Sse.Subtract(Sse.LoadVector128(packet + ray.offsetZ), ray.originZ);
            Vector128<Float> p1x = Sse.Subtract(Sse.LoadVector128(packet + 12 + ray.offsetX), ray.originX);
            Vector128<Float> p1y = Sse.Subtract(Sse.LoadVector128(packet + 12 + ray.offsetY), ray.originY);
            Vector128<Float> p1z = Sse.Subtract(Sse.LoadVector128(packet + 12 + ray.offsetZ), ray.originZ);
            Vector128<Float> p2x = Sse.Subtract(Sse.LoadVector128(packet + 24 + ray.offsetX), ray.originX);
            Vector128<Float> p2y = Sse.Subtract(Sse.LoadVector128(packet + 24 + ray.offsetY), ray.originY);
            Vector128<Float> p2z = Sse.Subtract(Sse.LoadVector128(packet + 24 + ray.offsetZ), ray.originZ);

            // The shear
            p0x = Sse.Add(p0x, Sse.Multiply(ray.shearX, p0z));
            p0y = Sse.Add(p0y, Sse.Multiply(ray.shearY, p0z));
            p1x = Sse.Add(p1x, Sse.Multiply(ray.shearX, p1z));
            p1y = Sse.Add(p1y, Sse.Multiply(ray.shearY, p1z));
            p2x = Sse.Add(p2x, Sse.Multiply(ray.shearX, p2z));
            p2y = Sse.Add(p2y, Sse.Multiply(ray.shearY, p2z));

            // The edge functions in double precision: the product of two floats is exact in a double, so the sign of each is exact
            Vector256<double> p0xd = Avx.ConvertToVector256Double(p0x), p0yd = Avx.ConvertToVector256Double(p0y);
            Vector256<double> p1xd = Avx.ConvertToVector256Double(p1x), p1yd = Avx.ConvertToVector256Double(p1y);
            Vector256<double> p2xd = Avx.ConvertToVector256Double(p2x), p2yd = Avx.ConvertToVector256Double(p2y);
            Vector256<double> e0Exact = Avx.Subtract(Avx.Multiply(p1xd, p2yd), Avx.Multiply(p1yd, p2xd));
            Vector256<double> e1Exact = Avx.Subtract(Avx.Multiply(p2xd, p0yd), Avx.Multiply(p2yd, p0xd));
            Vector256<double> e2Exact = Avx.Subtract(Avx.Multiply(p0xd, p1yd), Avx.Multiply(p0yd, p1xd));
            Vector256<double> zeroD = Vector256<double>.Zero;
            int anyNegative = Avx.MoveMask(Avx.Or(Avx.Or(Avx.CompareLessThan(e0Exact, zeroD), Avx.CompareLessThan(e1Exact, zeroD)),
                                                  Avx.CompareLessThan(e2Exact, zeroD)));
            int anyPositive = Avx.MoveMask(Avx.Or(Avx.Or(Avx.CompareGreaterThan(e0Exact, zeroD), Avx.CompareGreaterThan(e1Exact, zeroD)),
                                                  Avx.CompareGreaterThan(e2Exact, zeroD)));
            int outside = anyNegative & anyPositive;
            Vector128<Float> e0 = Avx.ConvertToVector128Single(e0Exact);
            Vector128<Float> e1 = Avx.ConvertToVector128Single(e1Exact);
            Vector128<Float> e2 = Avx.ConvertToVector128Single(e2Exact);

            // The determinant, and the scaled distance against the range of the ray
            Vector128<Float> det = Sse.Add(Sse.Add(e0, e1), e2);
            Vector128<Float> zero = Vector128<Float>.Zero;
            int noDeterminant = Sse.MoveMask(Sse.CompareEqual(det, zero));
            p0z = Sse.Multiply(p0z, ray.shearZ);
            p1z = Sse.Multiply(p1z, ray.shearZ);
            p2z = Sse.Multiply(p2z, ray.shearZ);
            Vector128<Float> tScaled = Sse.Add(Sse.Add(Sse.Multiply(e0, p0z), Sse.Multiply(e1, p1z)), Sse.Multiply(e2, p2z));
            Vector128<Float> tMaxDet = Sse.Multiply(Vector128.Create(tMax), det);
            Vector128<Float> negativeOut = Sse.Or(Sse.CompareGreaterThanOrEqual(tScaled, zero), Sse.CompareLessThan(tScaled, tMaxDet));
            Vector128<Float> positiveOut = Sse.Or(Sse.CompareLessThanOrEqual(tScaled, zero), Sse.CompareGreaterThan(tScaled, tMaxDet));
            int beyond = Sse.MoveMask(Sse.Or(Sse.And(Sse.CompareLessThan(det, zero), negativeOut), Sse.And(Sse.CompareGreaterThan(det, zero), positiveOut)));

            // The barycentric coordinates and the distance
            Vector128<Float> invDet = Sse.Divide(Vector128.Create(1.0f), det);
            Vector128<Float> t = Sse.Multiply(tScaled, invDet);

            // The distance is conservatively greater than zero: the bound of its error
            Vector128<Float> absolute = Vector128.Create(BitConverter.Int32BitsToSingle(0x7fffffff));
            Vector128<Float> maxZt = Sse.Max(Sse.Max(Sse.And(p0z, absolute), Sse.And(p1z, absolute)), Sse.And(p2z, absolute));
            Vector128<Float> deltaZ = Sse.Multiply(Vector128.Create(GammaThree), maxZt);
            Vector128<Float> maxXt = Sse.Max(Sse.Max(Sse.And(p0x, absolute), Sse.And(p1x, absolute)), Sse.And(p2x, absolute));
            Vector128<Float> maxYt = Sse.Max(Sse.Max(Sse.And(p0y, absolute), Sse.And(p1y, absolute)), Sse.And(p2y, absolute));
            Vector128<Float> deltaX = Sse.Multiply(Vector128.Create(GammaFive), Sse.Add(maxXt, maxZt));
            Vector128<Float> deltaY = Sse.Multiply(Vector128.Create(GammaFive), Sse.Add(maxYt, maxZt));
            Vector128<Float> deltaE = Sse.Multiply(Vector128.Create(2.0f),
                                                   Sse.Add(Sse.Add(Sse.Multiply(Sse.Multiply(Vector128.Create(GammaTwo), maxXt), maxYt),
                                                                   Sse.Multiply(deltaY, maxXt)),
                                                           Sse.Multiply(deltaX, maxYt)));
            Vector128<Float> maxE = Sse.Max(Sse.Max(Sse.And(e0, absolute), Sse.And(e1, absolute)), Sse.And(e2, absolute));
            Vector128<Float> deltaT = Sse.Multiply(Sse.Multiply(Vector128.Create(3.0f),
                                                                Sse.Add(Sse.Add(Sse.Multiply(Sse.Multiply(Vector128.Create(GammaThree), maxE), maxZt),
                                                                                Sse.Multiply(deltaE, maxZt)),
                                                                        Sse.Multiply(deltaZ, maxE))),
                                                   Sse.And(invDet, absolute));
            int tooNear = Sse.MoveMask(Sse.CompareLessThanOrEqual(t, deltaT));

            tHit = t;
            b0Out = Sse.Multiply(e0, invDet);
            b1Out = Sse.Multiply(e1, invDet);
            b2Out = Sse.Multiply(e2, invDet);
            return validBits & ~outside & ~noDeterminant & ~beyond & ~tooNear & 15;
        }

        // The same, a triangle at a time, for a processor without AVX
        private static int TestScalar(Float* packet, in SimdTriangleRay ray, Float tMax, out Vector128<Float> tHit, out Vector128<Float> b0Out, out Vector128<Float> b1Out,
                               out Vector128<Float> b2Out)
        {
            Float* ts = stackalloc Float[4];
            Float* b0s = stackalloc Float[4];
            Float* b1s = stackalloc Float[4];
            Float* b2s = stackalloc Float[4];
            Ray scalarRay = new Ray(ray.originRay, ray.directionRay);
            int bits = 0;
            for (int lane = 0; lane < 4; ++lane)
            {
                ts[lane] = b0s[lane] = b1s[lane] = b2s[lane] = 0;
                if (((int*)(packet + 36))[lane] < 0)
                {
                    continue;
                }
                Point3f p0 = new Point3f(packet[lane], packet[4 + lane], packet[8 + lane]);
                Point3f p1 = new Point3f(packet[12 + lane], packet[16 + lane], packet[20 + lane]);
                Point3f p2 = new Point3f(packet[24 + lane], packet[28 + lane], packet[32 + lane]);
                pstd.optional<TriangleIntersection> hit = pbrt.IntersectTriangle(scalarRay, tMax, p0, p1, p2);
                if (hit)
                {
                    bits |= 1 << lane;
                    ts[lane] = hit.value().t;
                    b0s[lane] = hit.value().b0;
                    b1s[lane] = hit.value().b1;
                    b2s[lane] = hit.value().b2;
                }
            }
            tHit = Vector128.Create(ts[0], ts[1], ts[2], ts[3]);
            b0Out = Vector128.Create(b0s[0], b0s[1], b0s[2], b0s[3]);
            b1Out = Vector128.Create(b1s[0], b1s[1], b1s[2], b1s[3]);
            b2Out = Vector128.Create(b2s[0], b2s[1], b2s[2], b2s[3]);
            return bits;
        }

        static readonly Float GammaTwo = pbrt.gamma(2);
        static readonly Float GammaThree = pbrt.gamma(3);
        static readonly Float GammaFive = pbrt.gamma(5);

        readonly SimdTriangleBlock block;
        readonly Float* packet;
        readonly TriangleMesh mesh;
        readonly int meshIndex;
        readonly Bounds3f bounds;
    }

    // The primitive of a packet: the packet with the material, the alpha texture, the medium interface and the number of the object, as
    // pbrt's SimplePrimitive and GeometricPrimitive hold them for a triangle
    public sealed unsafe class SimdTrianglePrimitive : Primitive
    {
        public SimdTrianglePrimitive(SimdTrianglePacket packet, Material material, MediumInterface mediumInterface, FloatTexture alpha, int objectId)
        {
            this.packet = packet;
            this.material = material;
            this.alpha = alpha;
            this.objectId = objectId;
            alphaFromPoint = alpha is FloatImageTexture && !packet.HasUVChannels;
            // (as the scene gives a triangle a SimplePrimitive, which holds no medium interface, unless it is a medium transition or has an alpha texture)
            if (mediumInterface != null && (mediumInterface.IsMediumTransition() || alpha != null))
            {
                this.mediumInterface = new MediumInterface(mediumInterface.inside, mediumInterface.outside, mediumInterface.priority,
                                                           mediumInterface.canOverlap, mediumInterface.overlapPriority);
                this.mediumInterface.volumeMaterial = mediumInterface.volumeMaterial;
            }
        }

        // Is the nearest hit of the packet what a walk of a hierarchy may keep as a lane and barycentric coordinates (no alpha texture)
        // (an image texture reads only the point and the texture coordinates of the hit)
        public bool Deferred
        {
            get { return alpha == null || alphaFromPoint; }
        }

        public Float* Data
        {
            get { return packet.Data; }
        }

        public override Bounds3f Bounds()
        {
            return packet.Bounds();
        }

        public override pstd.optional<ShapeIntersection> Intersect(Ray r, Float tMax = Infinity)
        {
            SimdTriangleRay prepared = new SimdTriangleRay(r);
            int bits = packet.Test(in prepared, tMax, out Vector128<Float> t, out Vector128<Float> b0, out Vector128<Float> b1, out Vector128<Float> b2);
            while (bits != 0)
            {
                int lane = SimdTrianglePacket.Nearest(bits, t);
                SurfaceInteraction intr = packet.Surface(lane, b0.GetElement(lane), b1.GetElement(lane), b2.GetElement(lane), t.GetElement(lane), r);
                if (alpha != null)
                {
                    // Possibly ignore the intersection by the stochastic alpha test of GeometricPrimitive (a lane that is ignored is not looked at again)
                    Float a = alpha.Evaluate(new TextureEvalContext(intr));
                    if (a < 1)
                    {
                        Float u = (a <= 0) ? 1.0f : pbrt.HashFloat(intr.p());
                        if (u > a)
                        {
                            bits &= ~(1 << lane);
                            continue;
                        }
                    }
                }
                intr.SetIntersectionProperties(material, null, mediumInterface);
                intr.objectId = objectId;
                return new ShapeIntersection(intr, t.GetElement(lane));
            }
            return default;
        }

        public override bool IntersectP(Ray r, Float tMax = Infinity)
        {
            if (alpha != null)
            {
                return Intersect(r, tMax).has_value();
            }
            return packet.IntersectP(r, tMax);
        }

        // The stochastic alpha test of GeometricPrimitive for a lane: false if the hit is ignored
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private bool Present(int lane, Float b0, Float b1, Float b2)
        {
            if (RenderProfile.Enabled)
            {
                long start = System.Diagnostics.Stopwatch.GetTimestamp();
                bool result = PresentExact(lane, b0, b1, b2);
                System.Threading.Interlocked.Add(ref RenderProfile.alphaTicks, System.Diagnostics.Stopwatch.GetTimestamp() - start);
                System.Threading.Interlocked.Increment(ref RenderProfile.alphaCount);
                return result;
            }
            return PresentExact(lane, b0, b1, b2);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private bool PresentExact(int lane, Float b0, Float b1, Float b2)
        {
            Float a = alpha.Evaluate(packet.AlphaContext(lane, b0, b1, b2));
            if (a >= 1)
            {
                return true;
            }
            Float u = (a <= 0) ? 1.0f : pbrt.HashFloat(packet.AlphaContext(lane, b0, b1, b2).p);
            return u <= a;
        }

        // For a walk of a hierarchy (Deferred): the nearest hit of the packet before tMax is recorded, and tMax is its distance
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool Nearest(in SimdTriangleRay ray, ref Float tMax, ref SimdTriangleHit hit)
        {
            int bits = packet.Test(in ray, tMax, out Vector128<Float> t, out Vector128<Float> b0, out Vector128<Float> b1, out Vector128<Float> b2);
            return Nearest(bits, t, b0, b1, b2, ref tMax, ref hit);
        }

        // The same for the lanes that were hit (bits) by a test of the memory of the packet
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool Nearest(int bits, Vector128<Float> t, Vector128<Float> b0, Vector128<Float> b1, Vector128<Float> b2, ref Float tMax, ref SimdTriangleHit hit)
        {
            while (bits != 0)
            {
                int lane = SimdTrianglePacket.Nearest(bits, t);
                if (alpha != null && !Present(lane, b0.GetElement(lane), b1.GetElement(lane), b2.GetElement(lane)))
                {
                    bits &= ~(1 << lane);
                    continue;
                }
                hit.primitive = this;
                hit.lane = lane;
                hit.b0 = b0.GetElement(lane);
                hit.b1 = b1.GetElement(lane);
                hit.b2 = b2.GetElement(lane);
                hit.t = t.GetElement(lane);
                tMax = hit.t;
                return true;
            }
            return false;
        }

        // For a walk of a hierarchy (Deferred): is there a hit before tMax
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool Any(in SimdTriangleRay ray, Float tMax)
        {
            int bits = packet.Test(in ray, tMax, out Vector128<Float> t, out Vector128<Float> b0, out Vector128<Float> b1, out Vector128<Float> b2);
            return Any(bits, t, b0, b1, b2);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool Any(int bits, Vector128<Float> t, Vector128<Float> b0, Vector128<Float> b1, Vector128<Float> b2)
        {
            if (alpha == null)
            {
                return bits != 0;
            }
            while (bits != 0)
            {
                int lane = SimdTrianglePacket.Nearest(bits, t);
                if (Present(lane, b0.GetElement(lane), b1.GetElement(lane), b2.GetElement(lane)))
                {
                    return true;
                }
                bits &= ~(1 << lane);
            }
            return false;
        }

        // The intersection of a hit that was recorded by Nearest
        public ShapeIntersection Finish(in SimdTriangleHit hit, Ray r)
        {
            long profileStart = RenderProfile.Enabled ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
            SurfaceInteraction intr = packet.Surface(hit.lane, hit.b0, hit.b1, hit.b2, hit.t, r);
            intr.SetIntersectionProperties(material, null, mediumInterface);
            intr.objectId = objectId;
            if (RenderProfile.Enabled)
            {
                System.Threading.Interlocked.Add(ref RenderProfile.finishTicks, System.Diagnostics.Stopwatch.GetTimestamp() - profileStart);
                System.Threading.Interlocked.Increment(ref RenderProfile.finishCount);
            }
            return new ShapeIntersection(intr, hit.t);
        }

        readonly SimdTrianglePacket packet;
        readonly Material material;
        readonly FloatTexture alpha;
        readonly int objectId;
        readonly bool alphaFromPoint;
        readonly MediumInterface mediumInterface;
    }

    // The mesh of "simdtrianglemesh" and "simdplymesh": the triangles of the mesh of the same parameters, in packets
    public static unsafe class SimdTriangleMesh
    {
        public static pstd.vector<Shape> Create(string name, Transform renderFromObject, Transform objectFromRender, bool reverseOrientation,
                                                ParameterDictionary parameters, IDictionary<string, FloatTexture> floatTextures, FileLoc loc,
                                                Allocator alloc)
        {
            string plainName = name == "simdplymesh" ? "plymesh" : "trianglemesh";
            pstd.vector<Shape> triangles = Shape.Create(plainName, renderFromObject, objectFromRender, reverseOrientation, parameters, floatTextures, loc, alloc);
            return Pack(triangles);
        }

        // The triangles of one mesh in packets of 4 that lie near each other (shapes that are not all triangles are returned as they are)
        public static pstd.vector<Shape> Pack(pstd.vector<Shape> triangles)
        {
            int count = (int)triangles.size();
            for (int i = 0; i < count; ++i)
            {
                if (!(triangles[i] is Triangle))
                {
                    // (something that is not a mesh of triangles, the displaced mesh of a "texture displacement" say: left as it is)
                    return triangles;
                }
            }
            if (count == 0)
            {
                return triangles;
            }
            TriangleMesh mesh = ((Triangle)triangles[0]).Mesh;
            int meshIndex = ((Triangle)triangles[0]).MeshIndex;

            // The centroids of the triangles, and the groups of 4 that lie near each other
            Point3f[] centroids = new Point3f[count];
            int[] order = new int[count];
            for (int i = 0; i < count; ++i)
            {
                int triangle = ((Triangle)triangles[i]).TriangleIndex;
                Point3f p0 = mesh.p[mesh.vertexIndices[3 * triangle]];
                Point3f p1 = mesh.p[mesh.vertexIndices[3 * triangle + 1]];
                Point3f p2 = mesh.p[mesh.vertexIndices[3 * triangle + 2]];
                centroids[i] = new Point3f((p0.x + p1.x + p2.x) / 3, (p0.y + p1.y + p2.y) / 3, (p0.z + p1.z + p2.z) / 3);
                order[i] = i;
            }
            int packetCount = (count + 3) / 4;
            int[] parts = new int[packetCount + 1];
            parts[0] = 0;
            int packetsMade = 0;
            Group(centroids, order, 0, count, parts, ref packetsMade);

            SimdTriangleBlock block = new SimdTriangleBlock(packetsMade);
            pstd.vector<Shape> packets = new pstd.vector<Shape>((ulong)packetsMade);
            for (int packetIndex = 0; packetIndex < packetsMade; ++packetIndex)
            {
                Float* data = block.Packet(packetIndex);
                int* ids = (int*)(data + 36);
                Bounds3f bounds = new Bounds3f();
                bool first = true;
                for (int lane = 0; lane < 4; ++lane)
                {
                    ids[lane] = -1;
                    int slot = parts[packetIndex] + lane;
                    if (slot >= parts[packetIndex + 1])
                    {
                        continue;
                    }
                    int triangle = ((Triangle)triangles[order[slot]]).TriangleIndex;
                    Point3f p0 = mesh.p[mesh.vertexIndices[3 * triangle]];
                    Point3f p1 = mesh.p[mesh.vertexIndices[3 * triangle + 1]];
                    Point3f p2 = mesh.p[mesh.vertexIndices[3 * triangle + 2]];
                    Bounds3f triangleBounds = pbrt.Union(new Bounds3f(p0, p1), p2);
                    bounds = first ? triangleBounds : pbrt.Union(bounds, triangleBounds);
                    first = false;
                    // (a triangle without area is never hit: its lane holds none)
                    if (pbrt.LengthSquared(pbrt.Cross(p2 - p0, p1 - p0)) == 0)
                    {
                        continue;
                    }
                    data[lane] = p0.x;
                    data[4 + lane] = p0.y;
                    data[8 + lane] = p0.z;
                    data[12 + lane] = p1.x;
                    data[16 + lane] = p1.y;
                    data[20 + lane] = p1.z;
                    data[24 + lane] = p2.x;
                    data[28 + lane] = p2.y;
                    data[32 + lane] = p2.z;
                    ids[lane] = triangle;
                }
                packets[(ulong)packetIndex] = new SimdTrianglePacket(block, packetIndex, mesh, meshIndex, bounds);
            }
            return packets;
        }

        // The triangles order[from, to) in groups of 4 (the last group of a part may have fewer): the part is split at the middle of the
        // centroids along their longest axis, at a multiple of 4 from `from`, until a part has no more than 4
        private static void Group(Point3f[] centroids, int[] order, int from, int to, int[] parts, ref int packetsMade)
        {
            int count = to - from;
            if (count <= 4)
            {
                parts[packetsMade + 1] = to;
                ++packetsMade;
                return;
            }
            Bounds3f box = new Bounds3f(centroids[order[from]], centroids[order[from]]);
            for (int i = from + 1; i < to; ++i)
            {
                box = pbrt.Union(box, centroids[order[i]]);
            }
            int axis = box.MaxDimension();
            Array.Sort(order, from, count, Comparer<int>.Create((int a, int b) => Component(centroids[a], axis).CompareTo(Component(centroids[b], axis))));
            int middle = from + Math.Max(4, ((count / 2 + 2) / 4) * 4);
            Group(centroids, order, from, middle, parts, ref packetsMade);
            Group(centroids, order, middle, to, parts, ref packetsMade);
        }

        private static Float Component(Point3f p, int axis)
        {
            return axis == 0 ? p.x : (axis == 1 ? p.y : p.z);
        }
    }
}
