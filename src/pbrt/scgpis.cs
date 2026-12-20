// (not in pbrt-v4) scgpis.cs
//
// Gaussian process implicit surfaces from sparse convolution noise (Xu, Bitterli, d'Eon and Jarosz, SIGGRAPH Asia 2025), as a shape. See sparseconv.cs for
// the noise. The realization of a sample is a seed: the field f(p) = mean(p) + amplitude * noise(p, seed) is a function that can be evaluated anywhere, in any
// order, with its exact gradient, so no point of it has to be drawn and conditioned on the others (the cost of the "gpis" shape grows with the square of the
// points of a path; this one does not grow), and everything that a sample does with it (the ray from a hit, the shadow rays, the other subpath of a
// bidirectional connection) is one realization. That is the "global" memory model of the paper, the one that has no bias of the memory models: the
// transport that is rendered is the ensemble average of the transport over the realizations of the noise, with full correlation.
//
// The surface is where f crosses 0 (f > 0 outside) and its normal is the normal of the gradient, so the hit is an ordinary surface interaction, with whatever
// material the shape has and every integrator, polarised or not (the one thing the integrators do is begin a realization for each sample, which they already
// do for "gpis": GpisRealizations).
//
// The march is that of the shape of the paper for the kernels whose gradient is bounded (the squared exponential, the Matern kernel of order 5/2 and the Gabor
// kernels): the ray is traced with steps of |f| over a bound of the gradient of f over the step, and the bound is made of the impulses of the realization that
// touch the segment (the weights are known: so it is a bound that the realization has, not a bound of every realization). The first zero of the ray is found with
// no missed crossing, which the fixed steps of the code of the paper cannot ensure. The Matern kernels of order 1/2 and 3/2 have a singular splat, no bound
// of the gradient, and are marched with a fixed step (the "step" parameter), which can miss two roots that are within a step of each other: a warning is given.
//
//   Shape "scgpis" "string kernel" "se"        "se", "matern25", "matern15", "matern05", "gaborani", "gaboriso"
//        "float sigma" 0.05 "float lengthscale" 0.2 "vector3 aniso" [1 1 1]       (the covariance of "se" is that of the "se" of "gpis")
//        "integer impulses" 8                   impulses per cell (cells are as wide as the support of the splat): more is closer to Gaussian, and slower
//        "string weights" "bernoulli"           "bernoulli" (the code of the paper) or "normal" (Algorithm 1 of the paper)
//        "float kernelscale" 4                  the radius of the support, in the units of the scale of the kernel (3 in the code of the paper)
//        "float a" "float frequency" "vector3 direction"   the Gabor kernels
//        "string mean" ... "point3 boxmin" "point3 boxmax"                    the means and the box of "gpis"
//        "string lengthscalefield" "constant"|"ramp"|"grid", "float scale0" 1 "float scale1" 1 (a ramp from "point3 rampstart" to "point3 rampend")
//        "string amplitudefield" ... likewise, with "float amplitude0" and "float amplitude1"
//        "float roottolerance" 1e-4 (of the length scale), "float step" 0.125 (of the length scale, for the fixed step) "integer maxsteps" 20000
//
// Where this differs from the code (and why): see the header of sparseconv.cs.

using System;
using System.Collections.Generic;

namespace pbrt
{
    public sealed class ScGpisModel
    {
        public ScProcess process;
        public SdfVector boxMin, boxMax;
        public double lengthScale, rootTolerance, step, block;
        public int maxSteps;
        public bool rigorous;
        // The shape reports the change of its normal (dndu, dndv): four more evaluations of the field at a hit
        public bool curvature;
        // The march takes the second order steps where the Hessian has a bound
        public bool secondOrder;
        // The memory of the realization between the rays of a path: the one realization of the sample (global), or one for each ray (renewal; renewalplus: conditioned
        // on the value and the gradient of the point that the ray leaves), with the ensemble of the hit (scensemble.cs) for the integrators that have it
        public ScMemory memory = ScMemory.Global;
        public ScNeeStrategy nee = ScNeeStrategy.All;
    }

    // ScMarchHit Definition
    public struct ScMarchHit
    {
        public bool hit;
        public double t;
        public SdfVector gradient;
    }

    public static class ScRayMarcher
    {
        // The first zero of f along origin + t * direction in [tStart, tEnd] (the ray leaves a surface point if its value is within the band of the tolerance there:
        // the zero that it leaves is not a hit)
        public static ScMarchHit March(ScGpisModel model, uint seed, SdfVector origin, SdfVector direction, double tStart, double tEnd, bool wantGradient,
                                       ScConditioning conditioning = null)
        {
            ScMarchHit result = default;
            ScProcess process = model.process;
            double tolerance = model.rootTolerance * model.lengthScale;
            double t = tStart;
            SdfVector gradient;
            double g = process.EvaluateConditioned(origin + t * direction, seed, conditioning, out gradient);
            if (!model.rigorous)
            {
                return MarchFixed(model, seed, origin, direction, tStart, tEnd, g, gradient, tolerance, wantGradient, conditioning);
            }
            bool armed = Math.Abs(g) >= tolerance;
            double blockEnd = t, bound = 1, hessian = double.PositiveInfinity;
            for (int iteration = 0; iteration < model.maxSteps; ++iteration)
            {
                if (armed && Math.Abs(g) < tolerance)
                {
                    return Refine(model, seed, origin, direction, t, g, gradient, tEnd, wantGradient, conditioning);
                }
                if (!(t < tEnd))
                {
                    return result;
                }
                if (t >= blockEnd)
                {
                    blockEnd = Math.Min(tEnd, t + model.block);
                    bound = Math.Max(1e-12, process.SegmentLipschitzConditioned(origin + t * direction, origin + blockEnd * direction, seed, conditioning));
                    hessian = model.secondOrder && conditioning == null ? process.SegmentHessian(origin + t * direction, origin + blockEnd * direction, seed) : double.PositiveInfinity;
                }
                double step = Math.Abs(g) / bound;
                if (!double.IsInfinity(hessian))
                {
                    // (the second order step: |f(t + s)| is at least |f| - |f'| s - H s^2 / 2 with the slope f' that the ray has here, so it has no zero before the s
                    // that makes that 0, which is longer than the first order one where the slope is below its bound)
                    double slopeAlong = Math.Abs(SdfVector.Dot(gradient, direction));
                    double second = hessian > 1e-12 ? (-slopeAlong + Math.Sqrt(slopeAlong * slopeAlong + 2 * hessian * Math.Abs(g))) / hessian : Math.Abs(g) / Math.Max(slopeAlong, 1e-12);
                    if (slopeAlong > 1e-12 && hessian > 1e-12)
                    {
                        second = 2 * Math.Abs(g) / (slopeAlong + Math.Sqrt(slopeAlong * slopeAlong + 2 * hessian * Math.Abs(g)));
                    }
                    step = Math.Max(step, second);
                }
                if (!armed)
                {
                    // (leaving the band of the surface that the ray starts on: by the slope, with a bound of the length)
                    double slope = Math.Abs(SdfVector.Dot(gradient, direction));
                    step = Math.Max(step, 4 * tolerance / Math.Max(slope, 1e-3 * bound));
                }
                step = Math.Min(step, blockEnd - t);
                if (step <= 0)
                {
                    step = 1e-12;
                }
                t += step;
                g = process.EvaluateConditioned(origin + t * direction, seed, conditioning, out gradient);
                if (!armed && Math.Abs(g) >= tolerance)
                {
                    armed = true;
                }
            }
            return result;
        }

        // The zero by Newton's method from a point of the band (a step is taken only if it is short and the slope is not nearly flat)
        private static ScMarchHit Refine(ScGpisModel model, uint seed, SdfVector origin, SdfVector direction, double t, double g, SdfVector gradient, double tEnd, bool wantGradient,
                                         ScConditioning conditioning)
        {
            ScMarchHit result = default;
            for (int i = 0; i < 4; ++i)
            {
                double slope = SdfVector.Dot(gradient, direction);
                double tolerance = model.rootTolerance * model.lengthScale;
                if (Math.Abs(slope) < 1e-6 || Math.Abs(g / slope) > 4 * tolerance / Math.Max(Math.Abs(slope), 1e-6) + model.lengthScale * 1e-3)
                {
                    break;
                }
                t -= g / slope;
                g = model.process.EvaluateConditioned(origin + t * direction, seed, conditioning, out gradient);
            }
            if (t > tEnd || t < 0)
            {
                return result;
            }
            result.hit = true;
            result.t = t;
            result.gradient = gradient;
            return result;
        }

        private static ScMarchHit MarchFixed(ScGpisModel model, uint seed, SdfVector origin, SdfVector direction, double tStart, double tEnd, double g, SdfVector gradient,
                                             double tolerance, bool wantGradient, ScConditioning conditioning)
        {
            ScMarchHit result = default;
            double h = model.step * model.lengthScale;
            double t = tStart;
            if (Math.Abs(g) < tolerance)
            {
                // (leaving the surface point: the sign that the ray moves into is that of the slope)
                double slope = SdfVector.Dot(gradient, direction);
                double leave = Math.Min(h, 4 * tolerance / Math.Max(Math.Abs(slope), 1e-6));
                t += leave;
                g = model.process.EvaluateConditioned(origin + t * direction, seed, conditioning, out gradient);
            }
            for (int iteration = 0; iteration < model.maxSteps && t < tEnd; ++iteration)
            {
                double t1 = Math.Min(tEnd, t + h);
                SdfVector g1v;
                double g1 = model.process.EvaluateConditioned(origin + t1 * direction, seed, conditioning, out g1v);
                if (g * g1 <= 0)
                {
                    double lo = t, hi = t1, glo = g;
                    for (int k = 0; k < 60; ++k)
                    {
                        double mid = 0.5 * (lo + hi);
                        SdfVector gmv;
                        double gm = model.process.EvaluateConditioned(origin + mid * direction, seed, conditioning, out gmv);
                        if (glo * gm <= 0)
                        {
                            hi = mid;
                        }
                        else
                        {
                            lo = mid;
                            glo = gm;
                        }
                        if (hi - lo < 1e-9 * model.lengthScale)
                        {
                            break;
                        }
                    }
                    double root = 0.5 * (lo + hi);
                    SdfVector rootGradient;
                    model.process.EvaluateConditioned(origin + root * direction, seed, conditioning, out rootGradient);
                    result.hit = true;
                    result.t = root;
                    result.gradient = rootGradient;
                    return result;
                }
                t = t1;
                g = g1;
                gradient = g1v;
            }
            return result;
        }
    }

    public sealed unsafe class ScGpisShape : Shape
    {
        private readonly ScGpisModel model;
        private readonly Transform renderFromObject, objectFromRender;
        private readonly bool reverseOrientation, transformSwapsHandedness;
        private readonly Bounds3f bounds;
        private readonly double size;

        public ScGpisShape(ScGpisModel model, Transform renderFromObject, Transform objectFromRender, bool reverseOrientation)
        {
            this.model = model;
            this.renderFromObject = renderFromObject;
            this.objectFromRender = objectFromRender;
            this.reverseOrientation = reverseOrientation;
            transformSwapsHandedness = renderFromObject.SwapsHandedness();
            Bounds3f result = new Bounds3f();
            for (int corner = 0; corner < 8; ++corner)
            {
                Point3f point = renderFromObject.Apply(new Point3f((Float)((corner & 1) != 0 ? model.boxMax.x : model.boxMin.x),
                                                                   (Float)((corner & 2) != 0 ? model.boxMax.y : model.boxMin.y),
                                                                   (Float)((corner & 4) != 0 ? model.boxMax.z : model.boxMin.z)));
                result = corner == 0 ? new Bounds3f(point) : pbrt.Union(result, point);
            }
            Vector3f pad = new Vector3f(1e-4f, 1e-4f, 1e-4f) * pbrt.Length(result.pMax - result.pMin);
            bounds = new Bounds3f(result.pMin - pad, result.pMax + pad);
            size = (model.boxMax - model.boxMin).Length();
        }

        public ScGpisModel Model { get { return model; } }

        public override string ToString()
        {
            return pbrt.StringPrintf("[ ScGpisShape box: %s ]", bounds);
        }

        public override Bounds3f Bounds()
        {
            return bounds;
        }

        public override DirectionCone NormalBounds()
        {
            return DirectionCone.EntireSphere();
        }

        public override Float Area()
        {
            return 0;
        }

        public override pstd.optional<ShapeSample> Sample(Point2f u)
        {
            return default;
        }

        public override Float PDF(Interaction intr)
        {
            return 0;
        }

        public override pstd.optional<ShapeSample> Sample(ShapeSampleContext ctx, Point2f u)
        {
            return default;
        }

        public override Float PDF(ShapeSampleContext ctx, Vector3f wi)
        {
            return 0;
        }

        private bool Prepare(Ray ray, Float tMax, out SdfVector origin, out SdfVector direction, out double scale, out double tStart, out double tEnd)
        {
            Point3f o = objectFromRender.Apply(ray.o);
            Vector3f d = objectFromRender.Apply(ray.d);
            double length = Math.Sqrt((double)d.x * d.x + (double)d.y * d.y + (double)d.z * d.z);
            origin = new SdfVector(o.x, o.y, o.z);
            direction = default;
            scale = length;
            tStart = 0;
            tEnd = 0;
            if (!(length > 0))
            {
                return false;
            }
            direction = new SdfVector(d.x / length, d.y / length, d.z / length);
            double limit = pbrt.IsInf(tMax) ? double.PositiveInfinity : (double)tMax * length;
            double lo = 0, hi = limit;
            for (int axis = 0; axis < 3; ++axis)
            {
                double dir = direction[axis], org = origin[axis];
                double a = model.boxMin[axis], b = model.boxMax[axis];
                if (Math.Abs(dir) < 1e-300)
                {
                    if (org < a || org > b)
                    {
                        return false;
                    }
                    continue;
                }
                double t0 = (a - org) / dir, t1 = (b - org) / dir;
                if (t0 > t1)
                {
                    double swap = t0;
                    t0 = t1;
                    t1 = swap;
                }
                lo = Math.Max(lo, t0);
                hi = Math.Min(hi, t1);
                if (!(lo < hi))
                {
                    return false;
                }
            }
            tStart = lo;
            tEnd = hi;
            return tEnd > tStart;
        }

        public override pstd.optional<ShapeIntersection> Intersect(Ray ray, Float tMax = Infinity)
        {
            SdfVector origin, direction;
            double scale, tStart, tEnd;
            if (!Prepare(ray, tMax, out origin, out direction, out scale, out tStart, out tEnd))
            {
                return default;
            }
            bool renewal = model.memory != ScMemory.Global && GpisRealizations.EnsembleAllowed;
            uint seed = renewal ? GpisRealizations.NextSeed() : GpisRealizations.GetSeed(model);
            ScConditioning conditioning = renewal ? PendingConditioning(ray, scale, seed) : null;
            ScMarchHit hit = ScRayMarcher.March(model, seed, origin, direction, tStart, tEnd, true, conditioning);
            if (!hit.hit)
            {
                return default;
            }
            SdfVector p = origin + hit.t * direction;
            SurfaceInteraction intr = InteractionFromPoint(p, hit.gradient, -ray.d, ray.time, seed);
            if (renewal && Math.Abs(SdfVector.Dot(hit.gradient, direction)) > 1e-9)
            {
                // (the ensemble of the gradient at the hit: the integrator that has it scatters with it instead of with the gradient of this realization)
                intr.gpisEnsemble = ScEnsembleHit.Create(model, p, direction, hit.gradient).ToRender(renderFromObject);
            }
            return new ShapeIntersection(intr, (Float)(hit.t / scale));
        }

        public override bool IntersectP(Ray ray, Float tMax = Infinity)
        {
            SdfVector origin, direction;
            double scale, tStart, tEnd;
            if (!Prepare(ray, tMax, out origin, out direction, out scale, out tStart, out tEnd))
            {
                return false;
            }
            bool renewal = model.memory != ScMemory.Global && GpisRealizations.EnsembleAllowed;
            uint seed = renewal ? GpisRealizations.NextSeed() : GpisRealizations.GetSeed(model);
            ScConditioning conditioning = renewal ? PendingConditioning(ray, scale, seed) : null;
            return ScRayMarcher.March(model, seed, origin, direction, tStart, tEnd, false, conditioning).hit;
        }

        // The realization of a ray that leaves a point of the surface (the vertex that the scattering function left: "renewalplus"): conditioned on the value 0
        // and the gradient of the scattering there
        private ScConditioning PendingConditioning(Ray ray, double scale, uint seed)
        {
            if (model.memory != ScMemory.RenewalPlus)
            {
                return null;
            }
            SdfVector position, gradient;
            if (!GpisRealizations.TakePending(model, new SdfVector(ray.o.x, ray.o.y, ray.o.z), 1e-3 * model.lengthScale / scale, out position, out gradient))
            {
                return null;
            }
            Point3f o = objectFromRender.Apply(new Point3f((Float)position.x, (Float)position.y, (Float)position.z));
            Normal3f g = objectFromRender.Apply(new Normal3f((Float)gradient.x, (Float)gradient.y, (Float)gradient.z));
            return ScConditioning.Create(model.process, seed, new SdfVector(o.x, o.y, o.z), new SdfVector(g.x, g.y, g.z));
        }

        // The surface interaction at a point of the surface with the outward normal of the gradient (f > 0 outside)
        public SurfaceInteraction InteractionFromPoint(SdfVector p, SdfVector gradient, Vector3f wo, Float time, uint seed)
        {
            double l = gradient.Length();
            SdfVector n = l > 0 ? gradient / l : new SdfVector(0, 0, 1);
            double ax = Math.Abs(n.z) < 0.9 ? 0 : 1, ay = 0, az = Math.Abs(n.z) < 0.9 ? 1 : 0;
            double ux = ay * n.z - az * n.y, uy = az * n.x - ax * n.z, uz = ax * n.y - ay * n.x;
            double ul = Math.Sqrt(ux * ux + uy * uy + uz * uz);
            ux *= size / ul;
            uy *= size / ul;
            uz *= size / ul;
            double vx = n.y * uz - n.z * uy, vy = n.z * ux - n.x * uz, vz = n.x * uy - n.y * ux;
            Point3f pr = renderFromObject.Apply(new Point3f((Float)p.x, (Float)p.y, (Float)p.z));
            Vector3f pu = renderFromObject.Apply(new Vector3f((Float)ux, (Float)uy, (Float)uz));
            Vector3f pv = renderFromObject.Apply(new Vector3f((Float)vx, (Float)vy, (Float)vz));
            bool flipNormal = reverseOrientation ^ transformSwapsHandedness;
            Vector3f pError = pbrt.gamma(8) * pbrt.Abs(new Vector3f(pr.x, pr.y, pr.z));
            // The change of the normal along the two tangents (what the manifold sampling of specular paths needs of a surface): the difference of the
            // normals of the same realization on either side of the point
            Normal3f dndu = new Normal3f(0, 0, 0), dndv = new Normal3f(0, 0, 0);
            if (model.curvature)
            {
                double h = 1e-3 * model.lengthScale;
                SdfVector tangentU = new SdfVector(ux, uy, uz), tangentV = new SdfVector(vx, vy, vz);
                SdfVector dnU = NormalChange(p, tangentU, h, seed), dnV = NormalChange(p, tangentV, h, seed);
                Normal3f nu = renderFromObject.Apply(new Normal3f((Float)dnU.x, (Float)dnU.y, (Float)dnU.z));
                Normal3f nv = renderFromObject.Apply(new Normal3f((Float)dnV.x, (Float)dnV.y, (Float)dnV.z));
                dndu = nu;
                dndv = nv;
            }
            return new SurfaceInteraction(new Point3fi(pr, pError), new Point2f(0, 0), wo, pu, pv, dndu, dndv, time, flipNormal, 0);
        }

        // The derivative of the unit normal along the vector t (of any length), by the central difference of the realization at a distance h along its direction
        private SdfVector NormalChange(SdfVector p, SdfVector t, double h, uint seed)
        {
            double length = t.Length();
            SdfVector unit = t / length;
            SdfVector g1, g2;
            model.process.Evaluate(p + h * unit, seed, out g1);
            model.process.Evaluate(p - h * unit, seed, out g2);
            SdfVector n1 = g1.Normalized(), n2 = g2.Normalized();
            return (n1 - n2) * (length / (2 * h));
        }
    }

    // ScGpis Definition: the parameters of the shape
    public static class ScGpis
    {
        public static pstd.vector<Shape> Create(Transform renderFromObject, Transform objectFromRender, bool reverseOrientation, ParameterDictionary parameters,
                                                FileLoc loc, Allocator alloc)
        {
            ScGpisModel model = CreateModel(parameters, loc);
            if (model == null)
            {
                return null;
            }
            pstd.vector<Shape> shapes = new pstd.vector<Shape>();
            shapes.push_back(new ScGpisShape(model, renderFromObject, objectFromRender, reverseOrientation));
            return shapes;
        }

        public static ScGpisModel CreateModel(ParameterDictionary parameters, FileLoc loc)
        {
            double sigma = parameters.GetOneFloat("sigma", 0.05f);
            double lengthScale = parameters.GetOneFloat("lengthscale", 0.2f);
            if (!(sigma > 0) || !(lengthScale > 0))
            {
                pbrt.ErrorExit(loc, "\"scgpis\": \"sigma\" and \"lengthscale\" must be positive.");
            }
            Vector3f anisoGiven = parameters.GetOneVector3f("aniso", new Vector3f(1, 1, 1));
            SdfVector aniso = new SdfVector(anisoGiven.x, anisoGiven.y, anisoGiven.z);
            string kernelName = parameters.GetOneString("kernel", "se");
            double kernelScale = parameters.GetOneFloat("kernelscale", kernelName == "se" ? 4f : 3f);
            ScKernel kernel;
            ScMatrix3 map;
            ScMatrix3 anisoRoot = ScMatrix3.Diagonal(Math.Sqrt(aniso.x), Math.Sqrt(aniso.y), Math.Sqrt(aniso.z));
            if (kernelName == "se")
            {
                kernel = new ScSquaredExponentialKernel();
                // (the splat exp(-|x|^2 / 2) of the length scale l / sqrt 2 has the autocorrelation of the length scale l)
                map = anisoRoot.Scaled(Math.Sqrt(2) / lengthScale);
            }
            else if (kernelName == "matern25" || kernelName == "matern15" || kernelName == "matern05")
            {
                double order = kernelName == "matern25" ? 2.5 : (kernelName == "matern15" ? 1.5 : 0.5);
                kernel = new ScMaternKernel(order, lengthScale);
                map = anisoRoot;
            }
            else if (kernelName == "gaborani" || kernelName == "gaboriso")
            {
                double a = parameters.GetOneFloat("a", (float)(1 / lengthScale));
                double frequency = parameters.GetOneFloat("frequency", (float)(1 / lengthScale));
                Vector3f dir = parameters.GetOneVector3f("direction", new Vector3f(0, 0, 1));
                kernel = kernelName == "gaborani" ? (ScKernel)new ScGaborAnisotropicKernel(a, frequency, new SdfVector(dir.x, dir.y, dir.z))
                                                  : new ScGaborIsotropicKernel(a, frequency);
                map = anisoRoot;
            }
            else
            {
                pbrt.ErrorExit(loc, "\"scgpis\": \"kernel\" is \"se\", \"matern25\", \"matern15\", \"matern05\", \"gaborani\" or \"gaboriso\".");
                return null;
            }
            ScCovariance covariance = new ScCovariance(kernel, sigma, map, kernelScale);
            string weightName = parameters.GetOneString("weights", "bernoulli");
            if (weightName != "bernoulli" && weightName != "normal")
            {
                pbrt.ErrorExit(loc, "\"scgpis\": \"weights\" is \"bernoulli\" or \"normal\".");
            }
            covariance.lengthScaleField = ParseField(parameters, loc, "lengthscalefield", "scale0", "scale1");
            covariance.amplitudeField = ParseField(parameters, loc, "amplitudefield", "amplitude0", "amplitude1");

            SdfVector boxMin, boxMin2, boxMax, boxMax2;
            GpMean mean = Gpis.ParseMean(parameters, loc, "scgpis", sigma * covariance.amplitudeField.Maximum() * 1.5, out boxMin, out boxMax);
            if (mean == null)
            {
                return null;
            }
            Point3f givenMin = parameters.GetOnePoint3f("boxmin", new Point3f((Float)boxMin.x, (Float)boxMin.y, (Float)boxMin.z));
            Point3f givenMax = parameters.GetOnePoint3f("boxmax", new Point3f((Float)boxMax.x, (Float)boxMax.y, (Float)boxMax.z));
            boxMin2 = new SdfVector(givenMin.x, givenMin.y, givenMin.z);
            boxMax2 = new SdfVector(givenMax.x, givenMax.y, givenMax.z);

            ScProcess process = new ScProcess(mean, covariance, parameters.GetOneInt("impulses", 8),
                                              weightName == "normal" ? ScWeights.Normal : ScWeights.Bernoulli);
            ScGpisModel model = new ScGpisModel();
            model.process = process;
            model.boxMin = boxMin2;
            model.boxMax = boxMax2;
            model.lengthScale = lengthScale;
            model.rootTolerance = parameters.GetOneFloat("roottolerance", 1e-4f);
            model.step = parameters.GetOneFloat("step", 0.125f);
            model.maxSteps = parameters.GetOneInt("maxsteps", 20000);
            model.block = lengthScale * parameters.GetOneFloat("block", 1f);
            model.curvature = parameters.GetOneBool("curvature", true);
            model.secondOrder = parameters.GetOneBool("secondorder", true);
            model.rigorous = process.HasRigorousBound && !parameters.GetOneBool("fixedstep", false);
            string memoryName = parameters.GetOneString("memory", "global");
            if (memoryName == "global")
            {
                model.memory = ScMemory.Global;
            }
            else if (memoryName == "renewal" || memoryName == "renewalplus")
            {
                model.memory = memoryName == "renewal" ? ScMemory.Renewal : ScMemory.RenewalPlus;
                if (!ScConditioning.Supports(process) || !model.rigorous)
                {
                    pbrt.ErrorExit(loc, "\"scgpis\": the renewal memory models have the ensemble of the gradient in closed form for the stationary \"se\" and \"matern25\" kernels.");
                }
            }
            else
            {
                pbrt.ErrorExit(loc, "\"scgpis\": \"memory\" is \"global\", \"renewal\" or \"renewalplus\".");
            }
            string neeName = parameters.GetOneString("nee", "all");
            if (neeName == "all")
            {
                model.nee = ScNeeStrategy.All;
            }
            else if (neeName == "uni")
            {
                model.nee = ScNeeStrategy.Uni;
            }
            else if (neeName == "emitter")
            {
                model.nee = ScNeeStrategy.Emitter;
            }
            else if (neeName == "cpnee")
            {
                model.nee = ScNeeStrategy.Cpnee;
            }
            else
            {
                pbrt.ErrorExit(loc, "\"scgpis\": \"nee\" is \"all\", \"uni\", \"emitter\" or \"cpnee\".");
            }
            if (!model.rigorous)
            {
                pbrt.Warning(loc, "\"scgpis\": the splat of this kernel has no bound of its gradient (or \"fixedstep\" is set): the ray is marched with the fixed step \"step\" (" +
                                  model.step + " of the length scale), which can miss two zeros that are closer than a step.");
            }
            return model;
        }

        private static ScField ParseField(ParameterDictionary parameters, FileLoc loc, string name, string firstName, string secondName)
        {
            string kind = parameters.GetOneString(name, "constant");
            double first = parameters.GetOneFloat(firstName, 1f), second = parameters.GetOneFloat(secondName, first == 1 ? 1f : (float)first);
            if (kind == "constant")
            {
                return new ScConstantField(first);
            }
            if (kind == "ramp")
            {
                Point3f start = parameters.GetOnePoint3f("rampstart", new Point3f(0, 0, -1));
                Point3f end = parameters.GetOnePoint3f("rampend", new Point3f(0, 0, 1));
                SdfVector direction = new SdfVector(end.x - start.x, end.y - start.y, end.z - start.z);
                double length = direction.Length();
                if (!(length > 0))
                {
                    pbrt.ErrorExit(loc, "\"scgpis\": \"rampstart\" and \"rampend\" are different points.");
                }
                return new ScRampField(first, second, new SdfVector(start.x, start.y, start.z), direction, length);
            }
            if (kind == "grid")
            {
                List<Float> values = parameters.GetFloatArray(name.Replace("field", "grid"));
                List<int> resolution = parameters.GetIntArray("gridres");
                Point3f lower = parameters.GetOnePoint3f("gridmin", new Point3f(-1, -1, -1));
                Point3f upper = parameters.GetOnePoint3f("gridmax", new Point3f(1, 1, 1));
                if (resolution.Count != 3 || resolution[0] < 2 || resolution[1] < 2 || resolution[2] < 2 || values.Count != resolution[0] * resolution[1] * resolution[2])
                {
                    pbrt.ErrorExit(loc, "\"scgpis\": a grid field needs \"gridres\" (at least 2 per axis) and as many values as the grid has points.");
                }
                double[] array = new double[values.Count];
                for (int i = 0; i < array.Length; ++i)
                {
                    array[i] = values[i];
                }
                return new ScGridField(array, resolution[0], resolution[1], resolution[2], new SdfVector(lower.x, lower.y, lower.z), new SdfVector(upper.x, upper.y, upper.z));
            }
            pbrt.ErrorExit(loc, "\"scgpis\": \"" + name + "\" is \"constant\", \"ramp\" or \"grid\".");
            return null;
        }
    }
}
