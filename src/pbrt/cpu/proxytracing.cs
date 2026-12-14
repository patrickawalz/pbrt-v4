// (not in pbrt-v4) cpu/proxytracing.cs
//
// Proxy tracing for "integralbdpt" ("bool proxytracing"): Su, Li, Yin, Zhang, Li, "Proxy Tracing: Unbiased Reciprocal Estimation for Optimized
// Sampling in BDPT" (arXiv 2503.23412). Written from the paper (and the subspaces of Su, Li, Wang, "Subspace Probabilistic Connections for
// Bidirectional Path Tracing", ACM TOG 41(4) 2022), not from the code of either.
//
// A light subpath that ends at a glossy surface next to the area light that it starts at (L S) would be connected to the eye subpath by the
// strategies of bdpt with the narrow lobe of the surface at the connection, which rarely points at the light. Proxy tracing keeps the glossy vertex S of
// the light subpaths of a pass (a pool of M light subpaths), takes one of them for an eye vertex z (the first vertex of the eye subpath that is not
// specular, with Gamma, the probabilities of the subspaces of S for the subspace of z), and traces the light vertex again from S toward z by sampling the BSDF
// of S: the path z S L has the lobe of S. The density of S is the density P(S) of the light subpath that made it, an integral over the light that has
// no closed form, and the estimate of the path needs 1 / P(S): it is estimated without bias (Algorithm 1 of the paper, ReciprocalEstimate), five times
// for each vertex of the pool, and the weight of the strategy against those of bdpt uses the density with the variance of the estimate (Eq. 26):
// the effective density of S is Gamma / (A (1 + CV^2)), with A the area of the subspace of S (the mean of 1 / P over it) and CV the coefficient of variation of the
// reciprocal estimate there. The statistics (the subspaces, A, CV, Gamma) come from a pre-trace and stay the same for the whole render, so the weights of
// every strategy of a path are the same function of the path in every pass.
//
// The paths of the strategy are those with an area light "DiffuseAreaLight" directly after S, in a scene without media (the estimate of P has no
// medium and no surface that is passed through: a surface that has no BSDF between S and the light is a restriction).
//
// Three tracers, one for each kind of path (each has its own pool, subspaces, Gamma and weight; a path is of one kind only), all with the same structure:
//   L S    (the default)                  S is the first vertex of the light subpath; the light is the retraced vertex.
//   L D S  ("bool proxydiffuse" true)     S follows a Lambertian vertex D: the point of the light is kept with S (the control vertex of the paper), D is traced again by the
//                                         BSDF of S, and its density is the integral over the point of D, estimated by the supporting density of two strategies
//                                         (Sec. 5.3: a cosine direction from the light, and one from S), bounded by the distance of S to the light.
//   L S S  ("bool proxychain" true)       S follows a glossy vertex (u = 2): the glossy vertex and the light are traced again by the BSDF of S and of that vertex; the
//                                         supporting density is the trace from S (the only strategy of the paper for u > 1).
// A vertex S of the last two is kept only in the subspaces of S in which the reciprocal estimates of the pre-trace ended (the estimate that reaches the
// limit of nodes is biased, and the strategy leaves the paths of the other subspaces to the other strategies).
// The grids of 10 x 10 pixels of Sec. 6.1 set the probability of trying the strategy (1 where it is more than 5% of the light of the first passes, 0.2 elsewhere).

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;

namespace pbrt
{
    using static pbrt;
    using PLight = PolarisedLightSystem.Light;
    using PAttenuation = PolarisedLightSystem.Attenuation;

    // A vertex S of a light subpath of the pool
    public sealed class ProxyPoolMember
    {
        // The surface point as the intersection returned it (before the BSDF was made: it is made again for the wavelengths of the sample that uses it)
        public SurfaceInteraction raw;
        // The mean of the reciprocal estimates of 1 / P(S)
        public double inverse;
        // The variance of one reciprocal estimate
        public double variance;
        public int subspace;
        // Whether a reciprocal estimate of the vertex was ended by the limit of nodes (it is biased)
        public bool truncated;
        // (L D S) The vertex of the light that the light subpath started at, as the intersection of a ray from the diffuse vertex that is before S returned it, and
        // the density of that point (the probability of the light times its density of position); null for the vertices S that are next to the light
        public SurfaceInteraction light;
        public double lightDensity;
    }

    public sealed unsafe class ProxyTracer
    {
        // The options
        public int lightPaths = 20000;
        public int poolSize = 400;
        public int repeats = 5;
        public int specularSubspaces = 20;
        public int eyeSubspaces = 10;
        // The weight k_d of the incident direction in the distance of the subspaces of the points z (Eq. 18)
        public float directionWeight = 0.05f;
        public int pretraceLightPaths = 200000;
        public int pretraceEyePoints = 20000;
        // The pairs of a vertex z and a vertex S that a round of the estimate of Gamma tries for each z
        public int pairsPerPointPerRound = 64;
        public int maxNodes = 200000;
        // The proxy samples of each camera subpath (the samples of the strategy are taken with n times the number of the others in the weights)
        public int samplesPerPath = 8;
        // The number of diffuse vertices between the light and the vertex S: 0 for the paths L S, 1 for the paths L D S (the vertex of the light is kept with S, and
        // the diffuse vertex is traced again, Sec. 5 of the paper with u = 1 and the control vertex at the light)
        public int prefix = 0;
        // The number of consecutive glossy vertices of the light subpath next to the vertex S, with S: 1 for L S and L D S, 2 for L S S (u = 2 of the paper: the
        // glossy vertex before S is traced again with S, by the BSDF of S and then that of the vertex that it finds; the density of S has only the strategy that traces from S)
        public int chain = 1;
        // The number of vertices after S that the strategy traces again, besides the light itself (0 for L S, 1 for L D S and for L S S)
        int Extra
        {
            get { return prefix + chain - 1; }
        }
        // The grids of the image (Sec. 6.1 of the paper): in a grid of gridSize x gridSize pixels in which the paths of the strategy are more than 5% of the light of the
        // first gridPasses passes, a camera subpath tries the strategy with probability 1, in the other grids with probability 0.2. The probability is a factor of the
        // density of the strategy for the path (the grid is the one of the pixel of the camera subpath of the path)
        public bool useGrid = true;
        public int gridPasses = 4;
        public const int gridSize = 10;
        public double gridShare = 0.05;
        public float gridLowProbability = 0.2f;

        readonly IntegralBDPTIntegrator integrator;
        readonly Camera camera;
        readonly LightSampler lightSampler;
        readonly bool polarised;
        // The bound B of f / q of the reciprocal estimate over all the points S, and the bounds of the area lights
        double bound;
        readonly List<Bounds3f> emitterBounds = new List<Bounds3f>();

        // The statistics of the pre-trace
        bool ready;
        ProxyDecisionTree specularTree;
        ProxyDecisionTree eyeTree;
        // The scale of the distance of the subspaces (Eq. 18)
        float sigma;
        double[] area;
        double[] cv2;
        // gamma[T][k]: the probability of the subspace k of S for a vertex z in the subspace T (a distribution over the k); the sum of a row is 1
        double[][] gamma;
        double[][] gammaCdf;
        // Gamma is learned for the first passes (the paper's 40 iterations): Gamma[T] is the sigmoids of gammaTheta[T] over their sum, with 10% uniform
        // probability; the moments are those of the Adam optimizer
        public int learningPasses = 40;
        public int adamStepsPerPass = 25;
        public double adamRate = 0.1;
        double[][] gammaTheta;
        double[][] gammaFirstMoment;
        double[][] gammaSecondMoment;
        long adamStep;
        // The table of the loss of a pass: lossTable[T * ns + k] is the sum of (the contribution of a sample of the subspace k of z in T times its probability
        // Gamma)^2 over Gamma, for the samples of the pass; the loss of Gamma[T] for the samples of all the passes is the sum over k of the total over Gamma[T][k]
        double[] lossTable;
        double[] lossTableTotal;
        int currentPass;
        double keepProbability = 1;
        int gridColumns;
        int gridRows;
        double[] gridProxy;
        double[] gridTotal;
        float[] gridAttempt;
        bool gridReady;
        bool learning;
        Point2i gridOrigin;
        SampledWavelengths gridLambda;

        // The pool of the pass: the vertices S that the queue of each subspace keeps (the last retainedPerSubspace of those that were generated, of this pass and of the
        // passes before it), the number of those that were generated in the subspace so far and the number of passes that traced them
        public int retainedPerSubspace = 200;
        List<ProxyPoolMember>[] retained;
        long[] generated;
        int passesGenerated;
        ProxyPoolMember[][] poolBySubspace;
        long poolCount;

        // The counts, for the report
        long boundViolations, truncated, estimates, nodesTotal, attempts, successes, passedEmitter;
        long pretraceSamples;
        double pretraceSeconds;
        double poolSeconds;

        public ProxyTracer(IntegralBDPTIntegrator integrator, Camera camera, LightSampler lightSampler, bool polarised)
        {
            this.integrator = integrator;
            this.camera = camera;
            this.lightSampler = lightSampler;
            this.polarised = polarised;
        }

        // ------------------------------------------------------------------------------------------------------------------------------
        // The reciprocal estimate (Algorithm 1)
        // ------------------------------------------------------------------------------------------------------------------------------

        // An unbiased estimate of 1 / integral(f). drawRatio() draws x from the supporting density q and returns f(x) / q(x); the ratio must
        // not be more than the bound B (the estimate is unbiased, and with finite variance, if it is), and the integral is positive. A node of the
        // tree of the estimate has g = 1 - ratio / B, contributes g / B, and has floor(|g|) children and one more with the probability of the
        // fraction of |g|; each child has the sign of g (the recursion of Algorithm 1 is the sum over the nodes of the tree). maxNodes ends a tree that
        // has not finished (the estimate is then biased, and it is counted).
        public static double ReciprocalEstimate(Func<double> drawRatio, Func<double> uniform, double bound, int maxNodes, out int nodes, out bool cut)
        {
            double sum = 0;
            // the signs of the nodes that are still to be visited
            List<int> pending = new List<int>();
            pending.Add(1);
            nodes = 0;
            cut = false;
            while (pending.Count > 0)
            {
                int sign = pending[pending.Count - 1];
                pending.RemoveAt(pending.Count - 1);
                ++nodes;
                double g = 1 - drawRatio() / bound;
                sum += sign * g / bound;
                double r = Math.Abs(g);
                int children = (int)Math.Floor(r);
                if (uniform() < r - children)
                {
                    ++children;
                }
                int childSign = g < 0 ? -sign : sign;
                for (int c = 0; c < children; ++c)
                {
                    pending.Add(childSign);
                }
                if (nodes >= maxNodes)
                {
                    cut = true;
                    break;
                }
            }
            return sum + 1 / bound;
        }

        // ------------------------------------------------------------------------------------------------------------------------------
        // The density of the vertex S of a light subpath: P(S) = integral over the light of f(y0), with
        //   f(y0) = pmf(light) pdfPos(y0) pdfDir(y0 -> S) |cos S| / d^2 V(y0, S)
        // and the supporting density q = 1/2 (the position of the light sample) + 1/2 (a point of the light that a cosine direction from S, to a side
        // of the surface chosen with probability 1/2, meets). With pdfDir <= cos / pi, f <= 4 pmf pdfPos q3, so B = 4 max(pmf pdfPos).
        // ------------------------------------------------------------------------------------------------------------------------------

        double ComputeBound()
        {
            double best = 0;
            SampledWavelengths lambda = camera.GetFilm().SampleWavelengths(0.5f);
            foreach (Light light in integrator.lights)
            {
                if (!(light is DiffuseAreaLight))
                {
                    continue;
                }
                double pmf = lightSampler.PMF(light);
                pstd.optional<LightBounds> lightBounds = light.Bounds();
                if (lightBounds)
                {
                    emitterBounds.Add(lightBounds.value().bounds);
                }
                IndependentSampler sampler = new IndependentSampler(1, 17);
                for (int i = 0; i < 64; ++i)
                {
                    sampler.StartPixelSample(new Point2i(i, 5), 0);
                    pstd.optional<LightLeSample> les = light.SampleLe(sampler.Get2D(), sampler.Get2D(), ref lambda, 0);
                    if (les && les.value().pdfPos > 0)
                    {
                        best = Math.Max(best, pmf * les.value().pdfPos);
                    }
                }
            }
            chainBound = 2 * best * 16;
            return 4 * best;
        }

        // The bound of f / q for the vertex S. With q >= 1/2 pmf pdfPos, f / q <= 2 pdfDir |cos S| / d^2 <= 2 / (pi d^2), and the distance d to the light is
        // not less than that to the bounds of the emitters; the other bound is the global one.
        double BoundFor(SurfaceInteraction S)
        {
            if (emitterBounds.Count == 0)
            {
                return bound;
            }
            double nearest = double.MaxValue;
            foreach (Bounds3f b in emitterBounds)
            {
                nearest = Math.Min(nearest, DistanceSquared(S.p(), b));
            }
            if (!(nearest > 0))
            {
                return bound;
            }
            return Math.Min(bound, 2 / (Math.PI * nearest));
        }

        // f and q at the point y0 of the light for the vertex S (the light has been chosen with its probability pmf); visible: the point is known to be seen from S
        void EvaluateSupport(SurfaceInteraction S, Interaction y0, DiffuseAreaLight light, double pmf, bool visible, out double f, out double q)
        {
            f = 0;
            q = 0;
            Vector3f toS = S.p() - y0.p();
            double d2 = LengthSquared(toS);
            if (d2 == 0)
            {
                return;
            }
            Vector3f w = toS / (Float)Math.Sqrt(d2);
            Float pdfPos = 0, pdfDir = 0;
            light.PDF_Le(y0, w, &pdfPos, &pdfDir);
            double cosLight = AbsDot(y0.n, w);
            double cosS = AbsDot(S.n, w);
            double pl = pmf * pdfPos;
            q = 0.5 * pl + 0.5 * 0.5 * (cosS / Math.PI) * cosLight / d2;
            if (pdfDir <= 0 || pdfPos <= 0)
            {
                return;
            }
            if (!visible && !integrator.Unoccluded(y0, S))
            {
                return;
            }
            f = pl * pdfDir * cosS / d2;
        }

        // A draw from q: its f / q (0 where the draw found nothing that emits toward S)
        double DrawRatio(SurfaceInteraction S, Sampler sampler, ref SampledWavelengths lambda)
        {
            if (sampler.Get1D() < 0.5f)
            {
                pstd.optional<SampledLight> sampled = lightSampler.Sample(sampler.Get1D());
                Point2f u0 = sampler.Get2D();
                Point2f u1 = sampler.Get2D();
                if (!sampled)
                {
                    return 0;
                }
                DiffuseAreaLight light = sampled.value().light as DiffuseAreaLight;
                if (light == null)
                {
                    return 0;
                }
                pstd.optional<LightLeSample> les = light.SampleLe(u0, u1, ref lambda, S.time);
                if (!les || !les.value().intr || les.value().pdfPos == 0)
                {
                    return 0;
                }
                EvaluateSupport(S, les.value().intr.value(), light, sampled.value().p, false, out double f, out double q);
                return q > 0 ? f / q : 0;
            }
            else
            {
                Float uSide = sampler.Get1D();
                Vector3f local = SampleCosineHemisphere(sampler.Get2D());
                Vector3f normal = (Vector3f)S.n;
                if (uSide < 0.5f)
                {
                    normal = -normal;
                }
                Frame frame = Frame.FromZ(normal);
                Vector3f direction = frame.FromLocal(local);
                RayDifferential ray = S.SpawnRay(direction);
                pstd.optional<ShapeIntersection> hit = integrator.Intersect(new Ray(ray));
                if (!hit)
                {
                    return 0;
                }
                SurfaceInteraction y0 = hit.value().intr;
                DiffuseAreaLight light = y0.areaLight as DiffuseAreaLight;
                if (light == null)
                {
                    return 0;
                }
                EvaluateSupport(S, y0, light, lightSampler.PMF(light), true, out double f, out double q);
                return q > 0 ? f / q : 0;
            }
        }

        // The estimate of 1 / P(S) as the mean of 'repeats' reciprocal estimates; the variance of one of them. For a vertex S that has a light kept with it (L D S) the
        // estimate is that of the density of the pair, 1 / (the density of the light times P(S given the light)) (the density of the light is known)
        void EstimateInverse(ProxyPoolMember member, Sampler sampler, ref SampledWavelengths lambdaRef, ScratchBuffer scratch)
        {
            SampledWavelengths lambda = lambdaRef;
            double sum = 0, sumSquares = 0;
            Func<double> uniform = () => (double)sampler.Get1D();
            double B = chain == 2 ? chainBound : (prefix == 0 ? BoundFor(member.raw) : BoundDiffuse(member));
            Func<double> drawOnce = () =>
            {
                return chain == 2 ? DrawRatioChain(member.raw, sampler, ref lambda, scratch)
                                  : (prefix == 0 ? DrawRatio(member.raw, sampler, ref lambda) : DrawRatioDiffuse(member, sampler, ref lambda, scratch));
            };
            if (prefix == 1 || chain == 2)
            {
                // The bound of these is a bound of the worst case, which is far from the draws of the vertex: a bound of twice the largest of draws that the estimate
                // does not use is a valid one (the estimate is unbiased if the draws are not more than twice the bound, which a bound of this kind does
                // not guarantee; the draws over it are counted)
                double largest = 0;
                for (int i = 0; i < boundDraws; ++i)
                {
                    largest = Math.Max(largest, drawOnce());
                }
                if (largest > 0)
                {
                    B = Math.Min(B, 2 * largest);
                }
            }
            Func<double> draw = () =>
            {
                double ratio = drawOnce();
                if (ratio > B * (prefix == 1 || chain == 2 ? 2.0001 : 1.0001))
                {
                    Interlocked.Increment(ref boundViolations);
                }
                return ratio;
            };
            for (int r = 0; r < repeats; ++r)
            {
                double estimate = ReciprocalEstimate(draw, uniform, B, maxNodes, out int nodes, out bool cut);
                sum += estimate;
                sumSquares += estimate * estimate;
                Interlocked.Increment(ref estimates);
                Interlocked.Add(ref nodesTotal, nodes);
                if (cut)
                {
                    Interlocked.Increment(ref truncated);
                    member.truncated = true;
                }
            }
            double scale = prefix == 0 ? 1.0 : 1.0 / member.lightDensity;
            member.inverse = sum / repeats * scale;
            member.variance = repeats > 1 ? Math.Max(0, (sumSquares - sum * sum / repeats) / (repeats - 1)) * scale * scale : 0;
            lambdaRef = lambda;
        }

        // ------------------------------------------------------------------------------------------------------------------------------
        // L D S: the density of S for the light y0 that is kept with it: P(S | y0) = integral over the point y1 of f(y1), with
        //   f(y1) = pdfDir(y0 -> y1) |cos y1| / d01^2 V(y0, y1)  *  pdf(y1: y0 -> S) |cos S| / d^2 V(y1, S)
        // (the density of the diffuse vertex and that of S given it) and the supporting density q = 1/2 (the point y1 that a cosine direction from y0, to a side
        // chosen with probability 1/2, meets) + 1/2 (the point that a cosine direction from S, the same way, meets): the two strategies of the paper (Sec. 5.3).
        // With the diffuse vertex a Lambertian reflector, pdf(y1: y0 -> S) <= 1 / pi and pdfDir <= cos / pi, and
        //   f / q <= 2 f / q1 <= 2 / (pi d^2) * 2,  f / q <= 2 f / q2 <= 2 / (pi d01^2) * 2,
        // so f / q <= 4 / pi min(1 / d^2, 1 / d01^2) <= 16 / (pi |S - y0|^2) (d + d01 >= |S - y0|).
        // ------------------------------------------------------------------------------------------------------------------------------

        double BoundDiffuse(ProxyPoolMember member)
        {
            double distance2 = DistanceSquared(member.raw.p(), member.light.p());
            return distance2 > 0 ? 16.0 / (Math.PI * distance2) : bound;
        }

        // Whether the BSDF is that of a vertex before S of L D S: a Lambertian reflector
        static bool IsDiffuseOnlyBsdf(BSDF bsdf)
        {
            return bsdf && bsdf.Flags() == BxDFFlags.DiffuseReflection;
        }

        // f and q at the point y1 (found by the ray 'ray', from the light if fromLight and from S if not)
        void EvaluateDiffuse(ProxyPoolMember member, SurfaceInteraction y1, RayDifferential ray, bool fromLight, Sampler sampler, ref SampledWavelengths lambda,
                             ScratchBuffer scratch, out double f, out double q)
        {
            f = 0;
            q = 0;
            SurfaceInteraction S = member.raw;
            SurfaceInteraction y0 = member.light;
            Vector3f a = y1.p() - y0.p();
            Vector3f b = S.p() - y1.p();
            double d01 = LengthSquared(a);
            double d = LengthSquared(b);
            if (d01 == 0 || d == 0)
            {
                return;
            }
            Vector3f w01 = a / (Float)Math.Sqrt(d01);
            Vector3f wS = b / (Float)Math.Sqrt(d);
            double cosLight = AbsDot(y0.n, w01);
            double cosY1FromLight = AbsDot(y1.n, w01);
            double cosY1ToS = AbsDot(y1.n, wS);
            double cosS = AbsDot(S.n, wS);
            bool visibleFromLight = fromLight || integrator.Unoccluded(y0, y1);
            bool visibleFromS = !fromLight || integrator.Unoccluded(y1, S);
            double q1 = visibleFromLight ? 0.5 * (cosLight / Math.PI) * cosY1FromLight / d01 : 0;
            double q2 = visibleFromS ? 0.5 * (cosS / Math.PI) * cosY1ToS / d : 0;
            q = 0.5 * q1 + 0.5 * q2;
            if (!(q > 0) || !visibleFromLight || !visibleFromS)
            {
                return;
            }
            Float pdfPos = 0, pdfDir = 0;
            ((DiffuseAreaLight)y0.areaLight).PDF_Le(y0, w01, &pdfPos, &pdfDir);
            if (pdfDir <= 0)
            {
                return;
            }
            BSDF bsdf1 = y1.GetBSDF(ray, ref lambda, camera, scratch, sampler);
            if (!IsDiffuseOnlyBsdf(bsdf1))
            {
                return;
            }
            double pdfS = bsdf1.PDF(-w01, wS, TransportMode.Importance, BxDFReflTransFlags.All);
            f = pdfDir * cosY1FromLight / d01 * pdfS * cosS / d;
        }

        // A draw from q: its f / q
        double DrawRatioDiffuse(ProxyPoolMember member, Sampler sampler, ref SampledWavelengths lambda, ScratchBuffer scratch)
        {
            bool fromLight = sampler.Get1D() < 0.5f;
            SurfaceInteraction origin = fromLight ? member.light : member.raw;
            Float uSide = sampler.Get1D();
            Vector3f local = SampleCosineHemisphere(sampler.Get2D());
            Vector3f normal = (Vector3f)origin.n;
            if (uSide < 0.5f)
            {
                normal = -normal;
            }
            Frame frame = Frame.FromZ(normal);
            RayDifferential ray = origin.SpawnRay(frame.FromLocal(local));
            pstd.optional<ShapeIntersection> hit = integrator.Intersect(new Ray(ray));
            double ratio = 0;
            if (hit)
            {
                EvaluateDiffuse(member, hit.value().intr, ray, fromLight, sampler, ref lambda, scratch, out double f, out double q);
                ratio = q > 0 ? f / q : 0;
            }
            scratch.Reset();
            return ratio;
        }

        // ------------------------------------------------------------------------------------------------------------------------------
        // The light subpaths of a pass: the glossy vertices that they have next to the light
        // ------------------------------------------------------------------------------------------------------------------------------

        // Whether the BSDF is that of a vertex S: glossy, with no diffuse lobe and no delta
        public static bool IsProxyBsdf(BSDF bsdf)
        {
            if (!bsdf)
            {
                return false;
            }
            BxDFFlags flags = bsdf.Flags();
            return IsGlossy(flags) && !IsDiffuse(flags) && !IsSpecular(flags);
        }

        // The vertex S that comes after a glossy vertex of a light subpath (L S S)
        SurfaceInteraction TraceLightVertexChain(Sampler sampler, ScratchBuffer scratchBuffer, ref SampledWavelengths lambda)
        {
            pstd.optional<SampledLight> sampled = lightSampler.Sample(sampler.Get1D());
            Point2f u0 = sampler.Get2D();
            Point2f u1 = sampler.Get2D();
            Float time = camera.SampleTime(sampler.Get1D());
            Float uc = sampler.Get1D();
            Point2f u2 = sampler.Get2D();
            if (!sampled)
            {
                return null;
            }
            DiffuseAreaLight light = sampled.value().light as DiffuseAreaLight;
            if (light == null)
            {
                return null;
            }
            pstd.optional<LightLeSample> les = light.SampleLe(u0, u1, ref lambda, time);
            if (!les || les.value().pdfPos == 0 || les.value().pdfDir == 0 || !les.value().L)
            {
                return null;
            }
            RayDifferential ray = new RayDifferential(les.value().ray);
            pstd.optional<ShapeIntersection> hit = integrator.Intersect(new Ray(ray));
            if (!hit)
            {
                return null;
            }
            SurfaceInteraction y1 = hit.value().intr;
            BSDF bsdf1 = y1.GetBSDF(ray, ref lambda, camera, scratchBuffer, sampler);
            if (!IsProxyBsdf(bsdf1))
            {
                return null;
            }
            pstd.optional<BSDFSample> bs = bsdf1.Sample_f(-ray.d, uc, u2, TransportMode.Importance, BxDFReflTransFlags.All);
            if (!bs || bs.value().pdf == 0)
            {
                return null;
            }
            RayDifferential ray2 = y1.SpawnRay(bs.value().wi);
            pstd.optional<ShapeIntersection> hit2 = integrator.Intersect(new Ray(ray2));
            if (!hit2)
            {
                return null;
            }
            SurfaceInteraction isect = hit2.value().intr;
            SurfaceInteraction raw = isect.Clone();
            BSDF bsdf = isect.GetBSDF(ray2, ref lambda, camera, scratchBuffer, sampler);
            return IsProxyBsdf(bsdf) ? raw : null;
        }

        // ------------------------------------------------------------------------------------------------------------------------------
        // L S S: the density of S is P(S) = integral over the light y0 and the glossy vertex y1 of
        //   f(y0, y1) = pmf pdfPos(y0) pdfDir(y0 -> y1) |cos y1| / d01^2 V  *  pdf_importance(y1: y0 -> S) |cos S| / d^2 V
        // and the supporting density is that of the trace from S (the only strategy of the paper for u > 1): a cosine direction from S, to a side chosen with
        // probability 1/2, meets y1, and the BSDF of y1 (radiance) samples the direction that meets the light y0. Then
        //   f / q = 2 pi pmf pdfPos (pdfDir / cos y0) pdf_importance(y1: y0 -> S) / pdf_radiance(y1: S -> y0)   <=   2 pmf pdfPos pdf ratio,
        // and the ratio of the densities of the BSDF in the two directions is not bounded by a constant of the BSDF here: the bound of the estimate is the one of the
        // pre-trace (chainBound), and the draws that exceed it are counted.
        // ------------------------------------------------------------------------------------------------------------------------------

        public double chainBound = 0;
        // The draws that give the bound of the estimate of a vertex S of L D S and L S S
        public int boundDraws = 64;

        double DrawRatioChain(SurfaceInteraction S, Sampler sampler, ref SampledWavelengths lambda, ScratchBuffer scratch)
        {
            double ratio = 0;
            Float uSide = sampler.Get1D();
            Vector3f local = SampleCosineHemisphere(sampler.Get2D());
            Float uc = sampler.Get1D();
            Point2f u2 = sampler.Get2D();
            Vector3f normal = (Vector3f)S.n;
            if (uSide < 0.5f)
            {
                normal = -normal;
            }
            Frame frame = Frame.FromZ(normal);
            RayDifferential ray = S.SpawnRay(frame.FromLocal(local));
            pstd.optional<ShapeIntersection> hit = integrator.Intersect(new Ray(ray));
            if (hit)
            {
                SurfaceInteraction y1 = hit.value().intr;
                BSDF bsdf1 = y1.GetBSDF(ray, ref lambda, camera, scratch, sampler);
                if (IsProxyBsdf(bsdf1))
                {
                    Vector3f toS = Normalize(S.p() - y1.p());
                    pstd.optional<BSDFSample> bs = bsdf1.Sample_f(toS, uc, u2, TransportMode.Radiance, BxDFReflTransFlags.All);
                    if (bs && bs.value().pdf > 0)
                    {
                        RayDifferential ray2 = y1.SpawnRay(bs.value().wi);
                        pstd.optional<ShapeIntersection> hit2 = integrator.Intersect(new Ray(ray2));
                        DiffuseAreaLight light = hit2 ? hit2.value().intr.areaLight as DiffuseAreaLight : null;
                        if (light != null)
                        {
                            SurfaceInteraction y0 = hit2.value().intr;
                            Vector3f a = y1.p() - y0.p();
                            Vector3f b = S.p() - y1.p();
                            double d01 = LengthSquared(a);
                            double d12 = LengthSquared(b);
                            if (d01 > 0 && d12 > 0)
                            {
                                Vector3f w01 = a / (Float)Math.Sqrt(d01);
                                Vector3f w12 = b / (Float)Math.Sqrt(d12);
                                Float pdfPos = 0, pdfDir = 0;
                                light.PDF_Le(y0, w01, &pdfPos, &pdfDir);
                                double cosLight = AbsDot(y0.n, w01);
                                double cosY1 = AbsDot(y1.n, w12);
                                double cosY1Light = AbsDot(y1.n, w01);
                                double cosS = AbsDot(S.n, w12);
                                // (the density of the sample of S: the cosine direction with the side, then the BSDF of y1; both as the density of the points y1 and y0)
                                double qS = 0.5 * (cosS / Math.PI) * cosY1 / d12;
                                double qY1 = bs.value().pdf * cosLight / d01;
                                double pdfRadiance = bs.value().pdf;
                                double pdfImportance = bsdf1.PDF(-w01, w12, TransportMode.Importance, BxDFReflTransFlags.All);
                                if (pdfDir > 0 && qS > 0 && pdfRadiance > 0 && integrator.Unoccluded(y1, S) && integrator.Unoccluded(y0, y1))
                                {
                                    double pl = lightSampler.PMF(light) * pdfPos;
                                    double f = pl * pdfDir * cosY1Light / d01 * pdfImportance * cosS / d12;
                                    double q = qS * qY1;
                                    ratio = q > 0 ? f / q : 0;
                                }
                            }
                        }
                    }
                }
            }
            scratch.Reset();
            return ratio;
        }

        // A vertex S of a light subpath (with the light that it started at, for L D S): null if the subpath has none
        ProxyPoolMember TraceMember(Sampler sampler, ScratchBuffer scratchBuffer, ref SampledWavelengths lambda)
        {
            ProxyPoolMember member = new ProxyPoolMember();
            if (chain == 2)
            {
                member.raw = TraceLightVertexChain(sampler, scratchBuffer, ref lambda);
                return member.raw == null ? null : member;
            }
            if (prefix == 0)
            {
                member.raw = TraceLightVertex(sampler, scratchBuffer, ref lambda);
                return member.raw == null ? null : member;
            }
            member.raw = TraceLightVertexDiffuse(sampler, scratchBuffer, ref lambda, out member.light, out member.lightDensity);
            return member.raw == null ? null : member;
        }

        // The vertex S that comes after a diffuse vertex of a light subpath (L D S), with the point of the light
        SurfaceInteraction TraceLightVertexDiffuse(Sampler sampler, ScratchBuffer scratchBuffer, ref SampledWavelengths lambda, out SurfaceInteraction lightPoint,
                                                   out double lightDensity)
        {
            lightPoint = null;
            lightDensity = 0;
            pstd.optional<SampledLight> sampled = lightSampler.Sample(sampler.Get1D());
            Point2f u0 = sampler.Get2D();
            Point2f u1 = sampler.Get2D();
            Float time = camera.SampleTime(sampler.Get1D());
            Float uc = sampler.Get1D();
            Point2f u2 = sampler.Get2D();
            if (!sampled)
            {
                return null;
            }
            DiffuseAreaLight light = sampled.value().light as DiffuseAreaLight;
            if (light == null)
            {
                return null;
            }
            pstd.optional<LightLeSample> les = light.SampleLe(u0, u1, ref lambda, time);
            if (!les || les.value().pdfPos == 0 || les.value().pdfDir == 0 || !les.value().L || !les.value().intr)
            {
                return null;
            }
            RayDifferential ray = new RayDifferential(les.value().ray);
            pstd.optional<ShapeIntersection> hit = integrator.Intersect(new Ray(ray));
            if (!hit)
            {
                return null;
            }
            SurfaceInteraction y1 = hit.value().intr;
            BSDF bsdf1 = y1.GetBSDF(ray, ref lambda, camera, scratchBuffer, sampler);
            if (!IsDiffuseOnlyBsdf(bsdf1))
            {
                return null;
            }
            // (the walk of the light subpath samples the BSDF of y1 in the mode of importance)
            pstd.optional<BSDFSample> bs = bsdf1.Sample_f(-ray.d, uc, u2, TransportMode.Importance, BxDFReflTransFlags.All);
            if (!bs || bs.value().pdf == 0)
            {
                return null;
            }
            RayDifferential ray2 = y1.SpawnRay(bs.value().wi);
            pstd.optional<ShapeIntersection> hit2 = integrator.Intersect(new Ray(ray2));
            if (!hit2)
            {
                return null;
            }
            SurfaceInteraction isect = hit2.value().intr;
            SurfaceInteraction raw = isect.Clone();
            BSDF bsdf = isect.GetBSDF(ray2, ref lambda, camera, scratchBuffer, sampler);
            if (!IsProxyBsdf(bsdf))
            {
                return null;
            }
            // the point of the light as an intersection (a ray from y1 to it)
            Ray back = y1.SpawnRayTo(les.value().intr.value());
            pstd.optional<ShapeIntersection> hit0 = integrator.Intersect(back, 1 + ShadowEpsilon);
            if (!hit0 || !(hit0.value().intr.areaLight is DiffuseAreaLight))
            {
                return null;
            }
            lightPoint = hit0.value().intr.Clone();
            lightDensity = sampled.value().p * les.value().pdfPos;
            return raw;
        }

        // One light subpath's first vertex: null if it has no vertex that is a vertex S
        SurfaceInteraction TraceLightVertex(Sampler sampler, ScratchBuffer scratchBuffer, ref SampledWavelengths lambda)
        {
            pstd.optional<SampledLight> sampled = lightSampler.Sample(sampler.Get1D());
            Point2f u0 = sampler.Get2D();
            Point2f u1 = sampler.Get2D();
            Float time = camera.SampleTime(sampler.Get1D());
            if (!sampled)
            {
                return null;
            }
            DiffuseAreaLight light = sampled.value().light as DiffuseAreaLight;
            if (light == null)
            {
                return null;
            }
            pstd.optional<LightLeSample> les = light.SampleLe(u0, u1, ref lambda, time);
            if (!les || les.value().pdfPos == 0 || les.value().pdfDir == 0 || !les.value().L)
            {
                return null;
            }
            RayDifferential ray = new RayDifferential(les.value().ray);
            pstd.optional<ShapeIntersection> hit = integrator.Intersect(new Ray(ray));
            if (!hit)
            {
                return null;
            }
            SurfaceInteraction isect = hit.value().intr;
            SurfaceInteraction raw = isect.Clone();
            BSDF bsdf = isect.GetBSDF(ray, ref lambda, camera, scratchBuffer, sampler);
            if (!IsProxyBsdf(bsdf))
            {
                return null;
            }
            return raw;
        }

        // ------------------------------------------------------------------------------------------------------------------------------
        // The statistics: pre-trace
        // ------------------------------------------------------------------------------------------------------------------------------

        sealed class EyePoint
        {
            public Vertex[] camera;
            public int count;
            public SampledWavelengths lambda;
            public Point3f p;
            public Normal3f n;
            // The unit vector from the point to the vertex before it in the camera subpath (its incident direction)
            public Vector3f wi;
        }

        // The unit vector from the point 'from' to the point 'to' (0 if they are one point)
        static Vector3f IncidentDirection(Point3f to, Point3f from)
        {
            Vector3f d = to - from;
            Float length = pbrt.Length(d);
            return length > 0 ? d / length : new Vector3f(0, 0, 0);
        }

        // At most count distinct items, each drawn with the probability of its weight (the items that were drawn already are drawn again, and
        // left out); the items are drawn evenly if no item has a weight
        static int[] PickCentroids(double[] weights, int count, Random random)
        {
            double total = 0;
            foreach (double w in weights)
            {
                total += w;
            }
            double[] cdf = new double[weights.Length];
            double running = 0;
            for (int i = 0; i < weights.Length; ++i)
            {
                running += total > 0 ? weights[i] : 1.0;
                cdf[i] = running;
            }
            HashSet<int> chosen = new HashSet<int>();
            List<int> result = new List<int>();
            for (int attempt = 0; attempt < 20 * count && result.Count < Math.Min(count, weights.Length); ++attempt)
            {
                double u = random.NextDouble() * running;
                int index = Array.BinarySearch(cdf, u);
                if (index < 0)
                {
                    index = ~index;
                }
                index = Math.Min(index, weights.Length - 1);
                if (chosen.Add(index))
                {
                    result.Add(index);
                }
            }
            return result.ToArray();
        }

        // The index of the first vertex of a camera subpath that is the vertex z of a proxy sample (-1 if there is none): the first that does not scatter
        // by a delta, a surface with a BSDF that has a connection
        public static int FindEyeVertex(Vertex[] cameraVertices, int count)
        {
            for (int j = 1; j < count; ++j)
            {
                Vertex v = cameraVertices[j];
                if (v.type != VertexType.Surface || !v.bsdf)
                {
                    return -1;
                }
                if (v.delta)
                {
                    continue;
                }
                return v.IsConnectible() && !v.subsurfaceExit ? j : -1;
            }
            return -1;
        }

        void Pretrace()
        {
            Stopwatch stopwatch = Stopwatch.StartNew();
            bound = ComputeBound();
            if (bound <= 0)
            {
                ready = false;
                return;
            }
            Film film = camera.GetFilm();
            // The vertices S
            int chunkSize = 1024;
            int chunks = (pretraceLightPaths + chunkSize - 1) / chunkSize;
            List<ProxyPoolMember>[] perChunk = new List<ProxyPoolMember>[chunks];
            int limit = 6000;
            long eligible = 0;
            long used = 0;
            object gate = new object();
            ParallelFor(0, chunks, (int chunk) =>
            {
                if (Interlocked.Read(ref eligible) >= limit)
                {
                    return;
                }
                IndependentSampler sampler = new IndependentSampler(1, 4242 + chunk);
                sampler.StartPixelSample(new Point2i(chunk, 99), 0);
                ScratchBuffer scratch = new ScratchBuffer();
                List<ProxyPoolMember> members = new List<ProxyPoolMember>();
                for (int i = 0; i < chunkSize; ++i)
                {
                    SampledWavelengths lambda = film.SampleWavelengths(sampler.Get1D());
                    ProxyPoolMember member = TraceMember(sampler, scratch, ref lambda);
                    scratch.Reset();
                    if (member == null)
                    {
                        continue;
                    }
                    EstimateInverse(member, sampler, ref lambda, scratch);
                    members.Add(member);
                }
                perChunk[chunk] = members;
                Interlocked.Add(ref eligible, members.Count);
                Interlocked.Add(ref used, chunkSize);
            });
            List<ProxyPoolMember> all = new List<ProxyPoolMember>();
            for (int c = 0; c < chunks; ++c)
            {
                if (perChunk[c] != null)
                {
                    all.AddRange(perChunk[c]);
                }
            }
            if (all.Count < 16)
            {
                ready = false;
                return;
            }
            // (all of the paths of the chunks that finished are used; the chunks that were skipped are not)
            double lightPathsUsed = used;
            keepProbability = Math.Min(1.0, (double)poolSize / Math.Max(1.0, (double)all.Count / lightPathsUsed * lightPaths));
            pretraceSamples = all.Count;

            // The points z
            int eyeChunks = (pretraceEyePoints + chunkSize - 1) / chunkSize;
            List<EyePoint>[] eyePerChunk = new List<EyePoint>[eyeChunks];
            int eyeLimit = 4000;
            long eyeFound = 0;
            Bounds2i pixelBounds = film.PixelBounds();
            int maxDepth = integrator.PathMaxDepth;
            ParallelFor(0, eyeChunks, (int chunk) =>
            {
                if (Interlocked.Read(ref eyeFound) >= eyeLimit)
                {
                    return;
                }
                IndependentSampler sampler = new IndependentSampler(1, 9001 + chunk);
                sampler.StartPixelSample(new Point2i(chunk, 77), 0);
                ScratchBuffer scratch = new ScratchBuffer();
                List<EyePoint> points = new List<EyePoint>();
                Filter filter = film.GetFilter();
                for (int i = 0; i < chunkSize; ++i)
                {
                    SampledWavelengths lambda = film.SampleWavelengths(sampler.Get1D());
                    Point2i pPixel = new Point2i(pixelBounds.pMin.x + (int)(sampler.Get1D() * (pixelBounds.pMax.x - pixelBounds.pMin.x)),
                                                 pixelBounds.pMin.y + (int)(sampler.Get1D() * (pixelBounds.pMax.y - pixelBounds.pMin.y)));
                    CameraSample cameraSample = GetCameraSample(sampler, pPixel, filter);
                    pstd.optional<CameraRayDifferential> cameraRay = camera.GenerateRayDifferential(cameraSample, ref lambda);
                    if (!cameraRay)
                    {
                        continue;
                    }
                    Vertex[] vertices = new Vertex[maxDepth + 2];
                    for (int v = 0; v < vertices.Length; ++v)
                    {
                        vertices[v] = new Vertex();
                    }
                    BDPTVolumeSink sink = new BDPTVolumeSink(maxDepth);
                    int count = BDPT.GenerateCameraSubpath(integrator, cameraRay.value().ray, ref lambda, sampler, scratch, maxDepth + 2, camera, vertices,
                                                           false, polarised, sink, 0);
                    int j = FindEyeVertex(vertices, count);
                    if (j < 0 || j + 1 + Extra > maxDepth)
                    {
                        continue;
                    }
                    EyePoint point = new EyePoint();
                    point.camera = vertices;
                    point.count = j + 1;
                    point.lambda = lambda;
                    point.p = vertices[j].p();
                    point.n = vertices[j].ng();
                    point.wi = IncidentDirection(vertices[j - 1].p(), point.p);
                    points.Add(point);
                }
                eyePerChunk[chunk] = points;
                Interlocked.Add(ref eyeFound, points.Count);
            });
            List<EyePoint> eyePoints = new List<EyePoint>();
            for (int c = 0; c < eyeChunks; ++c)
            {
                if (eyePerChunk[c] != null)
                {
                    eyePoints.AddRange(eyePerChunk[c]);
                }
            }
            if (eyePoints.Count < 16)
            {
                ready = false;
                return;
            }
            // The scale of the distance of the subspaces: the largest variance of the positions of the vertices S and z
            List<Point3f> positions = new List<Point3f>();
            foreach (ProxyPoolMember m in all)
            {
                positions.Add(m.raw.p());
            }
            foreach (EyePoint e in eyePoints)
            {
                positions.Add(e.p);
            }
            sigma = ProxyDecisionTree.SpatialScale(positions);

            // The centroids of the subspaces are vertices of paths that have a contribution, with the probability of the contribution: the pairs of a
            // point z and a vertex S that are drawn with the same probability are retraced, and the contribution of a pair that reaches the light is
            // that of the vertices S and z (that of the retrace times 1 / P(S)) that the pair has
            double[] contributionOfMember = new double[all.Count];
            double[] contributionOfPoint = new double[eyePoints.Count];
            ParallelFor(0, eyePoints.Count, (int index) =>
            {
                IndependentSampler sampler = new IndependentSampler(1, 51001 + index);
                sampler.StartPixelSample(new Point2i(index, 33), 0);
                ScratchBuffer scratch = new ScratchBuffer();
                EyePoint point = eyePoints[index];
                SampledWavelengths lambda = point.lambda;
                double total = 0;
                List<(int member, double value)> found = new List<(int, double)>();
                for (int pair = 0; pair < pairsPerPointPerRound; ++pair)
                {
                    int memberIndex = Math.Min(all.Count - 1, (int)(sampler.Get1D() * all.Count));
                    ProxyPoolMember member = all[memberIndex];
                    if (Retrace(point.camera, point.count, member, ref lambda, sampler, scratch, out Vertex[] path))
                    {
                        Vertex y0 = path[path.Length - 1];
                        Vertex sv = path[point.count];
                        SampledSpectrum Le = y0.Le(integrator.infiniteLights, sv, lambda);
                        double value = (y0.beta * Le).Average() * sv.pdfFwd * member.inverse;
                        if (!double.IsNaN(value) && !double.IsInfinity(value) && value > 0)
                        {
                            found.Add((memberIndex, value));
                            total += value;
                        }
                    }
                    scratch.Reset();
                }
                lock (contributionOfMember)
                {
                    foreach ((int member, double value) in found)
                    {
                        contributionOfMember[member] += value;
                    }
                    contributionOfPoint[index] += total;
                }
            });
            Random centroidRandom = new Random(2468);
            int[] specularCentroids = PickCentroids(contributionOfMember, specularSubspaces, centroidRandom);
            int[] eyeCentroids = PickCentroids(contributionOfPoint, eyeSubspaces, centroidRandom);

            // The classification of the vertices S: the closest centroid by the distance of Eq. 18 (position and normal), and a decision tree that is grown to fit it
            float[][] specularFeatures = new float[all.Count][];
            for (int i = 0; i < all.Count; ++i)
            {
                specularFeatures[i] = new float[6];
                ProxyDecisionTree.Features(6, sigma, 0, all[i].raw.p(), all[i].raw.n, new Vector3f(0, 0, 0), specularFeatures[i]);
            }
            float[][] specularCentroidFeatures = new float[specularCentroids.Length][];
            for (int c = 0; c < specularCentroids.Length; ++c)
            {
                specularCentroidFeatures[c] = specularFeatures[specularCentroids[c]];
            }
            int[] specularLabels = new int[all.Count];
            for (int i = 0; i < all.Count; ++i)
            {
                specularLabels[i] = ProxyDecisionTree.NearestCentroid(specularCentroidFeatures, specularFeatures[i]);
            }
            specularTree = ProxyDecisionTree.Build(6, sigma, 0, specularFeatures, specularLabels, specularCentroids.Length, 11);
            int ns = specularTree.subspaceCount;
            area = new double[ns];
            cv2 = new double[ns];
            double[] varianceSum = new double[ns];
            double[] squareSum = new double[ns];
            for (int i = 0; i < all.Count; ++i)
            {
                int k = specularTree.Classify(specularFeatures[i]);
                all[i].subspace = k;
                area[k] += all[i].inverse / lightPathsUsed;
                varianceSum[k] += all[i].variance / repeats;
                squareSum[k] += all[i].inverse * all[i].inverse;
            }
            for (int k = 0; k < ns; ++k)
            {
                cv2[k] = squareSum[k] > 0 ? varianceSum[k] / squareSum[k] : 0;
            }
            // The subspaces of S in which an estimate of 1 / P(S) did not end are not the domain of the strategy (the paths with a vertex S there are the ones of the
            // other strategies): the estimate of such a vertex is biased, and the subspace is a function of the position of S
            int disabled = 0;
            foreach (ProxyPoolMember m in all)
            {
                if (m.truncated && area[m.subspace] > 0)
                {
                    area[m.subspace] = 0;
                    ++disabled;
                }
            }
            if (disabled > 0)
            {
                Console.Error.WriteLine(StringPrintf("proxytracing: %d subspaces of S are left to the other strategies (their reciprocal estimates reached the limit of nodes)", disabled));
            }

            // The classification of the points z: the same, with the incident direction
            float[][] eyeFeatures = new float[eyePoints.Count][];
            for (int i = 0; i < eyePoints.Count; ++i)
            {
                eyeFeatures[i] = new float[9];
                ProxyDecisionTree.Features(9, sigma, directionWeight, eyePoints[i].p, eyePoints[i].n, eyePoints[i].wi, eyeFeatures[i]);
            }
            float[][] eyeCentroidFeatures = new float[eyeCentroids.Length][];
            for (int c = 0; c < eyeCentroids.Length; ++c)
            {
                eyeCentroidFeatures[c] = eyeFeatures[eyeCentroids[c]];
            }
            int[] eyeLabels = new int[eyePoints.Count];
            for (int i = 0; i < eyePoints.Count; ++i)
            {
                eyeLabels[i] = ProxyDecisionTree.NearestCentroid(eyeCentroidFeatures, eyeFeatures[i]);
            }
            eyeTree = ProxyDecisionTree.Build(9, sigma, directionWeight, eyeFeatures, eyeLabels, eyeCentroids.Length, 13);
            int nt = eyeTree.subspaceCount;

            learningPoints = eyePoints;
            // Gamma[T][k], the probability of the subspace k for a point z in T, starts uniform and is learned by the first passes of the render (the samples
            // of a pass give the table of the loss, and the passes after it use the Gamma that its minimum gives)
            gammaTheta = new double[nt][];
            gammaFirstMoment = new double[nt][];
            gammaSecondMoment = new double[nt][];
            gamma = new double[nt][];
            gammaCdf = new double[nt][];
            for (int T = 0; T < nt; ++T)
            {
                gammaTheta[T] = new double[ns];
                gammaFirstMoment[T] = new double[ns];
                gammaSecondMoment[T] = new double[ns];
            }
            lossTable = new double[nt * ns];
            lossTableTotal = new double[nt * ns];
            UpdateGamma();
            poolBySubspace = new ProxyPoolMember[ns][];
            attempts = successes = 0;
            gridLambda = film.SampleWavelengths(0.5f);
            gridOrigin = new Point2i(pixelBounds.pMin.x, pixelBounds.pMin.y);
            gridColumns = (pixelBounds.pMax.x - pixelBounds.pMin.x + gridSize - 1) / gridSize;
            gridRows = (pixelBounds.pMax.y - pixelBounds.pMin.y + gridSize - 1) / gridSize;
            gridProxy = new double[gridColumns * gridRows];
            gridTotal = new double[gridColumns * gridRows];
            gridAttempt = new float[gridColumns * gridRows];
            for (int g = 0; g < gridAttempt.Length; ++g)
            {
                gridAttempt[g] = 1.0f;
            }
            gridReady = false;
            ready = true;
            pretraceSeconds = stopwatch.Elapsed.TotalSeconds;
            Console.Error.WriteLine(StringPrintf("proxytracing: pre-trace %d light paths (%d vertices S, %d points z): %d subspaces of S, %d of z, bound B %f, " +
                                                 "keep probability %f, %f seconds", (long)lightPathsUsed, all.Count, eyePoints.Count, ns, nt, bound,
                                                 keepProbability, pretraceSeconds));
        }

        static void AddAtomic(ref double location, double value)
        {
            double seen = Volatile.Read(ref location);
            while (true)
            {
                double previous = Interlocked.CompareExchange(ref location, seen + value, seen);
                if (previous == seen)
                {
                    return;
                }
                seen = previous;
            }
        }

        // Gamma[T] from gammaTheta[T]: the sigmoids of the elements over their sum, with 10% of the probability uniform (conservative sampling)
        void UpdateGamma()
        {
            for (int T = 0; T < gammaTheta.Length; ++T)
            {
                int ns = gammaTheta[T].Length;
                if (gamma[T] == null)
                {
                    gamma[T] = new double[ns];
                    gammaCdf[T] = new double[ns];
                }
                double sum = 0;
                for (int k = 0; k < ns; ++k)
                {
                    sum += 1.0 / (1.0 + Math.Exp(-gammaTheta[T][k]));
                }
                double running = 0;
                for (int k = 0; k < ns; ++k)
                {
                    gamma[T][k] = 0.9 * (1.0 / (1.0 + Math.Exp(-gammaTheta[T][k]))) / sum + 0.1 / ns;
                    running += gamma[T][k];
                    gammaCdf[T][k] = running;
                }
            }
        }

        // The steps of Adam on gammaTheta for the loss of the samples of the passes so far: the sum over k of lossTableTotal / Gamma (the upper bound of the
        // variance of the estimate for the samples that were drawn with the Gamma of their pass)
        void LearnGamma()
        {
            for (int i = 0; i < lossTable.Length; ++i)
            {
                lossTableTotal[i] += lossTable[i];
                lossTable[i] = 0;
            }
            double beta1 = 0.9;
            double beta2 = 0.999;
            for (int T = 0; T < gammaTheta.Length; ++T)
            {
                int ns = gammaTheta[T].Length;
                double[] table = new double[ns];
                double largest = 0;
                for (int k = 0; k < ns; ++k)
                {
                    table[k] = lossTableTotal[T * ns + k];
                    largest = Math.Max(largest, table[k]);
                }
                if (!(largest > 0))
                {
                    continue;
                }
                // (the loss is scaled, which the optimizer does not see)
                for (int k = 0; k < ns; ++k)
                {
                    table[k] /= largest;
                }
                double[] sigmoid = new double[ns];
                double[] ownGamma = new double[ns];
                double[] gradient = new double[ns];
                for (int step = 0; step < adamStepsPerPass; ++step)
                {
                    double sum = 0;
                    for (int k = 0; k < ns; ++k)
                    {
                        sigmoid[k] = 1.0 / (1.0 + Math.Exp(-gammaTheta[T][k]));
                        sum += sigmoid[k];
                    }
                    double expectation = 0;
                    double[] g = new double[ns];
                    for (int k = 0; k < ns; ++k)
                    {
                        ownGamma[k] = sigmoid[k] / sum;
                        double finalGamma = 0.9 * ownGamma[k] + 0.1 / ns;
                        g[k] = -table[k] / (finalGamma * finalGamma);
                        expectation += g[k] * ownGamma[k];
                    }
                    for (int m = 0; m < ns; ++m)
                    {
                        gradient[m] = 0.9 * sigmoid[m] * (1 - sigmoid[m]) / sum * (g[m] - expectation);
                    }
                    ++adamStep;
                    for (int m = 0; m < ns; ++m)
                    {
                        gammaFirstMoment[T][m] = beta1 * gammaFirstMoment[T][m] + (1 - beta1) * gradient[m];
                        gammaSecondMoment[T][m] = beta2 * gammaSecondMoment[T][m] + (1 - beta2) * gradient[m] * gradient[m];
                        double first = gammaFirstMoment[T][m] / (1 - Math.Pow(beta1, adamStep));
                        double second = gammaSecondMoment[T][m] / (1 - Math.Pow(beta2, adamStep));
                        gammaTheta[T][m] -= adamRate * first / (Math.Sqrt(second) + 1e-12);
                        gammaTheta[T][m] = Math.Max(-12.0, Math.Min(12.0, gammaTheta[T][m]));
                    }
                }
            }
            UpdateGamma();
        }

        // ------------------------------------------------------------------------------------------------------------------------------
        // The pool of a pass
        // ------------------------------------------------------------------------------------------------------------------------------

        public void PreparePass(int pass, PolarisedPathIntegrator.Sensor sensor)
        {
            if (!ready && pass == 0)
            {
                Pretrace();
            }
            if (!ready)
            {
                return;
            }
            // (the samples of the pass before this one are in the table of the loss)
            if (pass >= 1 && pass <= learningPasses)
            {
                LearnGamma();
            }
            currentPass = pass;
            if (useGrid && !gridReady && pass >= gridPasses)
            {
                FinishGrids();
            }
            Stopwatch stopwatch = Stopwatch.StartNew();
            Film film = camera.GetFilm();
            int chunkSize = 512;
            int chunks = (lightPaths + chunkSize - 1) / chunkSize;
            List<ProxyPoolMember>[] perChunk = new List<ProxyPoolMember>[chunks];
            ParallelFor(0, chunks, (int chunk) =>
            {
                IndependentSampler sampler = new IndependentSampler(1, 777);
                sampler.StartPixelSample(new Point2i(chunk, 13), pass);
                ScratchBuffer scratch = new ScratchBuffer();
                List<ProxyPoolMember> members = new List<ProxyPoolMember>();
                for (int i = 0; i < chunkSize; ++i)
                {
                    if (chunk * chunkSize + i >= lightPaths)
                    {
                        break;
                    }
                    SampledWavelengths lambda = film.SampleWavelengths(sampler.Get1D());
                    ProxyPoolMember member = TraceMember(sampler, scratch, ref lambda);
                    scratch.Reset();
                    float keep = sampler.Get1D();
                    if (member == null || keep >= keepProbability)
                    {
                        continue;
                    }
                    member.subspace = specularTree.Classify(member.raw.p(), member.raw.n, new Vector3f(0, 0, 0));
                    if (!(area[member.subspace] > 0))
                    {
                        continue;
                    }
                    EstimateInverse(member, sampler, ref lambda, scratch);
                    members.Add(member);
                }
                perChunk[chunk] = members;
            });
            int subspaceCount = specularTree.subspaceCount;
            if (retained == null)
            {
                retained = new List<ProxyPoolMember>[subspaceCount];
                generated = new long[subspaceCount];
                for (int k = 0; k < subspaceCount; ++k)
                {
                    retained[k] = new List<ProxyPoolMember>();
                }
            }
            // the vertices of the pass go to the queues of their subspaces, which keep the last retainedPerSubspace of them (the order of the vertices is random,
            // so the ones that are kept are a sample of those that were generated: the cross-iteration reuse of SPCBPT, Sec. 7.4)
            long count = 0;
            for (int c = 0; c < chunks; ++c)
            {
                foreach (ProxyPoolMember member in perChunk[c])
                {
                    retained[member.subspace].Add(member);
                    ++generated[member.subspace];
                    ++count;
                }
            }
            ++passesGenerated;
            ProxyPoolMember[][] pool = new ProxyPoolMember[subspaceCount][];
            for (int k = 0; k < subspaceCount; ++k)
            {
                int keep = Math.Max(1, retainedPerSubspace);
                if (retainedPerSubspace <= 0)
                {
                    // (no reuse: the vertices of the pass only)
                    keep = int.MaxValue;
                }
                if (retained[k].Count > keep)
                {
                    retained[k].RemoveRange(0, retained[k].Count - keep);
                }
                pool[k] = retained[k].ToArray();
                if (retainedPerSubspace <= 0)
                {
                    retained[k].Clear();
                    generated[k] = pool[k].Length;
                    passesGenerated = 1;
                }
            }
            poolBySubspace = pool;
            poolCount = count;
            poolSeconds += stopwatch.Elapsed.TotalSeconds;
            if (pass == 0)
            {
                LearnBeforeRender(sensor);
            }
        }

        // Gamma for the passes of the render starts from what proxy samples of the points z of the pre-trace give: the passes of the learning of Gamma are run
        // here for them (the same samples as those of the render, from the pool of the first pass), as many as learningRounds
        public int learningRounds = 40;
        void LearnBeforeRender(PolarisedPathIntegrator.Sensor sensor)
        {
            Stopwatch stopwatch = Stopwatch.StartNew();
            learning = true;
            for (int round = 0; round < learningRounds; ++round)
            {
                int roundIndex = round;
                ParallelFor(0, learningPoints.Count, (int index) =>
                {
                    IndependentSampler sampler = new IndependentSampler(1, 88001 + index);
                    sampler.StartPixelSample(new Point2i(index, 21), roundIndex);
                    ScratchBuffer scratch = new ScratchBuffer();
                    EyePoint point = learningPoints[index];
                    SampledWavelengths lambda = point.lambda;
                    Sample(point.camera, point.count, ref lambda, sampler, scratch, IncidentDirection(point.camera[0].p(), point.camera[1].p()), sensor, out bool any);
                    scratch.Reset();
                });
                LearnGamma();
            }
            learning = false;
            learningSeconds = stopwatch.Elapsed.TotalSeconds;
        }
        double learningSeconds;
        List<EyePoint> learningPoints;

        // ------------------------------------------------------------------------------------------------------------------------------
        // Retracing from S toward z
        // ------------------------------------------------------------------------------------------------------------------------------

        // The path z S y0 for the eye vertex cameraVertices[t - 1]: the vertices of the camera subpath before z, z, S and the vertex of the light, with
        // the throughputs and the densities that a camera subpath that went through them would have (the densities of S and of the light are those of the sampling
        // of the BSDF at S, and the density of S that of the sampling of the BSDF at z: the weights of the strategies of bdpt for the path use them). false
        // if the vertices do not see each other or the BSDF of S has no sample that reaches the light.
        bool Retrace(Vertex[] cameraVertices, int t, ProxyPoolMember member, ref SampledWavelengths lambdaRef, Sampler sampler, ScratchBuffer scratchBuffer,
                     out Vertex[] path)
        {
            path = null;
            SampledWavelengths lambda = lambdaRef;
            Interlocked.Increment(ref attempts);
            Vertex z = cameraVertices[t - 1];
            Vector3f toS = member.raw.p() - z.p();
            if (LengthSquared(toS) == 0)
            {
                return false;
            }
            Vector3f wi = Normalize(toS);
            SampledSpectrum fz = z.bsdf.f(z.si.wo, wi, TransportMode.Radiance);
            Float pdfZ = z.bsdf.PDF(z.si.wo, wi);
            if (!(bool)fz || pdfZ <= 0)
            {
                return false;
            }
            SurfaceInteraction siS = member.raw.Clone();
            siS.wo = Normalize(z.p() - siS.p());
            RayDifferential toSRay = new RayDifferential(new Ray(z.p(), wi, z.time()));
            BSDF bsdfS = siS.GetBSDF(toSRay, ref lambda, camera, scratchBuffer, sampler);
            if (!IsProxyBsdf(bsdfS))
            {
                return false;
            }
            // the retrace: a sample of the BSDF of S toward z, and the light that it meets (most of the samples miss it: the vertices are made after)
            Float uc = sampler.Get1D();
            Point2f u2 = sampler.Get2D();
            bool pathPolarised = false;
            PAttenuation pathMatrix = default;
            pstd.optional<BSDFSample> bs = polarised
                ? bsdfS.Sample_f(siS.wo, uc, u2, TransportMode.Radiance, BxDFReflTransFlags.All, out pathPolarised, out pathMatrix)
                : bsdfS.Sample_f(siS.wo, uc, u2, TransportMode.Radiance, BxDFReflTransFlags.All);
            if (!bs)
            {
                return false;
            }
            RayDifferential ray = siS.SpawnRay(bs.value().wi);
            SurfaceInteraction isectY = null;
            BSDF bsdfY = default;
            SurfaceInteraction y0Interaction = null;
            BSDF bsdfY0 = default;
            Vector3f wiToLight = default;
            SampledSpectrum fY1 = default;
            Float pdfY1 = 0;
            pstd.optional<BSDFSample> bsY = default;
            bool pathPolarisedY = false;
            PAttenuation pathMatrixY = default;
            if (chain == 2)
            {
                // the glossy vertex that is traced again: the first surface that the sample meets, and the BSDF of that vertex finds the light
                pstd.optional<ShapeIntersection> hit = integrator.Intersect(new Ray(ray));
                if (!hit)
                {
                    return false;
                }
                isectY = hit.value().intr;
                bsdfY = isectY.GetBSDF(ray, ref lambda, camera, scratchBuffer, sampler);
                if (!IsProxyBsdf(bsdfY))
                {
                    return false;
                }
                isectY.wo = Normalize(siS.p() - isectY.p());
                Float ucY = sampler.Get1D();
                Point2f u2Y = sampler.Get2D();
                bsY = polarised
                    ? bsdfY.Sample_f(isectY.wo, ucY, u2Y, TransportMode.Radiance, BxDFReflTransFlags.All, out pathPolarisedY, out pathMatrixY)
                    : bsdfY.Sample_f(isectY.wo, ucY, u2Y, TransportMode.Radiance, BxDFReflTransFlags.All);
                if (!bsY || bsY.value().pdf == 0)
                {
                    return false;
                }
                RayDifferential rayY = isectY.SpawnRay(bsY.value().wi);
                pstd.optional<ShapeIntersection> hitY = integrator.Intersect(new Ray(rayY));
                if (!hitY || !(hitY.value().intr.areaLight is DiffuseAreaLight))
                {
                    return false;
                }
                y0Interaction = hitY.value().intr;
                bsdfY0 = y0Interaction.GetBSDF(rayY, ref lambda, camera, scratchBuffer, sampler);
                if (!bsdfY0 || !(bool)y0Interaction.Le(-bsY.value().wi, lambda))
                {
                    return false;
                }
                Interlocked.Increment(ref passedEmitter);
            }
            else if (prefix == 0)
            {
                for (int hops = 0; hops < 16; ++hops)
                {
                    pstd.optional<ShapeIntersection> hit = integrator.Intersect(new Ray(ray));
                    if (!hit)
                    {
                        return false;
                    }
                    isectY = hit.value().intr;
                    if (hops == 0 && isectY.areaLight == null)
                    {
                        // (a surface that is not an emitter, and has a BSDF, ends the retrace; the ones without a BSDF are passed through)
                        bsdfY = isectY.GetBSDF(ray, ref lambda, camera, scratchBuffer, sampler);
                        if (bsdfY)
                        {
                            return false;
                        }
                    }
                    else
                    {
                        bsdfY = isectY.GetBSDF(ray, ref lambda, camera, scratchBuffer, sampler);
                        if (bsdfY)
                        {
                            break;
                        }
                    }
                    isectY.SkipIntersection(ref ray, hit.value().tHit);
                    isectY = null;
                }
                if (isectY == null || !(isectY.areaLight is DiffuseAreaLight))
                {
                    return false;
                }
                Interlocked.Increment(ref passedEmitter);
                if (!(bool)isectY.Le(-bs.value().wi, lambda))
                {
                    return false;
                }
            }
            else
            {
                // the diffuse vertex that is traced again: the first surface that the sample meets, a Lambertian reflector that sees the light of the vertex S
                pstd.optional<ShapeIntersection> hit = integrator.Intersect(new Ray(ray));
                if (!hit)
                {
                    return false;
                }
                isectY = hit.value().intr;
                bsdfY = isectY.GetBSDF(ray, ref lambda, camera, scratchBuffer, sampler);
                if (!IsDiffuseOnlyBsdf(bsdfY))
                {
                    return false;
                }
                y0Interaction = member.light.Clone();
                Vector3f toLight = y0Interaction.p() - isectY.p();
                if (LengthSquared(toLight) == 0)
                {
                    return false;
                }
                wiToLight = Normalize(toLight);
                y0Interaction.wo = -wiToLight;
                isectY.wo = Normalize(siS.p() - isectY.p());
                Interlocked.Increment(ref passedEmitter);
                fY1 = bsdfY.f(isectY.wo, wiToLight, TransportMode.Radiance);
                pdfY1 = bsdfY.PDF(isectY.wo, wiToLight);
                if (!(bool)fY1 || pdfY1 <= 0)
                {
                    return false;
                }
                if (!(bool)y0Interaction.Le(-wiToLight, lambda) || !integrator.Unoccluded(isectY, y0Interaction))
                {
                    return false;
                }
                bsdfY0 = y0Interaction.GetBSDF(new RayDifferential(new Ray(isectY.p(), wiToLight)), ref lambda, camera, scratchBuffer, sampler);
                if (!bsdfY0)
                {
                    return false;
                }
            }
            if (!integrator.Unoccluded(z.GetInteraction(), siS))
            {
                return false;
            }
            Vertex zClone = z.Clone();
            Vertex previous = cameraVertices[t - 2].Clone();
            // the scattering at z toward S
            PathState state = new PathState(z.beta, z.pbeta, z.plight, true, polarised);
            BxDFFlags zFlags = IsDiffuse(z.bsdf.Flags()) ? BxDFFlags.DiffuseReflection : BxDFFlags.GlossyReflection;
            BSDFSample sampleZ = new BSDFSample(fz, wi, pdfZ, zFlags);
            state.ScatterSurface(z.bsdf, z.si, z.si.wo, sampleZ, TransportMode.Radiance, false, default);
            Vertex sv = Vertex.CreateSurface(siS, bsdfS, state.beta, pdfZ, zClone);
            sv.pbeta = state.pa;
            sv.plight = state.pl;
            sv.stack = z.stack;
            state.ScatterSurface(bsdfS, siS, siS.wo, bs.value(), TransportMode.Radiance, pathPolarised, pathMatrix);
            Vertex yv = Vertex.CreateSurface(isectY, bsdfY, state.beta, bs.value().pdf, sv);
            yv.pbeta = state.pa;
            yv.plight = state.pl;
            yv.stack = z.stack;
            Vertex y0v = null;
            if (Extra == 1)
            {
                Float pdfToLight = pdfY1;
                if (chain == 2)
                {
                    state.ScatterSurface(bsdfY, isectY, isectY.wo, bsY.value(), TransportMode.Radiance, pathPolarisedY, pathMatrixY);
                    pdfToLight = bsY.value().pdf;
                }
                else
                {
                    BSDFSample sampleY = new BSDFSample(fY1, wiToLight, pdfY1, BxDFFlags.DiffuseReflection);
                    state.ScatterSurface(bsdfY, isectY, isectY.wo, sampleY, TransportMode.Radiance, false, default);
                }
                y0v = Vertex.CreateSurface(y0Interaction, bsdfY0, state.beta, pdfToLight, yv);
                y0v.pbeta = state.pa;
                y0v.plight = state.pl;
                y0v.stack = z.stack;
            }
            Vertex last = Extra == 1 ? y0v : yv;
            if (!(bool)last.Le(integrator.infiniteLights, Extra == 1 ? yv : sv, lambda))
            {
                return false;
            }
            zClone.pdfRev = sv.PDF(integrator, yv, zClone);
            previous.pdfRev = zClone.PDF(integrator, sv, previous);
            if (Extra == 1)
            {
                sv.pdfRev = yv.PDF(integrator, y0v, sv);
            }
            path = new Vertex[t + 2 + Extra];
            for (int i = 0; i < t - 2; ++i)
            {
                path[i] = cameraVertices[i];
            }
            path[t - 2] = previous;
            path[t - 1] = zClone;
            path[t] = sv;
            path[t + 1] = yv;
            if (Extra == 1)
            {
                path[t + 2] = y0v;
            }
            lambdaRef = lambda;
            Interlocked.Increment(ref successes);
            return true;
        }

        // The estimate of the proxy strategy for the camera subpath: the contribution, weighted (0 if the subpath has no eye vertex z, or none
        // of the pool serves it)
        public SampledSpectrum Sample(Vertex[] cameraVertices, int count, ref SampledWavelengths lambda, Sampler sampler, ScratchBuffer scratchBuffer,
                                      Vector3f cameraDirection, PolarisedPathIntegrator.Sensor sensor, out bool any)
        {
            any = false;
            SampledSpectrum result = new SampledSpectrum(0.0f);
            if (!ready)
            {
                return result;
            }
            int j = FindEyeVertex(cameraVertices, count);
            // the path has the vertices up to z, S and the light: j + 3 vertices, j + 1 bounces
            if (j < 0 || j + 1 + Extra > integrator.PathMaxDepth || j + 1 + Extra < integrator.minPathDepth)
            {
                return result;
            }
            int t = j + 1;
            Vertex z = cameraVertices[j];
            int T = eyeTree.Classify(z.p(), z.ng(), IncidentDirection(cameraVertices[j - 1].p(), z.p()));
            int grid = useGrid && !learning ? GridOf(cameraVertices[0], cameraVertices[1]) : -1;
            float attemptProbability = learning ? 1.0f : AttemptProbability(grid);
            for (int draw = 0; draw < samplesPerPath; ++draw)
            {
                if (attemptProbability < 1.0f && sampler.Get1D() >= attemptProbability)
                {
                    continue;
                }
                Float u = sampler.Get1D();
                Float uMember = sampler.Get1D();
                int k = 0;
                while (k < gammaCdf[T].Length - 1 && u >= gammaCdf[T][k])
                {
                    ++k;
                }
                ProxyPoolMember[] members = poolBySubspace[k];
                if (members.Length == 0)
                {
                    continue;
                }
                ProxyPoolMember member = members[Math.Min(members.Length - 1, (int)(uMember * members.Length))];
                if (!Retrace(cameraVertices, t, member, ref lambda, sampler, scratchBuffer, out Vertex[] path))
                {
                    continue;
                }
                pstd.optional<Point2f> pRaster = default;
                Float misWeight = 0;
                SampledSpectrum weighted = BDPT.ConnectBDPT(integrator, ref lambda, new Vertex[0], path, 0, t + 2 + Extra, lightSampler, camera, sampler, ref pRaster,
                                                           ref misWeight, sensor, cameraDirection, null);
                // the factor of the estimate of 1 / p(S): N_k / (J M rho A_k (1 + CV_k^2)), with N_k the vertices that were generated in the subspace in the J passes so far, times the reciprocal estimate (the probability Gamma of the subspace is in
                // the effective density of the weight, and cancels); the samples are weighed with n times the density of the strategy, and are summed
                double factor = member.inverse * generated[k] / ((double)passesGenerated * lightPaths * keepProbability * area[k] * (1 + cv2[k]));
                any = true;
                SampledSpectrum contribution = weighted * (Float)factor;
                result += contribution;
                if (grid >= 0 && !gridReady)
                {
                    double shown = Math.Abs((double)contribution.Average());
                    if (!double.IsNaN(shown) && !double.IsInfinity(shown))
                    {
                        AddAtomic(ref gridProxy[grid], shown);
                    }
                }
                if (currentPass < learningPasses)
                {
                    // the value of the sample (the product of the contribution and the density that the strategy has for the path, up to what the paths have in
                    // common over the subspaces k: the weight of the strategy is its density over the sum of those of the strategies)
                    double value = Math.Abs((double)contribution.Average()) * gamma[T][k] / (area[k] * (1 + cv2[k]));
                    if (value > 0 && !double.IsNaN(value) && !double.IsInfinity(value))
                    {
                        AddAtomic(ref lossTable[T * gamma[T].Length + k], value * value / gamma[T][k]);
                    }
                }
            }
            return result;
        }

        // ------------------------------------------------------------------------------------------------------------------------------
        // The weight of the strategy among the others
        // ------------------------------------------------------------------------------------------------------------------------------

        // The vertex j of the path of the strategy (s, t): the camera subpath, then the light subpath from its last vertex to the first
        static Vertex PathVertex(Vertex[] lightVertices, int s, Vertex[] cameraVertices, int t, Vertex sampled, int j)
        {
            if (j < t)
            {
                return j == 0 && t == 1 ? sampled : cameraVertices[j];
            }
            int m = s - 1 - (j - t);
            return m == 0 && s == 1 ? sampled : lightVertices[m];
        }

        // The effective density of S in the strategy "proxy" for the path of the strategy (s, t), over the density of the strategy that samples S: 0 if the path
        // is not one of the proxy strategy; sIndex and y0Index are the indices (along the path, from the camera) of the vertices that the strategy does not sample
        // as the camera subpath would: S, and the light for L D S (-1 for L S, where the light is the retraced vertex)
        public Float EffectiveDensity(Vertex[] lightVertices, int s, Vertex[] cameraVertices, int t, Vertex sampled, out int sIndex, out int y0Index)
        {
            sIndex = -1;
            y0Index = -1;
            if (!ready)
            {
                return 0;
            }
            int n = s + t;
            if (n < 4 + Extra)
            {
                return 0;
            }
            Vertex y0 = PathVertex(lightVertices, s, cameraVertices, t, sampled, n - 1);
            bool emitter = (y0.type == VertexType.Light && y0.ei.light is DiffuseAreaLight) ||
                           (y0.type == VertexType.Surface && y0.si.areaLight is DiffuseAreaLight);
            if (!emitter)
            {
                return 0;
            }
            if (Extra == 1)
            {
                // the vertex that the strategy traces again: a Lambertian one (L D S), or a glossy one with S (L S S)
                Vertex g = PathVertex(lightVertices, s, cameraVertices, t, sampled, n - 2);
                if (g.type != VertexType.Surface || g.subsurfaceExit || !(chain == 2 ? IsProxyBsdf(g.bsdf) : IsDiffuseOnlyBsdf(g.bsdf)))
                {
                    return 0;
                }
            }
            Vertex S = PathVertex(lightVertices, s, cameraVertices, t, sampled, n - 2 - Extra);
            if (S.type != VertexType.Surface || S.subsurfaceExit || !IsProxyBsdf(S.bsdf))
            {
                return 0;
            }
            Vertex z = PathVertex(lightVertices, s, cameraVertices, t, sampled, n - 3 - Extra);
            if (z.type != VertexType.Surface || z.subsurfaceExit || !z.IsConnectible())
            {
                return 0;
            }
            for (int j = 1; j <= n - 4 - Extra; ++j)
            {
                Vertex v = PathVertex(lightVertices, s, cameraVertices, t, sampled, j);
                if (v.type != VertexType.Surface || !v.delta)
                {
                    return 0;
                }
            }
            int T = eyeTree.Classify(z.p(), z.ng(), IncidentDirection(PathVertex(lightVertices, s, cameraVertices, t, sampled, n - 4 - Extra).p(), z.p()));
            int k = specularTree.Classify(S.p(), S.ng(), new Vector3f(0, 0, 0));
            if (!(area[k] > 0))
            {
                return 0;
            }
            sIndex = n - 2 - Extra;
            y0Index = prefix == 1 ? n - 1 : -1;
            float attemptProbability = 1.0f;
            if (useGrid && gridReady)
            {
                attemptProbability = AttemptProbability(GridOf(PathVertex(lightVertices, s, cameraVertices, t, sampled, 0),
                                                              PathVertex(lightVertices, s, cameraVertices, t, sampled, 1)));
            }
            return (Float)(samplesPerPath * attemptProbability * gamma[T][k] / (area[k] * (1 + cv2[k])));
        }

        // The density that the vertex j of the path of the strategy (s, t) has when the path is sampled from the camera (read while the connection vertices have the
        // densities of the strategy)
        public static Float CameraDensity(Vertex[] lightVertices, int s, Vertex[] cameraVertices, int t, int j)
        {
            return j < t ? cameraVertices[j].pdfFwd : lightVertices[s - 1 - (j - t)].pdfRev;
        }

        // The grid of the pixel of a path whose camera subpath goes from the vertex v0 (the camera) to v1: -1 if there is none
        int GridOf(Vertex v0, Vertex v1)
        {
            if (gridAttempt == null)
            {
                return -1;
            }
            Vector3f d = v1.p() - v0.p();
            Float length = pbrt.Length(d);
            if (!(length > 0))
            {
                return -1;
            }
            Point2f pRaster = default;
            SampledWavelengths lambda = gridLambda;
            SampledSpectrum we = camera.We(new Ray(v0.p(), d / length), ref lambda, &pRaster);
            if (!(bool)we)
            {
                return -1;
            }
            int gx = ((int)Math.Floor(pRaster.x) - gridOrigin.x) / gridSize;
            int gy = ((int)Math.Floor(pRaster.y) - gridOrigin.y) / gridSize;
            if (gx < 0 || gy < 0 || gx >= gridColumns || gy >= gridRows)
            {
                return -1;
            }
            return gy * gridColumns + gx;
        }

        // The probability that a camera subpath tries the strategy in the grid of its pixel
        float AttemptProbability(int grid)
        {
            return gridReady && grid >= 0 ? gridAttempt[grid] : 1.0f;
        }

        // What a sample of the render gave in total (the light of the pass for its pixel): the share of the strategy in each grid is found from the first passes
        public void RecordTotal(Vertex[] cameraVertices, int count, SampledSpectrum L)
        {
            if (!ready || !useGrid || gridReady || count < 2)
            {
                return;
            }
            int grid = GridOf(cameraVertices[0], cameraVertices[1]);
            if (grid >= 0)
            {
                double value = Math.Abs((double)L.Average());
                if (!double.IsNaN(value) && !double.IsInfinity(value))
                {
                    AddAtomic(ref gridTotal[grid], value);
                }
            }
        }

        void FinishGrids()
        {
            long high = 0;
            for (int g = 0; g < gridAttempt.Length; ++g)
            {
                bool important = gridTotal[g] > 0 && gridProxy[g] > gridShare * gridTotal[g];
                gridAttempt[g] = important ? 1.0f : gridLowProbability;
                high += important ? 1 : 0;
            }
            gridReady = true;
            Console.Error.WriteLine(StringPrintf("proxytracing: %d of the %d grids of %d x %d pixels have more than %f of their light from the strategy (probability 1; 0.2 in the others)",
                                                 high, gridAttempt.Length, gridSize, gridSize, gridShare));
        }

        public void Report()
        {
            if (!ready)
            {
                Console.Error.WriteLine("proxytracing: no vertex S of a glossy surface at a light was found by the pre-trace: the strategy is off");
                return;
            }
            double support = 0;
            int rows = 0;
            long nonzero = 0;
            for (int T = 0; T < gamma.Length; ++T)
            {
                double squares = 0;
                for (int k = 0; k < gamma[T].Length; ++k)
                {
                    squares += gamma[T][k] * gamma[T][k];
                    nonzero += lossTableTotal[T * gamma[T].Length + k] > 0 ? 1 : 0;
                }
                support += 1.0 / squares;
                ++rows;
            }
            Console.Error.WriteLine(StringPrintf("proxytracing: Gamma has %f subspaces of S in effect for a subspace of z (of %d), %d of the entries of the loss table have samples (of %d)",
                                                 support / Math.Max(1, rows), specularTree.subspaceCount, nonzero, rows * specularTree.subspaceCount));
            Console.Error.WriteLine(StringPrintf("proxytracing: reciprocal estimates drew f / q over their bound %d times", boundViolations));
            Console.Error.WriteLine(StringPrintf("proxytracing: pool of the last pass %d vertices, retraces %d, with a light %d, paths that reached a light %d, reciprocal estimates %d (mean nodes %f, " +
                                                 "truncated %d), pool time %f seconds, pre-trace %f seconds, learning before the render %f seconds", poolCount, attempts, successes, passedEmitter, estimates,
                                                 estimates > 0 ? (double)nodesTotal / estimates : 0.0, truncated, poolSeconds, pretraceSeconds, learningSeconds));
        }
    }
}
