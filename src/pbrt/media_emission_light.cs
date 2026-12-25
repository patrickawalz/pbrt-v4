// (not in pbrt-v4) Next event estimation for the emission of a medium: any medium that says where it may emit
// (Medium.EmissionRegion) and bounds what it emits there (Medium.EmissionBoundUnit): the texture, grid, RGB grid and NanoVDB
// media, and an aggregate of them. After Villemin and Hery, "Multiple Importance Sampling for Emissive Effects" (2013): a
// voxel is chosen by its emission, then a point in it; Simon et al., "Line Integration for Rendering Heterogeneous Emissive
// Volumes" (2017) and Huang et al. (2021): the point gives a direction and the emission is gathered along the whole ray.
//
// The volpath integrator gathers the emission of a medium at every collision of a path (Huang et al. 2021 call this
// the "free-path" estimator). That strategy cannot find emission from small bright regions seen from a scattering
// vertex except by luck. This light is the other strategy: from a scattering vertex x it picks a point p of the medium
// with a probability density proportional to a bound of the emission, and estimates
//
//   integral over directions w of f(w) cos(theta) integral over t of T(x, x + t w) E(x + t w) dt dw
//     = integral over the volume of f cos T(x, p) E(p) / |p - x|^2 dp.
//
// It is reported as a light whose radiance is E(p) and whose density is pdf(p) |p - x|^2, which is a density over
// direction and distance. The shadow ray then estimates T(x, p) by ratio tracking, as for any other light, and the
// integrator combines the two strategies with the spectral MIS weights (see ProductionPathIntegrator).
//
// The density only needs to be positive wherever the emission is: the density of a voxel is proportional to the bound
// of the emission over it, and the point is uniform inside the voxel.

using System;
using System.Collections.Generic;

namespace pbrt
{
    public unsafe class VolumeEmissionLight : LightBase
    {
        public VolumeEmissionLight(Medium medium, int res)
            : base(LightType.Area, new Transform(), new MediumInterface(medium))
        {
            this.medium = medium;
            // (the light of the medium is in the medium's light layer)
            layer = medium.layer;
            moving = (medium is SGGXMedium flakes ? flakes.Inner() : medium) as TextureMedium;
            this.res = std.max(res, 1);
        }

        public Medium Medium() { return medium; }

        // The transformation of the medium at a time (only the texture medium moves)
        private Transform RenderFromMedium(Float time)
        {
            return moving != null ? moving.RenderFromMedium(time) : renderFromMedium;
        }

        private bool IsAnimated() { return moving != null && moving.IsAnimated(); }

        // Emitted radiance per length at the render-space point p along w (either way): sigma_a Le. The absorption of a
        // medium of microflakes, and so what it emits, depends on the direction.
        private SampledSpectrum EmissionAt(Point3f p, Vector3f w, SampledWavelengths lambda, Float time)
        {
            MediumProperties mp = medium.SamplePoint(p, w, lambda, time);
            return mp.sigma_a * mp.Le;
        }

        // The same as the mean over the directions, for the power of the light (the three axes for a medium of microflakes)
        private SampledSpectrum EmissionAt(Point3f p, SampledWavelengths lambda, Float time)
        {
            if (!(medium is SGGXMedium))
            {
                return EmissionAt(p, new Vector3f(0, 0, 1), lambda, time);
            }
            return (EmissionAt(p, new Vector3f(1, 0, 0), lambda, time) + EmissionAt(p, new Vector3f(0, 1, 0), lambda, time) +
                    EmissionAt(p, new Vector3f(0, 0, 1), lambda, time)) / 3;
        }

        // Whether the volumetric path tracer samples the emission along lines (see PdfDirection) and not at points
        public bool UsesFnee() { return fnee; }
        public void SetFnee(bool fnee) { this.fnee = fnee; }

        // The grid is built when the light is first used, because the textures of a medium are resolved after it is created
        private void EnsureBuilt()
        {
            if (cdf != null)
                return;
            lock (buildLock)
            {
                if (cdf != null)
                    return;
                Bounds3f bounds;
                Transform fromMedium;
                if (!medium.EmissionRegion(out bounds, out fromMedium))
                    pbrt.ErrorExit("A medium that is sampled as a light has no extent of its own.");
                renderFromMedium = fromMedium;
                voxelVolume = VoxelVolume(renderFromMedium, bounds);
                Float[] weights = new Float[res * res * res];
                Float[] sums = new Float[res * res * res + 1];
                Float total = 0;
                for (int z = 0; z < res; ++z)
                {
                    for (int y = 0; y < res; ++y)
                    {
                        for (int x = 0; x < res; ++x)
                        {
                            Point3f p0 = new Point3f((Float)x / res, (Float)y / res, (Float)z / res);
                            Point3f p1 = new Point3f((Float)(x + 1) / res, (Float)(y + 1) / res, (Float)(z + 1) / res);
                            // (the bound is asked over a box of the unit cube of the medium, in its first pose)
                            Float w = std.max<Float>(0, medium.EmissionBoundUnit(new Bounds3f(p0, p1)));
                            if (IsNaN(w) || IsInf(w))
                                pbrt.ErrorExit("The emission of a medium that is sampled as a light has a non-finite bound.");
                            int index = x + res * (y + res * z);
                            weights[index] = w;
                            total += w;
                            sums[index + 1] = total;
                        }
                    }
                }
                weight = weights;
                totalWeight = total;
                boundsMedium = bounds;
                cdf = sums;
            }
        }

        public bool HasEmission() { EnsureBuilt(); return totalWeight > 0; }

        // The box in render space that holds all of the emission (the voxels that may emit), over the whole shutter for a
        // medium that moves
        public Bounds3f RenderBounds()
        {
            EnsureBuilt();
            Bounds3f unit = new Bounds3f();
            for (int z = 0; z < res; ++z)
            {
                for (int y = 0; y < res; ++y)
                {
                    for (int x = 0; x < res; ++x)
                    {
                        if (weight[x + res * (y + res * z)] > 0)
                        {
                            unit = pbrt.Union(unit, new Point3f((Float)x / res, (Float)y / res, (Float)z / res));
                            unit = pbrt.Union(unit, new Point3f((Float)(x + 1) / res, (Float)(y + 1) / res, (Float)(z + 1) / res));
                        }
                    }
                }
            }
            Bounds3f emitting = new Bounds3f(boundsMedium.Lerp(unit.pMin), boundsMedium.Lerp(unit.pMax));
            if (IsAnimated())
                return moving.MotionBounds(emitting);
            Bounds3f b = new Bounds3f();
            for (int i = 0; i < 8; ++i)
                b = pbrt.Union(b, renderFromMedium.Apply(emitting.Corner(i)));
            return b;
        }

        // The volume in render space of a voxel of the grid, for a transformation of the medium
        private Float VoxelVolume(Transform renderFromMedium, Bounds3f bounds)
        {
            Vector3f ex = renderFromMedium.Apply(new Vector3f(bounds.pMax.x - bounds.pMin.x, 0, 0));
            Vector3f ey = renderFromMedium.Apply(new Vector3f(0, bounds.pMax.y - bounds.pMin.y, 0));
            Vector3f ez = renderFromMedium.Apply(new Vector3f(0, 0, bounds.pMax.z - bounds.pMin.z));
            Float renderVolume = std.abs(pbrt.Dot(pbrt.Cross(ex, ey), ez));
            return renderVolume / ((Float)res * res * res);
        }

        // The volume of a voxel at the time (a medium that moves rigidly keeps it; the scale of the motion is followed)
        protected Float VoxelVolumeAt(Float time)
        {
            if (!IsAnimated())
                return voxelVolume;
            return VoxelVolume(RenderFromMedium(time), boundsMedium);
        }

        // Probability density, with respect to volume in render space, of sampling the render-space point p
        public Float PdfPoint(Point3f p, Float time = 0)
        {
            EnsureBuilt();
            if (!(totalWeight > 0))
                return 0;
            Vector3f o = boundsMedium.Offset(RenderFromMedium(time).ApplyInverse(p));
            if (o.x < 0 || o.x >= 1 || o.y < 0 || o.y >= 1 || o.z < 0 || o.z >= 1)
                return 0;
            int x = std.min((int)(o.x * res), res - 1), y = std.min((int)(o.y * res), res - 1), z = std.min((int)(o.z * res), res - 1);
            return weight[x + res * (y + res * z)] / (totalWeight * VoxelVolumeAt(time));
        }

        // u.x picks the voxel and, once rescaled, the x coordinate inside it; u.y and uz are the other two coordinates
        protected bool SamplePointInVolume(Point2f u, Float uz, Float time, out Point3f p, out Float pdfPoint)
        {
            p = default;
            pdfPoint = 0;
            EnsureBuilt();
            if (!(totalWeight > 0))
                return false;
            Float target = u.x * totalWeight;
            int lo = 0, hi = res * res * res;
            // The first voxel whose cumulative weight exceeds the target
            while (lo < hi)
            {
                int mid = (lo + hi) / 2;
                if (cdf[mid + 1] <= target)
                    lo = mid + 1;
                else
                    hi = mid;
            }
            int index = std.min(lo, res * res * res - 1);
            if (!(weight[index] > 0))
                return false;
            Float ux = std.min((target - cdf[index]) / weight[index], OneMinusEpsilon);
            int ix = index % res, iy = (index / res) % res, iz = index / (res * res);
            Point3f pMedium = boundsMedium.Lerp(new Point3f((ix + ux) / res, (iy + u.y) / res, (iz + uz) / res));
            p = RenderFromMedium(time).Apply(pMedium);
            pdfPoint = weight[index] / (totalWeight * VoxelVolumeAt(time));
            return true;
        }

        // Forward next event estimation: a direction from x toward a point of the volume. The emission is then integrated
        // along the whole ray in that direction, so the density that counts is the one of the direction.
        public virtual bool SampleDirection(Point3f x, Point2f u, Float uz, Float time, out Vector3f w, out Float pdf)
        {
            w = default;
            pdf = 0;
            if (!SamplePointInVolume(u, uz, time, out Point3f p, out Float pdfPoint))
                return false;
            Vector3f d = p - x;
            Float distance2 = pbrt.LengthSquared(d);
            if (!(distance2 > 0))
                return false;
            w = d / std.sqrt(distance2);
            pdf = PdfDirection(x, w, time);
            return pdf > 0;
        }

        // The density, per solid angle at x, of the directions that SampleDirection() picks: the density of the points
        // times t^2, integrated over the ray. The density is constant over a voxel, so each voxel that the ray crosses adds
        // its density times the integral of t^2 over the crossing.
        public virtual Float PdfDirection(Point3f x, Vector3f w, Float time = 0)
        {
            EnsureBuilt();
            if (!(totalWeight > 0))
                return 0;
            Transform renderFromMedium = RenderFromMedium(time);
            // The ray in the units of the grid; the ray parameter is still the distance in render space
            Point3f oMedium = renderFromMedium.ApplyInverse(x);
            Vector3f dMedium = renderFromMedium.ApplyInverse(w);
            Float* o = stackalloc Float[3];
            Float* d = stackalloc Float[3];
            Float* pMin = stackalloc Float[3] { boundsMedium.pMin.x, boundsMedium.pMin.y, boundsMedium.pMin.z };
            Float* pMax = stackalloc Float[3] { boundsMedium.pMax.x, boundsMedium.pMax.y, boundsMedium.pMax.z };
            Float* oWorld = stackalloc Float[3] { oMedium.x, oMedium.y, oMedium.z };
            Float* dWorld = stackalloc Float[3] { dMedium.x, dMedium.y, dMedium.z };
            Float tEnter = 0, tExit = Infinity;
            for (int axis = 0; axis < 3; ++axis)
            {
                Float scale = res / (pMax[axis] - pMin[axis]);
                o[axis] = (oWorld[axis] - pMin[axis]) * scale;
                d[axis] = dWorld[axis] * scale;
                if (d[axis] == 0)
                {
                    if (o[axis] < 0 || o[axis] >= res)
                        return 0;
                    continue;
                }
                Float ta = (0 - o[axis]) / d[axis], tb = (res - o[axis]) / d[axis];
                if (ta > tb)
                {
                    Float swap = ta;
                    ta = tb;
                    tb = swap;
                }
                tEnter = std.max(tEnter, ta);
                tExit = std.min(tExit, tb);
                if (!(tEnter < tExit))
                    return 0;
            }

            int* cell = stackalloc int[3];
            int* step = stackalloc int[3];
            Float* tNext = stackalloc Float[3];
            Float* tDelta = stackalloc Float[3];
            for (int axis = 0; axis < 3; ++axis)
            {
                Float position = o[axis] + d[axis] * tEnter;
                cell[axis] = std.min(std.max((int)Math.Floor(position), 0), res - 1);
                if (d[axis] > 0)
                {
                    step[axis] = 1;
                    tDelta[axis] = 1 / d[axis];
                    tNext[axis] = tEnter + (cell[axis] + 1 - position) / d[axis];
                }
                else if (d[axis] < 0)
                {
                    step[axis] = -1;
                    tDelta[axis] = -1 / d[axis];
                    tNext[axis] = tEnter + (cell[axis] - position) / d[axis];
                }
                else
                {
                    step[axis] = 0;
                    tDelta[axis] = Infinity;
                    tNext[axis] = Infinity;
                }
            }

            double sum = 0;
            Float t = tEnter;
            while (t < tExit)
            {
                int axisNext = tNext[0] < tNext[1] ? (tNext[0] < tNext[2] ? 0 : 2) : (tNext[1] < tNext[2] ? 1 : 2);
                Float tEndCell = std.min(tNext[axisNext], tExit);
                double w0 = weight[cell[0] + res * (cell[1] + res * cell[2])];
                if (w0 > 0)
                    sum += w0 * ((double)tEndCell * tEndCell * tEndCell - (double)t * t * t) / 3;
                t = tEndCell;
                cell[axisNext] += step[axisNext];
                if (cell[axisNext] < 0 || cell[axisNext] >= res)
                    break;
                tNext[axisNext] += tDelta[axisNext];
            }
            return (Float)(sum / ((double)totalWeight * VoxelVolumeAt(time)));
        }

        public pstd.optional<LightLiSample> SampleLiVolume(LightSampleContext ctx, Point2f u, Float uz, SampledWavelengths lambda)
        {
            if (!SamplePointInVolume(u, uz, ctx.time, out Point3f p, out Float pdfPoint))
                return new pstd.optional<LightLiSample>();
            Vector3f d = p - ctx.p();
            Float distance2 = pbrt.LengthSquared(d);
            if (!(distance2 > 0))
                return new pstd.optional<LightLiSample>();
            Vector3f wi = d / std.sqrt(distance2);
            SampledSpectrum L = EmissionAt(p, wi, lambda, ctx.time);
            if (!L)
                return new pstd.optional<LightLiSample>();
            Interaction pLight = new Interaction(p, new MediumInterface(medium));
            pLight.time = ctx.time;
            return new LightLiSample(L, wi, pdfPoint * distance2, pLight);
        }

        public override pstd.optional<LightLiSample> SampleLi(LightSampleContext ctx, Point2f u, SampledWavelengths lambda,
                                                              bool allowIncompletePDF = false)
        {
            // The third coordinate of the point comes from a hash of the other two when the caller has no more samples
            return SampleLiVolume(ctx, u, (Float)((uint)pbrt.Hash(u.x, u.y) * 2.3283064365386963e-10f), lambda);
        }

        // The emission is found by volume sampling only
        public override Float PDF_Li(LightSampleContext ctx, Vector3f wi, bool allowIncompletePDF = false) { return 0; }

        public override SampledSpectrum Phi(SampledWavelengths lambda)
        {
            EnsureBuilt();
            if (!(totalWeight > 0))
                return new SampledSpectrum(0);
            // The emission integrated over the volume, estimated at points that follow the density of the light. The points
            // are a fixed low discrepancy sequence, so that the result does not depend on the sampler.
            const int pointCount = 64;
            SampledSpectrum sum = new SampledSpectrum(0);
            for (int i = 0; i < pointCount; ++i)
            {
                Point3f p;
                Float pdfPoint;
                if (!SamplePointInVolume(new Point2f(RadicalInverse(0, (uint64_t)i), RadicalInverse(1, (uint64_t)i)),
                                         RadicalInverse(2, (uint64_t)i), StartTime(), out p, out pdfPoint))
                    continue;
                sum += medium.EmissionForPower(p, lambda, StartTime()) / pdfPoint;
            }
            return 4 * Pi * sum / (Float)pointCount;
        }

        public override pstd.optional<LightBounds> Bounds()
        {
            EnsureBuilt();
            Bounds3f b = new Bounds3f();
            for (int i = 0; i < 8; ++i)
                b = pbrt.Union(b, renderFromMedium.Apply(boundsMedium.Corner(i)));
            // A medium that moves: the bounds of the box over the whole shutter (the emission goes in all directions, so there is no cone
            // to widen; the light sampler only needs the position, and it is the same at all times, so the probabilities do not depend on it)
            if (IsAnimated())
                b = moving.MotionBounds(boundsMedium);
            Float phi = 4 * Pi * totalWeight * voxelVolume;
            return new LightBounds(b, new Vector3f(0, 0, 1), phi, std.cos(Pi), std.cos(Pi / 2), false);
        }

        // The emission is the same in all directions: a point of the volume with the density PdfPoint(), and a direction that
        // is uniform over the sphere. The returned sample has no surface normal, so its cosine factor is 1. uz is the
        // third coordinate of the point.
        public pstd.optional<LightLeSample> SampleLeVolume(Point2f u1, Point2f u2, Float uz, SampledWavelengths lambda,
                                                           Float time)
        {
            if (!SamplePointInVolume(u1, uz, time, out Point3f p, out Float pdfPoint))
                return new pstd.optional<LightLeSample>();
            Vector3f w = pbrt.SampleUniformSphere(u2);
            SampledSpectrum L = EmissionAt(p, w, lambda, time);
            if (!L)
                return new pstd.optional<LightLeSample>();
            return new LightLeSample(L, new Ray(p, w, time), pdfPoint, pbrt.UniformSpherePDF(), medium);
        }

        public override pstd.optional<LightLeSample> SampleLe(Point2f u1, Point2f u2, ref SampledWavelengths lambda, Float time)
        {
            // The third coordinate of the point comes from a hash of the others when the caller has no more samples
            return SampleLeVolume(u1, u2, (Float)((uint)pbrt.Hash(u1.x, u1.y, u2.x) * 2.3283064365386963e-10f), lambda, time);
        }

        public override void PDF_Le(Ray ray, Float* pdfPos, Float* pdfDir)
        {
            *pdfPos = PdfPoint(ray.o, ray.time);
            *pdfDir = pbrt.UniformSpherePDF();
        }

        public override string ToString() { return pbrt.StringPrintf("[ VolumeEmissionLight res: %d ]", res); }

        private Float StartTime() { return moving != null ? moving.StartTime() : 0; }

        // The volume, in render space, of the cells that may emit (the region that the points are drawn from)
        protected Float CandidateVolume(Float time)
        {
            EnsureBuilt();
            int cells = 0;
            for (int i = 0; i < weight.Length; ++i)
            {
                if (weight[i] > 0)
                {
                    ++cells;
                }
            }
            return cells * VoxelVolumeAt(time);
        }

        // The number of cells that may emit
        public int CandidateCells()
        {
            EnsureBuilt();
            int cells = 0;
            for (int i = 0; i < weight.Length; ++i)
            {
                if (weight[i] > 0)
                {
                    ++cells;
                }
            }
            return cells;
        }

        protected Medium medium;
        private TextureMedium moving;
        private Transform renderFromMedium;
        private int res;
        private bool fnee;
        private Float[] weight, cdf;
        private Float totalWeight, voxelVolume;
        private Bounds3f boundsMedium;
        private readonly object buildLock = new object();
    }
}
