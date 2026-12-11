// (not in pbrt-v4) kulla2017_test.cs
//
// The pieces of Kulla, "Volume Rendering Techniques at Imageworks" (2017): the named priorities and the merge of equal ones, the empty
// volume that clips, the probe ray of the starting stack, the holdouts and the volumes that a mesh defines.

using System;
using System.Collections.Generic;
using testing;

namespace pbrt
{
    public static unsafe class Kulla2017Tests
    {
        static Medium MakeMedium(Float sigma)
        {
            ConstantSpectrum sigmaSpectrum = new ConstantSpectrum(sigma);
            ConstantSpectrum zero = new ConstantSpectrum(0.0f);
            return new HomogeneousMedium(sigmaSpectrum, sigmaSpectrum, 1.0f, zero, 0.0f, 0.0f, null);
        }

        static Primitive MakeSphere(Float radius, Medium inside, int priority)
        {
            Transform identity = new Transform();
            Sphere sphere = new Sphere(identity, identity, false, radius, -radius, radius, 360);
            return new GeometricPrimitive(sphere, null, null, new MediumInterface(inside, null, priority));
        }

        [TEST("VolumePriorityLevel", "Names")]
        public static void VolumePriorityLevel_Names()
        {
            FileLoc loc = new FileLoc();
            // The smaller number of Kulla wins there; the larger priority wins on the stack
            EXPECT_GT(VolumePriorityLevel.FromName("off", loc), VolumePriorityLevel.FromName("veryhigh", loc));
            EXPECT_GT(VolumePriorityLevel.FromName("veryhigh", loc), VolumePriorityLevel.FromName("high", loc));
            EXPECT_GT(VolumePriorityLevel.FromName("high", loc), VolumePriorityLevel.FromName("normal", loc));
            EXPECT_GT(VolumePriorityLevel.FromName("normal", loc), VolumePriorityLevel.FromName("low", loc));
            EXPECT_GT(VolumePriorityLevel.FromName("low", loc), VolumePriorityLevel.FromName("VeryLow", loc));
        }

        [TEST("BoundaryStack", "MergeEqualPriorities")]
        public static void BoundaryStack_MergeEqualPriorities()
        {
            Medium a = MakeMedium(1.0f), b = MakeMedium(2.0f);
            BoundaryStackElement first = new BoundaryStackElement(null, a), second = new BoundaryStackElement(null, b);

            // By default the volume entered last is on top
            BoundaryStack plain = default;
            plain.Push(first, 5);
            plain.Push(second, 5);
            EXPECT_TRUE(ReferenceEquals(plain.Top().medium, b));

            // Merged, the one entered first stays the medium, and leaving it leaves the other one
            BoundaryStack merged = default;
            merged.Push(first, 5, true);
            merged.Push(second, 5, true);
            EXPECT_TRUE(ReferenceEquals(merged.Top().medium, a));
            EXPECT_TRUE(merged.Pop(first, 5));
            EXPECT_TRUE(ReferenceEquals(merged.Top().medium, b));
            // A volume of a higher priority is still on top
            merged.Push(first, 7, true);
            EXPECT_TRUE(ReferenceEquals(merged.Top().medium, a));
        }

        [TEST("MediumTracking", "EmptyVolumeClips")]
        public static void MediumTracking_EmptyVolumeClips()
        {
            Medium fog = MakeMedium(1.0f);
            BoundaryStack stack = MediumTracking.Start(fog);
            EXPECT_TRUE(ReferenceEquals(MediumTracking.Current(stack), fog));
            // A boundary of high priority with no medium: nothing below it is seen while the path is inside
            Interaction intr = new Interaction();
            intr.n = new Normal3f(0, 0, 1);
            intr.mediumInterface = new MediumInterface(null, null, 900);
            intr.wo = new Vector3f(0, 0, 1);
            MediumTracking.CrossSurface(ref stack, intr, new Vector3f(0, 0, -1));
            EXPECT_TRUE(MediumTracking.Current(stack) == null);
            // And leaving it brings the fog back
            intr.wo = new Vector3f(0, 0, -1);
            MediumTracking.CrossSurface(ref stack, intr, new Vector3f(0, 0, 1));
            EXPECT_TRUE(ReferenceEquals(MediumTracking.Current(stack), fog));
        }

        [TEST("MediumTracking", "ProbeStartStack")]
        public static void MediumTracking_ProbeStartStack()
        {
            Medium outer = MakeMedium(1.0f), inner = MakeMedium(2.0f), camera = MakeMedium(0.5f);
            List<Primitive> primitives = new List<Primitive>();
            primitives.Add(MakeSphere(4, outer, 5));
            primitives.Add(MakeSphere(2, inner, 6));
            Primitive aggregate = new BVHAggregate(primitives);
            FileLoc loc = new FileLoc();

            // At the centre the camera is inside of both: the one of higher priority is on top, the camera medium is below
            BoundaryStack stack = MediumTracking.ProbeStack(new Point3f(0, 0, 0), new Vector3f(1, 0, 0), camera, aggregate, loc);
            EXPECT_EQ(stack.Size(), 3);
            EXPECT_TRUE(ReferenceEquals(MediumTracking.Current(stack), inner));
            EXPECT_TRUE(ReferenceEquals(stack.ElementFromTop(1).medium, outer));
            EXPECT_TRUE(ReferenceEquals(stack.ElementFromTop(2).medium, camera));

            // Between the spheres only the outer one
            stack = MediumTracking.ProbeStack(new Point3f(3, 0, 0), new Vector3f(0, 1, 0), camera, aggregate, loc);
            EXPECT_EQ(stack.Size(), 2);
            EXPECT_TRUE(ReferenceEquals(MediumTracking.Current(stack), outer));

            // Outside of both: the camera medium alone, whichever way the probe goes
            stack = MediumTracking.ProbeStack(new Point3f(10, 0, 0), new Vector3f(-1, 0, 0), camera, aggregate, loc);
            EXPECT_EQ(stack.Size(), 1);
            EXPECT_TRUE(ReferenceEquals(MediumTracking.Current(stack), camera));
        }

        // The probe at the centre of two spheres of equal priority: the outer one entered first, so merged it stays on top
        [TEST("MediumTracking", "ProbeMergesEqualPriorities")]
        public static void MediumTracking_ProbeMergesEqualPriorities()
        {
            Medium outer = MakeMedium(1.0f), inner = MakeMedium(2.0f);
            List<Primitive> primitives = new List<Primitive>();
            primitives.Add(MakeSphere(4, outer, 5));
            primitives.Add(MakeSphere(2, inner, 5));
            Primitive aggregate = new BVHAggregate(primitives);
            FileLoc loc = new FileLoc();
            bool saved = MediumTracking.mergeEqualPriorities;
            try
            {
                MediumTracking.mergeEqualPriorities = false;
                BoundaryStack stack = MediumTracking.ProbeStack(new Point3f(0, 0, 0), new Vector3f(1, 0, 0), null, aggregate, loc);
                EXPECT_TRUE(ReferenceEquals(MediumTracking.Current(stack), inner));
                MediumTracking.mergeEqualPriorities = true;
                stack = MediumTracking.ProbeStack(new Point3f(0, 0, 0), new Vector3f(1, 0, 0), null, aggregate, loc);
                EXPECT_TRUE(ReferenceEquals(MediumTracking.Current(stack), outer));
            }
            finally
            {
                MediumTracking.mergeEqualPriorities = saved;
            }
        }

        // The estimate of the amount held out, against its integral sigma_h (1 - exp(-sigma_t d)) / sigma_t
        [TEST("VolumeHoldout", "BackgroundVisibility")]
        public static void VolumeHoldout_BackgroundVisibility()
        {
            Float sigma = 0.8f, distance = 2.5f, share = 0.4f;
            Medium medium = MakeMedium(sigma / 2);
            // sigma_a = sigma_s = sigma / 2
            medium.holdout = share;
            EXPECT_TRUE(medium.HasHoldout());
            Float expected = share * (1 - (Float)Math.Exp(-sigma * distance));
            SampledWavelengths lambda = SampledWavelengths.SampleVisible(0.5f);
            Ray ray = new Ray(new Point3f(0, 0, 0), new Vector3f(0, 0, 1), 0);
            RNG rng = new RNG(7, 11);
            double sum = 0;
            int count = 200000;
            for (int i = 0; i < count; ++i)
            {
                sum += VolumeHoldout.BackgroundVisibility(ray, medium, distance, ref rng, rng.Uniform<Float>(), lambda);
            }
            double mean = sum / count;
            EXPECT_NEAR(mean, expected, 0.01 * expected + 0.002);
            // A medium that holds nothing out holds nothing out
            EXPECT_EQ(VolumeHoldout.BackgroundVisibility(ray, MakeMedium(1.0f), distance, ref rng, 0.5f, lambda), 0);
        }

        static VolumeMeshRegion MakeCube(Float lo, Float hi)
        {
            List<Point3f> points = new List<Point3f>();
            for (int i = 0; i < 8; ++i)
            {
                points.Add(new Point3f((i & 1) != 0 ? hi : lo, (i & 2) != 0 ? hi : lo, (i & 4) != 0 ? hi : lo));
            }
            int[,] faces =
            {
                { 0, 2, 1 }, { 1, 2, 3 }, { 4, 5, 6 }, { 5, 7, 6 }, { 0, 1, 4 }, { 1, 5, 4 },
                { 2, 6, 3 }, { 3, 6, 7 }, { 0, 4, 2 }, { 2, 4, 6 }, { 1, 3, 5 }, { 3, 7, 5 }
            };
            List<int> indices = new List<int>();
            for (int f = 0; f < 12; ++f)
            {
                indices.Add(faces[f, 0]);
                indices.Add(faces[f, 1]);
                indices.Add(faces[f, 2]);
            }
            return new VolumeMeshRegion(points, indices, new Transform());
        }

        [TEST("VolumeMeshRegion", "InsideAndIntervals")]
        public static void VolumeMeshRegion_InsideAndIntervals()
        {
            VolumeMeshRegion cube = MakeCube(1, 2);
            EXPECT_TRUE(cube.Inside(new Point3f(1.5f, 1.5f, 1.5f)));
            EXPECT_TRUE(!cube.Inside(new Point3f(0.5f, 1.5f, 1.5f)));
            EXPECT_TRUE(!cube.Inside(new Point3f(1.5f, 2.5f, 1.5f)));
            EXPECT_TRUE(!cube.Inside(new Point3f(5, 5, 5)));

            List<Float> intervals = new List<Float>();
            // From outside through the cube
            cube.Intervals(new Ray(new Point3f(0, 1.5f, 1.5f), new Vector3f(1, 0, 0), 0), 10, intervals);
            EXPECT_EQ(intervals.Count, 2);
            EXPECT_NEAR(intervals[0], 1, 1e-4);
            EXPECT_NEAR(intervals[1], 2, 1e-4);
            // From inside, out of the far side: the interval starts at 0
            cube.Intervals(new Ray(new Point3f(1.5f, 1.5f, 1.5f), new Vector3f(1, 0, 0), 0), 10, intervals);
            EXPECT_EQ(intervals.Count, 2);
            EXPECT_NEAR(intervals[0], 0, 1e-6);
            EXPECT_NEAR(intervals[1], 0.5f, 1e-4);
            // Cut by tMax inside the cube
            cube.Intervals(new Ray(new Point3f(0, 1.5f, 1.5f), new Vector3f(1, 0, 0), 0), 1.5f, intervals);
            EXPECT_EQ(intervals.Count, 2);
            EXPECT_NEAR(intervals[1], 1.5f, 1e-6);
            // A miss
            cube.Intervals(new Ray(new Point3f(0, 3, 1.5f), new Vector3f(1, 0, 0), 0), 10, intervals);
            EXPECT_EQ(intervals.Count, 0);
        }

        // The medium inside a mesh holds no extinction outside of it, and the majorant segments are cut to the mesh
        [TEST("MeshMaskedMedium", "SegmentsAndPoints")]
        public static void MeshMaskedMedium_SegmentsAndPoints()
        {
            Medium inner = MakeMedium(1.0f);
            MeshMaskedMedium masked = new MeshMaskedMedium(inner, MakeCube(1, 2));
            SampledWavelengths lambda = SampledWavelengths.SampleVisible(0.5f);
            EXPECT_TRUE((bool)masked.SamplePoint(new Point3f(1.5f, 1.5f, 1.5f), lambda).sigma_a);
            EXPECT_TRUE(!(bool)masked.SamplePoint(new Point3f(0.5f, 1.5f, 1.5f), lambda).sigma_a);

            Ray ray = new Ray(new Point3f(0, 1.5f, 1.5f), new Vector3f(1, 0, 0), 0);
            RayMajorantIterator iterator = masked.SampleRay(ray, 10, lambda, new ScratchBuffer());
            pstd.optional<RayMajorantSegment> segment = iterator.Next();
            EXPECT_TRUE((bool)segment);
            EXPECT_NEAR(segment.value().tMin, 1, 1e-4);
            EXPECT_NEAR(segment.value().tMax, 2, 1e-4);
            EXPECT_TRUE(!(bool)iterator.Next());
        }
    }
}
