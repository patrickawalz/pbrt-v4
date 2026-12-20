// (not in pbrt-v4) scensemble.cs: the ensemble of the surfaces of a sparse convolution GPIS at a hit, and the conditional product next event estimation
//
// Shi, Xu and Jarosz, "Conditional Product Next Event Estimation for Gaussian Process Implicit Surfaces" (EGSR 2026), on the Renewal+ memory model of Xu,
// Bitterli, d'Eon and Jarosz (SIGGRAPH Asia 2025). In the renewal models each ray has a realization of its own, so what the transport at a hit has to
// average is over the gradient of the realization there, and that is a Gaussian that the hit has conditioned on what the ray measured: the derivative of the
// field along the ray (the march knows it), which leaves the two components of the gradient that are free,
//
//        grad f = c + gu a + gv b          gu, gv standard normal,          c = grad mean + sigma g_w M^T w,  a = sigma sqrt(g) M^T u,  b = sigma sqrt(g) M^T v,
//
// where (u, v, w) is an orthonormal frame of the space of the kernel with w along the ray (M d / |M d|), g the variance of the gradient of the kernel and M the
// map of the world to the kernel space ("the conditional visible gradient distribution" of the paper: the gradient of a visible point on the ray).
//
// The ensemble scatters like a microfacet distribution of mirrors whose normals are those of this plane of gradients: the density of the direction that a ray
// leaves in is the density of the normal over the Jacobian of the reflection, in closed form (the plane is perpendicular to the ray, which makes the Jacobian
// short): with n the unit normal that reflects wo into wi,
//
//        p(wi) = phi(gu) phi(gv) g_ray^2 / (4 |a x b| (n . wo)^4).
//
// Three strategies sample the direction of a light and are combined at the vertex by the balance heuristic:
//   UNI      the scattering function itself: gu and gv are drawn and the normal is reflected (ScEnsembleBxDF.Sample_f).
//   emitter  the light is sampled (its own SampleLi) and the density of the ensemble gives the weight of the direction (p(wi) above).
//   CPNEE    the conditional product next event estimation: gv is drawn, and gu from the Gaussian truncated to the values whose reflection is inside the cone of
//            the light. On the plane of gradients that vary with gu the normals are those of a great circle, whose reflections of wo are a circle of directions
//            (the "scattering circle", of radius sqrt(1 - (wo . m)^2) around -(wo . m) m with m the pole of the great circle); the cone of the light is
//            another circle, and the part of the first inside the second is an arc whose ends are the values of gu that bound the truncation (an interval, the
//            two tails, none or all). The paper finds the ends of the arc from the intersection of the two circles through their Euclidean centres; here they
//            are found from the equation of the circle in the angle of the reflection, which is the same two points.
//   The density of CPNEE of a direction is the ensemble density over the mass of the truncation, p(wi) / Z(gv), for the directions of the cone.
//
// The ensemble is the renewal model: it is the average over realizations that are independent between rays (Renewal+: conditioned on the value and the gradient
// at the origin of the ray, scconditioning.cs), not the realization of one sample, so it is a model of the paper that has the bias of the model of the paper
// against the global realization (which is what "memory" "global" renders), and no bias in the estimator of the model.

using System;
using Attenuation = pbrt.PolarisedLightSystem.Attenuation;

namespace pbrt
{
    public enum ScMemory
    {
        Global,
        Renewal,
        RenewalPlus,
    }

    public enum ScNeeStrategy
    {
        All,
        Uni,
        Emitter,
        Cpnee,
    }

    // The set of the gu whose reflection is inside a cone: none, all, an interval or the two tails
    public struct ScCapArc
    {
        public int kind;
        public double low, high;
        public double mass;
    }

    public sealed class ScEnsembleHit
    {
        public ScGpisModel model;
        public SdfVector position, direction;
        public SdfVector centre, axisU, axisV;
        public double alongRay;
        private double crossLength;

        // The ensemble of the hit at `p` of the ray along `d` (unit, in the space of the object), where the realization has the gradient `gradient`
        public static ScEnsembleHit Create(ScGpisModel model, SdfVector p, SdfVector d, SdfVector gradient)
        {
            ScCovariance covariance = model.process.covariance;
            ScKernel kernel = covariance.kernel;
            double scale = covariance.lengthScaleField.At(p);
            ScMatrix3 map = covariance.worldToKernel.Scaled(1 / scale);
            double sigma = covariance.AmplitudeAt(p);
            double gradientVariance = kernel.GradientVariance();
            SdfVector meanGradient = model.process.mean.Gradient(p);
            SdfVector md = map.Multiply(d);
            double mdLength = md.Length();
            SdfVector w = md / mdLength;
            double gw = (SdfVector.Dot(gradient, d) - SdfVector.Dot(meanGradient, d)) / (sigma * mdLength);
            // (the free directions: u across the ray and the direction of the longest correlation, the paper's choice, which makes the plane collapse to a line
            // where the correlation along one axis is infinite)
            int longest = 0;
            double smallest = double.MaxValue;
            for (int axis = 0; axis < 3; ++axis)
            {
                SdfVector e = new SdfVector(axis == 0 ? 1 : 0, axis == 1 ? 1 : 0, axis == 2 ? 1 : 0);
                double length = map.Multiply(e).Length();
                if (length < smallest - 1e-12)
                {
                    smallest = length;
                    longest = axis;
                }
            }
            SdfVector q = map.Multiply(new SdfVector(longest == 0 ? 1 : 0, longest == 1 ? 1 : 0, longest == 2 ? 1 : 0));
            SdfVector u = SdfVector.Cross(w, q);
            if (u.LengthSquared() < 1e-12 * q.LengthSquared())
            {
                u = Math.Abs(w.x) < 0.9 ? SdfVector.Cross(w, new SdfVector(1, 0, 0)) : SdfVector.Cross(w, new SdfVector(0, 1, 0));
            }
            u = u.Normalized();
            SdfVector v = SdfVector.Cross(w, u);
            double scaleGradient = sigma * Math.Sqrt(gradientVariance);
            ScEnsembleHit hit = new ScEnsembleHit();
            hit.model = model;
            hit.position = p;
            hit.direction = d;
            hit.centre = meanGradient + (sigma * gw) * map.MultiplyTranspose(w);
            hit.axisU = scaleGradient * map.MultiplyTranspose(u);
            hit.axisV = scaleGradient * map.MultiplyTranspose(v);
            hit.alongRay = SdfVector.Dot(gradient, d);
            hit.crossLength = SdfVector.Cross(hit.axisU, hit.axisV).Length();
            return hit;
        }

        // The same hit in the space of the render: the position and the direction as a point and a vector, the gradient (a covector) as a normal
        public ScEnsembleHit ToRender(Transform renderFromObject)
        {
            ScEnsembleHit hit = new ScEnsembleHit();
            hit.model = model;
            Point3f pr = renderFromObject.Apply(new Point3f((Float)position.x, (Float)position.y, (Float)position.z));
            hit.position = new SdfVector(pr.x, pr.y, pr.z);
            Vector3f dr = renderFromObject.Apply(new Vector3f((Float)direction.x, (Float)direction.y, (Float)direction.z));
            hit.direction = new SdfVector(dr.x, dr.y, dr.z).Normalized();
            hit.centre = Covector(renderFromObject, centre);
            hit.axisU = Covector(renderFromObject, axisU);
            hit.axisV = Covector(renderFromObject, axisV);
            hit.alongRay = SdfVector.Dot(hit.centre, hit.direction);
            hit.crossLength = SdfVector.Cross(hit.axisU, hit.axisV).Length();
            return hit;
        }

        private static SdfVector Covector(Transform renderFromObject, SdfVector g)
        {
            Normal3f n = renderFromObject.Apply(new Normal3f((Float)g.x, (Float)g.y, (Float)g.z));
            return new SdfVector(n.x, n.y, n.z);
        }

        // The gradient that reflects wo into wi, and the (gu, gv) of it (false where there is none: wo and wi on no mirror, or a ray that is along the surface)
        public bool Inverse(SdfVector wo, SdfVector wi, out double gu, out double gv, out SdfVector normal)
        {
            gu = 0;
            gv = 0;
            normal = default;
            SdfVector h = wo + wi;
            double hl = h.Length();
            if (!(hl > 1e-9))
            {
                return false;
            }
            SdfVector n = h / hl;
            double cosine = SdfVector.Dot(n, wo);
            if (!(cosine > 1e-9) || !(Math.Abs(alongRay) > 1e-300))
            {
                return false;
            }
            normal = n;
            SdfVector g = (-alongRay / cosine) * n;
            SdfVector delta = g - centre;
            double aa = SdfVector.Dot(axisU, axisU), ab = SdfVector.Dot(axisU, axisV), bb = SdfVector.Dot(axisV, axisV);
            double ra = SdfVector.Dot(axisU, delta), rb = SdfVector.Dot(axisV, delta);
            double det = aa * bb - ab * ab;
            if (!(det > 0))
            {
                return false;
            }
            gu = (bb * ra - ab * rb) / det;
            gv = (aa * rb - ab * ra) / det;
            return true;
        }

        // The gradient of the field for a pair (gu, gv)
        public SdfVector GradientOf(double gu, double gv)
        {
            return centre + gu * axisU + gv * axisV;
        }

        private static double Density(double x)
        {
            return Math.Exp(-0.5 * x * x) / Math.Sqrt(2 * Math.PI);
        }

        // The density of the direction that the normal of (gu, gv) reflects wo into, per solid angle
        private double DensityOf(double gu, double gv, double cosine)
        {
            return Density(gu) * Density(gv) * alongRay * alongRay / (4 * crossLength * cosine * cosine * cosine * cosine);
        }

        // The density of wi for the ensemble (0 where no mirror of the plane sends wo to wi)
        public double DirectionPdf(SdfVector wo, SdfVector wi)
        {
            double gu, gv;
            SdfVector n;
            if (!Inverse(wo, wi, out gu, out gv, out n))
            {
                return 0;
            }
            return DensityOf(gu, gv, SdfVector.Dot(n, wo));
        }

        // The direction of a draw of (gu, gv), from two standard normals
        public bool Sample(SdfVector wo, double z0, double z1, out SdfVector wi, out double pdf, out SdfVector gradient)
        {
            wi = default;
            pdf = 0;
            gradient = GradientOf(z0, z1);
            double length = gradient.Length();
            if (!(length > 0))
            {
                return false;
            }
            SdfVector n = gradient / length;
            double cosine = SdfVector.Dot(n, wo);
            if (cosine < 0)
            {
                n = -n;
                cosine = -cosine;
            }
            if (!(cosine > 1e-9))
            {
                return false;
            }
            wi = 2 * cosine * n - wo;
            pdf = DensityOf(z0, z1, cosine);
            return pdf > 0;
        }

        // The gradient that a scattering from wo to wi has (what the ray that leaves conditions the realization on): along the normal, with the length that the
        // ray has measured
        public bool GradientFor(SdfVector wo, SdfVector wi, out SdfVector gradient)
        {
            gradient = default;
            double gu, gv;
            SdfVector n;
            if (!Inverse(wo, wi, out gu, out gv, out n))
            {
                return false;
            }
            gradient = GradientOf(gu, gv);
            return true;
        }

        // The values of gu whose reflection of wo is inside the cone around `axis` (cosine of the half angle `cosHalf`), for the given gv
        public ScCapArc Arc(double gv, SdfVector wo, SdfVector axis, double cosHalf)
        {
            ScCapArc arc = default;
            SdfVector c = centre + gv * axisV;
            double al = axisU.Length();
            SdfVector m = SdfVector.Cross(axisU, c);
            double ml = m.Length();
            if (!(al > 0) || !(ml > 1e-14 * al * c.Length()))
            {
                return arc;
            }
            m = m / ml;
            SdfVector e1 = axisU / al;
            SdfVector e2 = SdfVector.Cross(m, e1);
            double c1 = SdfVector.Dot(c, e1), c2 = SdfVector.Dot(c, e2);
            double wo1 = SdfVector.Dot(wo, e1), wo2 = SdfVector.Dot(wo, e2), woM = SdfVector.Dot(wo, m);
            double rho = Math.Sqrt(wo1 * wo1 + wo2 * wo2);
            double alpha = Math.Atan2(wo2, wo1);
            // (the reflections of wo by the normals of the great circle, with the angle psi = 2 phi - alpha: a circle of the radius rho around -(wo . m) m)
            double A = -woM * SdfVector.Dot(m, axis);
            double B = rho * SdfVector.Dot(e1, axis), C = rho * SdfVector.Dot(e2, axis);
            double R = Math.Sqrt(B * B + C * C);
            if (R < 1e-12)
            {
                arc.kind = A >= cosHalf ? 1 : 0;
                arc.mass = arc.kind == 1 ? 1 : 0;
                return arc;
            }
            double t = (cosHalf - A) / R;
            if (t <= -1)
            {
                arc.kind = 1;
                arc.mass = 1;
                return arc;
            }
            if (t > 1)
            {
                return arc;
            }
            double delta = Math.Acos(t);
            double psi0 = Math.Atan2(C, B);
            double phi1 = 0.5 * (psi0 - delta + alpha);
            phi1 -= Math.PI * Math.Floor(phi1 / Math.PI);
            double phi2 = phi1 + delta;
            if (phi2 <= Math.PI)
            {
                // (gu falls as the angle of the normal grows)
                arc.kind = 2;
                arc.low = ValueAt(phi2, c1, c2, al);
                arc.high = ValueAt(phi1, c1, c2, al);
                arc.mass = Mass(arc.low, arc.high);
            }
            else
            {
                arc.kind = 3;
                arc.low = ValueAt(phi1, c1, c2, al);
                arc.high = ValueAt(phi2 - Math.PI, c1, c2, al);
                arc.mass = GpMath.NormalCdf(arc.low) + GpMath.NormalTail(arc.high);
            }
            return arc;
        }

        // The gu of the line of normals at the angle phi of the plane of the great circle
        private static double ValueAt(double phi, double c1, double c2, double al)
        {
            double s = Math.Sin(phi);
            if (!(s > 1e-300))
            {
                return phi < 0.5 * Math.PI ? double.PositiveInfinity : double.NegativeInfinity;
            }
            return (c2 * Math.Cos(phi) / s - c1) / al;
        }

        private static double Mass(double low, double high)
        {
            if (low >= 0)
            {
                return GpMath.NormalTail(low) - GpMath.NormalTail(high);
            }
            return GpMath.NormalCdf(high) - GpMath.NormalCdf(low);
        }

        // A draw of the standard normal truncated to [low, high] from u in [0, 1)
        private static double Truncated(double low, double high, double u)
        {
            if (low >= 0)
            {
                double q = GpMath.NormalTail(low) - u * (GpMath.NormalTail(low) - GpMath.NormalTail(high));
                return -GpMath.NormalQuantile(Math.Max(q, 1e-300));
            }
            double p = GpMath.NormalCdf(low) + u * (GpMath.NormalCdf(high) - GpMath.NormalCdf(low));
            return GpMath.NormalQuantile(Math.Min(Math.Max(p, 1e-300), 1 - 1e-16));
        }

        // The conditional product next event estimation: a direction towards the cone of a light, with its density
        public bool CpneeSample(SdfVector wo, SdfVector axis, double cosHalf, double uv, double uu, out SdfVector wi, out double pdf)
        {
            wi = default;
            pdf = 0;
            double gv = GpMath.NormalQuantile(Math.Min(Math.Max(uv, 1e-12), 1 - 1e-12));
            ScCapArc arc = Arc(gv, wo, axis, cosHalf);
            if (arc.kind == 0 || !(arc.mass > 1e-14))
            {
                return false;
            }
            double gu;
            if (arc.kind == 1)
            {
                gu = GpMath.NormalQuantile(Math.Min(Math.Max(uu, 1e-12), 1 - 1e-12));
            }
            else if (arc.kind == 2)
            {
                gu = Truncated(arc.low, arc.high, uu);
            }
            else
            {
                double lowMass = GpMath.NormalCdf(arc.low), highMass = GpMath.NormalTail(arc.high);
                double pick = uu * (lowMass + highMass);
                if (pick < lowMass)
                {
                    gu = Truncated(double.NegativeInfinity, arc.low, pick / lowMass);
                }
                else
                {
                    gu = Truncated(arc.high, double.PositiveInfinity, (pick - lowMass) / highMass);
                }
            }
            SdfVector direction;
            double density;
            SdfVector gradient;
            if (!Sample(wo, gu, gv, out direction, out density, out gradient))
            {
                return false;
            }
            wi = direction;
            pdf = density / arc.mass;
            return pdf > 0;
        }

        // The density of the direction wi for the conditional product sampling of the cone (0 outside it)
        public double CpneePdf(SdfVector wo, SdfVector wi, SdfVector axis, double cosHalf)
        {
            if (SdfVector.Dot(wi, axis) < cosHalf)
            {
                return 0;
            }
            double gu, gv;
            SdfVector n;
            if (!Inverse(wo, wi, out gu, out gv, out n))
            {
                return 0;
            }
            ScCapArc arc = Arc(gv, wo, axis, cosHalf);
            if (arc.kind == 0 || !(arc.mass > 1e-14))
            {
                return 0;
            }
            return DensityOf(gu, gv, SdfVector.Dot(n, wo)) / arc.mass;
        }
    }

    // The cone of the directions to a light from a point (the bounding sphere of its shape: the exact cone of a sphere)
    public static class ScEnsembleLights
    {
        public static bool Cone(Light light, SdfVector x, out SdfVector axis, out double cosHalf)
        {
            axis = default;
            cosHalf = 1;
            DiffuseAreaLight area = light as DiffuseAreaLight;
            Point3f center;
            Float radius;
            if (area == null || !area.BoundingSphere(out center, out radius))
            {
                return false;
            }
            SdfVector toCentre = new SdfVector(center.x - x.x, center.y - x.y, center.z - x.z);
            double distance = toCentre.Length();
            double r = radius * (1 + 1e-5);
            if (!(distance > r * 1.0001))
            {
                return false;
            }
            axis = toCentre / distance;
            double sine = r / distance;
            cosHalf = Math.Sqrt(Math.Max(0, 1 - sine * sine));
            return true;
        }
    }

    // ScEnsembleBxDF Definition: the BxDF of a hit of the ensemble (smooth conductor facets, whose normals are the gradients of the ensemble)
    public sealed unsafe class ScEnsembleBxDF : BxDF
    {
        public ScEnsembleBxDF(ScEnsembleHit hit, Frame frame, SampledSpectrum eta, SampledSpectrum k)
        {
            this.hit = hit;
            this.frame = frame;
            this.eta = eta;
            this.k = k;
        }

        public ScEnsembleHit Hit { get { return hit; } }

        public Frame LocalFrame { get { return frame; } }

        public override BxDFFlags Flags()
        {
            return BxDFFlags.GlossyReflection;
        }

        private SdfVector Render(Vector3f local)
        {
            Vector3f v = frame.FromLocal(local);
            return new SdfVector(v.x, v.y, v.z);
        }

        private Vector3f ToLocal(SdfVector render)
        {
            return frame.ToLocal(new Vector3f((Float)render.x, (Float)render.y, (Float)render.z));
        }

        // The scalar value of the scattering of wo to wi for the normal n (f |cos wi| = F p(wi))
        private bool Evaluate(Vector3f wo, Vector3f wi, bool pending, out SampledSpectrum f, out Float pdf, out Vector3f wm)
        {
            f = default;
            pdf = 0;
            wm = default;
            if (wo.z == 0 || wi.z == 0)
            {
                return false;
            }
            SdfVector woRender = Render(wo), wiRender = Render(wi);
            double gu, gv;
            SdfVector n;
            if (!hit.Inverse(woRender, wiRender, out gu, out gv, out n))
            {
                return false;
            }
            double density = hit.DirectionPdf(woRender, wiRender);
            if (!(density > 0))
            {
                return false;
            }
            wm = ToLocal(n);
            SampledSpectrum F = FrComplex(AbsDot(wo, wm), eta, k);
            f = F * (Float)(density / Math.Abs(wi.z));
            pdf = (Float)density;
            if (pending)
            {
                SetPending(hit.GradientOf(gu, gv));
            }
            return true;
        }

        // The ray that leaves along wi has a realization that is conditioned on this gradient at this point (Renewal+)
        private void SetPending(SdfVector gradient)
        {
            if (hit.model.memory == ScMemory.RenewalPlus)
            {
                GpisRealizations.SetPending(hit.model, hit.position, gradient);
            }
        }

        public override SampledSpectrum f(Vector3f wo, Vector3f wi, TransportMode mode)
        {
            SampledSpectrum f;
            Float pdf;
            Vector3f wm;
            return Evaluate(wo, wi, true, out f, out pdf, out wm) ? f : default;
        }

        public override pstd.optional<BSDFSample> Sample_f(Vector3f wo, Float uc, Point2f u, TransportMode mode, BxDFReflTransFlags sampleFlags)
        {
            Vector3f wm;
            return Sample(wo, u, true, out wm);
        }

        private pstd.optional<BSDFSample> Sample(Vector3f wo, Point2f u, bool pending, out Vector3f wm)
        {
            wm = default;
            if (wo.z == 0)
            {
                return default;
            }
            double r = Math.Sqrt(-2 * Math.Log(Math.Max((double)u.x, 1e-300)));
            double phi = 2 * Math.PI * u.y;
            SdfVector wiRender;
            double density;
            SdfVector gradient;
            if (!hit.Sample(Render(wo), r * Math.Cos(phi), r * Math.Sin(phi), out wiRender, out density, out gradient))
            {
                return default;
            }
            Vector3f wi = ToLocal(wiRender);
            if (wi.z == 0)
            {
                return default;
            }
            SdfVector n = gradient.Normalized();
            if (SdfVector.Dot(n, Render(wo)) < 0)
            {
                n = -n;
            }
            wm = ToLocal(n);
            SampledSpectrum F = FrComplex(AbsDot(wo, wm), eta, k);
            if (pending)
            {
                SetPending(gradient);
            }
            return new BSDFSample(F * (Float)(density / Math.Abs(wi.z)), wi, (Float)density, BxDFFlags.GlossyReflection);
        }

        public override Float PDF(Vector3f wo, Vector3f wi, TransportMode mode, BxDFReflTransFlags sampleFlags)
        {
            if ((sampleFlags & BxDFReflTransFlags.Reflection) == 0 || wo.z == 0 || wi.z == 0)
            {
                return 0;
            }
            return (Float)hit.DirectionPdf(Render(wo), Render(wi));
        }

        public override bool HasMuellerMatrix()
        {
            return true;
        }

        // The matrix of the facet over its scalar reflectance (the first element of the matrix is the reflectance, and the scalar value of the BxDF has it)
        private bool NormalisedFacet(BSDF bsdf, Vector3f wo, Vector3f wi, Vector3f wm, TransportMode mode, out Attenuation matrix)
        {
            Attenuation facet = PolarisedFacet.Conductor(bsdf, 1, wo, wi, wm, eta, k, mode == TransportMode.Radiance);
            return PolarisedFacet.Normalise(facet, FrComplex(AbsDot(wo, wm), eta, k), new SampledSpectrum(1f), out matrix);
        }

        // The mirror facet that reflects wo into wi: the Mueller matrix of the Fresnel equations at its normal
        public override SampledSpectrum f(BSDF bsdf, Vector3f wo, Vector3f wi, TransportMode mode, out bool polarised, out Attenuation matrix)
        {
            SampledSpectrum f;
            Float pdf;
            Vector3f wm;
            polarised = false;
            matrix = default;
            if (!Evaluate(wo, wi, true, out f, out pdf, out wm))
            {
                return default;
            }
            polarised = NormalisedFacet(bsdf, wo, wi, wm, mode, out matrix);
            return f;
        }

        public override pstd.optional<BSDFSample> Sample_f(BSDF bsdf, Vector3f wo, Float uc, Point2f u, TransportMode mode, BxDFReflTransFlags sampleFlags,
                                                           out bool polarised, out Attenuation matrix)
        {
            Vector3f wm;
            pstd.optional<BSDFSample> sample = Sample(wo, u, true, out wm);
            polarised = false;
            matrix = default;
            if (!sample)
            {
                return default;
            }
            polarised = NormalisedFacet(bsdf, wo, sample.value().wi, wm, mode, out matrix);
            return sample;
        }

        public override void Regularize()
        {
        }

        public static string Name() { return "ScEnsembleBxDF"; }

        public override string ToString()
        {
            return StringPrintf("[ ScEnsembleBxDF eta: %s k: %s ]", eta, k);
        }

        private readonly ScEnsembleHit hit;
        private readonly Frame frame;
        private readonly SampledSpectrum eta, k;
    }
}
