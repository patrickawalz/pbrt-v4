// pbrt is Copyright(c) 1998-2020 Matt Pharr, Wenzel Jakob, and Greg Humphreys.
// The pbrt source code is licensed under the Apache License, Version 2.0.
// SPDX: Apache-2.0
// util/transform.h, util/transform.cpp
//
// C++ operator()(x) overloads are exposed as Apply(x); Float* parameters stay pointers.

using System;
using System.Runtime.CompilerServices;

namespace pbrt
{
    public static unsafe partial class pbrt
    {
        public static Transform Inverse(Transform t)
        {
            return new Transform(t.GetInverseMatrix(), t.GetMatrix());
        }

        public static Transform Transpose(Transform t)
        {
            return new Transform(Transpose(t.GetMatrix()), Transpose(t.GetInverseMatrix()));
        }

        public static Transform Rotate(Float sinTheta, Float cosTheta, Vector3f axis)
        {
            Vector3f a = Normalize(axis);
            SquareMatrix4 m = new SquareMatrix4();
            // Compute rotation of first basis vector
            m[0][0] = a.x * a.x + (1 - a.x * a.x) * cosTheta;
            m[0][1] = a.x * a.y * (1 - cosTheta) - a.z * sinTheta;
            m[0][2] = a.x * a.z * (1 - cosTheta) + a.y * sinTheta;
            m[0][3] = 0;

            // Compute rotations of second and third basis vectors
            m[1][0] = a.x * a.y * (1 - cosTheta) + a.z * sinTheta;
            m[1][1] = a.y * a.y + (1 - a.y * a.y) * cosTheta;
            m[1][2] = a.y * a.z * (1 - cosTheta) - a.x * sinTheta;
            m[1][3] = 0;

            m[2][0] = a.x * a.z * (1 - cosTheta) - a.y * sinTheta;
            m[2][1] = a.y * a.z * (1 - cosTheta) + a.x * sinTheta;
            m[2][2] = a.z * a.z + (1 - a.z * a.z) * cosTheta;
            m[2][3] = 0;

            return new Transform(m, Transpose(m));
        }

        public static Transform Rotate(Float theta, Vector3f axis)
        {
            Float sinTheta = std.sin(Radians(theta));
            Float cosTheta = std.cos(Radians(theta));
            return Rotate(sinTheta, cosTheta, axis);
        }

        public static Transform RotateFromTo(Vector3f from, Vector3f to)
        {
            // Compute intermediate vector for vector reflection
            Vector3f refl;
            if (std.abs(from.x) < 0.72f && std.abs(to.x) < 0.72f)
                refl = new Vector3f(1, 0, 0);
            else if (std.abs(from.y) < 0.72f && std.abs(to.y) < 0.72f)
                refl = new Vector3f(0, 1, 0);
            else
                refl = new Vector3f(0, 0, 1);

            // Initialize matrix _r_ for rotation
            Vector3f u = refl - from, v = refl - to;
            SquareMatrix4 r = new SquareMatrix4();
            for (int i = 0; i < 3; ++i)
                for (int j = 0; j < 3; ++j)
                    // Initialize matrix element _r[i][j]_
                    r[i][j] = ((i == j) ? 1 : 0) - 2 / Dot(u, u) * u[i] * u[j] -
                              2 / Dot(v, v) * v[i] * v[j] +
                              4 * Dot(u, v) / (Dot(u, u) * Dot(v, v)) * v[i] * u[j];

            return new Transform(r, Transpose(r));
        }

        // Transform Function Definitions
        public static Transform Translate(Vector3f delta)
        {
            SquareMatrix4 m = new SquareMatrix4(1, 0, 0, delta.x,
                                                0, 1, 0, delta.y,
                                                0, 0, 1, delta.z,
                                                0, 0, 0, 1);
            SquareMatrix4 minv = new SquareMatrix4(1, 0, 0, -delta.x,
                                                   0, 1, 0, -delta.y,
                                                   0, 0, 1, -delta.z,
                                                   0, 0, 0, 1);
            return new Transform(m, minv);
        }

        public static Transform Scale(Float x, Float y, Float z)
        {
            SquareMatrix4 m = new SquareMatrix4(x, 0, 0, 0,
                                                0, y, 0, 0,
                                                0, 0, z, 0,
                                                0, 0, 0, 1);
            SquareMatrix4 minv = new SquareMatrix4(1 / x, 0, 0, 0,
                                                   0, 1 / y, 0, 0,
                                                   0, 0, 1 / z, 0,
                                                   0, 0, 0, 1);
            return new Transform(m, minv);
        }

        public static Transform RotateX(Float theta)
        {
            Float sinTheta = std.sin(Radians(theta));
            Float cosTheta = std.cos(Radians(theta));
            SquareMatrix4 m = new SquareMatrix4(1, 0, 0, 0,
                                                0, cosTheta, -sinTheta, 0,
                                                0, sinTheta, cosTheta, 0,
                                                0, 0, 0, 1);
            return new Transform(m, Transpose(m));
        }

        public static Transform RotateY(Float theta)
        {
            Float sinTheta = std.sin(Radians(theta));
            Float cosTheta = std.cos(Radians(theta));
            SquareMatrix4 m = new SquareMatrix4(cosTheta, 0, sinTheta, 0,
                                                0, 1, 0, 0,
                                                -sinTheta, 0, cosTheta, 0,
                                                0, 0, 0, 1);
            return new Transform(m, Transpose(m));
        }

        public static Transform RotateZ(Float theta)
        {
            Float sinTheta = std.sin(Radians(theta));
            Float cosTheta = std.cos(Radians(theta));
            SquareMatrix4 m = new SquareMatrix4(cosTheta, -sinTheta, 0, 0,
                                                sinTheta, cosTheta, 0, 0,
                                                0, 0, 1, 0,
                                                0, 0, 0, 1);
            return new Transform(m, Transpose(m));
        }

        public static Transform LookAt(Point3f pos, Point3f look, Vector3f up)
        {
            SquareMatrix4 worldFromCamera = new SquareMatrix4();
            // Initialize fourth column of viewing matrix
            worldFromCamera[0][3] = pos.x;
            worldFromCamera[1][3] = pos.y;
            worldFromCamera[2][3] = pos.z;
            worldFromCamera[3][3] = 1;

            // Initialize first three columns of viewing matrix
            Vector3f dir = Normalize(look - pos);
            if (Length(Cross(Normalize(up), dir)) == 0)
                LOG_FATAL(string.Format("LookAt: \"up\" vector ({0}, {1}, {2}) and viewing direction " +
                          "({3}, {4}, {5}) " +
                          "passed to LookAt are pointing in the same direction.",
                          up.x, up.y, up.z, dir.x, dir.y, dir.z));

            Vector3f right = Normalize(Cross(Normalize(up), dir));
            Vector3f newUp = Cross(dir, right);
            worldFromCamera[0][0] = right.x;
            worldFromCamera[1][0] = right.y;
            worldFromCamera[2][0] = right.z;
            worldFromCamera[3][0] = 0;
            worldFromCamera[0][1] = newUp.x;
            worldFromCamera[1][1] = newUp.y;
            worldFromCamera[2][1] = newUp.z;
            worldFromCamera[3][1] = 0;
            worldFromCamera[0][2] = dir.x;
            worldFromCamera[1][2] = dir.y;
            worldFromCamera[2][2] = dir.z;
            worldFromCamera[3][2] = 0;

            SquareMatrix4 cameraFromWorld = InvertOrExit(worldFromCamera);
            return new Transform(cameraFromWorld, worldFromCamera);
        }

        public static Transform Orthographic(Float zNear, Float zFar)
        {
            return Scale(1, 1, 1 / (zFar - zNear)) * Translate(new Vector3f(0, 0, -zNear));
        }

        public static Transform Perspective(Float fov, Float n, Float f)
        {
            // Perform projective divide for perspective projection
            SquareMatrix4 persp = new SquareMatrix4(1, 0, 0, 0,
                                                    0, 1, 0, 0,
                                                    0, 0, f / (f - n), -f * n / (f - n),
                                                    0, 0, 1, 0);

            // Scale canonical perspective view to specified field of view
            Float invTanAng = 1 / std.tan(Radians(fov) / 2);
            return Scale(invTanAng, invTanAng, 1) * new Transform(persp);
        }
    }


    // Transform Definition
    public unsafe struct Transform
    {
        // Transform Public Methods
        public Transform()
        {
            m = new SquareMatrix4();
            mInv = new SquareMatrix4();
        }

        public Transform(SquareMatrix4 m)
        {
            this.m = m;
            mInv = default;
            pstd.optional<SquareMatrix4> inv = Inverse(m);
            if (inv)
                mInv = inv.value();
            else
            {
                // Initialize _mInv_ with NaNs
                Float NaN = Float.NaN;
                for (int i = 0; i < 4; ++i)
                    for (int j = 0; j < 4; ++j)
                        mInv[i][j] = NaN;
            }
        }

        public unsafe Transform(Float[,] mat) : this(MakeMatrix(mat)) { }
        private static SquareMatrix4 MakeMatrix(Float[,] mat)
        {
            SquareMatrix4 r = new SquareMatrix4();
            for (int i = 0; i < 4; ++i)
                for (int j = 0; j < 4; ++j)
                    r[i][j] = mat[i, j];
            return r;
        }

        public Transform(SquareMatrix4 m, SquareMatrix4 mInv)
        {
            this.m = m;
            this.mInv = mInv;
        }

        public SquareMatrix4 GetMatrix() { return m; }
        public SquareMatrix4 GetInverseMatrix() { return mInv; }

        public static bool operator ==(Transform a, Transform t) { return t.m == a.m; }
        public static bool operator !=(Transform a, Transform t) { return t.m != a.m; }
        public override bool Equals(object o) { return o is Transform t && this == t; }
        public override int GetHashCode() { return m.GetHashCode(); }

        public Transform(Frame frame)
            : this(new SquareMatrix4(frame.x.x, frame.x.y, frame.x.z, 0, frame.y.x, frame.y.y,
                                     frame.y.z, 0, frame.z.x, frame.z.y, frame.z.z, 0, 0, 0, 0,
                                     1))
        { }

        public Transform(Quaternion q)
        {
            Float xx = q.v.x * q.v.x, yy = q.v.y * q.v.y, zz = q.v.z * q.v.z;
            Float xy = q.v.x * q.v.y, xz = q.v.x * q.v.z, yz = q.v.y * q.v.z;
            Float wx = q.v.x * q.w, wy = q.v.y * q.w, wz = q.v.z * q.w;

            mInv = new SquareMatrix4();
            mInv[0][0] = 1 - 2 * (yy + zz);
            mInv[0][1] = 2 * (xy + wz);
            mInv[0][2] = 2 * (xz - wy);
            mInv[1][0] = 2 * (xy - wz);
            mInv[1][1] = 1 - 2 * (xx + zz);
            mInv[1][2] = 2 * (yz + wx);
            mInv[2][0] = 2 * (xz + wy);
            mInv[2][1] = 2 * (yz - wx);
            mInv[2][2] = 1 - 2 * (xx + yy);

            // Transpose since we are left-handed.  Ugh.
            m = Transpose(mInv);
        }

        // Transform::operator()(Point3<T>)
        public Point3f Apply(Point3f p)
        {
            Float xp = m[0][0] * p.x + m[0][1] * p.y + m[0][2] * p.z + m[0][3];
            Float yp = m[1][0] * p.x + m[1][1] * p.y + m[1][2] * p.z + m[1][3];
            Float zp = m[2][0] * p.x + m[2][1] * p.y + m[2][2] * p.z + m[2][3];
            Float wp = m[3][0] * p.x + m[3][1] * p.y + m[3][2] * p.z + m[3][3];
            if (wp == 1)
                return new Point3f(xp, yp, zp);
            else
                return new Point3f(xp, yp, zp) / wp;
        }

        // Transform::operator()(Vector3<T>)
        public Vector3f Apply(Vector3f v)
        {
            return new Vector3f(m[0][0] * v.x + m[0][1] * v.y + m[0][2] * v.z,
                                m[1][0] * v.x + m[1][1] * v.y + m[1][2] * v.z,
                                m[2][0] * v.x + m[2][1] * v.y + m[2][2] * v.z);
        }

        // Transform::operator()(Normal3<T>)
        public Normal3f Apply(Normal3f n)
        {
            Float x = n.x, y = n.y, z = n.z;
            return new Normal3f(mInv[0][0] * x + mInv[1][0] * y + mInv[2][0] * z,
                                mInv[0][1] * x + mInv[1][1] * y + mInv[2][1] * z,
                                mInv[0][2] * x + mInv[1][2] * y + mInv[2][2] * z);
        }

        // Transform Inline Method Definitions
        public unsafe Ray Apply(Ray r, Float* tMax = null)
        {
            Point3fi o = Apply(new Point3fi(r.o));
            Vector3f d = Apply(r.d);
            // Offset ray origin to edge of error bounds and compute _tMax_
            Float lengthSquared = LengthSquared(d);
            if (lengthSquared > 0)
            {
                Float dt = Dot(Abs(d), o.Error()) / lengthSquared;
                o += d * dt;
                if (tMax != null)
                    *tMax -= dt;
            }

            return new Ray((Point3f)o, d, r.time);
        }

        public unsafe RayDifferential Apply(RayDifferential r, Float* tMax = null)
        {
            Ray tr = Apply(new Ray(r), tMax);
            RayDifferential ret = new RayDifferential(tr.o, tr.d, tr.time);
            ret.hasDifferentials = r.hasDifferentials;
            ret.rxOrigin = Apply(r.rxOrigin);
            ret.ryOrigin = Apply(r.ryOrigin);
            ret.rxDirection = Apply(r.rxDirection);
            ret.ryDirection = Apply(r.ryDirection);
            return ret;
        }

        public Bounds3f Apply(Bounds3f b)
        {
            Transform M = this;
            Bounds3f bt = new Bounds3f();
            for (int i = 0; i < 8; ++i)
                bt = Union(bt, M.Apply(b.Corner(i)));
            return bt;
        }

        public static Transform operator *(Transform t1, Transform t2)
        {
            return new Transform(t1.m * t2.m, t2.mInv * t1.mInv);
        }

        public bool IsIdentity() { return m.IsIdentity(); }

        public bool HasScale(Float tolerance = 1e-3f)
        {
            Float la2 = LengthSquared(Apply(new Vector3f(1, 0, 0)));
            Float lb2 = LengthSquared(Apply(new Vector3f(0, 1, 0)));
            Float lc2 = LengthSquared(Apply(new Vector3f(0, 0, 1)));
            return (std.abs(la2 - 1) > tolerance || std.abs(lb2 - 1) > tolerance ||
                    std.abs(lc2 - 1) > tolerance);
        }

        public Interaction ApplyInverse(Interaction @in)
        {
            Interaction ret = new Interaction();
            Transform t = Inverse(this);
            ret.pi = t.Apply(@in.pi);
            // Transform remaining members of _Interaction_
            ret.n = t.Apply(@in.n);
            if (LengthSquared(ret.n) > 0)
                ret.n = Normalize(ret.n);
            ret.uv = @in.uv;
            ret.wo = t.Apply(@in.wo);
            if (LengthSquared(ret.wo) > 0)
                ret.wo = Normalize(ret.wo);
            ret.time = @in.time;
            ret.mediumInterface = @in.mediumInterface;
            return ret;
        }

        // Transform::operator Quaternion()
        public static explicit operator Quaternion(Transform t)
        {
            SquareMatrix4 m = t.m;
            Float trace = m[0][0] + m[1][1] + m[2][2];
            Quaternion quat = new Quaternion();
            if (trace > 0f)
            {
                // Compute w from matrix trace, then xyz
                Float s = std.sqrt(trace + 1.0f);
                quat.w = s / 2.0f;
                s = 0.5f / s;
                quat.v.x = (m[2][1] - m[1][2]) * s;
                quat.v.y = (m[0][2] - m[2][0]) * s;
                quat.v.z = (m[1][0] - m[0][1]) * s;
            }
            else
            {
                // Compute largest of $x$, $y$, or $z$, then remaining components
                int[] nxt = { 1, 2, 0 };
                Float[] q = new Float[3];
                int i = 0;
                if (m[1][1] > m[0][0])
                    i = 1;
                if (m[2][2] > m[i][i])
                    i = 2;
                int j = nxt[i];
                int k = nxt[j];
                Float s = SafeSqrt((m[i][i] - (m[j][j] + m[k][k])) + 1.0f);
                q[i] = s * 0.5f;
                if (s != 0f)
                    s = 0.5f / s;
                quat.w = (m[k][j] - m[j][k]) * s;
                q[j] = (m[j][i] + m[i][j]) * s;
                q[k] = (m[k][i] + m[i][k]) * s;
                quat.v.x = q[0];
                quat.v.y = q[1];
                quat.v.z = q[2];
            }
            return quat;
        }

        public SurfaceInteraction ApplyInverse(SurfaceInteraction si)
        {
            SurfaceInteraction ret = new SurfaceInteraction();
            // Transform _p_ and _pError_ in _SurfaceInteraction_
            ret.pi = Apply(si.pi);

            // Transform remaining members of _SurfaceInteraction_
            Transform t = Inverse(this);
            ret.n = Normalize(t.Apply(si.n));
            ret.wo = Normalize(t.Apply(si.wo));
            ret.time = si.time;
            ret.mediumInterface = si.mediumInterface;
            ret.uv = si.uv;
            ret.dpdu = t.Apply(si.dpdu);
            ret.dpdv = t.Apply(si.dpdv);
            ret.dndu = t.Apply(si.dndu);
            ret.dndv = t.Apply(si.dndv);
            ret.shading.n = Normalize(t.Apply(si.shading.n));
            // (the derivatives of the normal are transformed as the normal is, without its normalisation: the length that they belong to)
            Float transformedNormalLength = Length(t.Apply(si.shading.n));
            Float sourceNormalLength = si.shading.interpolatedNormalLength > 0 ? si.shading.interpolatedNormalLength : 1;
            ret.shading.interpolatedNormalLength = si.shading.interpolatedNormalLength > 0 || std.abs(transformedNormalLength - 1) > 1e-6f
                                                       ? sourceNormalLength * transformedNormalLength : 0;
            ret.shading.differentialsExact = si.shading.differentialsExact;
            ret.shading.dpdu = t.Apply(si.shading.dpdu);
            ret.shading.dpdv = t.Apply(si.shading.dpdv);
            ret.shading.dndu = t.Apply(si.shading.dndu);
            ret.shading.dndv = t.Apply(si.shading.dndv);
            ret.dudx = si.dudx;
            ret.dvdx = si.dvdx;
            ret.dudy = si.dudy;
            ret.dvdy = si.dvdy;
            ret.dpdx = t.Apply(si.dpdx);
            ret.dpdy = t.Apply(si.dpdy);
            ret.material = si.material;
            ret.areaLight = si.areaLight;
            ret.shading.n = FaceForward(ret.shading.n, ret.n);
            ret.faceIndex = si.faceIndex;
            ret.edgeKind = si.edgeKind;
            ret.edgeCoordinates = si.edgeCoordinates;
            ret.edgeU = t.Apply(si.edgeU);
            ret.edgeV = t.Apply(si.edgeV);
            ret.objectId = si.objectId;
            ret.uvTriangleMesh = si.uvTriangleMesh;
            ret.uvPatchMesh = si.uvPatchMesh;
            ret.uvPrimitive = si.uvPrimitive;
            ret.uvParameter = si.uvParameter;
            return ret;
        }

        public Interaction Apply(Interaction @in)
        {
            Interaction ret = new Interaction();
            ret.pi = Apply(@in.pi);
            // Transform remaining members of _Interaction_
            ret.n = Apply(@in.n);
            if (LengthSquared(ret.n) > 0)
                ret.n = Normalize(ret.n);
            ret.uv = @in.uv;
            ret.wo = Apply(@in.wo);
            if (LengthSquared(ret.wo) > 0)
                ret.wo = Normalize(ret.wo);
            ret.time = @in.time;
            ret.mediumInterface = @in.mediumInterface;
            return ret;
        }

        public Point3fi ApplyInverse(Point3fi p)
        {
            Float x = (Float)p.x, y = (Float)p.y, z = (Float)p.z;
            // Transform _Point3fi_ _p_ by _mInv_
            Float xp = (mInv[0][0] * x + mInv[0][1] * y) + (mInv[0][2] * z + mInv[0][3]);
            Float yp = (mInv[1][0] * x + mInv[1][1] * y) + (mInv[1][2] * z + mInv[1][3]);
            Float zp = (mInv[2][0] * x + mInv[2][1] * y) + (mInv[2][2] * z + mInv[2][3]);
            Float wp = (mInv[3][0] * x + mInv[3][1] * y) + (mInv[3][2] * z + mInv[3][3]);

            // Compute absolute error for transformed point
            Vector3f pOutError = new Vector3f();
            if (p.IsExact())
            {
                pOutError.x = gamma(3) * (std.abs(mInv[0][0] * x) + std.abs(mInv[0][1] * y) +
                                          std.abs(mInv[0][2] * z));
                pOutError.y = gamma(3) * (std.abs(mInv[1][0] * x) + std.abs(mInv[1][1] * y) +
                                          std.abs(mInv[1][2] * z));
                pOutError.z = gamma(3) * (std.abs(mInv[2][0] * x) + std.abs(mInv[2][1] * y) +
                                          std.abs(mInv[2][2] * z));
            }
            else
            {
                // Compute error for transformed approximate _p_
                Vector3f pInError = p.Error();
                pOutError.x = (gamma(3) + 1) * (std.abs(mInv[0][0]) * pInError.x +
                                                std.abs(mInv[0][1]) * pInError.y +
                                                std.abs(mInv[0][2]) * pInError.z) +
                              gamma(3) * (std.abs(mInv[0][0] * x) + std.abs(mInv[0][1] * y) +
                                          std.abs(mInv[0][2] * z) + std.abs(mInv[0][3]));
                pOutError.y = (gamma(3) + 1) * (std.abs(mInv[1][0]) * pInError.x +
                                                std.abs(mInv[1][1]) * pInError.y +
                                                std.abs(mInv[1][2]) * pInError.z) +
                              gamma(3) * (std.abs(mInv[1][0] * x) + std.abs(mInv[1][1] * y) +
                                          std.abs(mInv[1][2] * z) + std.abs(mInv[1][3]));
                pOutError.z = (gamma(3) + 1) * (std.abs(mInv[2][0]) * pInError.x +
                                                std.abs(mInv[2][1]) * pInError.y +
                                                std.abs(mInv[2][2]) * pInError.z) +
                              gamma(3) * (std.abs(mInv[2][0] * x) + std.abs(mInv[2][1] * y) +
                                          std.abs(mInv[2][2] * z) + std.abs(mInv[2][3]));
            }

            if (wp == 1)
                return new Point3fi(new Point3f(xp, yp, zp), pOutError);
            else
                return new Point3fi(new Point3f(xp, yp, zp), pOutError) / wp;
        }

        public SurfaceInteraction Apply(SurfaceInteraction si)
        {
            SurfaceInteraction ret = new SurfaceInteraction();
            Transform t = this;
            // Transform _p_ and _pError_ in _SurfaceInteraction_
            ret.pi = t.Apply(si.pi);

            // Transform remaining members of _SurfaceInteraction_
            ret.n = Normalize(t.Apply(si.n));
            ret.wo = Normalize(t.Apply(si.wo));
            ret.time = si.time;
            ret.mediumInterface = si.mediumInterface;
            ret.uv = si.uv;
            ret.dpdu = t.Apply(si.dpdu);
            ret.dpdv = t.Apply(si.dpdv);
            ret.dndu = t.Apply(si.dndu);
            ret.dndv = t.Apply(si.dndv);
            ret.shading.n = Normalize(t.Apply(si.shading.n));
            // (the derivatives of the normal are transformed as the normal is, without its normalisation: the length that they belong to)
            Float transformedNormalLength = Length(t.Apply(si.shading.n));
            Float sourceNormalLength = si.shading.interpolatedNormalLength > 0 ? si.shading.interpolatedNormalLength : 1;
            ret.shading.interpolatedNormalLength = si.shading.interpolatedNormalLength > 0 || std.abs(transformedNormalLength - 1) > 1e-6f
                                                       ? sourceNormalLength * transformedNormalLength : 0;
            ret.shading.differentialsExact = si.shading.differentialsExact;
            ret.shading.dpdu = t.Apply(si.shading.dpdu);
            ret.shading.dpdv = t.Apply(si.shading.dpdv);
            ret.shading.dndu = t.Apply(si.shading.dndu);
            ret.shading.dndv = t.Apply(si.shading.dndv);
            ret.dudx = si.dudx;
            ret.dvdx = si.dvdx;
            ret.dudy = si.dudy;
            ret.dvdy = si.dvdy;
            ret.dpdx = t.Apply(si.dpdx);
            ret.dpdy = t.Apply(si.dpdy);
            ret.material = si.material;
            ret.areaLight = si.areaLight;
            ret.shading.n = FaceForward(ret.shading.n, ret.n);
            ret.faceIndex = si.faceIndex;
            ret.edgeKind = si.edgeKind;
            ret.edgeCoordinates = si.edgeCoordinates;
            ret.edgeU = t.Apply(si.edgeU);
            ret.edgeV = t.Apply(si.edgeV);
            ret.objectId = si.objectId;
            ret.uvTriangleMesh = si.uvTriangleMesh;
            ret.uvPatchMesh = si.uvPatchMesh;
            ret.uvPrimitive = si.uvPrimitive;
            ret.uvParameter = si.uvParameter;
            return ret;
        }

        public Point3f ApplyInverse(Point3f p)
        {
            Float x = p.x, y = p.y, z = p.z;
            Float xp = (mInv[0][0] * x + mInv[0][1] * y) + (mInv[0][2] * z + mInv[0][3]);
            Float yp = (mInv[1][0] * x + mInv[1][1] * y) + (mInv[1][2] * z + mInv[1][3]);
            Float zp = (mInv[2][0] * x + mInv[2][1] * y) + (mInv[2][2] * z + mInv[2][3]);
            Float wp = (mInv[3][0] * x + mInv[3][1] * y) + (mInv[3][2] * z + mInv[3][3]);
            CHECK_NE(wp, 0);
            if (wp == 1)
                return new Point3f(xp, yp, zp);
            else
                return new Point3f(xp, yp, zp) / wp;
        }

        public Point3fi Apply(Point3fi p)
        {
            Float x = (Float)p.x, y = (Float)p.y, z = (Float)p.z;
            // Compute transformed coordinates from point _(x, y, z)_
            Float xp = (m[0][0] * x + m[0][1] * y) + (m[0][2] * z + m[0][3]);
            Float yp = (m[1][0] * x + m[1][1] * y) + (m[1][2] * z + m[1][3]);
            Float zp = (m[2][0] * x + m[2][1] * y) + (m[2][2] * z + m[2][3]);
            Float wp = (m[3][0] * x + m[3][1] * y) + (m[3][2] * z + m[3][3]);

            // Compute absolute error for transformed point, _pError_
            Vector3f pError = new Vector3f();
            if (p.IsExact())
            {
                // Compute error for transformed exact _p_
                pError.x = gamma(3) * (std.abs(m[0][0] * x) + std.abs(m[0][1] * y) +
                                       std.abs(m[0][2] * z) + std.abs(m[0][3]));
                pError.y = gamma(3) * (std.abs(m[1][0] * x) + std.abs(m[1][1] * y) +
                                       std.abs(m[1][2] * z) + std.abs(m[1][3]));
                pError.z = gamma(3) * (std.abs(m[2][0] * x) + std.abs(m[2][1] * y) +
                                       std.abs(m[2][2] * z) + std.abs(m[2][3]));
            }
            else
            {
                // Compute error for transformed approximate _p_
                Vector3f pInError = p.Error();
                pError.x = (gamma(3) + 1) * (std.abs(m[0][0]) * pInError.x +
                                             std.abs(m[0][1]) * pInError.y +
                                             std.abs(m[0][2]) * pInError.z) +
                           gamma(3) * (std.abs(m[0][0] * x) + std.abs(m[0][1] * y) +
                                       std.abs(m[0][2] * z) + std.abs(m[0][3]));
                pError.y = (gamma(3) + 1) * (std.abs(m[1][0]) * pInError.x +
                                             std.abs(m[1][1]) * pInError.y +
                                             std.abs(m[1][2]) * pInError.z) +
                           gamma(3) * (std.abs(m[1][0] * x) + std.abs(m[1][1] * y) +
                                       std.abs(m[1][2] * z) + std.abs(m[1][3]));
                pError.z = (gamma(3) + 1) * (std.abs(m[2][0]) * pInError.x +
                                             std.abs(m[2][1]) * pInError.y +
                                             std.abs(m[2][2]) * pInError.z) +
                           gamma(3) * (std.abs(m[2][0] * x) + std.abs(m[2][1] * y) +
                                       std.abs(m[2][2] * z) + std.abs(m[2][3]));
            }

            if (wp == 1)
                return new Point3fi(new Point3f(xp, yp, zp), pError);
            else
                return new Point3fi(new Point3f(xp, yp, zp), pError) / wp;
        }

        public Vector3fi Apply(Vector3fi v)
        {
            Float x = (Float)v.x, y = (Float)v.y, z = (Float)v.z;
            // Compute transformed vector error
            Vector3f vOutError = new Vector3f();
            if (v.IsExact())
            {
                vOutError.x = gamma(3) * (std.abs(m[0][0] * x) + std.abs(m[0][1] * y) +
                                          std.abs(m[0][2] * z));
                vOutError.y = gamma(3) * (std.abs(m[1][0] * x) + std.abs(m[1][1] * y) +
                                          std.abs(m[1][2] * z));
                vOutError.z = gamma(3) * (std.abs(m[2][0] * x) + std.abs(m[2][1] * y) +
                                          std.abs(m[2][2] * z));
            }
            else
            {
                Vector3f vInError = v.Error();
                vOutError.x = (gamma(3) + 1) * (std.abs(m[0][0]) * vInError.x +
                                                std.abs(m[0][1]) * vInError.y +
                                                std.abs(m[0][2]) * vInError.z) +
                              gamma(3) * (std.abs(m[0][0] * x) + std.abs(m[0][1] * y) +
                                          std.abs(m[0][2] * z));
                vOutError.y = (gamma(3) + 1) * (std.abs(m[1][0]) * vInError.x +
                                                std.abs(m[1][1]) * vInError.y +
                                                std.abs(m[1][2]) * vInError.z) +
                              gamma(3) * (std.abs(m[1][0] * x) + std.abs(m[1][1] * y) +
                                          std.abs(m[1][2] * z));
                vOutError.z = (gamma(3) + 1) * (std.abs(m[2][0]) * vInError.x +
                                                std.abs(m[2][1]) * vInError.y +
                                                std.abs(m[2][2]) * vInError.z) +
                              gamma(3) * (std.abs(m[2][0] * x) + std.abs(m[2][1] * y) +
                                          std.abs(m[2][2] * z));
            }

            // Compute transformed vector
            Float xp = m[0][0] * x + m[0][1] * y + m[0][2] * z;
            Float yp = m[1][0] * x + m[1][1] * y + m[1][2] * z;
            Float zp = m[2][0] * x + m[2][1] * y + m[2][2] * z;

            return new Vector3fi(new Vector3f(xp, yp, zp), vOutError);
        }

        public Vector3f ApplyInverse(Vector3f v)
        {
            Float x = v.x, y = v.y, z = v.z;
            return new Vector3f(mInv[0][0] * x + mInv[0][1] * y + mInv[0][2] * z,
                                mInv[1][0] * x + mInv[1][1] * y + mInv[1][2] * z,
                                mInv[2][0] * x + mInv[2][1] * y + mInv[2][2] * z);
        }

        public Normal3f ApplyInverse(Normal3f n)
        {
            Float x = n.x, y = n.y, z = n.z;
            return new Normal3f(m[0][0] * x + m[1][0] * y + m[2][0] * z,
                                m[0][1] * x + m[1][1] * y + m[2][1] * z,
                                m[0][2] * x + m[1][2] * y + m[2][2] * z);
        }

        public unsafe Ray ApplyInverse(Ray r, Float* tMax = null)
        {
            Point3fi o = ApplyInverse(new Point3fi(r.o));
            Vector3f d = ApplyInverse(r.d);
            // Offset ray origin to edge of error bounds and compute _tMax_
            Float lengthSquared = LengthSquared(d);
            if (lengthSquared > 0)
            {
                Vector3f oError = new Vector3f(o.x.Width() / 2, o.y.Width() / 2, o.z.Width() / 2);
                Float dt = Dot(Abs(d), oError) / lengthSquared;
                o += d * dt;
                if (tMax != null)
                    *tMax -= dt;
            }
            return new Ray((Point3f)o, d, r.time);
        }

        public unsafe RayDifferential ApplyInverse(RayDifferential r, Float* tMax = null)
        {
            Ray tr = ApplyInverse(new Ray(r), tMax);
            RayDifferential ret = new RayDifferential(tr.o, tr.d, tr.time);
            ret.hasDifferentials = r.hasDifferentials;
            ret.rxOrigin = ApplyInverse(r.rxOrigin);
            ret.ryOrigin = ApplyInverse(r.ryOrigin);
            ret.rxDirection = ApplyInverse(r.rxDirection);
            ret.ryDirection = ApplyInverse(r.ryDirection);
            return ret;
        }

        public bool SwapsHandedness()
        {
            SquareMatrix3 s = new SquareMatrix3(m[0][0], m[0][1], m[0][2],
                                                m[1][0], m[1][1], m[1][2],
                                                m[2][0], m[2][1], m[2][2]);
            return Determinant(s) < 0;
        }

        // Decomposes the matrix into M = Translate(T) * R * S: the translation T, the rotation R as a quaternion and the symmetric
        // 3x3 stretch S = R^T M (scale and shear along any axes). R is the rotation that is closest to the 3x3 part of the matrix
        // (it maximises trace(R^T M)): the polar factor when the determinant is positive, as in pbrt-v4. It is found in closed form
        // (Horn 1987; Liu and Theobald 2010), in double precision, without the iteration of pbrt-v4. A matrix that swaps the
        // handedness (negative determinant) gets a proper rotation and an S with a negative eigenvalue, so that the quaternion is
        // that of a rotation; a singular matrix (a scale of zero) gets a rotation as well and is not an error.
        public unsafe void Decompose(Vector3f* T, Quaternion* R, SquareMatrix4* S)
        {
            // Extract translation _T_ from transformation matrix
            T->x = m[0][3];
            T->y = m[1][3];
            T->z = m[2][3];

            // The rotation closest to the upper left 3x3 matrix, found in double precision and stored as a Float quaternion
            double w, x, y, z;
            RotationOfClosestFit((double)m[0][0], (double)m[0][1], (double)m[0][2], (double)m[1][0], (double)m[1][1],
                                 (double)m[1][2], (double)m[2][0], (double)m[2][1], (double)m[2][2], out w, out x, out y, out z);
            *R = new Quaternion(new Vector3f((Float)x, (Float)y, (Float)z), (Float)w);

            // The stretch S = R^T M with the rotation as it is stored, so that R * S gives back the matrix
            SquareMatrix4 rotation = new Transform(*R).m;
            *S = new SquareMatrix4(
                rotation[0][0] * m[0][0] + rotation[1][0] * m[1][0] + rotation[2][0] * m[2][0],
                rotation[0][0] * m[0][1] + rotation[1][0] * m[1][1] + rotation[2][0] * m[2][1],
                rotation[0][0] * m[0][2] + rotation[1][0] * m[1][2] + rotation[2][0] * m[2][2], 0,
                rotation[0][1] * m[0][0] + rotation[1][1] * m[1][0] + rotation[2][1] * m[2][0],
                rotation[0][1] * m[0][1] + rotation[1][1] * m[1][1] + rotation[2][1] * m[2][1],
                rotation[0][1] * m[0][2] + rotation[1][1] * m[1][2] + rotation[2][1] * m[2][2], 0,
                rotation[0][2] * m[0][0] + rotation[1][2] * m[1][0] + rotation[2][2] * m[2][0],
                rotation[0][2] * m[0][1] + rotation[1][2] * m[1][1] + rotation[2][2] * m[2][1],
                rotation[0][2] * m[0][2] + rotation[1][2] * m[1][2] + rotation[2][2] * m[2][2], 0,
                0, 0, 0, 1);
        }

        // The rotation q = (w, x, y, z) that maximises trace(R^T M) for the 3x3 matrix M (row major arguments). With the sums
        // S_ab = M[b][a], trace(R(q)^T M) = q^T N q for the symmetric traceless 4x4 matrix N below, so q is the eigenvector of the
        // largest eigenvalue of N. That eigenvalue is the largest root of x^4 + c2 x^2 + c1 x + c0 (c2 = -2 |M|^2, c1 = -8 det M,
        // c0 = det N): Newton's method from sqrt(3) |M|, an upper bound where the polynomial is convex, converges to it from above.
        // The eigenvector is a row of the cofactor matrix of N - x I (which has rank 3 and is a multiple of q q^T).
        public static void RotationOfClosestFit(double m00, double m01, double m02, double m10, double m11, double m12,
                                                  double m20, double m21, double m22,
                                                  out double w, out double x, out double y, out double z)
        {
            double sumSquares = m00 * m00 + m01 * m01 + m02 * m02 + m10 * m10 + m11 * m11 + m12 * m12 + m20 * m20 + m21 * m21 + m22 * m22;
            if (!(sumSquares > 0))
            {
                w = 1;
                x = y = z = 0;
                return;
            }

            // Scale M to |M| = 1, so that the powers of the entries below stay in range for single precision
            double inverseNorm = 1 / Math.Sqrt(sumSquares);
            m00 *= inverseNorm;
            m01 *= inverseNorm;
            m02 *= inverseNorm;
            m10 *= inverseNorm;
            m11 *= inverseNorm;
            m12 *= inverseNorm;
            m20 *= inverseNorm;
            m21 *= inverseNorm;
            m22 *= inverseNorm;
            sumSquares = 1;

            // N, with S_xx = m00, S_xy = m10, S_xz = m20, S_yx = m01, S_yy = m11, S_yz = m21, S_zx = m02, S_zy = m12, S_zz = m22
            double n00 = m00 + m11 + m22;
            double n01 = m21 - m12;
            double n02 = m02 - m20;
            double n03 = m10 - m01;
            double n11 = m00 - m11 - m22;
            double n12 = m10 + m01;
            double n13 = m02 + m20;
            double n22 = -m00 + m11 - m22;
            double n23 = m21 + m12;
            double n33 = -m00 - m11 + m22;

            double detM = m00 * (m11 * m22 - m12 * m21) - m01 * (m10 * m22 - m12 * m20) + m02 * (m10 * m21 - m11 * m20);
            double c2 = -2 * sumSquares;
            double c1 = -8 * detM;
            double c0;
            {
                double r0, r1, r2, r3;
                CofactorRow(n00, n01, n02, n03, n11, n12, n13, n22, n23, n33, 0, out r0, out r1, out r2, out r3);
                c0 = n00 * r0 + n01 * r1 + n02 * r2 + n03 * r3;
            }

            double lambda = Math.Sqrt(3 * sumSquares);
            for (int i = 0; i < 50; ++i)
            {
                double l2 = lambda * lambda;
                double f = l2 * l2 + c2 * l2 + c1 * lambda + c0;
                double df = 4 * l2 * lambda + 2 * c2 * lambda + c1;
                if (df == 0)
                    break;
                double delta = f / df;
                lambda -= delta;
                if (Math.Abs(delta) < 1e-12 * lambda)
                    break;
            }

            // The row of the cofactor matrix with the largest norm (row i is q_i times q: the larger q_i is, the less the rounding
            // of the cofactors matters, which is what keeps single precision accurate)
            double best = -1;
            double b0 = 1, b1 = 0, b2 = 0, b3 = 0;
            for (int row = 0; row < 4; ++row)
            {
                double c00, c01, c02, c03;
                CofactorRow(n00 - lambda, n01, n02, n03, n11 - lambda, n12, n13, n22 - lambda, n23, n33 - lambda, row,
                            out c00, out c01, out c02, out c03);
                double norm = c00 * c00 + c01 * c01 + c02 * c02 + c03 * c03;
                if (norm > best)
                {
                    best = norm;
                    b0 = c00;
                    b1 = c01;
                    b2 = c02;
                    b3 = c03;
                }
            }
            double length = Math.Sqrt(best);
            if (!(length > 0))
            {
                w = 1;
                x = y = z = 0;
                return;
            }
            w = b0 / length;
            x = b1 / length;
            y = b2 / length;
            z = b3 / length;
        }

        private static double Det3(double a, double b, double c, double d, double e, double f, double g, double h, double i)
        {
            return a * (e * i - f * h) - b * (d * i - f * g) + c * (d * h - e * g);
        }

        // The cofactors C_row,0 .. C_row,3 of a symmetric 4x4 matrix (the entries a_ij with i <= j are given)
        private static void CofactorRow(double a00, double a01, double a02, double a03, double a11, double a12, double a13,
                                        double a22, double a23, double a33, int row,
                                        out double c0, out double c1, out double c2, out double c3)
        {
            switch (row)
            {
                case 0:
                    c0 = Det3(a11, a12, a13, a12, a22, a23, a13, a23, a33);
                    c1 = -Det3(a01, a12, a13, a02, a22, a23, a03, a23, a33);
                    c2 = Det3(a01, a11, a13, a02, a12, a23, a03, a13, a33);
                    c3 = -Det3(a01, a11, a12, a02, a12, a22, a03, a13, a23);
                    break;
                case 1:
                    c0 = -Det3(a01, a02, a03, a12, a22, a23, a13, a23, a33);
                    c1 = Det3(a00, a02, a03, a02, a22, a23, a03, a23, a33);
                    c2 = -Det3(a00, a01, a03, a02, a12, a23, a03, a13, a33);
                    c3 = Det3(a00, a01, a02, a02, a12, a22, a03, a13, a23);
                    break;
                case 2:
                    c0 = Det3(a01, a02, a03, a11, a12, a13, a13, a23, a33);
                    c1 = -Det3(a00, a02, a03, a01, a12, a13, a03, a23, a33);
                    c2 = Det3(a00, a01, a03, a01, a11, a13, a03, a13, a33);
                    c3 = -Det3(a00, a01, a02, a01, a11, a12, a03, a13, a23);
                    break;
                default:
                    c0 = -Det3(a01, a02, a03, a11, a12, a13, a12, a22, a23);
                    c1 = Det3(a00, a02, a03, a01, a12, a13, a02, a22, a23);
                    c2 = -Det3(a00, a01, a03, a01, a11, a13, a02, a12, a23);
                    c3 = Det3(a00, a01, a02, a01, a11, a12, a02, a12, a22);
                    break;
            }
        }


        public override string ToString()
        {
            return $"[ m: {m} mInv: {mInv} ]";
        }

        // Transform Private Members
        private SquareMatrix4 m, mInv;
    }

    // Transform Function Declarations



}  // namespace pbrt
