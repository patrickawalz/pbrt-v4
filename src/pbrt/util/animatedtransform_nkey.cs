// pbrt is Copyright(c) 1998-2020 Matt Pharr, Wenzel Jakob, and Greg Humphreys.
// The pbrt source code is licensed under the Apache License, Version 2.0.
// SPDX: Apache-2.0
// util/transform.h, util/transform.cpp (AnimatedTransform)

using System;

namespace pbrt
{

    // (not in pbrt-v4) N-key generalisation of pbrt's two-key AnimatedTransform, modelled on the keyframe animation
    // tracks of the original Mitsuba (AnimatedTransform / AnimationTrack in mitsuba/core/track.h): every key is decomposed into
    // translation T, rotation R (a quaternion) and scale S, and each segment between two consecutive keys is interpolated on its
    // own. Before the first and after the last key the transformation is clamped.
    //
    // Decomposed interpolation: T and S linearly, R by a slerp along the shortest arc between the two quaternions of the segment.
    // The bounds (MotionBounds, BoundPointMotion) are those of pbrt: per segment the zeros of the derivative of the motion of a
    // point are found with interval arithmetic and Newton's method; the bounds of the animation are the union of the bounds of
    // its segments. With two keys everything is exactly pbrt's AnimatedTransform (TwoKeyAnimatedTransform).
    //
    // Screw interpolation: the rigid part of the key (R, T) moves by a constant screw motion exp(s * xi), s from 0 to 1 over the
    // segment: the rotation about one fixed line in space by the angle of the segment, and the slide along that line, at constant
    // rates. The scale is interpolated linearly, as for the decomposed interpolation. See docs/animated-transforms.md.
    public sealed unsafe class NKeyAnimatedTransform : AnimatedTransform
    {
        // NKeyAnimatedTransform Public Methods

        // N keys: keyTimes must increase strictly, there must be at least two keys.
        public NKeyAnimatedTransform(Transform[] keyTransforms, Float[] keyTimes,
                                     MotionInterpolation interpolation = MotionInterpolation.Decomposed)
            : this((Transform[])keyTransforms.Clone(), (Float[])keyTimes.Clone(), interpolation, true)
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

        private NKeyAnimatedTransform(Transform[] keyTransforms, Float[] keyTimes, MotionInterpolation interpolation, bool validate)
        {
            if (validate)
                Validate(keyTransforms, keyTimes);
            this.interpolation = interpolation;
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
                    SquareMatrix4 Rm = new SquareMatrix4();
                    Vector3f Ti = new Vector3f();
                    SquareMatrix4 Si = new SquareMatrix4();
                    keyTransforms[i].Decompose(&Ti, &Rm, &Si);
                    T[i] = Ti;
                    S[i] = Si;
                    R[i] = (Quaternion)new Transform(Rm);
                }
            }

            // Every segment follows the shortest arc between its two keys: the sign of the quaternion at
            // the end of the segment is chosen relative to the quaternion at its start (a quaternion and its
            // negation are the same rotation). Each segment is thereby exactly pbrt's two key animation
            // between its keys.
            Rend = new Quaternion[nKeys - 1];
            for (int k = 0; k < nKeys - 1; ++k)
                Rend[k] = Dot(R[k], R[k + 1]) < 0 ? -R[k + 1] : R[k + 1];

            if (interpolation == MotionInterpolation.Screw)
            {
                screws = new ScrewSegment[nKeys - 1];
                for (int k = 0; k < nKeys - 1; ++k)
                    screws[k] = segmentStatic[k] ? null : BuildScrew(k);
                return;
            }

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

        public MotionInterpolation Interpolation
        {
            get
            {
                return interpolation;
            }
        }

        public override bool IsAnimated() { return actuallyAnimated; }

        public override bool HasScale()
        {
            for (int i = 0; i < nKeys; ++i)
                if (keyTransforms[i].HasScale())
                    return true;
            return false;
        }

        // The number of keys
        public override int KeyCount
        {
            get
            {
                return nKeys;
            }
        }

        // The number of segments between consecutive keys
        public override int SegmentCount
        {
            get
            {
                return nKeys - 1;
            }
        }

        public override Transform GetKeyTransform(int i)
        {
            return keyTransforms[i];
        }

        public override Float GetKeyTime(int i)
        {
            return keyTimes[i];
        }

        public override Float SegmentRotationAngle(int segment)
        {
            if (!actuallyAnimated || segmentStatic[segment])
                return 0;
            return 2 * SafeACos(Dot(R[segment], Rend[segment]));
        }

        public override bool IsSimilarity(out Float scale)
        {
            return IsSimilarity(keyTransforms, out scale);
        }

        // Whether every key is a similarity with the same scale, see AnimatedTransform.IsSimilarity
        public static bool IsSimilarity(Transform[] keys, out Float scale)
        {
            scale = 1;
            for (int i = 0; i < keys.Length; ++i)
            {
                SquareMatrix4 m = keys[i].GetMatrix();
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

        public override AnimatedTransform PreMultiply(Transform t)
        {
            Transform[] keys = new Transform[nKeys];
            for (int i = 0; i < nKeys; ++i)
                keys[i] = t * keyTransforms[i];
            return new NKeyAnimatedTransform(keys, keyTimes, interpolation, false);
        }

        public override string ToString()
        {
            string s = $"[ AnimatedTransform startTransform: {startTransform} endTransform: {endTransform} " +
                       $"startTime: {startTime} endTime: {endTime} actuallyAnimated: {actuallyAnimated} keys: {nKeys} " +
                       $"interpolation: {interpolation}";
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

        public override Transform Interpolate(Float time)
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

            return InterpolateSegment(k, time);
        }

        // The transformation at a time strictly inside the segment k
        private Transform InterpolateSegment(int k, Float time)
        {
            Float dt = (time - keyTimes[k]) / (keyTimes[k + 1] - keyTimes[k]);
            if (interpolation == MotionInterpolation.Screw)
                return ScrewInterpolate(screws[k], dt);
            return DecomposedMotion.Interpolate(T[k], T[k + 1], R[k], Rend[k], S[k], S[k + 1], dt);
        }

        // The bounds of the box b over the whole time range: the union of the bounds of the segments
        public override Bounds3f MotionBounds(Bounds3f b)
        {
            if (!actuallyAnimated)
                return startTransform.Apply(b);
            Bounds3f bounds = SegmentMotionBounds(0, b);
            for (int k = 1; k < nKeys - 1; ++k)
                bounds = Union(bounds, SegmentMotionBounds(k, b));
            return bounds;
        }

        // The bounds of the box b over the time range of one segment (between keys segment and segment + 1)
        public override Bounds3f SegmentMotionBounds(int segment, Bounds3f b)
        {
            if (segmentStatic[segment])
                return keyTransforms[segment].Apply(b);
            if (interpolation == MotionInterpolation.Decomposed && !segments[segment].hasRotation)
                return Union(keyTransforms[segment].Apply(b), keyTransforms[segment + 1].Apply(b));
            // Return motion bounds accounting for animated rotation
            Bounds3f bounds = new Bounds3f();
            for (int corner = 0; corner < 8; ++corner)
                bounds = Union(bounds, SegmentBoundPointMotion(segment, b.Corner(corner)));
            return bounds;
        }

        // The bounds of the motion of the point p over the whole time range
        public override Bounds3f BoundPointMotion(Point3f p)
        {
            if (!actuallyAnimated)
                return new Bounds3f(startTransform.Apply(p));
            Bounds3f bounds = SegmentBoundPointMotion(0, p);
            for (int k = 1; k < nKeys - 1; ++k)
                bounds = Union(bounds, SegmentBoundPointMotion(k, p));
            return bounds;
        }

        // The bounds of the motion of the point p over the time range of one segment
        public override Bounds3f SegmentBoundPointMotion(int segment, Point3f p)
        {
            if (segmentStatic[segment])
                return new Bounds3f(keyTransforms[segment].Apply(p));
            if (interpolation == MotionInterpolation.Screw)
                return ScrewBoundPointMotion(screws[segment], keyTransforms[segment], keyTransforms[segment + 1], p);
            return DecomposedMotion.BoundPointMotion(segments[segment], keyTransforms[segment], keyTransforms[segment + 1],
                                                     keyTimes[segment], keyTimes[segment + 1],
                                                     T[segment], T[segment + 1], R[segment], Rend[segment],
                                                     S[segment], S[segment + 1], p);
        }

        // ------------------------------------------------------------------------------------------
        // Screw interpolation

        // One segment of the screw interpolation. The motion of the rigid part is D(s) = exp(s * xi) with the twist
        // xi = (omega, v), omega = theta * axis: D(s) x = Rot(axis, s * theta) x + V(s * theta) (s * v), and D(1) takes the
        // rigid part of the key k to the one of the key k + 1. Pivot free: there is no point on the axis that gets divided by
        // sin(theta), so a rotation that goes to zero is a plain translation.
        private sealed class ScrewSegment
        {
            public Vector3f axis;
            public Float theta;
            public Vector3f v;
            public Transform rigid;         // Translate(T[k]) * Rotate(R[k]): the rigid part of the key k
            public bool scaleChanges;       // S[k] differs from S[k + 1]
            public SquareMatrix4 S0, S1;
            public bool hasScale;           // S[k] or S[k + 1] is not the identity
            public Transform scale;         // the scale when it does not change
        }

        private ScrewSegment BuildScrew(int k)
        {
            ScrewSegment screw = new ScrewSegment();
            screw.rigid = Translate(T[k]) * new Transform(R[k]);

            // The rotation and the translation that take the rigid part of the key k to the one of the key k + 1:
            // D(1) = [Rrel, trel] with Rrel = R[k + 1] R[k]^T and trel = T[k + 1] - Rrel T[k]
            Transform rotationStart = new Transform(R[k]);
            Transform rotationEnd = new Transform(Rend[k]);
            Transform relative = rotationEnd * Inverse(rotationStart);
            Quaternion q = (Quaternion)relative;
            if (q.w < 0)
                q = -q;
            Float sinHalf = Length(q.v);
            screw.theta = 2 * std.atan2(sinHalf, q.w);
            screw.axis = sinHalf > 1e-12f ? q.v / sinHalf : new Vector3f(0, 0, 1);
            if (!(screw.theta > 0))
                screw.theta = 0;
            Vector3f trel = T[k + 1] - relative.Apply(T[k]);

            // The twist: v = V(theta)^-1 trel, V^-1 = I - theta / 2 [a]x + E(theta) [a]x^2 with
            // E = 1 - theta sin(theta) / (2 (1 - cos(theta))) (theta^2 / 12 for a small angle)
            Float theta = screw.theta;
            Float E = theta < 1e-3f ? theta * theta / 12 : 1 - theta * std.sin(theta) / (2 * (1 - std.cos(theta)));
            Vector3f axisCrossT = Cross(screw.axis, trel);
            screw.v = trel - (theta / 2) * axisCrossT + E * Cross(screw.axis, axisCrossT);

            screw.S0 = S[k];
            screw.S1 = S[k + 1];
            screw.scaleChanges = S[k] != S[k + 1];
            screw.hasScale = !S[k].IsIdentity() || !S[k + 1].IsIdentity();
            if (!screw.scaleChanges && screw.hasScale)
                screw.scale = new Transform(S[k]);
            return screw;
        }

        // The rotation matrix about the axis by phi and the translation of D at s: x -> Rot x + t. rot is row major 3x3.
        private static void ScrewMotion(ScrewSegment screw, Float s, out Float rot00, out Float rot01, out Float rot02,
                                        out Float rot10, out Float rot11, out Float rot12,
                                        out Float rot20, out Float rot21, out Float rot22, out Vector3f translation)
        {
            Float phi = s * screw.theta;
            Float sinPhi = std.sin(phi);
            Float cosPhi = std.cos(phi);
            Vector3f a = screw.axis;
            Float oneMinusCos = 1 - cosPhi;
            rot00 = cosPhi + a.x * a.x * oneMinusCos;
            rot01 = a.x * a.y * oneMinusCos - a.z * sinPhi;
            rot02 = a.x * a.z * oneMinusCos + a.y * sinPhi;
            rot10 = a.y * a.x * oneMinusCos + a.z * sinPhi;
            rot11 = cosPhi + a.y * a.y * oneMinusCos;
            rot12 = a.y * a.z * oneMinusCos - a.x * sinPhi;
            rot20 = a.z * a.x * oneMinusCos - a.y * sinPhi;
            rot21 = a.z * a.y * oneMinusCos + a.x * sinPhi;
            rot22 = cosPhi + a.z * a.z * oneMinusCos;

            // t = V(phi) (s v), V = I + P [a]x + Q [a]x^2 with P = (1 - cos(phi)) / phi, Q = (phi - sin(phi)) / phi
            Float P, Q;
            if (phi < 1e-3f)
            {
                P = phi / 2 - phi * phi * phi / 24;
                Q = phi * phi / 6 - phi * phi * phi * phi / 120;
            }
            else
            {
                P = oneMinusCos / phi;
                Q = (phi - sinPhi) / phi;
            }
            Vector3f sv = s * screw.v;
            Vector3f aCrossV = Cross(a, sv);
            translation = sv + P * aCrossV + Q * Cross(a, aCrossV);
        }

        // The transformation at dt (0 to 1) of the segment: D(dt) * rigid part of the key * scale(dt)
        private static Transform ScrewInterpolate(ScrewSegment screw, Float dt)
        {
            Float r00, r01, r02, r10, r11, r12, r20, r21, r22;
            Vector3f t;
            ScrewMotion(screw, dt, out r00, out r01, out r02, out r10, out r11, out r12, out r20, out r21, out r22, out t);
            SquareMatrix4 d = new SquareMatrix4(r00, r01, r02, t.x,
                                                r10, r11, r12, t.y,
                                                r20, r21, r22, t.z,
                                                0, 0, 0, 1);
            // The inverse of a rigid motion: the transposed rotation, and -R^T t
            SquareMatrix4 dInv = new SquareMatrix4(r00, r10, r20, -(r00 * t.x + r10 * t.y + r20 * t.z),
                                                   r01, r11, r21, -(r01 * t.x + r11 * t.y + r21 * t.z),
                                                   r02, r12, r22, -(r02 * t.x + r12 * t.y + r22 * t.z),
                                                   0, 0, 0, 1);
            Transform result = new Transform(d, dInv) * screw.rigid;
            if (screw.scaleChanges)
                result = result * new Transform((1 - dt) * screw.S0 + dt * screw.S1);
            else if (screw.hasScale)
                result = result * screw.scale;
            return result;
        }

        // The position at s (0 to 1) of the point whose position before the screw motion is y = rigid part (scale(s) p)
        private static Point3f ScrewPosition(ScrewSegment screw, Point3f y, Float s)
        {
            Float r00, r01, r02, r10, r11, r12, r20, r21, r22;
            Vector3f t;
            ScrewMotion(screw, s, out r00, out r01, out r02, out r10, out r11, out r12, out r20, out r21, out r22, out t);
            return new Point3f(r00 * y.x + r01 * y.y + r02 * y.z + t.x,
                               r10 * y.x + r11 * y.y + r12 * y.z + t.y,
                               r20 * y.x + r21 * y.y + r22 * y.z + t.z);
        }

        // The bounds of the motion of the point p over the segment, exact like pbrt's: the positions at the two keys and at the
        // zeros of the motion derivative. With y(s) = y0 + s w the position of the point before the screw motion (linear in s,
        // also when the scale changes), x(s) = Rot(a, s theta) y(s) + V(s theta) (s v) and, with Rot(a, phi) y = a (a.y) +
        // (y - a (a.y)) cos(phi) + (a x y) sin(phi) and s V(s theta) v = s a (a.v) + (1 - cos(phi)) (a x v) / theta -
        // sin(phi) (a (a.v) - v) / theta, every coordinate of the motion derivative has the form of pbrt's
        //     c1 + (c2 + c3 s) cos(theta s) + (c4 + c5 s) sin(theta s)
        // with the constants below (no division by theta: they are finite for every rotation). So FindZeros of pbrt (interval
        // arithmetic and Newton's method; its argument is half of the frequency) finds the zeros.
        private static Bounds3f ScrewBoundPointMotion(ScrewSegment screw, Transform keyStart, Transform keyEnd, Point3f p)
        {
            Point3f pStart = keyStart.Apply(p);
            Point3f pEnd = keyEnd.Apply(p);
            Bounds3f bounds = new Bounds3f(pStart, pEnd);
            Float theta = screw.theta;

            // Without rotation the motion is a translation (plus the linear scale): the keys bound it
            if (theta == 0)
                return bounds;

            // The positions of the point before the screw motion at the two ends (the scale at the start and at the end)
            Point3f y0p = screw.rigid.Apply(screw.hasScale ? new Transform(screw.S0).Apply(p) : p);
            Point3f y1p = screw.rigid.Apply(screw.hasScale ? new Transform(screw.S1).Apply(p) : p);
            Vector3f y0 = new Vector3f(y0p.x, y0p.y, y0p.z);
            Vector3f w = y1p - y0p;
            Vector3f a = screw.axis;
            Vector3f v = screw.v;
            Float aw = Dot(a, w);
            Float ay0 = Dot(a, y0);
            Float av = Dot(a, v);
            Vector3f aCrossW = Cross(a, w);
            Vector3f aCrossV = Cross(a, v);
            Vector3f aCrossY0 = Cross(a, y0);
            Vector3f c1 = a * (aw + av);
            Vector3f c2 = w - a * aw + theta * aCrossY0 - a * av + v;
            Vector3f c3 = theta * aCrossW;
            Vector3f c4 = aCrossW - theta * (y0 - a * ay0) + aCrossV;
            Vector3f c5 = -theta * (w - a * aw);

            for (int c = 0; c < 3; ++c)
            {
                Float[] zeros = new Float[16];
                int nZeros = 0;
                unsafe
                {
                    DecomposedMotion.FindZeros(Component(c1, c), Component(c2, c), Component(c3, c), Component(c4, c),
                                               Component(c5, c), theta / 2, new Interval(0, 1), new pstd.span<Float>(zeros),
                                               &nZeros);
                }
                CHECK_LE(nZeros, zeros.Length);
                for (int i = 0; i < nZeros; ++i)
                {
                    Float s = zeros[i];
                    if (s <= 0 || s >= 1)
                        continue;       // the keys are in the bounds already
                    Point3f y = new Point3f(y0.x + s * w.x, y0.y + s * w.y, y0.z + s * w.z);
                    bounds = Union(bounds, ScrewPosition(screw, y, s));
                }
            }
            return bounds;
        }

        private static Float Component(Vector3f v, int c)
        {
            return c == 0 ? v.x : (c == 1 ? v.y : v.z);
        }

        // NKeyAnimatedTransform Private Members
        private MotionInterpolation interpolation = MotionInterpolation.Decomposed;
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
        private ScrewSegment[] screws;
    }

}  // namespace pbrt
