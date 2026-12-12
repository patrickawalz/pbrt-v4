// (not in pbrt-v4, "integralbdpt" with "mnee") The manifold next event estimation from the other end: a vertex of a light subpath (a diffuse vertex, or
// the light itself) that the camera sees through delta specular surfaces. The straight connection to the lens of the camera is stopped by a surface
// that bends the light; the solver finds the specular chain from the vertex to the lens, and the estimate splats to the film where the chain arrives.
// It is LuxCore's light side LMNEE (pathtracer_mnee.cpp: LMNEEConnectToEye, LMNEEMultiConnectToEye) with the importance mode of the specular vertices
// (no division by the square of the relative index), and with the light itself as the start vertex (the camera that sees a light in a mirror).
// The weights are those of the eye side with the roles exchanged (BDPT.MISWeightManifoldLight, Vertex.cameraSlot).

using System;
using System.Collections.Generic;
using PLight = pbrt.PolarisedLightSystem.Light;
using PAttenuation = pbrt.PolarisedLightSystem.Attenuation;

namespace pbrt
{
    using static pbrt;

    public abstract unsafe partial class VolumePathSupport
    {
        // "mneelight" (off by default: it is not validated, see the notes of the delivery): the light side strategy, with the camera of the perspective projection (the camera that has a lens point and the importance of a ray)
        protected bool manifoldLightOption = true;

        public bool ManifoldLightOn(Camera camera)
        {
            return manifold != null && manifoldLightOption && camera is PerspectiveCamera;
        }

        public bool ManifoldEnabled
        {
            get { return manifold != null; }
        }

        public bool HasSpecularSurfaces()
        {
            return SpecularTargets().Length > 0;
        }

        public int PathMaxDepth
        {
            get { return maxDepth; }
        }

        // The Stokes vector of the light of a vertex of a light subpath (`start`, as it leaves toward the first surface of the chain) after the Mueller matrices of
        // the specular interfaces of the chain, in the order that the light goes (the importance mode of the light subpath's walk); each matrix over its
        // first element, which the scalar factor of the chain carries
        public PLight PolarisedThroughChain(ManifoldLightResult result, PLight start)
        {
            PLight state = start;
            for (int i = 0; i < result.n; ++i)
            {
                ManifoldSurface surface = result.chain[i].surface;
                Vector3f towardPrevious = Normalize(result.pts[i] - result.pts[i + 1]);
                Vector3f towardNext = Normalize(result.pts[i + 2] - result.pts[i + 1]);
                BSDFSample sample;
                if (surface.IsMirror())
                {
                    sample = new BSDFSample(new SampledSpectrum(1f), towardNext, 1, BxDFFlags.SpecularReflection, 1);
                }
                else
                {
                    Float cosTheta = CosTheta(surface.bsdf.RenderToLocal(towardPrevious));
                    Float etap = cosTheta > 0 ? surface.dielectric.Eta() : 1 / surface.dielectric.Eta();
                    sample = new BSDFSample(new SampledSpectrum(1f), towardNext, 1, BxDFFlags.SpecularTransmission, etap);
                }
                if (!PolarisedPathIntegrator.SpecularAttenuation(surface.bsdf, surface.intr, towardPrevious, sample, TransportMode.Importance, out PAttenuation matrix))
                {
                    return state;
                }
                state = matrix * SafeDiv(new SampledSpectrum(1f), matrix.GetIntensity()) * state;
            }
            return state;
        }

        // The chain of the manifold from `x0` to the endpoint `ep`, for the surface `blocker` that the straight line meets: the single vertex when it
        // solves and the segment after it is free, else the chain of vertices (from the vertex that the solver reaches from the endpoint, with the aim
        // shifts of the eye side). The geometric term is the Jacobian of the directions at x0 to the position of the endpoint.
        bool SolveManifoldChain(Interaction x0, ManifoldEndpoint ep, SurfaceInteraction blocker, Ray blockerRay, SampledWavelengths lambda,
                                out ManifoldChainVertex[] chain, out int n, out Float geometricTerm)
        {
            chain = null;
            n = 0;
            geometricTerm = 0;
            IntegratorManifoldTracer tracer = new IntegratorManifoldTracer(this, lambda);
            SampledWavelengths lambdaWork = lambda;
            BSDF blockerBsdf = blocker.material != null ? blocker.GetBSDF(blockerRay.d, ref lambdaWork, new ScratchBuffer()) : default;
            ManifoldSurface shadowSurface = ManifoldSurface.Create(blocker, blockerBsdf, lambda, lambdaWork);
            if (shadowSurface == null)
            {
                ManifoldStats.Count("light-blocker-not-specular");
                return false;
            }
            ManifoldNee options = manifold;
            Float etaVertex = shadowSurface.etaVertex;
            Point3f x0p = x0.p();
            bool solveOk = ManifoldSolver.SolveSingleVertex(tracer, x0, x0.time, ep, shadowSurface, etaVertex, options.maxIterations, false, default,
                                                           out ManifoldVertex vtx, out SurfaceInteraction finalIntr, out BSDF finalBsdf, out Float solvedG,
                                                           out Float solvedDet1, out Float solvedDet2);
            ManifoldStats.Count(solveOk ? "light-single-solved" : "light-single-failed");
            if (solveOk && !SingleVertexBlocked(finalIntr, ep, x0.time))
            {
                chain = new ManifoldChainVertex[1];
                chain[0].v = vtx;
                chain[0].etaVertex = etaVertex;
                chain[0].dispersive = shadowSurface.dispersive;
                chain[0].surface = shadowSurface.At(finalIntr, finalBsdf);
                n = 1;
                geometricTerm = solvedG;
                return true;
            }
            if (options.maxSpecular <= 1)
            {
                return false;
            }
            chain = new ManifoldChainVertex[ManifoldSolver.MaxChainVertices];
            int maxVertices = Math.Min(options.maxSpecular, ManifoldSolver.MaxChainVertices);
            n = ManifoldSolver.ChainDiscover(tracer, x0, x0.time, ep, shadowSurface, chain, maxVertices);
            ManifoldStats.Count("light-chain-discovered-" + n);
            if (n < 2)
            {
                return false;
            }
            ManifoldJacobianBlock[] geoBlocks = new ManifoldJacobianBlock[ManifoldSolver.MaxChainVertices];
            bool chainSolved = ManifoldSolver.SolveChain(tracer, x0.time, x0p, ep, chain, n, options.maxIterations, out string failWhy, geoBlocks);
            if (!chainSolved)
            {
                Float[] aimShifts = new Float[] { 0f, 0.3f, 0.6f, -0.3f, 0.15f, 0.9f, -0.6f, 1.3f };
                for (int a = 0; a < aimShifts.Length && !chainSolved; ++a)
                {
                    ManifoldChainVertex[] chainEnd = new ManifoldChainVertex[ManifoldSolver.MaxChainVertices];
                    int nEnd = ManifoldSolver.ChainDiscoverFromEnd(tracer, x0, x0.time, ep, shadowSurface, chainEnd, maxVertices, aimShifts[a]);
                    if (nEnd >= 2 && ManifoldSolver.SolveChain(tracer, x0.time, x0p, ep, chainEnd, nEnd, options.maxIterations, out string failEnd, geoBlocks))
                    {
                        chain = chainEnd;
                        n = nEnd;
                        chainSolved = true;
                    }
                }
            }
            ManifoldStats.Count((chainSolved ? "light-chain-solved-n" : "light-chain-failed-n") + n);
            if (!chainSolved)
            {
                ManifoldStats.Count("light-chain-solve-fail-" + failWhy);
                return false;
            }
            if (!ManifoldSolver.ChainGeometricTerm(x0p, ep, chain, n, geoBlocks, out geometricTerm, out string geoFail))
            {
                ManifoldStats.Count("light-chain-geo-fail");
                return false;
            }
            return true;
        }

        // The specular factor of a vertex for light that goes from x0 toward the lens (the importance mode: the transmittance of a dielectric without
        // the division by the square of the relative index, the Fresnel reflectance of a conductor); `towardX0` is the direction to the previous point
        static bool ImportanceFactor(ManifoldChainVertex vertex, Vector3f towardX0, out SampledSpectrum factor)
        {
            factor = new SampledSpectrum(0f);
            ManifoldSurface surface = vertex.surface;
            Vector3f local = surface.bsdf.RenderToLocal(towardX0);
            if (surface.conductor != null)
            {
                factor = FrComplex(AbsCosTheta(local), surface.conductor.Eta(), surface.conductor.K());
                return (bool)factor;
            }
            Float eta = surface.dielectric.Eta();
            Float cosTheta = CosTheta(local);
            Float etap = cosTheta > 0 ? eta : 1 / eta;
            Float sin2Theta = Math.Max((Float)0, 1 - cosTheta * cosTheta) / (etap * etap);
            if (sin2Theta >= 1)
            {
                return false;
            }
            Float T = 1 - FrDielectric(cosTheta, eta);
            factor = new SampledSpectrum(T);
            return T > 0;
        }

        // The result of the connection of a vertex of a light subpath to the camera through a chain
        public sealed class ManifoldLightResult
        {
            public SampledSpectrum L;           // the contribution to the film (the sample's factor of the film included)
            public Float density;               // the density of the vertex of the connection for a camera subpath that reaches it through the chain
            public Point2f pRaster;
            public SurfaceInteraction firstSurface; // the surface of the chain next to the vertex
            public Vector3f toCamera;           // the direction of the light where it reaches the lens
            public Interaction lens;
            public Vector3f wiFirst;            // the direction from the vertex to the first surface
            public ManifoldChainVertex[] chain;
            public Point3f[] pts;
            public int n;
            public SampledSpectrum beamR;
        }

        // The point of the lens for the sample `u`, without the straight line to a vertex: from a reference in front of the camera
        bool SampleLens(Camera camera, Float time, Point2f u, ref SampledWavelengths lambda, out Interaction lens, out Float lensArea)
        {
            lens = null;
            lensArea = 1;
            Point3f ahead = camera.GetCameraTransform().RenderFromCamera(new Point3f(0, 0, 1), time);
            Interaction reference = new Interaction(ahead, new Normal3f(0, 0, 0), time, (Medium)null);
            pstd.optional<CameraWiSample> cs = camera.SampleWi(reference, u, ref lambda);
            if (!cs)
            {
                return false;
            }
            Float d2 = DistanceSquared(cs.value().pLens.p(), ahead);
            Float cosLens = AbsDot(cs.value().pLens.n, cs.value().wi);
            if (!(cosLens > 0) || !(cs.value().pdf > 0))
            {
                return false;
            }
            lensArea = d2 / (cosLens * cs.value().pdf);
            lens = cs.value().pLens;
            return true;
        }

        // The first surface that stops a shadow ray from `from` to the lens (null: none)
        const int SeedAttempts = 8;

        static bool IsSpecularMaterial(Material material)
        {
            return material is DielectricMaterial || material.GetType().Name == "ConductorMaterial";
        }

        // The bounds of the specular parts of the scene (the aim of the seeds that have no blocker to start from), found once: the primitives
        // are walked through their fields
        Bounds3f[] specularTargets;
        readonly object specularTargetsLock = new object();

        Bounds3f[] SpecularTargets()
        {
            if (specularTargets == null)
            {
                lock (specularTargetsLock)
                {
                    if (specularTargets == null)
                    {
                        List<Bounds3f> found = new List<Bounds3f>();
                        CollectSpecular(aggregate, found, new HashSet<object>(ReferenceEqualityComparer.Instance));
                        specularTargets = found.ToArray();
                    }
                }
            }
            return specularTargets;
        }

        // True when the primitive has a specular surface; the leaves that do add their bounds
        static bool CollectSpecular(object node, List<Bounds3f> found, HashSet<object> visited)
        {
            if (node == null || !visited.Add(node))
            {
                return false;
            }
            const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;
            if (node is GeometricPrimitive || node is SimplePrimitive)
            {
                System.Reflection.FieldInfo field = node.GetType().GetField("material", flags);
                Material material = field != null ? field.GetValue(node) as Material : null;
                if (material != null && IsSpecularMaterial(material))
                {
                    found.Add(((Primitive)node).Bounds());
                    return true;
                }
                return false;
            }
            bool any = false;
            List<Bounds3f> inner = new List<Bounds3f>();
            foreach (System.Reflection.FieldInfo field in node.GetType().GetFields(flags))
            {
                object value = field.GetValue(node);
                if (value is Primitive)
                {
                    any |= CollectSpecular(value, inner, visited);
                }
                else if (value is Primitive[] array)
                {
                    foreach (Primitive child in array)
                    {
                        any |= CollectSpecular(child, inner, visited);
                    }
                }
                else if (value is List<Primitive> list)
                {
                    foreach (Primitive child in list)
                    {
                        any |= CollectSpecular(child, inner, visited);
                    }
                }
            }
            if (node is TransformedPrimitive)
            {
                if (any)
                {
                    found.Add(((Primitive)node).Bounds());
                }
            }
            else
            {
                found.AddRange(inner);
            }
            return any;
        }

        // The first specular surface along a direction from the vertex, aimed (reproducibly) at a point of the bounds of a specular part of the
        // scene
        SurfaceInteraction SeedBlocker(Interaction from, Interaction lens, int attempt, out Ray ray)
        {
            ray = default;
            Bounds3f[] targets = SpecularTargets();
            if (targets.Length == 0)
            {
                return null;
            }
            RNG rng = new RNG(Hash(from.p()), Hash(lens.p(), attempt));
            Bounds3f box = targets[(int)(rng.Uniform<Float>() * targets.Length) % targets.Length];
            Point3f aim = new Point3f(Lerp(rng.Uniform<Float>(), box.pMin.x, box.pMax.x), Lerp(rng.Uniform<Float>(), box.pMin.y, box.pMax.y),
                                      Lerp(rng.Uniform<Float>(), box.pMin.z, box.pMax.z));
            Vector3f direction = aim - from.p();
            if (LengthSquared(direction) == 0)
            {
                return null;
            }
            direction = Normalize(direction);
            ray = from.SpawnRay(direction);
            for (int guard = 0; guard < 32; ++guard)
            {
                pstd.optional<ShapeIntersection> si = Intersect(ray, Infinity);
                if (!si)
                {
                    return null;
                }
                if (ThinCoatMaterial.Blocks(si.value().intr, ray.d))
                {
                    return si.value().intr.material != null && IsSpecularMaterial(si.value().intr.material) ? si.value().intr : null;
                }
                ray = si.value().intr.SpawnRay(direction);
            }
            return null;
        }

        SurfaceInteraction FirstBlocker(Interaction from, Interaction lens, out Ray ray)
        {
            Vector3f direction = lens.p() - from.p();
            ray = from.SpawnRay(direction);
            for (int guard = 0; guard < 32; ++guard)
            {
                pstd.optional<ShapeIntersection> si = Intersect(ray, 1 - ShadowEpsilon);
                if (!si)
                {
                    return null;
                }
                if (ThinCoatMaterial.Blocks(si.value().intr, ray.d))
                {
                    return si.value().intr;
                }
                ray = si.value().intr.SpawnRay(direction);
            }
            return null;
        }

        // The importance that the camera has for the light that arrives at the lens along `chain`'s last segment, with the factor that the sampled lens
        // point has: the product that stands where the intensity of a point light stands
        bool CameraImportance(Camera camera, Interaction lens, Float lensArea, Point3f last, Float time, ref SampledWavelengths lambda, out SampledSpectrum intensity,
                              out Point2f pRaster, out Float pdfDir, out Vector3f arrival)
        {
            intensity = new SampledSpectrum(0f);
            pRaster = default;
            pdfDir = 0;
            arrival = Normalize(lens.p() - last);
            Ray cameraRay = new Ray(lens.p(), -arrival, time);
            Point2f raster = default;
            SampledSpectrum We = camera.We(cameraRay, ref lambda, &raster);
            if (!We)
            {
                return false;
            }
            Float pdfPos;
            Float pdfDirection;
            camera.PDF_We(cameraRay, &pdfPos, &pdfDirection);
            pRaster = raster;
            pdfDir = pdfDirection;
            intensity = We * (AbsDot(lens.n, arrival) * lensArea);
            return pdfDir > 0;
        }

        // The estimate of the connection of the vertex `qs` (the vertex s - 1 of a light subpath of s vertices) to the camera through the chain of the
        // manifold. `null` where there is none (no surface that bends the light stops the straight line, no solution, a mode or a factor that fails).
        public ManifoldLightResult ManifoldLightConnect(Vertex qs, Vertex[] lightVertices, int s, Camera camera, Point2f uLens, SampledWavelengths lambda, int maxDepth,
                                                        int minDepth)
        {
            if (manifold == null || qs == null)
            {
                return null;
            }
            bool lightVertex = qs.type == VertexType.Light;
            if (lightVertex)
            {
                // the light at a position or an area: the directions of a distant light or of an infinite one have no vertex of the chain
                // (a light at a position is not seen by the camera: its image is a point)
                if (s != 1 || qs.ei == null || qs.ei.light == null || qs.ei.light.Type() != LightType.Area || !ManifoldNee.TakesLight(qs.ei.light))
                {
                    return null;
                }
            }
            else if (qs.type == VertexType.Medium)
            {
                if (qs.mi == null || qs.mi.phase == null || qs.delta || !qs.IsConnectible())
                {
                    return null;
                }
            }
            else if (qs.type != VertexType.Surface || qs.bsdf == null || qs.delta || !qs.IsConnectible() || qs.subsurfaceExit)
            {
                return null;
            }
            bool inMedium = qs.type == VertexType.Medium;
            Interaction x0 = qs.GetInteraction();
            Float time = x0.time;
            SampledWavelengths lambdaLens = lambda;
            if (!SampleLens(camera, time, uLens, ref lambdaLens, out Interaction lens, out Float lensArea))
            {
                return null;
            }
            ManifoldEndpoint ep = new ManifoldEndpoint();
            ep.isDir = false;
            ep.pos = lens.p();
            ep.dir = new Vector3f(0, 0, 0);
            // The seed of the solve: the surface that blocks the way to the lens, else (the way is free, as for the reflection of a light that the
            // camera sees, or the first guess failed) the first specular surface that a direction sampled from the vertex hits
            ManifoldChainVertex[] chain = null;
            int n = 0;
            Float geometricTerm = 0;
            bool solved = false;
            ManifoldStats.Count("light-entered");
            for (int attempt = 0; attempt < SeedAttempts && !solved; ++attempt)
            {
                Ray blockerRay;
                SurfaceInteraction blocker = attempt == 0 ? FirstBlocker(x0, lens, out blockerRay) : SeedBlocker(x0, lens, attempt, out blockerRay);
                if (blocker == null)
                {
                    continue;
                }
                solved = SolveManifoldChain(x0, ep, blocker, blockerRay, lambda, out chain, out n, out geometricTerm);
            }
            if (!solved)
            {
                return null;
            }
            // (the path has the vertices of the light subpath, those of the chain and the camera)
            int depth = s + n - 1;
            if (depth > maxDepth || depth < minDepth)
            {
                return null;
            }
            if (!(geometricTerm > 0) || float.IsNaN(geometricTerm) || float.IsInfinity(geometricTerm))
            {
                ManifoldStats.Count("light-asm-geo");
                return null;
            }
            Point3f[] pts = new Point3f[ManifoldSolver.MaxChainVertices + 2];
            pts[0] = x0.p();
            for (int i = 0; i < n; ++i)
            {
                pts[i + 1] = chain[i].v.p;
            }
            pts[n + 1] = lens.p();
            SampledSpectrum specProduct = new SampledSpectrum(1f);
            bool chainDispersive = false;
            for (int i = 0; i < n; ++i)
            {
                Vector3f towardX0 = Normalize(pts[i] - pts[i + 1]);
                Vector3f towardLens = Normalize(pts[i + 2] - pts[i + 1]);
                Float cosI = Dot(chain[i].v.gn, towardX0);
                Float cosO = Dot(chain[i].v.gn, towardLens);
                bool refraction = cosI * cosO < 0;
                if (chain[i].surface.IsMirror() ? refraction : !refraction)
                {
                    ManifoldStats.Count("light-asm-mode");
                    return null;
                }
                if (!ImportanceFactor(chain[i], towardX0, out SampledSpectrum factor))
                {
                    ManifoldStats.Count("light-asm-spec");
                    return null;
                }
                specProduct *= factor;
                chainDispersive |= chain[i].dispersive;
            }
            if (!specProduct)
            {
                return null;
            }
            if (!CameraImportance(camera, lens, lensArea, pts[n], time, ref lambdaLens, out SampledSpectrum intensity, out Point2f pRaster, out Float pdfDir,
                                  out Vector3f arrival))
            {
                ManifoldStats.Count("light-asm-camera");
                return null;
            }

            // The vertex's own factor: the scattering function toward the first surface with its cosine and the throughput of the subpath, or for the light
            // the radiance that it emits toward the first surface with the cosine, over the density of its point
            Vector3f wiFirst = Normalize(pts[1] - pts[0]);
            SampledSpectrum vertexPart;
            if (lightVertex)
            {
                Light light = qs.ei.light;
                Float pdfPoint = qs.pdfFwd;
                if (!(pdfPoint > 0))
                {
                    return null;
                }
                if (light.Type() == LightType.Area)
                {
                    Interaction y = x0;
                    SampledSpectrum emitted = light.L(y.p(), y.n, y.uv, wiFirst, lambda, time);
                    vertexPart = emitted * (AbsDot(wiFirst, y.n) / pdfPoint);
                }
                else
                {
                    // a light at a position: the intensity toward the first surface (its radiance there over the squared distance)
                    LightSampleContext context = new LightSampleContext(chain[0].surface.intr);
                    pstd.optional<LightLiSample> ls = light.SampleLi(context, new Point2f(0.5f, 0.5f), lambda, false);
                    if (!ls)
                    {
                        return null;
                    }
                    vertexPart = ls.value().L * (DistanceSquared(chain[0].surface.intr.p(), x0.p()) / pdfPoint);
                }
            }
            else if (inMedium)
            {
                SampledSpectrum phaseValue = qs.mi.phase.pSpectral(qs.mi.wo, wiFirst);
                if (!phaseValue)
                {
                    ManifoldStats.Count("light-asm-bsdf");
                    return null;
                }
                vertexPart = qs.beta * phaseValue;
            }
            else
            {
                SampledSpectrum f = qs.bsdf.f(qs.si.wo, wiFirst, TransportMode.Importance) * AbsDot(wiFirst, qs.si.shading.n);
                if (!f)
                {
                    ManifoldStats.Count("light-asm-bsdf");
                    return null;
                }
                vertexPart = qs.beta * f;
            }

            Services rs = NewServices(null, qs.stack, new RNG(Hash(x0.p()), Hash(lens.p())));
            VolumeContext ctx = new VolumeContext();
            ctx.lambda = lambda;
            ctx.time = time;
            ctx.r = new SampledSpectrum(1f);
            SampledSpectrum T = ChainTransmittance(rs, ctx, x0, chain, n, lens, out SampledSpectrum beamR);
            if (!T)
            {
                ManifoldStats.Count("light-asm-blocked");
                return null;
            }
            SampledSpectrum r = beamR;
            if (!lightVertex && s >= 2)
            {
                r *= qs.rProd;
            }
            if (!r)
            {
                return null;
            }
            Film film = camera.GetFilm();
            Float splatScale = (Float)film.FullResolution().x * (Float)film.FullResolution().y / (Float)film.PixelBounds().Area();
            SampledSpectrum lit = vertexPart * specProduct * intensity * T * (geometricTerm * splatScale / r.Average());
            if (chainDispersive)
            {
                lit = KeepHero(lit);
            }
            if (!lit)
            {
                ManifoldStats.Count("light-asm-black");
                return null;
            }

            // The density with which a camera subpath reaches the vertex through the chain
            Float density = pdfDir * ChainProbability(chain, n, pts) * geometricTerm * (inMedium ? 1 : AbsDot(wiFirst, x0.n));
            if (!(density > 0) || float.IsNaN(density) || float.IsInfinity(density))
            {
                ManifoldStats.Count("light-asm-density");
                return null;
            }
            ManifoldLightResult result = new ManifoldLightResult();
            result.L = lit;
            result.density = density;
            result.pRaster = pRaster;
            result.firstSurface = chain[0].surface.intr;
            result.toCamera = arrival;
            result.lens = lens;
            result.wiFirst = wiFirst;
            result.chain = chain;
            result.pts = pts;
            result.n = n;
            result.beamR = beamR;
            ManifoldStats.Count(inMedium ? "light-connected-medium" : "light-connected");
            return result;
        }

        // The vertices of a camera subpath that the manifold reaches from the other side (the camera, delta specular surfaces that it can solve, a
        // vertex that is not delta): `cameraSlot` of the vertex is the density that the walk gave it over the density of the chain
        // (the density of EffectiveCameraDensity), as `manifoldSlot` is for the light subpaths
        public void AssignCameraSlots(Vertex[] path, int count, SampledWavelengths lambda, Camera camera)
        {
            if (manifold == null || !manifoldLightOption || count < 3 || !(camera is PerspectiveCamera))
            {
                return;
            }
            IntegratorManifoldTracer tracer = new IntegratorManifoldTracer(this, lambda);
            Vertex source = path[0];
            for (int index = 2; index < count && index - 1 <= manifold.maxSpecular; ++index)
            {
                Vertex previous = path[index - 1];
                if (previous.type != VertexType.Surface || !previous.delta || previous.bsdf == null)
                {
                    return;
                }
                Vertex x0 = path[index];
                if (x0.delta)
                {
                    continue;
                }
                bool emissive = x0.type == VertexType.Surface && x0.si != null && x0.si.areaLight != null;
                bool x0Medium = x0.type == VertexType.Medium && x0.mi != null && x0.mi.phase != null;
                if (!x0Medium && (x0.type != VertexType.Surface || (x0.bsdf == null && !emissive)))
                {
                    return;
                }
                if (emissive && !ManifoldNee.TakesLight(x0.si.areaLight))
                {
                    return;
                }
                int n = index - 1;
                ManifoldChainVertex[] chain = new ManifoldChainVertex[ManifoldSolver.MaxChainVertices];
                Point3f[] pts = new Point3f[ManifoldSolver.MaxChainVertices + 2];
                pts[0] = x0.p();
                bool valid = true;
                for (int k = 0; k < n && valid; ++k)
                {
                    Vertex v = path[index - 1 - k];
                    ManifoldSurface surface = ManifoldSurface.Create(v.si, v.bsdf, lambda, lambda);
                    valid = ManifoldSolver.ChainVertexInit(surface, out chain[k]);
                    pts[k + 1] = v.p();
                }
                if (!valid)
                {
                    return;
                }
                pts[n + 1] = source.p();
                for (int k = 0; k < n && valid; ++k)
                {
                    Float cosI = Dot(chain[k].v.gn, Normalize(pts[k] - pts[k + 1]));
                    Float cosO = Dot(chain[k].v.gn, Normalize(pts[k + 2] - pts[k + 1]));
                    valid = chain[k].surface.IsMirror() ? cosI * cosO > 0 : cosI * cosO < 0;
                }
                if (!valid)
                {
                    return;
                }
                ManifoldEndpoint ep = new ManifoldEndpoint();
                ep.pos = source.p();
                ep.isDir = false;
                if (!ManifoldSolver.ChainGeometry(tracer, x0.time(), x0.p(), ep, chain, n, out Float geometricTerm))
                {
                    return;
                }
                Ray cameraRay = new Ray(source.p(), Normalize(pts[n] - source.p()), x0.time());
                Float pdfPos;
                Float pdfDir;
                camera.PDF_We(cameraRay, &pdfPos, &pdfDir);
                Float density = pdfDir * ChainProbability(chain, n, pts) * geometricTerm * (x0Medium ? 1 : AbsDot(Normalize(pts[1] - pts[0]), x0.GetInteraction().n));
                if (density > 0 && !float.IsNaN(density) && !float.IsInfinity(density))
                {
                    x0.cameraSlot = (x0.pdfFwd != 0 ? x0.pdfFwd : 1) / density;
                    ManifoldStats.Count("camera-slot-set");
                }
                return;
            }
        }

        // The weight of the light side strategy at a vertex x0 that the light subpath reached through delta vertices from the light, as well as the camera
        // through the chain: the paths that the vertex has are the three of the manifold, the camera subpath with the connection through the chain to the
        // light (A), the light subpath with the connection through the chain to the camera (B) and the camera subpath that the scattering at x0 takes through
        // the chain to the light (U). With the densities of the chains in whole, a = Ec p_l, b = E_L p_l, u = Ec Ed:  the weight of B is b / (a + b + u).
        // `y` is u / a, the density Ed that the scattering at x0 has for the point of the light over the density that the sampling of the light has for it.
        public bool ManifoldLightPairRatio(Vertex[] lightVertices, int s, Point3f cameraSide, SampledWavelengths lambda, out Float y)
        {
            y = 0;
            Vertex x0 = lightVertices[s - 1];
            Vertex source = lightVertices[0];
            bool x0InMedium = x0.type == VertexType.Medium && x0.mi != null && x0.mi.phase != null;
            if (manifold == null || s < 3 || (!x0InMedium && (x0.type != VertexType.Surface || x0.bsdf == null)) || x0.delta || source.type != VertexType.Light || source.ei == null ||
                source.ei.light == null)
            {
                return false;
            }
            LightType lightType = source.ei.light.Type();
            if (lightType == LightType.DeltaPosition || lightType == LightType.DeltaDirection)
            {
                // The scattering function cannot find a light of a delta: the unidirectional strategy does not exist (the ratio is 0)
                y = 0;
                return true;
            }
            if (lightType == LightType.Infinite)
            {
                // the light at infinity: the camera path that scatters at x0 through the same delta surfaces leaves the scene toward it
                if (s - 2 > manifold.maxSpecular || s - 2 > ManifoldSolver.MaxChainVertices)
                {
                    return false;
                }
                List<SurfaceInteraction> walkIntr = new List<SurfaceInteraction>();
                List<BSDF> walkBsdf = new List<BSDF>();
                for (int k = 0; k < s - 2; ++k)
                {
                    Vertex v = lightVertices[s - 2 - k];
                    if (v.type != VertexType.Surface || !v.delta || v.bsdf == null)
                    {
                        return false;
                    }
                    walkIntr.Add(v.si);
                    walkBsdf.Add(v.bsdf);
                }
                Vector3f towardLightInfinite = Normalize(source.p() - lightVertices[1].p());
                Vector3f woCameraInfinite = Normalize(cameraSide - x0.p());
                Vector3f wiFirstInfinite = Normalize(lightVertices[s - 2].p() - x0.p());
                Float originPdfInfinite = x0InMedium ? x0.mi.phase.PDF(woCameraInfinite, wiFirstInfinite) : x0.bsdf.PDF(woCameraInfinite, wiFirstInfinite);
                if (!ManifoldPairDensitiesInfinite(x0.GetInteraction(), originPdfInfinite, walkIntr, walkBsdf, towardLightInfinite, source.ei.light, lambda,
                                                   out Float scatterInfinite, out Float lightInfinite))
                {
                    return false;
                }
                y = scatterInfinite / lightInfinite;
                return true;
            }
            if (lightType != LightType.Area)
            {
                return false;
            }
            int n = s - 2;
            if (n > manifold.maxSpecular || n > ManifoldSolver.MaxChainVertices)
            {
                return false;
            }
            ManifoldChainVertex[] chain = new ManifoldChainVertex[ManifoldSolver.MaxChainVertices];
            Point3f[] pts = new Point3f[ManifoldSolver.MaxChainVertices + 2];
            pts[0] = x0.p();
            for (int k = 0; k < n; ++k)
            {
                Vertex v = lightVertices[s - 2 - k];
                if (v.type != VertexType.Surface || !v.delta || v.bsdf == null)
                {
                    return false;
                }
                ManifoldSurface surface = ManifoldSurface.Create(v.si, v.bsdf, lambda, lambda);
                if (!ManifoldSolver.ChainVertexInit(surface, out chain[k]))
                {
                    return false;
                }
                pts[k + 1] = v.p();
            }
            Interaction yInteraction = source.GetInteraction();
            pts[n + 1] = source.p();
            ManifoldEndpoint ep = new ManifoldEndpoint();
            ep.pos = source.p();
            ep.isDir = false;
            IntegratorManifoldTracer tracer = new IntegratorManifoldTracer(this, lambda);
            if (!ManifoldSolver.ChainGeometry(tracer, x0.time(), x0.p(), ep, chain, n, out Float geometricTerm))
            {
                return false;
            }
            Vector3f woCamera = Normalize(cameraSide - x0.p());
            Vector3f wiFirst = Normalize(pts[1] - pts[0]);
            Float originPdf = x0InMedium ? x0.mi.phase.PDF(woCamera, wiFirst) : x0.bsdf.PDF(woCamera, wiFirst);
            Vector3f towardLight = Normalize(source.p() - pts[n]);
            Float scatterDensity = originPdf * ChainProbability(chain, n, pts) * geometricTerm * AbsDot(towardLight, yInteraction.n);
            LightSampleContext context = x0InMedium ? new LightSampleContext(x0.GetInteraction()) : new LightSampleContext(x0.si);
            Vector3f straight = Normalize(source.p() - x0.p());
            Float lightDensity = pointLightSampler.PMF(context, source.ei.light) * source.ei.light.PDF_Li(context, straight, allowIncompletePdf) *
                                 AbsDot(straight, yInteraction.n) / DistanceSquared(x0.p(), source.p());
            if (!(scatterDensity > 0) || !(lightDensity > 0) || float.IsNaN(scatterDensity) || float.IsNaN(lightDensity))
            {
                return false;
            }
            y = scatterDensity / lightDensity;
            return true;
        }
    }
}
