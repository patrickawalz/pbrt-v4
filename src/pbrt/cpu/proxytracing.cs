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
    }

    public sealed unsafe class ProxyTracer
    {
        // The options
        public int lightPaths = 20000;
        public int poolSize = 400;
        public int repeats = 5;
        public int specularSubspaces = 100;
        public int eyeSubspaces = 10;
        public int pretraceLightPaths = 200000;
        public int pretraceEyePoints = 20000;
        // The pairs of a vertex z and a vertex S that a round of the estimate of Gamma tries for each z
        public int pairsPerPointPerRound = 64;
        public int maxNodes = 200000;
        // The proxy samples of each camera subpath (the samples of the strategy are taken with n times the number of the others in the weights)
        public int samplesPerPath = 8;

        readonly IntegralBDPTIntegrator integrator;
        readonly Camera camera;
        readonly LightSampler lightSampler;
        readonly bool polarised;
        // The bound B of f / q of the reciprocal estimate over all the points S, and the bounds of the area lights
        double bound;
        readonly List<Bounds3f> emitterBounds = new List<Bounds3f>();

        // The statistics of the pre-trace
        bool ready;
        ProxyKdTree specularTree;
        ProxyKdTree eyeTree;
        double[] area;
        double[] cv2;
        // gamma[T][k]: the probability of the subspace k of S for a vertex z in the subspace T (a distribution over the k); the sum of a row is 1
        double[][] gamma;
        double[][] gammaCdf;
        double keepProbability = 1;

        // The pool of the pass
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

        // The estimate of 1 / P(S) as the mean of 'repeats' reciprocal estimates; the variance of one of them
        void EstimateInverse(SurfaceInteraction S, Sampler sampler, ref SampledWavelengths lambdaRef, out double inverse, out double variance)
        {
            SampledWavelengths lambda = lambdaRef;
            double sum = 0, sumSquares = 0;
            Func<double> uniform = () => (double)sampler.Get1D();
            double B = BoundFor(S);
            Func<double> draw = () =>
            {
                double ratio = DrawRatio(S, sampler, ref lambda);
                if (ratio > B * 1.0001)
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
                }
            }
            inverse = sum / repeats;
            variance = repeats > 1 ? Math.Max(0, (sumSquares - sum * sum / repeats) / (repeats - 1)) : 0;
            lambdaRef = lambda;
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
        }

        static float Spread(List<Point3f> points)
        {
            double meanX = 0, meanY = 0, meanZ = 0;
            foreach (Point3f p in points)
            {
                meanX += p.x;
                meanY += p.y;
                meanZ += p.z;
            }
            meanX /= points.Count;
            meanY /= points.Count;
            meanZ /= points.Count;
            double vx = 0, vy = 0, vz = 0;
            foreach (Point3f p in points)
            {
                vx += (p.x - meanX) * (p.x - meanX);
                vy += (p.y - meanY) * (p.y - meanY);
                vz += (p.z - meanZ) * (p.z - meanZ);
            }
            return (float)Math.Sqrt(Math.Max(vx, Math.Max(vy, vz)) / points.Count);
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
                    SurfaceInteraction raw = TraceLightVertex(sampler, scratch, ref lambda);
                    scratch.Reset();
                    if (raw == null)
                    {
                        continue;
                    }
                    ProxyPoolMember member = new ProxyPoolMember();
                    member.raw = raw;
                    EstimateInverse(raw, sampler, ref lambda, out member.inverse, out member.variance);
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

            // The subspaces of S
            List<Point3f> positions = new List<Point3f>();
            foreach (ProxyPoolMember m in all)
            {
                positions.Add(m.raw.p());
            }
            float normalScale = Math.Max(Spread(positions), 1e-3f);
            float[][] features = new float[all.Count][];
            for (int i = 0; i < all.Count; ++i)
            {
                features[i] = new float[ProxyKdTree.FeatureCount];
                ProxyKdTree.Features(all[i].raw.p(), all[i].raw.n, normalScale, features[i]);
            }
            specularTree = ProxyKdTree.Build(features, normalScale, specularSubspaces, 8);
            int ns = specularTree.leafCount;
            area = new double[ns];
            cv2 = new double[ns];
            double[] varianceSum = new double[ns];
            double[] squareSum = new double[ns];
            for (int i = 0; i < all.Count; ++i)
            {
                int k = specularTree.Classify(features[i]);
                all[i].subspace = k;
                area[k] += all[i].inverse / lightPathsUsed;
                varianceSum[k] += all[i].variance / repeats;
                squareSum[k] += all[i].inverse * all[i].inverse;
            }
            for (int k = 0; k < ns; ++k)
            {
                cv2[k] = squareSum[k] > 0 ? varianceSum[k] / squareSum[k] : 0;
            }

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
                    if (j < 0 || j + 1 > maxDepth)
                    {
                        continue;
                    }
                    EyePoint point = new EyePoint();
                    point.camera = vertices;
                    point.count = j + 1;
                    point.lambda = lambda;
                    point.p = vertices[j].p();
                    point.n = vertices[j].ng();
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
            float[][] eyeFeatures = new float[eyePoints.Count][];
            for (int i = 0; i < eyePoints.Count; ++i)
            {
                eyeFeatures[i] = new float[ProxyKdTree.FeatureCount];
                ProxyKdTree.Features(eyePoints[i].p, eyePoints[i].n, normalScale, eyeFeatures[i]);
            }
            eyeTree = ProxyKdTree.Build(eyeFeatures, normalScale, eyeSubspaces, 8);
            int nt = eyeTree.leafCount;

            // Gamma[T][k] is the expected contribution of the proxy samples of a vertex z in T through the subspace k: the mean of the contribution that
            // retracing from S gives, for the vertices S that are drawn for the pairs (a subspace with the probability of the round, one of its vertices at random),
            // with the weight 1 / P(S) of the pool. The first round draws the subspaces uniformly, the next ones with half of the probability uniform and
            // half that of Gamma so far.
            List<ProxyPoolMember>[] membersBySubspace = new List<ProxyPoolMember>[ns];
            for (int k = 0; k < ns; ++k)
            {
                membersBySubspace[k] = new List<ProxyPoolMember>();
            }
            foreach (ProxyPoolMember member in all)
            {
                membersBySubspace[member.subspace].Add(member);
            }
            double[][] contribution = new double[nt][];
            double[][] proposal = new double[nt][];
            double[][] proposalCdf = new double[nt][];
            for (int T = 0; T < nt; ++T)
            {
                contribution[T] = new double[ns];
                proposal[T] = new double[ns];
                proposalCdf[T] = new double[ns];
            }
            int rounds = 3;
            for (int round = 0; round < rounds; ++round)
            {
                for (int T = 0; T < nt; ++T)
                {
                    double total = 0;
                    for (int k = 0; k < ns; ++k)
                    {
                        total += contribution[T][k];
                    }
                    double running = 0;
                    for (int k = 0; k < ns; ++k)
                    {
                        proposal[T][k] = round == 0 || !(total > 0) ? 1.0 / ns : 0.5 / ns + 0.5 * contribution[T][k] / total;
                        running += proposal[T][k];
                        proposalCdf[T][k] = running;
                    }
                }
                int pairsPerPoint = pairsPerPointPerRound;
                object contributionGate = new object();
                int roundIndex = round;
                ParallelFor(0, eyePoints.Count, (int index) =>
                {
                    IndependentSampler sampler = new IndependentSampler(1, 31337 + index);
                    sampler.StartPixelSample(new Point2i(index, 55), roundIndex);
                    ScratchBuffer scratch = new ScratchBuffer();
                    EyePoint point = eyePoints[index];
                    int T = eyeTree.Classify(eyeFeatures[index]);
                    SampledWavelengths lambda = point.lambda;
                    double[] local = new double[ns];
                    for (int pair = 0; pair < pairsPerPoint; ++pair)
                    {
                        Float u = sampler.Get1D();
                        int k = 0;
                        while (k < ns - 1 && u * proposalCdf[T][ns - 1] >= proposalCdf[T][k])
                        {
                            ++k;
                        }
                        List<ProxyPoolMember> candidates = membersBySubspace[k];
                        ProxyPoolMember member = candidates[Math.Min(candidates.Count - 1, (int)(sampler.Get1D() * candidates.Count))];
                        if (Retrace(point.camera, point.count, member, ref lambda, sampler, scratch, out Vertex[] path))
                        {
                            Vertex y0 = path[point.count + 1];
                            Vertex sv = path[point.count];
                            SampledSpectrum Le = y0.Le(integrator.infiniteLights, sv, lambda);
                            double value = (y0.beta * Le).Average() * sv.pdfFwd * member.inverse * candidates.Count / proposal[T][k];
                            if (!double.IsNaN(value) && !double.IsInfinity(value))
                            {
                                local[k] += value;
                            }
                        }
                        scratch.Reset();
                    }
                    lock (contributionGate)
                    {
                        for (int k = 0; k < ns; ++k)
                        {
                            contribution[T][k] += local[k];
                        }
                    }
                });
            }
            gamma = new double[nt][];
            gammaCdf = new double[nt][];
            for (int T = 0; T < nt; ++T)
            {
                double total = 0;
                for (int k = 0; k < ns; ++k)
                {
                    total += contribution[T][k];
                }
                gamma[T] = new double[ns];
                gammaCdf[T] = new double[ns];
                double running = 0;
                for (int k = 0; k < ns; ++k)
                {
                    // 10% of the probability is uniform
                    gamma[T][k] = 0.9 * (total > 0 ? contribution[T][k] / total : 1.0 / ns) + 0.1 / ns;
                    running += gamma[T][k];
                    gammaCdf[T][k] = running;
                }
            }
            poolBySubspace = new ProxyPoolMember[ns][];
            attempts = successes = 0;
            ready = true;
            pretraceSeconds = stopwatch.Elapsed.TotalSeconds;
            Console.Error.WriteLine(StringPrintf("proxytracing: pre-trace %d light paths (%d vertices S, %d points z): %d subspaces of S, %d of z, bound B %f, " +
                                                 "keep probability %f, %f seconds", (long)lightPathsUsed, all.Count, eyePoints.Count, ns, nt, bound,
                                                 keepProbability, pretraceSeconds));
        }

        // ------------------------------------------------------------------------------------------------------------------------------
        // The pool of a pass
        // ------------------------------------------------------------------------------------------------------------------------------

        public void PreparePass(int pass)
        {
            if (!ready && pass == 0)
            {
                Pretrace();
            }
            if (!ready)
            {
                return;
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
                    SurfaceInteraction raw = TraceLightVertex(sampler, scratch, ref lambda);
                    scratch.Reset();
                    float keep = sampler.Get1D();
                    if (raw == null || keep >= keepProbability)
                    {
                        continue;
                    }
                    ProxyPoolMember member = new ProxyPoolMember();
                    member.raw = raw;
                    member.subspace = specularTree.Classify(raw.p(), raw.n);
                    EstimateInverse(raw, sampler, ref lambda, out member.inverse, out member.variance);
                    members.Add(member);
                }
                perChunk[chunk] = members;
            });
            List<ProxyPoolMember>[] byK = new List<ProxyPoolMember>[specularTree.leafCount];
            long count = 0;
            for (int c = 0; c < chunks; ++c)
            {
                foreach (ProxyPoolMember member in perChunk[c])
                {
                    if (byK[member.subspace] == null)
                    {
                        byK[member.subspace] = new List<ProxyPoolMember>();
                    }
                    byK[member.subspace].Add(member);
                    ++count;
                }
            }
            ProxyPoolMember[][] pool = new ProxyPoolMember[specularTree.leafCount][];
            for (int k = 0; k < pool.Length; ++k)
            {
                pool[k] = byK[k] != null ? byK[k].ToArray() : new ProxyPoolMember[0];
            }
            poolBySubspace = pool;
            poolCount = count;
            poolSeconds += stopwatch.Elapsed.TotalSeconds;
        }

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
            if (!(bool)yv.Le(integrator.infiniteLights, sv, lambda))
            {
                return false;
            }
            zClone.pdfRev = sv.PDF(integrator, yv, zClone);
            previous.pdfRev = zClone.PDF(integrator, sv, previous);
            path = new Vertex[t + 2];
            for (int i = 0; i < t - 2; ++i)
            {
                path[i] = cameraVertices[i];
            }
            path[t - 2] = previous;
            path[t - 1] = zClone;
            path[t] = sv;
            path[t + 1] = yv;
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
            if (j < 0 || j + 1 > integrator.PathMaxDepth || j + 1 < integrator.minPathDepth)
            {
                return result;
            }
            int t = j + 1;
            Vertex z = cameraVertices[j];
            int T = eyeTree.Classify(z.p(), z.ng());
            for (int draw = 0; draw < samplesPerPath; ++draw)
            {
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
                SampledSpectrum weighted = BDPT.ConnectBDPT(integrator, ref lambda, new Vertex[0], path, 0, t + 2, lightSampler, camera, sampler, ref pRaster,
                                                           ref misWeight, sensor, cameraDirection, null);
                // the factor of the estimate of 1 / p(S): n_k / (M rho A_k (1 + CV_k^2)) times the reciprocal estimate (the probability Gamma of the subspace is in
                // the effective density of the weight, and cancels); the samples are weighed with n times the density of the strategy, and are summed
                double factor = member.inverse * members.Length / ((double)lightPaths * keepProbability * area[k] * (1 + cv2[k]));
                any = true;
                result += weighted * (Float)factor;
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
        // is not one of the proxy strategy; sIsCamera and sVertex tell where the density that the path has for S as the next vertex of z is
        public Float EffectiveDensity(Vertex[] lightVertices, int s, Vertex[] cameraVertices, int t, Vertex sampled, out bool sInCamera, out Vertex sVertex)
        {
            sInCamera = false;
            sVertex = null;
            if (!ready)
            {
                return 0;
            }
            int n = s + t;
            if (n < 4)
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
            Vertex S = PathVertex(lightVertices, s, cameraVertices, t, sampled, n - 2);
            if (S.type != VertexType.Surface || S.subsurfaceExit || !IsProxyBsdf(S.bsdf))
            {
                return 0;
            }
            Vertex z = PathVertex(lightVertices, s, cameraVertices, t, sampled, n - 3);
            if (z.type != VertexType.Surface || z.subsurfaceExit || !z.IsConnectible())
            {
                return 0;
            }
            for (int j = 1; j <= n - 4; ++j)
            {
                Vertex v = PathVertex(lightVertices, s, cameraVertices, t, sampled, j);
                if (v.type != VertexType.Surface || !v.delta)
                {
                    return 0;
                }
            }
            int T = eyeTree.Classify(z.p(), z.ng());
            int k = specularTree.Classify(S.p(), S.ng());
            if (!(area[k] > 0))
            {
                return 0;
            }
            sInCamera = n - 2 < t;
            sVertex = S;
            return (Float)(samplesPerPath * gamma[T][k] / (area[k] * (1 + cv2[k])));
        }

        public void Report()
        {
            if (!ready)
            {
                Console.Error.WriteLine("proxytracing: no vertex S of a glossy surface at a light was found by the pre-trace: the strategy is off");
                return;
            }
            Console.Error.WriteLine(StringPrintf("proxytracing: reciprocal estimates drew f / q over their bound %d times", boundViolations));
            Console.Error.WriteLine(StringPrintf("proxytracing: pool of the last pass %d vertices, retraces %d, with a light %d, paths that reached a light %d, reciprocal estimates %d (mean nodes %f, " +
                                                 "truncated %d), pool time %f seconds, pre-trace %f seconds", poolCount, attempts, successes, passedEmitter, estimates,
                                                 estimates > 0 ? (double)nodesTotal / estimates : 0.0, truncated, poolSeconds, pretraceSeconds));
        }
    }
}
