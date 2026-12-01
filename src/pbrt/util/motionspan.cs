// pbrt is Copyright(c) 1998-2020 Matt Pharr, Wenzel Jakob, and Greg Humphreys.
// The pbrt source code is licensed under the Apache License, Version 2.0.
// SPDX: Apache-2.0
// util/transform.h, util/transform.cpp (AnimatedTransform)

using System;

namespace pbrt
{

    // AnimatedTransform Definition: pbrt-v4's two key transformation. The start and the end transformation are decomposed into a
    // translation, a rotation (a quaternion) and a scale; between the two times the translation and the scale are interpolated
    // linearly and the rotation by slerp. Before the start time and after the end time the transformation is clamped.
    public sealed unsafe class MotionSpan : AnimatedTransform
    {
        // MotionSpan Public Methods
        public MotionSpan() { }
        public MotionSpan(Transform t) : this(t, 0, t, 1) { }

        public MotionSpan(Transform startTransform, Float startTime,
                                       Transform endTransform, Float endTime)
        {
            this.startTransform = startTransform;
            this.endTransform = endTransform;
            this.startTime = startTime;
            this.endTime = endTime;
            hasKeys = true;
            actuallyAnimated = startTransform != endTransform;
            if (!actuallyAnimated)
                return;
            unsafe
            {
                // Decompose start and end transformations
                SquareMatrix4 Rm = new SquareMatrix4();
                Vector3f T0 = new Vector3f(), T1 = new Vector3f();
                SquareMatrix4 S0 = new SquareMatrix4(), S1 = new SquareMatrix4();
                startTransform.Decompose(&T0, &Rm, &S0);
                T[0] = T0; S[0] = S0;
                R[0] = (Quaternion)new Transform(Rm);

                endTransform.Decompose(&T1, &Rm, &S1);
                T[1] = T1; S[1] = S1;
                R[1] = (Quaternion)new Transform(Rm);
            }

            // Flip _R[1]_ if needed to select shortest path
            if (Dot(R[0], R[1]) < 0)
                R[1] = -R[1];

            hasRotation = Dot(R[0], R[1]) < 0.9995f;

            // Compute terms of motion derivative function (all zero without a rotation)
            if (hasRotation)
                segment = DecomposedMotion.BuildSegment(T[0], T[1], R[0], R[1], S[0], S[1]);
            else
                segment = new DecomposedMotion.MotionSegment();
        }

        public override bool IsAnimated() { return actuallyAnimated; }

        public override Transform Interpolate(Float time)
        {
            // Handle boundary conditions for matrix interpolation
            if (!actuallyAnimated || time <= startTime)
                return startTransform;
            if (time >= endTime)
                return endTransform;

            Float dt = (time - startTime) / (endTime - startTime);
            return DecomposedMotion.Interpolate(T[0], T[1], R[0], R[1], S[0], S[1], dt);
        }

        public override bool HasScale() { return startTransform.HasScale() || endTransform.HasScale(); }

        public override Bounds3f MotionBounds(Bounds3f b)
        {
            if (!actuallyAnimated)
                return startTransform.Apply(b);
            if (!hasRotation)
                return Union(startTransform.Apply(b), endTransform.Apply(b));
            // Return motion bounds accounting for animated rotation
            Bounds3f bounds = new Bounds3f();
            for (int corner = 0; corner < 8; ++corner)
                bounds = Union(bounds, BoundPointMotion(b.Corner(corner)));
            return bounds;
        }

        public override Bounds3f BoundPointMotion(Point3f p)
        {
            if (!actuallyAnimated)
                return new Bounds3f(startTransform.Apply(p));
            return DecomposedMotion.BoundPointMotion(segment, startTransform, endTransform, startTime, endTime,
                                                     T[0], T[1], R[0], R[1], S[0], S[1], p);
        }

        public override int KeyCount
        {
            get
            {
                return hasKeys ? 2 : 0;
            }
        }

        public override int SegmentCount
        {
            get
            {
                return hasKeys ? 1 : 0;
            }
        }

        public override Transform GetKeyTransform(int i)
        {
            return i == 0 ? startTransform : endTransform;
        }

        public override Float GetKeyTime(int i)
        {
            return i == 0 ? startTime : endTime;
        }

        public override Bounds3f SegmentMotionBounds(int segment, Bounds3f b)
        {
            return MotionBounds(b);
        }

        public override Bounds3f SegmentBoundPointMotion(int segment, Point3f p)
        {
            return BoundPointMotion(p);
        }

        public override Float SegmentRotationAngle(int segment)
        {
            if (!actuallyAnimated)
                return 0;
            return 2 * SafeACos(Dot(R[0], R[1]));
        }

        public override bool IsSimilarity(out Float scale)
        {
            return MotionTimeline.IsSimilarity(new Transform[] { startTransform, endTransform }, out scale);
        }

        public override MotionInterpolation Interpolation
        {
            get
            {
                return MotionInterpolation.Decomposed;
            }
        }

        public override AnimatedTransform PreMultiply(Transform t)
        {
            return new MotionSpan(t * startTransform, startTime, t * endTransform, endTime);
        }

        public override string ToString()
        {
            string s = $"[ AnimatedTransform startTransform: {startTransform} endTransform: {endTransform} " +
                       $"startTime: {startTime} endTime: {endTime} actuallyAnimated: {actuallyAnimated}";
            if (actuallyAnimated)
                s += $" T: [ {T[0]} {T[1]} ] R: [ {R[0]} {R[1]} ] S: [ {S[0]} {S[1]} ] hasRotation: {hasRotation}";
            return s + " ]";
        }

        // MotionSpan Private Members
        private bool hasKeys = false;
        private bool actuallyAnimated = false;
        private Vector3f[] T = new Vector3f[2];
        private Quaternion[] R = new Quaternion[2];
        private SquareMatrix4[] S = new SquareMatrix4[2];
        private bool hasRotation;
        private DecomposedMotion.MotionSegment segment;
    }

}  // namespace pbrt
