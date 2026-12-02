// pbrt is Copyright(c) 1998-2020 Matt Pharr, Wenzel Jakob, and Greg Humphreys.
// The pbrt source code is licensed under the Apache License, Version 2.0.
// SPDX: Apache-2.0
// util/transform.h, util/transform.cpp (AnimatedTransform)
//
// C++ operator()(x) overloads are exposed as Apply(x); Float* parameters stay pointers.
//
// AnimatedTransform is pbrt-v4's animated transformation generalised to any number of keys (MotionBegin / MotionEnd). With two
// keys it is exactly pbrt-v4's AnimatedTransform. See docs/animated-transforms.md.

using System;
using System.Runtime.CompilerServices;

namespace pbrt
{

    // AnimatedTransform Definition
    //
    // (not in pbrt-v4: more than two keys, modelled on the keyframe animation tracks of the original Mitsuba, AnimatedTransform /
    // AnimationTrack in mitsuba/core/track.h.) Every key is decomposed into translation T, rotation R (a quaternion) and scale S,
    // and each segment between two consecutive keys is interpolated on its own: T and S linearly, R by a slerp along the shortest
    // arc between the two quaternions of the segment. Before the first and after the last key the transformation is clamped.
    // The bounds (MotionBounds, BoundPointMotion) are those of pbrt: per segment the zeros of the derivative of the motion of a
    // point are found with interval arithmetic and Newton's method; the bounds of the animation are the union of the bounds of
    // its segments.
    public sealed unsafe class AnimatedTransform
    {
        // AnimatedTransform Public Methods

        // A transformation that does not move (no keys)
        public AnimatedTransform() { }

        public AnimatedTransform(Transform t) : this(t, 0, t, 1) { }

        // pbrt-v4's two keys
        public AnimatedTransform(Transform startTransform, Float startTime, Transform endTransform, Float endTime)
            : this(new Transform[] { startTransform, endTransform }, new Float[] { startTime, endTime }, false)
        {
        }

        // N keys: keyTimes must increase strictly, there must be at least two keys.
        public AnimatedTransform(Transform[] keyTransforms, Float[] keyTimes)
            : this((Transform[])keyTransforms.Clone(), (Float[])keyTimes.Clone(), true)
        {
        }

        // Throws an ArgumentException unless there are two keys at least, a time for each and the times increase strictly
        public static void Validate(Transform[] keyTransforms, Float[] keyTimes)
        {
            if (keyTransforms.Length < 2)
                throw new ArgumentException("An AnimatedTransform needs at least two keys.");
            if (keyTransforms.Length != keyTimes.Length)
                throw new ArgumentException("An AnimatedTransform needs one time per key transform.");
            for (int i = 0; i < keyTimes.Length; ++i)
            {
                if (float.IsNaN((float)keyTimes[i]))
                    throw new ArgumentException("The key times of an AnimatedTransform must not be NaN.");
                if (i > 0 && !(keyTimes[i] > keyTimes[i - 1]))
                    throw new ArgumentException("The key times of an AnimatedTransform must increase strictly.");
            }
        }

        private AnimatedTransform(Transform[] keyTransforms, Float[] keyTimes, bool validate)
        {
            if (validate)
                Validate(keyTransforms, keyTimes);
            nKeys = keyTransforms.Length;
            this.keyTransforms = keyTransforms;
            this.keyTimes = keyTimes;
            startTransform = keyTransforms[0];
            endTransform = keyTransforms[nKeys - 1];
            startTime = keyTimes[0];
            endTime = keyTimes[nKeys - 1];

            segmentStatic = new bool[nKeys - 1];
            actuallyAnimated = false;
            for (int i = 0; i < nKeys - 1; ++i)
            {
                segmentStatic[i] = keyTransforms[i] == keyTransforms[i + 1];
                actuallyAnimated |= !segmentStatic[i];
            }
            if (!actuallyAnimated)
                return;

            // Decompose all the keys
            T = new Vector3f[nKeys];
            R = new Quaternion[nKeys];
            S = new SquareMatrix4[nKeys];
            unsafe
            {
                for (int i = 0; i < nKeys; ++i)
                {
                    Vector3f Ti = new Vector3f();
                    Quaternion Ri = new Quaternion();
                    SquareMatrix4 Si = new SquareMatrix4();
                    keyTransforms[i].Decompose(&Ti, &Ri, &Si);
                    T[i] = Ti;
                    S[i] = Si;
                    R[i] = Ri;
                }
            }

            // Every segment follows the shortest arc between its two keys: the sign of the quaternion at
            // the end of the segment is chosen relative to the quaternion at its start (a quaternion and its
            // negation are the same rotation). Each segment is thereby exactly pbrt's two key animation
            // between its keys.
            Rend = new Quaternion[nKeys - 1];
            for (int k = 0; k < nKeys - 1; ++k)
                Rend[k] = Dot(R[k], R[k + 1]) < 0 ? -R[k + 1] : R[k + 1];

            // Compute the terms of the motion derivative function of every segment
            segments = new DecomposedMotion.MotionSegment[nKeys - 1];
            for (int k = 0; k < nKeys - 1; ++k)
            {
                if (segmentStatic[k])
                {
                    segments[k] = new DecomposedMotion.MotionSegment();
                    continue;
                }
                bool segmentHasRotation = Dot(R[k], Rend[k]) < 0.9995f;
                if (segmentHasRotation)
                    segments[k] = DecomposedMotion.BuildSegment(T[k], T[k + 1], R[k], Rend[k], S[k], S[k + 1]);
                else
                    segments[k] = new DecomposedMotion.MotionSegment();
                segments[k].hasRotation = segmentHasRotation;
            }
        }

        public bool IsAnimated() { return actuallyAnimated; }

        public bool HasScale()
        {
            for (int i = 0; i < nKeys; ++i)
                if (keyTransforms[i].HasScale())
                    return true;
            return false;
        }

        // The number of keys (none for a transformation that was default constructed)
        public int KeyCount
        {
            get
            {
                return nKeys;
            }
        }

        // The number of segments between consecutive keys
        public int SegmentCount
        {
            get
            {
                return nKeys > 0 ? nKeys - 1 : 0;
            }
        }

        public Transform GetKeyTransform(int i)
        {
            return keyTransforms[i];
        }

        public Float GetKeyTime(int i)
        {
            return keyTimes[i];
        }

        // (not in pbrt-v4) The angle in radians, from 0 to pi, of the rotation between the two keys of a segment (the shortest arc, as
        // Interpolate() follows it). The rotation of a segment turns at a constant angular speed.
        public Float SegmentRotationAngle(int segment)
        {
            if (!actuallyAnimated || segmentStatic[segment])
                return 0;
            return 2 * SafeACos(Dot(R[segment], Rend[segment]));
        }

        // (not in pbrt-v4) Whether every key is a similarity (a rotation, a translation and one uniform scale, no shear), with the
        // same scale in all of them; the scale is returned (1 for rigid keys). Then Interpolate() is a similarity with that scale at
        // every time, normals only rotate, and areas are multiplied by scale squared.
        public bool IsSimilarity(out Float scale)
        {
            scale = 1;
            for (int i = 0; i < nKeys; ++i)
            {
                SquareMatrix4 m = keyTransforms[i].GetMatrix();
                Vector3f c0 = new Vector3f(m[0][0], m[1][0], m[2][0]);
                Vector3f c1 = new Vector3f(m[0][1], m[1][1], m[2][1]);
                Vector3f c2 = new Vector3f(m[0][2], m[1][2], m[2][2]);
                Float s = Length(c0);
                Float tolerance = 1e-4f * s;
                if (!(s > 0) || std.abs(Length(c1) - s) > tolerance || std.abs(Length(c2) - s) > tolerance ||
                    std.abs(Dot(c0, c1)) > tolerance * s || std.abs(Dot(c0, c2)) > tolerance * s ||
                    std.abs(Dot(c1, c2)) > tolerance * s)
                    return false;
                if (i == 0)
                    scale = s;
                else if (std.abs(s - scale) > 1e-4f * scale)
                    return false;
            }
            return true;
        }

        // A new AnimatedTransform whose keys are t * (the keys of this one), at the same times
        public AnimatedTransform PreMultiply(Transform t)
        {
            if (nKeys == 0)
                return new AnimatedTransform(t * startTransform, startTime, t * endTransform, endTime);
            Transform[] keys = new Transform[nKeys];
            for (int i = 0; i < nKeys; ++i)
                keys[i] = t * keyTransforms[i];
            return new AnimatedTransform(keys, keyTimes, false);
        }

        // The motion between the times t0 and t1 (both inside of one segment) as a transformation of its own: its two keys are the
        // transformations at t0 and at t1. The linear and the slerp motion are the same motion on a part of their time range, so
        // this is the same motion, with bounds of the part only.
        public AnimatedTransform Slice(Float t0, Float t1)
        {
            return new AnimatedTransform(new Transform[] { Interpolate(t0), Interpolate(t1) }, new Float[] { t0, t1 });
        }

        public override string ToString()
        {
            string s = $"[ AnimatedTransform startTransform: {startTransform} endTransform: {endTransform} " +
                       $"startTime: {startTime} endTime: {endTime} actuallyAnimated: {actuallyAnimated} keys: {nKeys}";
            if (actuallyAnimated)
                for (int i = 0; i < nKeys; ++i)
                    s += $" key[{i}]: time {keyTimes[i]} T: {T[i]} R: {R[i]} S: {S[i]}";
            return s + " ]";
        }

        // The index k of the segment [keyTimes[k], keyTimes[k + 1]) that contains time, for
        // keyTimes[0] < time < keyTimes[nKeys - 1]
        private int FindSegment(Float time)
        {
            int lo = 0, hi = nKeys - 1;
            while (hi - lo > 1)
            {
                int mid = (lo + hi) >> 1;
                if (keyTimes[mid] <= time)
                    lo = mid;
                else
                    hi = mid;
            }
            return lo;
        }

        // The transformation at a time (the first key before the first time, the last key after the last time)
        public Transform Interpolate(Float time)
        {
            // Handle boundary conditions for matrix interpolation
            if (!actuallyAnimated || time <= startTime)
                return startTransform;
            if (time >= endTime)
                return endTransform;

            // Find the segment that contains _time_
            int k = 0;
            if (nKeys > 2)
            {
                k = FindSegment(time);
                if (time == keyTimes[k] || segmentStatic[k])
                    return keyTransforms[k];
            }

            // Interpolate at _dt_ inside the segment
            Float dt = (time - keyTimes[k]) / (keyTimes[k + 1] - keyTimes[k]);
            return DecomposedMotion.Interpolate(T[k], T[k + 1], R[k], Rend[k], S[k], S[k + 1], dt);
        }

        // The bounds of the box b over the whole time range: the union of the bounds of the segments
        public Bounds3f MotionBounds(Bounds3f b)
        {
            if (!actuallyAnimated)
                return startTransform.Apply(b);
            Bounds3f bounds = SegmentMotionBounds(0, b);
            for (int k = 1; k < nKeys - 1; ++k)
                bounds = Union(bounds, SegmentMotionBounds(k, b));
            return bounds;
        }

        // The bounds of the box b over the time range of one segment (between keys segment and segment + 1)
        public Bounds3f SegmentMotionBounds(int segment, Bounds3f b)
        {
            if (segmentStatic[segment])
                return keyTransforms[segment].Apply(b);
            if (!segments[segment].hasRotation)
                return Union(keyTransforms[segment].Apply(b), keyTransforms[segment + 1].Apply(b));
            // Return motion bounds accounting for animated rotation
            Bounds3f bounds = new Bounds3f();
            for (int corner = 0; corner < 8; ++corner)
                bounds = Union(bounds, SegmentBoundPointMotion(segment, b.Corner(corner)));
            return bounds;
        }

        // The bounds of the motion of the point p over the whole time range
        public Bounds3f BoundPointMotion(Point3f p)
        {
            if (!actuallyAnimated)
                return new Bounds3f(startTransform.Apply(p));
            Bounds3f bounds = SegmentBoundPointMotion(0, p);
            for (int k = 1; k < nKeys - 1; ++k)
                bounds = Union(bounds, SegmentBoundPointMotion(k, p));
            return bounds;
        }

        // The bounds of the motion of the point p over the time range of one segment
        public Bounds3f SegmentBoundPointMotion(int segment, Point3f p)
        {
            if (segmentStatic[segment])
                return new Bounds3f(keyTransforms[segment].Apply(p));
            return DecomposedMotion.BoundPointMotion(segments[segment], keyTransforms[segment], keyTransforms[segment + 1],
                                                     keyTimes[segment], keyTimes[segment + 1],
                                                     T[segment], T[segment + 1], R[segment], Rend[segment],
                                                     S[segment], S[segment + 1], p);
        }

        // AnimatedTransform Public Methods
        public unsafe Ray Apply(Ray r, Float* tMax = null)
        {
            Transform t = Interpolate(r.time);
            return t.Apply(r, tMax);
        }

        public unsafe Ray ApplyInverse(Ray r, Float* tMax = null)
        {
            Transform t = Interpolate(r.time);
            return t.ApplyInverse(r, tMax);
        }

        public unsafe RayDifferential Apply(RayDifferential r, Float* tMax = null)
        {
            Transform t = Interpolate(r.time);
            return t.Apply(r, tMax);
        }

        public Point3f Apply(Point3f p, Float time)
        {
            return Interpolate(time).Apply(p);
        }

        public Point3f ApplyInverse(Point3f p, Float time)
        {
            return Interpolate(time).ApplyInverse(p);
        }

        public Vector3f Apply(Vector3f v, Float time)
        {
            return Interpolate(time).Apply(v);
        }

        public Vector3f ApplyInverse(Vector3f v, Float time)
        {
            return Interpolate(time).ApplyInverse(v);
        }

        public Normal3f Apply(Normal3f n, Float time)
        {
            return Interpolate(time).Apply(n);
        }

        public Normal3f ApplyInverse(Normal3f n, Float time)
        {
            return Interpolate(time).ApplyInverse(n);
        }

        public Interaction Apply(Interaction it)
        {
            return Interpolate(it.time).Apply(it);
        }

        public Interaction ApplyInverse(Interaction it)
        {
            return Interpolate(it.time).ApplyInverse(it);
        }

        public SurfaceInteraction Apply(SurfaceInteraction it)
        {
            return Interpolate(it.time).Apply(it);
        }

        public SurfaceInteraction ApplyInverse(SurfaceInteraction it)
        {
            return Interpolate(it.time).ApplyInverse(it);
        }

        // (not in pbrt-v4) The sum of the angles of the segments: no direction rotates away from where it was by more than this
        // (nor by more than pi), whichever two times are compared.
        public Float TotalRotationAngle()
        {
            Float total = 0;
            for (int k = 0; k < SegmentCount; ++k)
                total += SegmentRotationAngle(k);
            return total;
        }

        // (not in pbrt-v4) The time at which the rotation has turned by "angle" radians since the first key, along the path of the
        // segments (the end time for an angle beyond the total, the start time for an angle of zero or less)
        public Float TimeAtRotationAngle(Float angle)
        {
            if (!IsAnimated() || !(angle > 0))
                return startTime;
            Float turned = 0;
            for (int k = 0; k < SegmentCount; ++k)
            {
                Float segmentAngle = SegmentRotationAngle(k);
                if (segmentAngle > 0 && turned + segmentAngle >= angle)
                    return GetKeyTime(k) + (angle - turned) / segmentAngle * (GetKeyTime(k + 1) - GetKeyTime(k));
                turned += segmentAngle;
            }
            return endTime;
        }

        // AnimatedTransform Public Members (the first and the last key)
        public Transform startTransform, endTransform;
        public Float startTime = 0, endTime = 1;

        // AnimatedTransform Private Members
        private bool actuallyAnimated = false;
        private int nKeys = 0;
        private Transform[] keyTransforms;
        private Float[] keyTimes;
        private bool[] segmentStatic;
        private Vector3f[] T;
        private Quaternion[] R;     // the rotation of each key
        private Quaternion[] Rend;  // the rotation at the end of each segment, with the sign that gives the shortest arc
        private SquareMatrix4[] S;
        private DecomposedMotion.MotionSegment[] segments;
    }

    // The decomposed motion of pbrt-v4 (translation and scale linear, rotation by slerp) of one segment between two keys: the
    // interpolation, and the terms of the derivative of the motion of a point that the bounds are made of. Used by AnimatedTransform.
    internal static unsafe class DecomposedMotion
    {
        // The terms of the motion derivative of a point in one segment
        internal struct DerivativeTerm
        {
            public DerivativeTerm(Float c, Float x, Float y, Float z) { kc = c; kx = x; ky = y; kz = z; }
            public Float kc, kx, ky, kz;
            public Float Eval(Point3f p) { return kc + kx * p.x + ky * p.y + kz * p.z; }
        }

        internal sealed class MotionSegment
        {
            public bool hasRotation;
            public DerivativeTerm[] c1 = new DerivativeTerm[3], c2 = new DerivativeTerm[3],
                                    c3 = new DerivativeTerm[3], c4 = new DerivativeTerm[3],
                                    c5 = new DerivativeTerm[3];
        }

        // The transformation at dt (0 to 1) between two keys, given their decompositions; R1 has the sign of the shortest arc.
        // pbrt-v4 builds Translate(trans) * Transform(rotate) * Transform(scale), three 4x4 products and the inverse of a 4x4
        // matrix. The result is an affine transformation, so the matrix and its inverse are made here directly, from the 3x3
        // blocks: m = [R S | t] and mInv = [S^-1 R^T | -S^-1 R^T t], with the same compensated sums and differences of products
        // as the 4x4 matrix products and inverse of pbrt-v4. A scale that is not invertible gives the NaNs of pbrt's Transform.
        internal static Transform Interpolate(Vector3f T0, Vector3f T1, Quaternion R0, Quaternion R1,
                                              SquareMatrix4 S0, SquareMatrix4 S1, Float dt)
        {
            // Interpolate translation at _dt_
            Vector3f trans = (1 - dt) * T0 + dt * T1;

            // Interpolate rotation at _dt_ (the matrix of Transform(Quaternion))
            Quaternion q = Slerp(dt, R0, R1);
            Float xx = q.v.x * q.v.x, yy = q.v.y * q.v.y, zz = q.v.z * q.v.z;
            Float xy = q.v.x * q.v.y, xz = q.v.x * q.v.z, yz = q.v.y * q.v.z;
            Float wx = q.v.x * q.w, wy = q.v.y * q.w, wz = q.v.z * q.w;
            Float r00 = 1 - 2 * (yy + zz), r01 = 2 * (xy - wz), r02 = 2 * (xz + wy);
            Float r10 = 2 * (xy + wz), r11 = 1 - 2 * (xx + zz), r12 = 2 * (yz - wx);
            Float r20 = 2 * (xz - wy), r21 = 2 * (yz + wx), r22 = 1 - 2 * (xx + yy);

            // Interpolate scale at _dt_
            Float u = 1 - dt;
            Float s00 = u * S0[0][0] + dt * S1[0][0], s01 = u * S0[0][1] + dt * S1[0][1], s02 = u * S0[0][2] + dt * S1[0][2];
            Float s10 = u * S0[1][0] + dt * S1[1][0], s11 = u * S0[1][1] + dt * S1[1][1], s12 = u * S0[1][2] + dt * S1[1][2];
            Float s20 = u * S0[2][0] + dt * S1[2][0], s21 = u * S0[2][1] + dt * S1[2][1], s22 = u * S0[2][2] + dt * S1[2][2];

            // m = Translate(trans) * Rotate * Scale
            SquareMatrix4 m = new SquareMatrix4(
                InnerProduct(r00, s00, r01, s10, r02, s20), InnerProduct(r00, s01, r01, s11, r02, s21),
                InnerProduct(r00, s02, r01, s12, r02, s22), trans.x,
                InnerProduct(r10, s00, r11, s10, r12, s20), InnerProduct(r10, s01, r11, s11, r12, s21),
                InnerProduct(r10, s02, r11, s12, r12, s22), trans.y,
                InnerProduct(r20, s00, r21, s10, r22, s20), InnerProduct(r20, s01, r21, s11, r22, s21),
                InnerProduct(r20, s02, r21, s12, r22, s22), trans.z,
                0, 0, 0, 1);

            // The inverse of the scale (the adjugate with differences of products, as Inverse(SquareMatrix3))
            Float det = InnerProduct(s00, DifferenceOfProducts(s11, s22, s12, s21), -s01, DifferenceOfProducts(s10, s22, s12, s20),
                                     s02, DifferenceOfProducts(s10, s21, s11, s20));
            if (det == 0)
            {
                Float nan = Float.NaN;
                return new Transform(m, new SquareMatrix4(nan, nan, nan, nan, nan, nan, nan, nan, nan, nan, nan, nan, 0, 0, 0, 1));
            }
            Float invDet = 1 / det;
            Float i00 = invDet * DifferenceOfProducts(s11, s22, s12, s21), i10 = invDet * DifferenceOfProducts(s12, s20, s10, s22);
            Float i20 = invDet * DifferenceOfProducts(s10, s21, s11, s20), i01 = invDet * DifferenceOfProducts(s02, s21, s01, s22);
            Float i11 = invDet * DifferenceOfProducts(s00, s22, s02, s20), i21 = invDet * DifferenceOfProducts(s01, s20, s00, s21);
            Float i02 = invDet * DifferenceOfProducts(s01, s12, s02, s11), i12 = invDet * DifferenceOfProducts(s02, s10, s00, s12);
            Float i22 = invDet * DifferenceOfProducts(s00, s11, s01, s10);

            // mInv = Scale^-1 * Rotate^T * Translate(-trans); the rotation is orthogonal: its inverse is its transpose
            Float b00 = InnerProduct(i00, r00, i01, r01, i02, r02), b01 = InnerProduct(i00, r10, i01, r11, i02, r12),
                  b02 = InnerProduct(i00, r20, i01, r21, i02, r22);
            Float b10 = InnerProduct(i10, r00, i11, r01, i12, r02), b11 = InnerProduct(i10, r10, i11, r11, i12, r12),
                  b12 = InnerProduct(i10, r20, i11, r21, i12, r22);
            Float b20 = InnerProduct(i20, r00, i21, r01, i22, r02), b21 = InnerProduct(i20, r10, i21, r11, i22, r12),
                  b22 = InnerProduct(i20, r20, i21, r21, i22, r22);
            SquareMatrix4 mInv = new SquareMatrix4(
                b00, b01, b02, InnerProduct(b00, -trans.x, b01, -trans.y, b02, -trans.z),
                b10, b11, b12, InnerProduct(b10, -trans.x, b11, -trans.y, b12, -trans.z),
                b20, b21, b22, InnerProduct(b20, -trans.x, b21, -trans.y, b22, -trans.z),
                0, 0, 0, 1);
            return new Transform(m, mInv);
        }

        // The bounds of the motion of the point p over the time range of one segment: its positions at the two keys and at the
        // zeros of the motion derivative (a zero time outside of the segment, which the root finding allows for by a small
        // tolerance, is clamped to the keys of the segment)
        internal static Bounds3f BoundPointMotion(MotionSegment seg, Transform keyStart, Transform keyEnd,
                                                  Float timeStart, Float timeEnd,
                                                  Vector3f T0, Vector3f T1, Quaternion R0, Quaternion R1,
                                                  SquareMatrix4 S0, SquareMatrix4 S1, Point3f p)
        {
            Bounds3f bounds = new Bounds3f(keyStart.Apply(p), keyEnd.Apply(p));
            Float cosTheta = Dot(R0, R1);
            Float theta = SafeACos(cosTheta);
            for (int c = 0; c < 3; ++c)
            {
                // Find any motion derivative zeros for the component _c_
                Float[] zeros = new Float[8];
                int nZeros = 0;
                unsafe
                {
                    FindZeros(seg.c1[c].Eval(p), seg.c2[c].Eval(p), seg.c3[c].Eval(p), seg.c4[c].Eval(p),
                              seg.c5[c].Eval(p), theta, new Interval(0, 1), new pstd.span<Float>(zeros), &nZeros);
                }
                CHECK_LE(nZeros, zeros.Length);

                // Expand bounding box for any motion derivative zeros found
                for (int i = 0; i < nZeros; ++i)
                {
                    Float zeroTime = Lerp(zeros[i], timeStart, timeEnd);
                    Point3f pz;
                    if (zeroTime <= timeStart)
                        pz = keyStart.Apply(p);
                    else if (zeroTime >= timeEnd)
                        pz = keyEnd.Apply(p);
                    else
                        pz = Interpolate(T0, T1, R0, R1, S0, S1, (zeroTime - timeStart) / (timeEnd - timeStart)).Apply(p);
                    bounds = Union(bounds, pz);
                }
            }
            return bounds;
        }

        // The terms of the motion derivative of a point for the segment between two keys
        internal static MotionSegment BuildSegment(Vector3f T0, Vector3f T1, Quaternion R0, Quaternion R1,
                                                  SquareMatrix4 S0, SquareMatrix4 S1)
        {
            MotionSegment seg = new MotionSegment();
            Float cosTheta = Dot(R0, R1);
            Float theta = SafeACos(cosTheta);
            Quaternion qperp = Normalize(R1 - R0 * cosTheta);

            Float t0x = T0.x;
            Float t0y = T0.y;
            Float t0z = T0.z;
            Float t1x = T1.x;
            Float t1y = T1.y;
            Float t1z = T1.z;
            Float q0x = R0.v.x;
            Float q0y = R0.v.y;
            Float q0z = R0.v.z;
            Float q0w = R0.w;
            Float qperpx = qperp.v.x;
            Float qperpy = qperp.v.y;
            Float qperpz = qperp.v.z;
            Float qperpw = qperp.w;
            Float s000 = S0[0][0];
            Float s001 = S0[0][1];
            Float s002 = S0[0][2];
            Float s010 = S0[1][0];
            Float s011 = S0[1][1];
            Float s012 = S0[1][2];
            Float s020 = S0[2][0];
            Float s021 = S0[2][1];
            Float s022 = S0[2][2];
            Float s100 = S1[0][0];
            Float s101 = S1[0][1];
            Float s102 = S1[0][2];
            Float s110 = S1[1][0];
            Float s111 = S1[1][1];
            Float s112 = S1[1][2];
            Float s120 = S1[2][0];
            Float s121 = S1[2][1];
            Float s122 = S1[2][2];

            seg.c1[0] = new DerivativeTerm(
                -t0x + t1x,
                (-1 + q0y * q0y + q0z * q0z + qperpy * qperpy + qperpz * qperpz) * s000 +
                    q0w * q0z * s010 - qperpx * qperpy * s010 + qperpw * qperpz * s010 -
                    q0w * q0y * s020 - qperpw * qperpy * s020 - qperpx * qperpz * s020 +
                    s100 - q0y * q0y * s100 - q0z * q0z * s100 - qperpy * qperpy * s100 -
                    qperpz * qperpz * s100 - q0w * q0z * s110 + qperpx * qperpy * s110 -
                    qperpw * qperpz * s110 + q0w * q0y * s120 + qperpw * qperpy * s120 +
                    qperpx * qperpz * s120 +
                    q0x * (-(q0y * s010) - q0z * s020 + q0y * s110 + q0z * s120),
                (-1 + q0y * q0y + q0z * q0z + qperpy * qperpy + qperpz * qperpz) * s001 +
                    q0w * q0z * s011 - qperpx * qperpy * s011 + qperpw * qperpz * s011 -
                    q0w * q0y * s021 - qperpw * qperpy * s021 - qperpx * qperpz * s021 +
                    s101 - q0y * q0y * s101 - q0z * q0z * s101 - qperpy * qperpy * s101 -
                    qperpz * qperpz * s101 - q0w * q0z * s111 + qperpx * qperpy * s111 -
                    qperpw * qperpz * s111 + q0w * q0y * s121 + qperpw * qperpy * s121 +
                    qperpx * qperpz * s121 +
                    q0x * (-(q0y * s011) - q0z * s021 + q0y * s111 + q0z * s121),
                (-1 + q0y * q0y + q0z * q0z + qperpy * qperpy + qperpz * qperpz) * s002 +
                    q0w * q0z * s012 - qperpx * qperpy * s012 + qperpw * qperpz * s012 -
                    q0w * q0y * s022 - qperpw * qperpy * s022 - qperpx * qperpz * s022 +
                    s102 - q0y * q0y * s102 - q0z * q0z * s102 - qperpy * qperpy * s102 -
                    qperpz * qperpz * s102 - q0w * q0z * s112 + qperpx * qperpy * s112 -
                    qperpw * qperpz * s112 + q0w * q0y * s122 + qperpw * qperpy * s122 +
                    qperpx * qperpz * s122 +
                    q0x * (-(q0y * s012) - q0z * s022 + q0y * s112 + q0z * s122));

            seg.c2[0] = new DerivativeTerm(
                0,
                -(qperpy * qperpy * s000) - qperpz * qperpz * s000 + qperpx * qperpy * s010 -
                    qperpw * qperpz * s010 + qperpw * qperpy * s020 + qperpx * qperpz * s020 +
                    q0y * q0y * (s000 - s100) + q0z * q0z * (s000 - s100) +
                    qperpy * qperpy * s100 + qperpz * qperpz * s100 - qperpx * qperpy * s110 +
                    qperpw * qperpz * s110 - qperpw * qperpy * s120 - qperpx * qperpz * s120 +
                    2 * q0x * qperpy * s010 * theta - 2 * q0w * qperpz * s010 * theta +
                    2 * q0w * qperpy * s020 * theta + 2 * q0x * qperpz * s020 * theta +
                    q0y * (q0x * (-s010 + s110) + q0w * (-s020 + s120) +
                           2 * (-2 * qperpy * s000 + qperpx * s010 + qperpw * s020) * theta) +
                    q0z * (q0w * (s010 - s110) + q0x * (-s020 + s120) -
                           2 * (2 * qperpz * s000 + qperpw * s010 - qperpx * s020) * theta),
                -(qperpy * qperpy * s001) - qperpz * qperpz * s001 + qperpx * qperpy * s011 -
                    qperpw * qperpz * s011 + qperpw * qperpy * s021 + qperpx * qperpz * s021 +
                    q0y * q0y * (s001 - s101) + q0z * q0z * (s001 - s101) +
                    qperpy * qperpy * s101 + qperpz * qperpz * s101 - qperpx * qperpy * s111 +
                    qperpw * qperpz * s111 - qperpw * qperpy * s121 - qperpx * qperpz * s121 +
                    2 * q0x * qperpy * s011 * theta - 2 * q0w * qperpz * s011 * theta +
                    2 * q0w * qperpy * s021 * theta + 2 * q0x * qperpz * s021 * theta +
                    q0y * (q0x * (-s011 + s111) + q0w * (-s021 + s121) +
                           2 * (-2 * qperpy * s001 + qperpx * s011 + qperpw * s021) * theta) +
                    q0z * (q0w * (s011 - s111) + q0x * (-s021 + s121) -
                           2 * (2 * qperpz * s001 + qperpw * s011 - qperpx * s021) * theta),
                -(qperpy * qperpy * s002) - qperpz * qperpz * s002 + qperpx * qperpy * s012 -
                    qperpw * qperpz * s012 + qperpw * qperpy * s022 + qperpx * qperpz * s022 +
                    q0y * q0y * (s002 - s102) + q0z * q0z * (s002 - s102) +
                    qperpy * qperpy * s102 + qperpz * qperpz * s102 - qperpx * qperpy * s112 +
                    qperpw * qperpz * s112 - qperpw * qperpy * s122 - qperpx * qperpz * s122 +
                    2 * q0x * qperpy * s012 * theta - 2 * q0w * qperpz * s012 * theta +
                    2 * q0w * qperpy * s022 * theta + 2 * q0x * qperpz * s022 * theta +
                    q0y * (q0x * (-s012 + s112) + q0w * (-s022 + s122) +
                           2 * (-2 * qperpy * s002 + qperpx * s012 + qperpw * s022) * theta) +
                    q0z * (q0w * (s012 - s112) + q0x * (-s022 + s122) -
                           2 * (2 * qperpz * s002 + qperpw * s012 - qperpx * s022) * theta));

            seg.c3[0] = new DerivativeTerm(
                0,
                -2 *
                    (q0x * qperpy * s010 - q0w * qperpz * s010 + q0w * qperpy * s020 +
                     q0x * qperpz * s020 - q0x * qperpy * s110 + q0w * qperpz * s110 -
                     q0w * qperpy * s120 - q0x * qperpz * s120 +
                     q0y * (-2 * qperpy * s000 + qperpx * s010 + qperpw * s020 +
                            2 * qperpy * s100 - qperpx * s110 - qperpw * s120) +
                     q0z * (-2 * qperpz * s000 - qperpw * s010 + qperpx * s020 +
                            2 * qperpz * s100 + qperpw * s110 - qperpx * s120)) *
                    theta,
                -2 *
                    (q0x * qperpy * s011 - q0w * qperpz * s011 + q0w * qperpy * s021 +
                     q0x * qperpz * s021 - q0x * qperpy * s111 + q0w * qperpz * s111 -
                     q0w * qperpy * s121 - q0x * qperpz * s121 +
                     q0y * (-2 * qperpy * s001 + qperpx * s011 + qperpw * s021 +
                            2 * qperpy * s101 - qperpx * s111 - qperpw * s121) +
                     q0z * (-2 * qperpz * s001 - qperpw * s011 + qperpx * s021 +
                            2 * qperpz * s101 + qperpw * s111 - qperpx * s121)) *
                    theta,
                -2 *
                    (q0x * qperpy * s012 - q0w * qperpz * s012 + q0w * qperpy * s022 +
                     q0x * qperpz * s022 - q0x * qperpy * s112 + q0w * qperpz * s112 -
                     q0w * qperpy * s122 - q0x * qperpz * s122 +
                     q0y * (-2 * qperpy * s002 + qperpx * s012 + qperpw * s022 +
                            2 * qperpy * s102 - qperpx * s112 - qperpw * s122) +
                     q0z * (-2 * qperpz * s002 - qperpw * s012 + qperpx * s022 +
                            2 * qperpz * s102 + qperpw * s112 - qperpx * s122)) *
                    theta);

            seg.c4[0] = new DerivativeTerm(
                0,
                -(q0x * qperpy * s010) + q0w * qperpz * s010 - q0w * qperpy * s020 -
                    q0x * qperpz * s020 + q0x * qperpy * s110 - q0w * qperpz * s110 +
                    q0w * qperpy * s120 + q0x * qperpz * s120 + 2 * q0y * q0y * s000 * theta +
                    2 * q0z * q0z * s000 * theta - 2 * qperpy * qperpy * s000 * theta -
                    2 * qperpz * qperpz * s000 * theta + 2 * qperpx * qperpy * s010 * theta -
                    2 * qperpw * qperpz * s010 * theta + 2 * qperpw * qperpy * s020 * theta +
                    2 * qperpx * qperpz * s020 * theta +
                    q0y * (-(qperpx * s010) - qperpw * s020 + 2 * qperpy * (s000 - s100) +
                           qperpx * s110 + qperpw * s120 - 2 * q0x * s010 * theta -
                           2 * q0w * s020 * theta) +
                    q0z * (2 * qperpz * s000 + qperpw * s010 - qperpx * s020 -
                           2 * qperpz * s100 - qperpw * s110 + qperpx * s120 +
                           2 * q0w * s010 * theta - 2 * q0x * s020 * theta),
                -(q0x * qperpy * s011) + q0w * qperpz * s011 - q0w * qperpy * s021 -
                    q0x * qperpz * s021 + q0x * qperpy * s111 - q0w * qperpz * s111 +
                    q0w * qperpy * s121 + q0x * qperpz * s121 + 2 * q0y * q0y * s001 * theta +
                    2 * q0z * q0z * s001 * theta - 2 * qperpy * qperpy * s001 * theta -
                    2 * qperpz * qperpz * s001 * theta + 2 * qperpx * qperpy * s011 * theta -
                    2 * qperpw * qperpz * s011 * theta + 2 * qperpw * qperpy * s021 * theta +
                    2 * qperpx * qperpz * s021 * theta +
                    q0y * (-(qperpx * s011) - qperpw * s021 + 2 * qperpy * (s001 - s101) +
                           qperpx * s111 + qperpw * s121 - 2 * q0x * s011 * theta -
                           2 * q0w * s021 * theta) +
                    q0z * (2 * qperpz * s001 + qperpw * s011 - qperpx * s021 -
                           2 * qperpz * s101 - qperpw * s111 + qperpx * s121 +
                           2 * q0w * s011 * theta - 2 * q0x * s021 * theta),
                -(q0x * qperpy * s012) + q0w * qperpz * s012 - q0w * qperpy * s022 -
                    q0x * qperpz * s022 + q0x * qperpy * s112 - q0w * qperpz * s112 +
                    q0w * qperpy * s122 + q0x * qperpz * s122 + 2 * q0y * q0y * s002 * theta +
                    2 * q0z * q0z * s002 * theta - 2 * qperpy * qperpy * s002 * theta -
                    2 * qperpz * qperpz * s002 * theta + 2 * qperpx * qperpy * s012 * theta -
                    2 * qperpw * qperpz * s012 * theta + 2 * qperpw * qperpy * s022 * theta +
                    2 * qperpx * qperpz * s022 * theta +
                    q0y * (-(qperpx * s012) - qperpw * s022 + 2 * qperpy * (s002 - s102) +
                           qperpx * s112 + qperpw * s122 - 2 * q0x * s012 * theta -
                           2 * q0w * s022 * theta) +
                    q0z * (2 * qperpz * s002 + qperpw * s012 - qperpx * s022 -
                           2 * qperpz * s102 - qperpw * s112 + qperpx * s122 +
                           2 * q0w * s012 * theta - 2 * q0x * s022 * theta));

            seg.c5[0] = new DerivativeTerm(
                0,
                2 *
                    (qperpy * qperpy * s000 + qperpz * qperpz * s000 -
                     qperpx * qperpy * s010 + qperpw * qperpz * s010 -
                     qperpw * qperpy * s020 - qperpx * qperpz * s020 -
                     qperpy * qperpy * s100 - qperpz * qperpz * s100 +
                     q0y * q0y * (-s000 + s100) + q0z * q0z * (-s000 + s100) +
                     qperpx * qperpy * s110 - qperpw * qperpz * s110 +
                     q0y * (q0x * (s010 - s110) + q0w * (s020 - s120)) +
                     qperpw * qperpy * s120 + qperpx * qperpz * s120 +
                     q0z * (-(q0w * s010) + q0x * s020 + q0w * s110 - q0x * s120)) *
                    theta,
                2 *
                    (qperpy * qperpy * s001 + qperpz * qperpz * s001 -
                     qperpx * qperpy * s011 + qperpw * qperpz * s011 -
                     qperpw * qperpy * s021 - qperpx * qperpz * s021 -
                     qperpy * qperpy * s101 - qperpz * qperpz * s101 +
                     q0y * q0y * (-s001 + s101) + q0z * q0z * (-s001 + s101) +
                     qperpx * qperpy * s111 - qperpw * qperpz * s111 +
                     q0y * (q0x * (s011 - s111) + q0w * (s021 - s121)) +
                     qperpw * qperpy * s121 + qperpx * qperpz * s121 +
                     q0z * (-(q0w * s011) + q0x * s021 + q0w * s111 - q0x * s121)) *
                    theta,
                2 *
                    (qperpy * qperpy * s002 + qperpz * qperpz * s002 -
                     qperpx * qperpy * s012 + qperpw * qperpz * s012 -
                     qperpw * qperpy * s022 - qperpx * qperpz * s022 -
                     qperpy * qperpy * s102 - qperpz * qperpz * s102 +
                     q0y * q0y * (-s002 + s102) + q0z * q0z * (-s002 + s102) +
                     qperpx * qperpy * s112 - qperpw * qperpz * s112 +
                     q0y * (q0x * (s012 - s112) + q0w * (s022 - s122)) +
                     qperpw * qperpy * s122 + qperpx * qperpz * s122 +
                     q0z * (-(q0w * s012) + q0x * s022 + q0w * s112 - q0x * s122)) *
                    theta);

            seg.c1[1] = new DerivativeTerm(
                -t0y + t1y,
                -(qperpx * qperpy * s000) - qperpw * qperpz * s000 - s010 + q0z * q0z * s010 +
                    qperpx * qperpx * s010 + qperpz * qperpz * s010 - q0y * q0z * s020 +
                    qperpw * qperpx * s020 - qperpy * qperpz * s020 + qperpx * qperpy * s100 +
                    qperpw * qperpz * s100 + q0w * q0z * (-s000 + s100) +
                    q0x * q0x * (s010 - s110) + s110 - q0z * q0z * s110 -
                    qperpx * qperpx * s110 - qperpz * qperpz * s110 +
                    q0x * (q0y * (-s000 + s100) + q0w * (s020 - s120)) + q0y * q0z * s120 -
                    qperpw * qperpx * s120 + qperpy * qperpz * s120,
                -(qperpx * qperpy * s001) - qperpw * qperpz * s001 - s011 + q0z * q0z * s011 +
                    qperpx * qperpx * s011 + qperpz * qperpz * s011 - q0y * q0z * s021 +
                    qperpw * qperpx * s021 - qperpy * qperpz * s021 + qperpx * qperpy * s101 +
                    qperpw * qperpz * s101 + q0w * q0z * (-s001 + s101) +
                    q0x * q0x * (s011 - s111) + s111 - q0z * q0z * s111 -
                    qperpx * qperpx * s111 - qperpz * qperpz * s111 +
                    q0x * (q0y * (-s001 + s101) + q0w * (s021 - s121)) + q0y * q0z * s121 -
                    qperpw * qperpx * s121 + qperpy * qperpz * s121,
                -(qperpx * qperpy * s002) - qperpw * qperpz * s002 - s012 + q0z * q0z * s012 +
                    qperpx * qperpx * s012 + qperpz * qperpz * s012 - q0y * q0z * s022 +
                    qperpw * qperpx * s022 - qperpy * qperpz * s022 + qperpx * qperpy * s102 +
                    qperpw * qperpz * s102 + q0w * q0z * (-s002 + s102) +
                    q0x * q0x * (s012 - s112) + s112 - q0z * q0z * s112 -
                    qperpx * qperpx * s112 - qperpz * qperpz * s112 +
                    q0x * (q0y * (-s002 + s102) + q0w * (s022 - s122)) + q0y * q0z * s122 -
                    qperpw * qperpx * s122 + qperpy * qperpz * s122);

            seg.c2[1] = new DerivativeTerm(
                0,
                qperpx * qperpy * s000 + qperpw * qperpz * s000 + q0z * q0z * s010 -
                    qperpx * qperpx * s010 - qperpz * qperpz * s010 - q0y * q0z * s020 -
                    qperpw * qperpx * s020 + qperpy * qperpz * s020 - qperpx * qperpy * s100 -
                    qperpw * qperpz * s100 + q0x * q0x * (s010 - s110) - q0z * q0z * s110 +
                    qperpx * qperpx * s110 + qperpz * qperpz * s110 + q0y * q0z * s120 +
                    qperpw * qperpx * s120 - qperpy * qperpz * s120 +
                    2 * q0z * qperpw * s000 * theta + 2 * q0y * qperpx * s000 * theta -
                    4 * q0z * qperpz * s010 * theta + 2 * q0z * qperpy * s020 * theta +
                    2 * q0y * qperpz * s020 * theta +
                    q0x * (q0w * s020 + q0y * (-s000 + s100) - q0w * s120 +
                           2 * qperpy * s000 * theta - 4 * qperpx * s010 * theta -
                           2 * qperpw * s020 * theta) +
                    q0w * (-(q0z * s000) + q0z * s100 + 2 * qperpz * s000 * theta -
                           2 * qperpx * s020 * theta),
                qperpx * qperpy * s001 + qperpw * qperpz * s001 + q0z * q0z * s011 -
                    qperpx * qperpx * s011 - qperpz * qperpz * s011 - q0y * q0z * s021 -
                    qperpw * qperpx * s021 + qperpy * qperpz * s021 - qperpx * qperpy * s101 -
                    qperpw * qperpz * s101 + q0x * q0x * (s011 - s111) - q0z * q0z * s111 +
                    qperpx * qperpx * s111 + qperpz * qperpz * s111 + q0y * q0z * s121 +
                    qperpw * qperpx * s121 - qperpy * qperpz * s121 +
                    2 * q0z * qperpw * s001 * theta + 2 * q0y * qperpx * s001 * theta -
                    4 * q0z * qperpz * s011 * theta + 2 * q0z * qperpy * s021 * theta +
                    2 * q0y * qperpz * s021 * theta +
                    q0x * (q0w * s021 + q0y * (-s001 + s101) - q0w * s121 +
                           2 * qperpy * s001 * theta - 4 * qperpx * s011 * theta -
                           2 * qperpw * s021 * theta) +
                    q0w * (-(q0z * s001) + q0z * s101 + 2 * qperpz * s001 * theta -
                           2 * qperpx * s021 * theta),
                qperpx * qperpy * s002 + qperpw * qperpz * s002 + q0z * q0z * s012 -
                    qperpx * qperpx * s012 - qperpz * qperpz * s012 - q0y * q0z * s022 -
                    qperpw * qperpx * s022 + qperpy * qperpz * s022 - qperpx * qperpy * s102 -
                    qperpw * qperpz * s102 + q0x * q0x * (s012 - s112) - q0z * q0z * s112 +
                    qperpx * qperpx * s112 + qperpz * qperpz * s112 + q0y * q0z * s122 +
                    qperpw * qperpx * s122 - qperpy * qperpz * s122 +
                    2 * q0z * qperpw * s002 * theta + 2 * q0y * qperpx * s002 * theta -
                    4 * q0z * qperpz * s012 * theta + 2 * q0z * qperpy * s022 * theta +
                    2 * q0y * qperpz * s022 * theta +
                    q0x * (q0w * s022 + q0y * (-s002 + s102) - q0w * s122 +
                           2 * qperpy * s002 * theta - 4 * qperpx * s012 * theta -
                           2 * qperpw * s022 * theta) +
                    q0w * (-(q0z * s002) + q0z * s102 + 2 * qperpz * s002 * theta -
                           2 * qperpx * s022 * theta));

            seg.c3[1] = new DerivativeTerm(
                0,
                2 *
                    (-(q0x * qperpy * s000) - q0w * qperpz * s000 + 2 * q0x * qperpx * s010 +
                     q0x * qperpw * s020 + q0w * qperpx * s020 + q0x * qperpy * s100 +
                     q0w * qperpz * s100 - 2 * q0x * qperpx * s110 - q0x * qperpw * s120 -
                     q0w * qperpx * s120 +
                     q0z * (2 * qperpz * s010 - qperpy * s020 + qperpw * (-s000 + s100) -
                            2 * qperpz * s110 + qperpy * s120) +
                     q0y *
                         (-(qperpx * s000) - qperpz * s020 + qperpx * s100 + qperpz * s120)) *
                    theta,
                2 *
                    (-(q0x * qperpy * s001) - q0w * qperpz * s001 + 2 * q0x * qperpx * s011 +
                     q0x * qperpw * s021 + q0w * qperpx * s021 + q0x * qperpy * s101 +
                     q0w * qperpz * s101 - 2 * q0x * qperpx * s111 - q0x * qperpw * s121 -
                     q0w * qperpx * s121 +
                     q0z * (2 * qperpz * s011 - qperpy * s021 + qperpw * (-s001 + s101) -
                            2 * qperpz * s111 + qperpy * s121) +
                     q0y *
                         (-(qperpx * s001) - qperpz * s021 + qperpx * s101 + qperpz * s121)) *
                    theta,
                2 *
                    (-(q0x * qperpy * s002) - q0w * qperpz * s002 + 2 * q0x * qperpx * s012 +
                     q0x * qperpw * s022 + q0w * qperpx * s022 + q0x * qperpy * s102 +
                     q0w * qperpz * s102 - 2 * q0x * qperpx * s112 - q0x * qperpw * s122 -
                     q0w * qperpx * s122 +
                     q0z * (2 * qperpz * s012 - qperpy * s022 + qperpw * (-s002 + s102) -
                            2 * qperpz * s112 + qperpy * s122) +
                     q0y *
                         (-(qperpx * s002) - qperpz * s022 + qperpx * s102 + qperpz * s122)) *
                    theta);

            seg.c4[1] = new DerivativeTerm(
                0,
                -(q0x * qperpy * s000) - q0w * qperpz * s000 + 2 * q0x * qperpx * s010 +
                    q0x * qperpw * s020 + q0w * qperpx * s020 + q0x * qperpy * s100 +
                    q0w * qperpz * s100 - 2 * q0x * qperpx * s110 - q0x * qperpw * s120 -
                    q0w * qperpx * s120 + 2 * qperpx * qperpy * s000 * theta +
                    2 * qperpw * qperpz * s000 * theta + 2 * q0x * q0x * s010 * theta +
                    2 * q0z * q0z * s010 * theta - 2 * qperpx * qperpx * s010 * theta -
                    2 * qperpz * qperpz * s010 * theta + 2 * q0w * q0x * s020 * theta -
                    2 * qperpw * qperpx * s020 * theta + 2 * qperpy * qperpz * s020 * theta +
                    q0y * (-(qperpx * s000) - qperpz * s020 + qperpx * s100 + qperpz * s120 -
                           2 * q0x * s000 * theta) +
                    q0z * (2 * qperpz * s010 - qperpy * s020 + qperpw * (-s000 + s100) -
                           2 * qperpz * s110 + qperpy * s120 - 2 * q0w * s000 * theta -
                           2 * q0y * s020 * theta),
                -(q0x * qperpy * s001) - q0w * qperpz * s001 + 2 * q0x * qperpx * s011 +
                    q0x * qperpw * s021 + q0w * qperpx * s021 + q0x * qperpy * s101 +
                    q0w * qperpz * s101 - 2 * q0x * qperpx * s111 - q0x * qperpw * s121 -
                    q0w * qperpx * s121 + 2 * qperpx * qperpy * s001 * theta +
                    2 * qperpw * qperpz * s001 * theta + 2 * q0x * q0x * s011 * theta +
                    2 * q0z * q0z * s011 * theta - 2 * qperpx * qperpx * s011 * theta -
                    2 * qperpz * qperpz * s011 * theta + 2 * q0w * q0x * s021 * theta -
                    2 * qperpw * qperpx * s021 * theta + 2 * qperpy * qperpz * s021 * theta +
                    q0y * (-(qperpx * s001) - qperpz * s021 + qperpx * s101 + qperpz * s121 -
                           2 * q0x * s001 * theta) +
                    q0z * (2 * qperpz * s011 - qperpy * s021 + qperpw * (-s001 + s101) -
                           2 * qperpz * s111 + qperpy * s121 - 2 * q0w * s001 * theta -
                           2 * q0y * s021 * theta),
                -(q0x * qperpy * s002) - q0w * qperpz * s002 + 2 * q0x * qperpx * s012 +
                    q0x * qperpw * s022 + q0w * qperpx * s022 + q0x * qperpy * s102 +
                    q0w * qperpz * s102 - 2 * q0x * qperpx * s112 - q0x * qperpw * s122 -
                    q0w * qperpx * s122 + 2 * qperpx * qperpy * s002 * theta +
                    2 * qperpw * qperpz * s002 * theta + 2 * q0x * q0x * s012 * theta +
                    2 * q0z * q0z * s012 * theta - 2 * qperpx * qperpx * s012 * theta -
                    2 * qperpz * qperpz * s012 * theta + 2 * q0w * q0x * s022 * theta -
                    2 * qperpw * qperpx * s022 * theta + 2 * qperpy * qperpz * s022 * theta +
                    q0y * (-(qperpx * s002) - qperpz * s022 + qperpx * s102 + qperpz * s122 -
                           2 * q0x * s002 * theta) +
                    q0z * (2 * qperpz * s012 - qperpy * s022 + qperpw * (-s002 + s102) -
                           2 * qperpz * s112 + qperpy * s122 - 2 * q0w * s002 * theta -
                           2 * q0y * s022 * theta));

            seg.c5[1] = new DerivativeTerm(
                0,
                -2 *
                    (qperpx * qperpy * s000 + qperpw * qperpz * s000 + q0z * q0z * s010 -
                     qperpx * qperpx * s010 - qperpz * qperpz * s010 - q0y * q0z * s020 -
                     qperpw * qperpx * s020 + qperpy * qperpz * s020 -
                     qperpx * qperpy * s100 - qperpw * qperpz * s100 +
                     q0w * q0z * (-s000 + s100) + q0x * q0x * (s010 - s110) -
                     q0z * q0z * s110 + qperpx * qperpx * s110 + qperpz * qperpz * s110 +
                     q0x * (q0y * (-s000 + s100) + q0w * (s020 - s120)) + q0y * q0z * s120 +
                     qperpw * qperpx * s120 - qperpy * qperpz * s120) *
                    theta,
                -2 *
                    (qperpx * qperpy * s001 + qperpw * qperpz * s001 + q0z * q0z * s011 -
                     qperpx * qperpx * s011 - qperpz * qperpz * s011 - q0y * q0z * s021 -
                     qperpw * qperpx * s021 + qperpy * qperpz * s021 -
                     qperpx * qperpy * s101 - qperpw * qperpz * s101 +
                     q0w * q0z * (-s001 + s101) + q0x * q0x * (s011 - s111) -
                     q0z * q0z * s111 + qperpx * qperpx * s111 + qperpz * qperpz * s111 +
                     q0x * (q0y * (-s001 + s101) + q0w * (s021 - s121)) + q0y * q0z * s121 +
                     qperpw * qperpx * s121 - qperpy * qperpz * s121) *
                    theta,
                -2 *
                    (qperpx * qperpy * s002 + qperpw * qperpz * s002 + q0z * q0z * s012 -
                     qperpx * qperpx * s012 - qperpz * qperpz * s012 - q0y * q0z * s022 -
                     qperpw * qperpx * s022 + qperpy * qperpz * s022 -
                     qperpx * qperpy * s102 - qperpw * qperpz * s102 +
                     q0w * q0z * (-s002 + s102) + q0x * q0x * (s012 - s112) -
                     q0z * q0z * s112 + qperpx * qperpx * s112 + qperpz * qperpz * s112 +
                     q0x * (q0y * (-s002 + s102) + q0w * (s022 - s122)) + q0y * q0z * s122 +
                     qperpw * qperpx * s122 - qperpy * qperpz * s122) *
                    theta);

            seg.c1[2] = new DerivativeTerm(
                -t0z + t1z,
                (qperpw * qperpy * s000 - qperpx * qperpz * s000 - q0y * q0z * s010 -
                 qperpw * qperpx * s010 - qperpy * qperpz * s010 - s020 + q0y * q0y * s020 +
                 qperpx * qperpx * s020 + qperpy * qperpy * s020 - qperpw * qperpy * s100 +
                 qperpx * qperpz * s100 + q0x * q0z * (-s000 + s100) + q0y * q0z * s110 +
                 qperpw * qperpx * s110 + qperpy * qperpz * s110 +
                 q0w * (q0y * (s000 - s100) + q0x * (-s010 + s110)) +
                 q0x * q0x * (s020 - s120) + s120 - q0y * q0y * s120 -
                 qperpx * qperpx * s120 - qperpy * qperpy * s120),
                (qperpw * qperpy * s001 - qperpx * qperpz * s001 - q0y * q0z * s011 -
                 qperpw * qperpx * s011 - qperpy * qperpz * s011 - s021 + q0y * q0y * s021 +
                 qperpx * qperpx * s021 + qperpy * qperpy * s021 - qperpw * qperpy * s101 +
                 qperpx * qperpz * s101 + q0x * q0z * (-s001 + s101) + q0y * q0z * s111 +
                 qperpw * qperpx * s111 + qperpy * qperpz * s111 +
                 q0w * (q0y * (s001 - s101) + q0x * (-s011 + s111)) +
                 q0x * q0x * (s021 - s121) + s121 - q0y * q0y * s121 -
                 qperpx * qperpx * s121 - qperpy * qperpy * s121),
                (qperpw * qperpy * s002 - qperpx * qperpz * s002 - q0y * q0z * s012 -
                 qperpw * qperpx * s012 - qperpy * qperpz * s012 - s022 + q0y * q0y * s022 +
                 qperpx * qperpx * s022 + qperpy * qperpy * s022 - qperpw * qperpy * s102 +
                 qperpx * qperpz * s102 + q0x * q0z * (-s002 + s102) + q0y * q0z * s112 +
                 qperpw * qperpx * s112 + qperpy * qperpz * s112 +
                 q0w * (q0y * (s002 - s102) + q0x * (-s012 + s112)) +
                 q0x * q0x * (s022 - s122) + s122 - q0y * q0y * s122 -
                 qperpx * qperpx * s122 - qperpy * qperpy * s122));

            seg.c2[2] = new DerivativeTerm(
                0,
                (q0w * q0y * s000 - q0x * q0z * s000 - qperpw * qperpy * s000 +
                 qperpx * qperpz * s000 - q0w * q0x * s010 - q0y * q0z * s010 +
                 qperpw * qperpx * s010 + qperpy * qperpz * s010 + q0x * q0x * s020 +
                 q0y * q0y * s020 - qperpx * qperpx * s020 - qperpy * qperpy * s020 -
                 q0w * q0y * s100 + q0x * q0z * s100 + qperpw * qperpy * s100 -
                 qperpx * qperpz * s100 + q0w * q0x * s110 + q0y * q0z * s110 -
                 qperpw * qperpx * s110 - qperpy * qperpz * s110 - q0x * q0x * s120 -
                 q0y * q0y * s120 + qperpx * qperpx * s120 + qperpy * qperpy * s120 -
                 2 * q0y * qperpw * s000 * theta + 2 * q0z * qperpx * s000 * theta -
                 2 * q0w * qperpy * s000 * theta + 2 * q0x * qperpz * s000 * theta +
                 2 * q0x * qperpw * s010 * theta + 2 * q0w * qperpx * s010 * theta +
                 2 * q0z * qperpy * s010 * theta + 2 * q0y * qperpz * s010 * theta -
                 4 * q0x * qperpx * s020 * theta - 4 * q0y * qperpy * s020 * theta),
                (q0w * q0y * s001 - q0x * q0z * s001 - qperpw * qperpy * s001 +
                 qperpx * qperpz * s001 - q0w * q0x * s011 - q0y * q0z * s011 +
                 qperpw * qperpx * s011 + qperpy * qperpz * s011 + q0x * q0x * s021 +
                 q0y * q0y * s021 - qperpx * qperpx * s021 - qperpy * qperpy * s021 -
                 q0w * q0y * s101 + q0x * q0z * s101 + qperpw * qperpy * s101 -
                 qperpx * qperpz * s101 + q0w * q0x * s111 + q0y * q0z * s111 -
                 qperpw * qperpx * s111 - qperpy * qperpz * s111 - q0x * q0x * s121 -
                 q0y * q0y * s121 + qperpx * qperpx * s121 + qperpy * qperpy * s121 -
                 2 * q0y * qperpw * s001 * theta + 2 * q0z * qperpx * s001 * theta -
                 2 * q0w * qperpy * s001 * theta + 2 * q0x * qperpz * s001 * theta +
                 2 * q0x * qperpw * s011 * theta + 2 * q0w * qperpx * s011 * theta +
                 2 * q0z * qperpy * s011 * theta + 2 * q0y * qperpz * s011 * theta -
                 4 * q0x * qperpx * s021 * theta - 4 * q0y * qperpy * s021 * theta),
                (q0w * q0y * s002 - q0x * q0z * s002 - qperpw * qperpy * s002 +
                 qperpx * qperpz * s002 - q0w * q0x * s012 - q0y * q0z * s012 +
                 qperpw * qperpx * s012 + qperpy * qperpz * s012 + q0x * q0x * s022 +
                 q0y * q0y * s022 - qperpx * qperpx * s022 - qperpy * qperpy * s022 -
                 q0w * q0y * s102 + q0x * q0z * s102 + qperpw * qperpy * s102 -
                 qperpx * qperpz * s102 + q0w * q0x * s112 + q0y * q0z * s112 -
                 qperpw * qperpx * s112 - qperpy * qperpz * s112 - q0x * q0x * s122 -
                 q0y * q0y * s122 + qperpx * qperpx * s122 + qperpy * qperpy * s122 -
                 2 * q0y * qperpw * s002 * theta + 2 * q0z * qperpx * s002 * theta -
                 2 * q0w * qperpy * s002 * theta + 2 * q0x * qperpz * s002 * theta +
                 2 * q0x * qperpw * s012 * theta + 2 * q0w * qperpx * s012 * theta +
                 2 * q0z * qperpy * s012 * theta + 2 * q0y * qperpz * s012 * theta -
                 4 * q0x * qperpx * s022 * theta - 4 * q0y * qperpy * s022 * theta));

            seg.c3[2] = new DerivativeTerm(
                0,
                -2 *
                    (-(q0w * qperpy * s000) + q0x * qperpz * s000 + q0x * qperpw * s010 +
                     q0w * qperpx * s010 - 2 * q0x * qperpx * s020 + q0w * qperpy * s100 -
                     q0x * qperpz * s100 - q0x * qperpw * s110 - q0w * qperpx * s110 +
                     q0z * (qperpx * s000 + qperpy * s010 - qperpx * s100 - qperpy * s110) +
                     2 * q0x * qperpx * s120 +
                     q0y * (qperpz * s010 - 2 * qperpy * s020 + qperpw * (-s000 + s100) -
                            qperpz * s110 + 2 * qperpy * s120)) *
                    theta,
                -2 *
                    (-(q0w * qperpy * s001) + q0x * qperpz * s001 + q0x * qperpw * s011 +
                     q0w * qperpx * s011 - 2 * q0x * qperpx * s021 + q0w * qperpy * s101 -
                     q0x * qperpz * s101 - q0x * qperpw * s111 - q0w * qperpx * s111 +
                     q0z * (qperpx * s001 + qperpy * s011 - qperpx * s101 - qperpy * s111) +
                     2 * q0x * qperpx * s121 +
                     q0y * (qperpz * s011 - 2 * qperpy * s021 + qperpw * (-s001 + s101) -
                            qperpz * s111 + 2 * qperpy * s121)) *
                    theta,
                -2 *
                    (-(q0w * qperpy * s002) + q0x * qperpz * s002 + q0x * qperpw * s012 +
                     q0w * qperpx * s012 - 2 * q0x * qperpx * s022 + q0w * qperpy * s102 -
                     q0x * qperpz * s102 - q0x * qperpw * s112 - q0w * qperpx * s112 +
                     q0z * (qperpx * s002 + qperpy * s012 - qperpx * s102 - qperpy * s112) +
                     2 * q0x * qperpx * s122 +
                     q0y * (qperpz * s012 - 2 * qperpy * s022 + qperpw * (-s002 + s102) -
                            qperpz * s112 + 2 * qperpy * s122)) *
                    theta);

            seg.c4[2] = new DerivativeTerm(
                0,
                q0w * qperpy * s000 - q0x * qperpz * s000 - q0x * qperpw * s010 -
                    q0w * qperpx * s010 + 2 * q0x * qperpx * s020 - q0w * qperpy * s100 +
                    q0x * qperpz * s100 + q0x * qperpw * s110 + q0w * qperpx * s110 -
                    2 * q0x * qperpx * s120 - 2 * qperpw * qperpy * s000 * theta +
                    2 * qperpx * qperpz * s000 * theta - 2 * q0w * q0x * s010 * theta +
                    2 * qperpw * qperpx * s010 * theta + 2 * qperpy * qperpz * s010 * theta +
                    2 * q0x * q0x * s020 * theta + 2 * q0y * q0y * s020 * theta -
                    2 * qperpx * qperpx * s020 * theta - 2 * qperpy * qperpy * s020 * theta +
                    q0z * (-(qperpx * s000) - qperpy * s010 + qperpx * s100 + qperpy * s110 -
                           2 * q0x * s000 * theta) +
                    q0y * (-(qperpz * s010) + 2 * qperpy * s020 + qperpw * (s000 - s100) +
                           qperpz * s110 - 2 * qperpy * s120 + 2 * q0w * s000 * theta -
                           2 * q0z * s010 * theta),
                q0w * qperpy * s001 - q0x * qperpz * s001 - q0x * qperpw * s011 -
                    q0w * qperpx * s011 + 2 * q0x * qperpx * s021 - q0w * qperpy * s101 +
                    q0x * qperpz * s101 + q0x * qperpw * s111 + q0w * qperpx * s111 -
                    2 * q0x * qperpx * s121 - 2 * qperpw * qperpy * s001 * theta +
                    2 * qperpx * qperpz * s001 * theta - 2 * q0w * q0x * s011 * theta +
                    2 * qperpw * qperpx * s011 * theta + 2 * qperpy * qperpz * s011 * theta +
                    2 * q0x * q0x * s021 * theta + 2 * q0y * q0y * s021 * theta -
                    2 * qperpx * qperpx * s021 * theta - 2 * qperpy * qperpy * s021 * theta +
                    q0z * (-(qperpx * s001) - qperpy * s011 + qperpx * s101 + qperpy * s111 -
                           2 * q0x * s001 * theta) +
                    q0y * (-(qperpz * s011) + 2 * qperpy * s021 + qperpw * (s001 - s101) +
                           qperpz * s111 - 2 * qperpy * s121 + 2 * q0w * s001 * theta -
                           2 * q0z * s011 * theta),
                q0w * qperpy * s002 - q0x * qperpz * s002 - q0x * qperpw * s012 -
                    q0w * qperpx * s012 + 2 * q0x * qperpx * s022 - q0w * qperpy * s102 +
                    q0x * qperpz * s102 + q0x * qperpw * s112 + q0w * qperpx * s112 -
                    2 * q0x * qperpx * s122 - 2 * qperpw * qperpy * s002 * theta +
                    2 * qperpx * qperpz * s002 * theta - 2 * q0w * q0x * s012 * theta +
                    2 * qperpw * qperpx * s012 * theta + 2 * qperpy * qperpz * s012 * theta +
                    2 * q0x * q0x * s022 * theta + 2 * q0y * q0y * s022 * theta -
                    2 * qperpx * qperpx * s022 * theta - 2 * qperpy * qperpy * s022 * theta +
                    q0z * (-(qperpx * s002) - qperpy * s012 + qperpx * s102 + qperpy * s112 -
                           2 * q0x * s002 * theta) +
                    q0y * (-(qperpz * s012) + 2 * qperpy * s022 + qperpw * (s002 - s102) +
                           qperpz * s112 - 2 * qperpy * s122 + 2 * q0w * s002 * theta -
                           2 * q0z * s012 * theta));

            seg.c5[2] = new DerivativeTerm(
                0,
                2 *
                    (qperpw * qperpy * s000 - qperpx * qperpz * s000 + q0y * q0z * s010 -
                     qperpw * qperpx * s010 - qperpy * qperpz * s010 - q0y * q0y * s020 +
                     qperpx * qperpx * s020 + qperpy * qperpy * s020 +
                     q0x * q0z * (s000 - s100) - qperpw * qperpy * s100 +
                     qperpx * qperpz * s100 +
                     q0w * (q0y * (-s000 + s100) + q0x * (s010 - s110)) - q0y * q0z * s110 +
                     qperpw * qperpx * s110 + qperpy * qperpz * s110 + q0y * q0y * s120 -
                     qperpx * qperpx * s120 - qperpy * qperpy * s120 +
                     q0x * q0x * (-s020 + s120)) *
                    theta,
                2 *
                    (qperpw * qperpy * s001 - qperpx * qperpz * s001 + q0y * q0z * s011 -
                     qperpw * qperpx * s011 - qperpy * qperpz * s011 - q0y * q0y * s021 +
                     qperpx * qperpx * s021 + qperpy * qperpy * s021 +
                     q0x * q0z * (s001 - s101) - qperpw * qperpy * s101 +
                     qperpx * qperpz * s101 +
                     q0w * (q0y * (-s001 + s101) + q0x * (s011 - s111)) - q0y * q0z * s111 +
                     qperpw * qperpx * s111 + qperpy * qperpz * s111 + q0y * q0y * s121 -
                     qperpx * qperpx * s121 - qperpy * qperpy * s121 +
                     q0x * q0x * (-s021 + s121)) *
                    theta,
                2 *
                    (qperpw * qperpy * s002 - qperpx * qperpz * s002 + q0y * q0z * s012 -
                     qperpw * qperpx * s012 - qperpy * qperpz * s012 - q0y * q0y * s022 +
                     qperpx * qperpx * s022 + qperpy * qperpy * s022 +
                     q0x * q0z * (s002 - s102) - qperpw * qperpy * s102 +
                     qperpx * qperpz * s102 +
                     q0w * (q0y * (-s002 + s102) + q0x * (s012 - s112)) - q0y * q0z * s112 +
                     qperpw * qperpx * s112 + qperpy * qperpz * s112 + q0y * q0y * s122 -
                     qperpx * qperpx * s122 - qperpy * qperpy * s122 +
                     q0x * q0x * (-s022 + s122)) *
                    theta);
            return seg;
        }

        // AnimatedTransform Private Methods
        internal static unsafe void FindZeros(Float c1, Float c2, Float c3, Float c4, Float c5,
                                             Float theta, Interval tInterval,
                                             pstd.span<Float> zeros, int* nZeros, int depth = 8)
        {
            // Compute motion derivative interval
            Interval dadt =
                new Interval(c1) +
                (new Interval(c2) + new Interval(c3) * tInterval) * Cos(new Interval(2 * theta) * tInterval) +
                (new Interval(c4) + new Interval(c5) * tInterval) * Sin(new Interval(2 * theta) * tInterval);

            if (dadt.LowerBound() > 0 || dadt.UpperBound() < 0 ||
                dadt.LowerBound() == dadt.UpperBound())
                return;

            if (depth > 0 && dadt.Width() > 1e-3)
            {
                // Split _tInterval_ and check both resulting intervals
                Float mid = tInterval.Midpoint();
                FindZeros(c1, c2, c3, c4, c5, theta, new Interval(tInterval.LowerBound(), mid), zeros,
                          nZeros, depth - 1);
                FindZeros(c1, c2, c3, c4, c5, theta, new Interval(mid, tInterval.UpperBound()), zeros,
                          nZeros, depth - 1);

            }
            else
            {
                // Use Newton's method to refine zero
                Float tNewton = tInterval.Midpoint();
                for (int i = 0; i < 4; ++i)
                {
                    Float fNewton = c1 + (c2 + c3 * tNewton) * std.cos(2 * theta * tNewton) +
                                    (c4 + c5 * tNewton) * std.sin(2 * theta * tNewton);
                    Float fPrimeNewton =
                        (c3 + 2 * (c4 + c5 * tNewton) * theta) * std.cos(2 * tNewton * theta) +
                        (c5 - 2 * (c2 + c3 * tNewton) * theta) * std.sin(2 * tNewton * theta);
                    if (fNewton == 0 || fPrimeNewton == 0)
                        break;
                    tNewton = tNewton - fNewton / fPrimeNewton;
                }

                if (tNewton >= tInterval.LowerBound() - 1e-3f &&
                    tNewton < tInterval.UpperBound() + 1e-3f)
                {
                    zeros[*nZeros] = tNewton;
                    (*nZeros)++;
                }
            }
        }

    }

}  // namespace pbrt
