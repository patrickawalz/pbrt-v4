// (not in pbrt-v4) sdfemitter.cs
//
// Volumetric emitters shaped by a signed distance field (Huang, Zheng, Xu, Kitamura and Wang, "Efficient Monte Carlo Rendering of
// Implicit-Shaped Volumetric Emitters", CVM 2026). The inside of the field (negative) emits; the emission is a medium's, so it is
// gathered along every ray that goes through it by the volume integrators, and found from a point of the path by next event estimation
// that draws a direction (the emission is integrated along its whole line: "emission_fnee").
//
// The paper's sampling: a point is drawn uniformly in a region that holds the inside, kept if it is inside, and the direction from the
// shaded point x to it is the sample. The density of the direction w is that of the points that fall on its line,
//
//     p(w) = (1 / |C|) sum over the intervals [r-, r+] of the line inside of the field of (r+^3 - r-^3) / 3        (their equation 13)
//
// with C the region the points are drawn from. Three things differ from the paper on purpose:
//  - the estimate is the emission along the line over p(w) for a point that was kept, and zero for one that was not, so the volume of the
//    inside is never needed (the weight of a sample does not depend on it; a wrong volume would be a wrong brightness). It is used for
//    the power of the light, which only chooses how often the light is sampled;
//  - the intervals are found by stepping with the Lipschitz bound of the field, the safe step |f| / L, and the surface is crossed where
//    |f| is under a tolerance of 1e-8 of the box: no step is taken that could miss a crossing (the paper's maximum step is a heuristic);
//  - the emission may vary inside ("profile"): the line integral is then estimated by the volume integrators, as for any medium that emits,
//    and the density of the directions is the one of the uniform points, which only needs to be positive where there is emission.
//
// Default: "rejection". Measured on six emitters (thin and thick box frames, torus, gyroid shell, solid sphere, displaced sphere; scenes/sdfemitter,
// 160x120, 64 spp, floor region, error against 1024 spp without next event estimation) the two ways reach the same error to within a few percent
// (stratified 1 to 5 percent lower RMSE), while stratified costs 3 to 15 percent more time (its grid is classified with the field once and every
// sample is drawn from the cell list), so by error times time the rejection mode wins or ties on every scene. Stratified wastes far fewer samples
// (kept 16.5% against 2.6% of the points for the thin frame, 45.6% against 24.2% for the torus, 24.3% against 15.4% for the gyroid shell, 73.8%
// against 46.5% for a solid sphere): it is the mode for an emitter that is far thinner than these or whose field is expensive.
//
// Two ways to choose the region C ("sampling"), both unbiased, which differ in how many points are wasted:
//  - "rejection": C is the box of the field (its own bound, or "pmin" and "pmax"), one cell;
//  - "stratified": the box is cut into "emission_nee_res" cells on a side; a cell is kept unless the field is provably positive over all
//    of it (the value at its centre minus the local Lipschitz bound times the radius of the cell is over zero), so C is the union of the
//    cells that may hold the inside, which for a thin or hollow shape is a fraction of the box.
//
//   MakeNamedMedium "glow" "string type" "sdfemitter" "string sdf" "torus(1, .2)"
//        "spectrum Le" ... "float Lescale" 20           the radiance per unit of length along a line (times the absorption below)
//        "spectrum sigma_a" 0.001                       the absorption of the emitter (the paper's emitter has none: a small one is kept
//                                                       because the emission of a medium is sigma_a Le), "spectrum sigma_s" 0, "float g" 0
//        "float majorant" 8/diagonal                     the null-collision rate that gathers the emission (see Create)
//        "string profile" "uniform"                     | "depth": 0 at the surface growing to 1 at "float depthscale" inside
//        "string sampling" "rejection"                  | "stratified" (the default is the one that was faster at equal error, see below)
//        "bool emission_nee" true "bool emission_fnee" true "integer emission_nee_res" 16   (see Medium.CreateEmissionSampling)
//        "string sdf" "point3 pmin" "point3 pmax" "float lipschitz" 1                       (see sdfexpression.cs)

using System;
using System.Collections.Generic;
using System.Threading;

namespace pbrt
{
    public sealed unsafe class SdfEmitterMedium : Medium, IMajorantMedium<RayMajorantIterator>
    {
        private readonly SdfNode field;
        private readonly SdfVector lower, upper;
        private readonly Bounds3f bounds;
        private readonly Transform renderFromMedium;
        private readonly DenselySampledSpectrum sigma_a_spec, sigma_s_spec, Le_spec;
        private readonly HGPhaseFunction phase;
        private readonly bool depthProfile;
        private readonly double depthScale;
        private readonly double lipschitzFactor;
        private readonly double tolerance;
        private readonly bool rejection;
        private readonly Float extraMajorant;

        public SdfEmitterMedium(SdfNode field, SdfVector lower, SdfVector upper, Transform renderFromMedium, Spectrum sigma_a, Spectrum sigma_s, Float g,
                                Spectrum Le, Float LeScale, bool depthProfile, double depthScale, double lipschitzFactor, bool rejection, Float extraMajorant, Allocator alloc)
        {
            this.field = field;
            this.lower = lower;
            this.upper = upper;
            bounds = new Bounds3f(new Point3f((Float)lower.x, (Float)lower.y, (Float)lower.z), new Point3f((Float)upper.x, (Float)upper.y, (Float)upper.z));
            this.renderFromMedium = renderFromMedium;
            sigma_a_spec = new DenselySampledSpectrum(sigma_a, alloc);
            sigma_s_spec = new DenselySampledSpectrum(sigma_s, alloc);
            Le_spec = new DenselySampledSpectrum(Le, alloc);
            Le_spec.Scale(LeScale);
            phase = new HGPhaseFunction(g, HGPhaseFunction.creationRayleigh);
            this.depthProfile = depthProfile;
            this.depthScale = depthScale;
            this.lipschitzFactor = lipschitzFactor;
            this.rejection = rejection;
            this.extraMajorant = extraMajorant;
            tolerance = 1e-8 * Math.Max(upper.x - lower.x, Math.Max(upper.y - lower.y, upper.z - lower.z));
        }

        public override string ToString()
        {
            return pbrt.StringPrintf("[ SdfEmitterMedium bounds: %s sampling: %s ]", bounds, rejection ? "rejection" : "stratified");
        }

        public override bool IsEmissive()
        {
            return Le_spec.MaxValue() > 0;
        }

        // The value of the field at a point of the render space
        private double FieldAt(Point3f pRender)
        {
            Point3f p = renderFromMedium.ApplyInverse(pRender);
            return field.Evaluate(new SdfVector(p.x, p.y, p.z));
        }

        public bool Inside(Point3f pRender)
        {
            return FieldAt(pRender) < 0;
        }

        public override MediumProperties SamplePoint(Point3f p, SampledWavelengths lambda)
        {
            double f = FieldAt(p);
            if (!(f < 0))
            {
                return new MediumProperties { sigma_a = new SampledSpectrum(0f), sigma_s = new SampledSpectrum(0f), phase = phase, Le = new SampledSpectrum(0f) };
            }
            Float profile = depthProfile ? (Float)Math.Min(1.0, -f / depthScale) : 1f;
            return new MediumProperties { sigma_a = sigma_a_spec.Sample(lambda), sigma_s = sigma_s_spec.Sample(lambda), phase = phase,
                                          Le = profile * Le_spec.Sample(lambda) };
        }

        public RayMajorantIterator SampleRay(Ray ray, Float raytMax, SampledWavelengths lambda)
        {
            ray = renderFromMedium.ApplyInverse(ray, &raytMax);
            Float tMin, tMax;
            if (!bounds.IntersectP(ray.o, ray.d, raytMax, &tMin, &tMax))
            {
                return new HomogeneousMajorantIterator();
            }
            return new HomogeneousMajorantIterator(tMin, tMax, sigma_a_spec.Sample(lambda) + sigma_s_spec.Sample(lambda) + new SampledSpectrum(extraMajorant));
        }

        public override RayMajorantIterator SampleRay(Ray ray, Float tMax, SampledWavelengths lambda, ScratchBuffer buf)
        {
            return SampleRay(ray, tMax, lambda);
        }

        public override bool EmissionRegion(out Bounds3f mediumBounds, out Transform renderFromMedium)
        {
            mediumBounds = bounds;
            renderFromMedium = this.renderFromMedium;
            return true;
        }

        // The bound of the emission over a cell: the emission where the field may be negative over it, none where it is provably positive
        public override Float EmissionBoundUnit(Bounds3f unitBox)
        {
            Point3f a = bounds.Lerp(unitBox.pMin), b = bounds.Lerp(unitBox.pMax);
            SdfVector center = new SdfVector(0.5 * ((double)a.x + b.x), 0.5 * ((double)a.y + b.y), 0.5 * ((double)a.z + b.z));
            double radius = 0.5 * Math.Sqrt(Math.Pow((double)b.x - a.x, 2) + Math.Pow((double)b.y - a.y, 2) + Math.Pow((double)b.z - a.z, 2));
            double lip = lipschitzFactor * field.Lipschitz(center, radius);
            if (field.Evaluate(center) - lip * radius > 0)
            {
                return 0;
            }
            return sigma_a_spec.MaxValue() * Le_spec.MaxValue();
        }

        protected override VolumeEmissionLight CreateEmissionLight(int res)
        {
            return new SdfEmitterLight(this, res);
        }

        protected override int EmissionResolution(int requested)
        {
            return rejection ? 1 : requested;
        }

        // The parts of the line from x along w (a unit vector of the render space) that are inside of the field, as pairs of distances along
        // it, up to maxDistance. The steps are the safe ones, |f| over the Lipschitz bound of the field along the line.
        public int InteriorIntervals(Point3f x, Vector3f w, double maxDistance, List<double> pairs)
        {
            pairs.Clear();
            Point3f om = renderFromMedium.ApplyInverse(x);
            Vector3f dm = renderFromMedium.ApplyInverse(w);
            double scale = Math.Sqrt((double)dm.x * dm.x + (double)dm.y * dm.y + (double)dm.z * dm.z);
            if (!(scale > 0))
            {
                return 0;
            }
            SdfVector origin = new SdfVector(om.x, om.y, om.z);
            SdfVector direction = new SdfVector(dm.x / scale, dm.y / scale, dm.z / scale);
            double a = 0, b = double.IsInfinity(maxDistance) ? double.PositiveInfinity : maxDistance * scale;
            for (int axis = 0; axis < 3; ++axis)
            {
                double d = direction[axis], o = origin[axis], lo = lower[axis], hi = upper[axis];
                if (Math.Abs(d) < 1e-300)
                {
                    if (o < lo || o > hi)
                    {
                        return 0;
                    }
                    continue;
                }
                double t0 = (lo - o) / d, t1 = (hi - o) / d;
                if (t0 > t1)
                {
                    double swap = t0;
                    t0 = t1;
                    t1 = swap;
                }
                a = Math.Max(a, t0);
                b = Math.Min(b, t1);
                if (!(a < b))
                {
                    return 0;
                }
            }
            double lip = lipschitzFactor * field.RayLipschitz(origin + a * direction, origin + b * direction);
            if (!(lip > 0))
            {
                lip = lipschitzFactor * field.Lipschitz();
            }
            double t = a;
            double f = field.Evaluate(origin + t * direction);
            bool inside = f < 0;
            double enter = a;
            for (int iteration = 0; iteration < 200000 && t < b; ++iteration)
            {
                double distance = Math.Abs(f) / lip;
                if (distance > tolerance)
                {
                    t += distance;
                    if (t >= b)
                    {
                        break;
                    }
                    f = field.Evaluate(origin + t * direction);
                    continue;
                }
                // On the surface: cross it, and find the side that the line is on after it
                double crossing = t;
                t += 3 * tolerance;
                if (t >= b)
                {
                    break;
                }
                f = field.Evaluate(origin + t * direction);
                bool nowInside = f < 0;
                if (nowInside != inside)
                {
                    if (nowInside)
                    {
                        enter = crossing;
                    }
                    else
                    {
                        pairs.Add(enter / scale);
                        pairs.Add(crossing / scale);
                    }
                    inside = nowInside;
                }
            }
            if (inside)
            {
                pairs.Add(enter / scale);
                pairs.Add(Math.Min(b, t) / scale);
            }
            return pairs.Count / 2;
        }

        public static SdfEmitterMedium Create(ParameterDictionary parameters, Transform renderFromMedium, FileLoc loc, Allocator alloc)
        {
            SdfNode field = SdfExpression.Parse(parameters, loc, "sdfemitter", out SdfVector lower, out SdfVector upper);
            if (parameters.GetOneBool("compile", true))
            {
                field = SdfCompiledNode.Compile(field);
            }
            if (!field.IsRigorous())
            {
                pbrt.Warning(loc, "\"sdfemitter\": the Lipschitz bound of the field is not proven: the intervals of a line may miss a crossing. " +
                                  "\"float lipschitz\" (1) multiplies the bound.");
            }
            Spectrum sigma_a = parameters.GetOneSpectrum("sigma_a", null, SpectrumType.Unbounded, alloc);
            if (sigma_a == null)
            {
                sigma_a = new ConstantSpectrum(0.001f);
            }
            Spectrum sigma_s = parameters.GetOneSpectrum("sigma_s", null, SpectrumType.Unbounded, alloc);
            if (sigma_s == null)
            {
                sigma_s = new ConstantSpectrum(0f);
            }
            Spectrum Le = parameters.GetOneSpectrum("Le", null, SpectrumType.Illuminant, alloc);
            Float LeScale = parameters.GetOneFloat("Lescale", 1f);
            if (Le == null || Le.MaxValue() == 0)
            {
                Le = new ConstantSpectrum(0f);
            }
            else
            {
                LeScale /= pbrt.SpectrumToPhotometric(Le);
            }
            string profile = parameters.GetOneString("profile", "uniform");
            if (profile != "uniform" && profile != "depth")
            {
                pbrt.ErrorExit(loc, "\"sdfemitter\": \"profile\" is \"uniform\" or \"depth\".");
            }
            double depthScale = parameters.GetOneFloat("depthscale", 0.2f);
            string sampling = parameters.GetOneString("sampling", "rejection");
            if (sampling != "stratified" && sampling != "rejection")
            {
                pbrt.ErrorExit(loc, "\"sdfemitter\": \"sampling\" is \"stratified\" or \"rejection\".");
            }
            // The null collisions that gather the emission along a ray: with the majorant at the absorption alone (a thousandth per unit), a ray
            // meets a collision once in a thousand units and then takes all of the emission of a thousand units at once, which is noise for every
            // path that is not sampled from the emitter. Each collision of a majorant m takes sigma_a Le / m instead. The default is eight over the
            // diagonal of the box, so that a ray through the emitter meets several.
            double diagonal = Math.Sqrt((upper.x - lower.x) * (upper.x - lower.x) + (upper.y - lower.y) * (upper.y - lower.y) + (upper.z - lower.z) * (upper.z - lower.z));
            Float majorant = parameters.GetOneFloat("majorant", (Float)(8 / diagonal));
            return new SdfEmitterMedium(field, lower, upper, renderFromMedium, sigma_a, sigma_s, parameters.GetOneFloat("g", 0f), Le, LeScale,
                                        profile == "depth", depthScale, parameters.GetOneFloat("lipschitz", 1f), sampling == "rejection", majorant, alloc);
        }
    }

    // SdfEmitterLight Definition: the sampling of the directions of the paper (equation 13) for the light of an SDF emitter
    public sealed unsafe class SdfEmitterLight : VolumeEmissionLight
    {
        private readonly SdfEmitterMedium emitter;
        private long tried, kept;
        [ThreadStatic] private static List<double> intervals;

        public SdfEmitterLight(SdfEmitterMedium emitter, int res) : base(emitter, res)
        {
            this.emitter = emitter;
        }

        // The fraction of the points that were drawn that were inside of the field, since the last Reset
        public double Acceptance()
        {
            long n = Interlocked.Read(ref tried);
            return n > 0 ? (double)Interlocked.Read(ref kept) / n : 0;
        }

        public void ResetStatistics()
        {
            Interlocked.Exchange(ref tried, 0);
            Interlocked.Exchange(ref kept, 0);
        }

        public override bool SampleDirection(Point3f x, Point2f u, Float uz, Float time, out Vector3f w, out Float pdf)
        {
            w = default;
            pdf = 0;
            if (!SamplePointInVolume(u, uz, time, out Point3f p, out Float pdfPoint))
            {
                return false;
            }
            Interlocked.Increment(ref tried);
            if (!emitter.Inside(p))
            {
                // (a point that is outside is a sample of the density that contributes nothing: the weight of the samples that are kept does not
                // depend on how many are not)
                return false;
            }
            Interlocked.Increment(ref kept);
            Vector3f d = p - x;
            Float distance2 = pbrt.LengthSquared(d);
            if (!(distance2 > 0))
            {
                return false;
            }
            w = d / std.sqrt(distance2);
            pdf = PdfDirection(x, w, time);
            return pdf > 0;
        }

        // Equation 13 over the volume of the region that the points are drawn from
        public override Float PdfDirection(Point3f x, Vector3f w, Float time = 0)
        {
            if (intervals == null)
            {
                intervals = new List<double>();
            }
            int count = emitter.InteriorIntervals(x, w, double.PositiveInfinity, intervals);
            if (count == 0)
            {
                return 0;
            }
            double sum = 0;
            for (int i = 0; i < count; ++i)
            {
                double near = intervals[2 * i], far = intervals[2 * i + 1];
                sum += (far * far * far - near * near * near) / 3;
            }
            double volume = CandidateVolume(time);
            return volume > 0 ? (Float)(sum / volume) : 0;
        }
    }
}
