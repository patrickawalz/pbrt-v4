// (not in pbrt-v4) cpu/volumepathsupport_smsrestir.cs
//
// Spatiotemporal resampling of the caustic paths of specular manifold sampling: Hong, Duan, Wang, Yuksel, Zeltner and Lin, "Sample Space Partitioning and
// Spatiotemporal Resampling for Specular Manifold Sampling" (SIGGRAPH Asia 2025), section 5: generalized resampled importance sampling (GRIS, Lin et al. 2022)
// with the manifold shift mapping and the generalized pairwise MIS.
//
//   "bool smsrestir"          the caustic paths of one specular vertex at the first visible surface of each pixel are resampled (false)
//   "integer smsrestirshift"  the cap of the Newton iterations of a shift walk (5)
//   "integer smsrestircap"    the cap of the confidence weight of a reservoir (20, as the paper)
//   "integer smsrestirradius" the radius in pixels of the spatial neighbour (30, as the paper)
//
// The domain of a pixel is the caustic paths x^ = [x*, x_n] from the shading point x_1 of the pixel (the first surface that does not bend the light, seen by
// the camera) through one specular vertex x* (an admissible solution of the object that the path chooses) to a point x_n of a light. The integrand is equation
// 13: f(x^) = rho(x_1) G Tr Le, and the paths are sampled by specular manifold sampling alone (the weights of the strategies that scatter from x_1 into the
// chain and hit the light are zero at x_1: the paper defines the domain as the paths that the sampler can sample, with no MIS with the scattering function).
// A candidate is drawn by the walk of the sampler (the partitioned seeds of smspartition.cs where "smstiles" says), its unbiased contribution weight is
//     W = K / (p(object) p(mode) P(C) p(x_n)),
// with K the number of trials of the series of Bernoulli trials (the estimate of 1 / P_conditional), and the reservoir (x^, W, c) of GRIS carries it. The shift
// mapping from the domain of a pixel to that of another keeps x_n and runs a manifold walk from x* (at most "smsrestirshift" iterations) that ends on a solution
// of the other shading point; its Jacobian determinant is 1, and it is verified by the walk back (invertibility). The MIS weights are the generalized pairwise
// ones with the confidence weights; four walks are made for each neighbour.
//
// The objects of the candidate are chosen with the density of section 4.2 (the objects with a prior of the light first), the mode (the refraction and the
// reflection of a dielectric object are two sets of paths) with probability 1/2 each.
// Where this module is on, the connections of one vertex from the first surface (SampleLdSpecular) and the paths that its scattering function takes through
// one vertex to a light (the weight of ManifoldHitWeight) are left to it. The chains of two or more vertices are the estimate that they were.
// It is for scenes without participating media, and it does not combine with "smsbatch" > 1.

using System;
using System.Collections.Generic;
using System.Threading;

namespace pbrt
{
    using static pbrt;

    // A path of the domain of a pixel, as the shift mapping carries it: the object, the mode, the point of the light with its endpoint, and the solved vertex
    public struct SmsRestirSample
    {
        public int objectIndex;
        public bool reflect;
        public int lightIndex;
        public LightLiSample lightSample;
        public ManifoldEndpoint endpoint;
        public Point3f vertex;
    }

    // The reservoir of GRIS: the sample, its unbiased contribution weight, the confidence weight and the contribution of the sample in the domain that holds it
    public struct SmsReservoir
    {
        public bool valid;
        public SmsRestirSample sample;
        public Float W;
        public Float confidence;
        public SampledSpectrum value;
        public Float target;
    }

    // What the domain of a pixel is: the first visible surface, the wavelengths of the sample of the pass
    public sealed class SmsRestirPixel
    {
        public SurfaceInteraction x1;
        public SampledWavelengths lambda;
        public Float time;
    }

    public abstract unsafe partial class VolumePathSupport
    {
        bool smsRestir;
        int smsRestirShift = 5;
        Float smsRestirCap = 20;
        int smsRestirRadius = 30;
        Bounds2i smsRestirBounds;
        int smsRestirWidth, smsRestirHeight;
        SmsRestirPixel[] smsPixels, smsPixelsPrevious;
        SmsReservoir[] smsFinal, smsFinalPrevious, smsTemporal;
        SampledSpectrum[] smsRadiance;
        bool[] smsRadianceValid;
        long smsWalks;
        // (MAGI_RESTIR_STAGES: 0 the candidates alone, 1 with the temporal stage, 2 with both)
        static readonly int smsRestirStages = int.Parse(Environment.GetEnvironmentVariable("MAGI_RESTIR_STAGES") ?? "2");

        protected void ParseSmsRestir(ParameterDictionary parameters, FileLoc loc)
        {
            smsRestir = parameters.GetOneBool("smsrestir", false);
            smsRestirShift = Math.Max(1, parameters.GetOneInt("smsrestirshift", 5));
            smsRestirCap = Math.Max(1f, parameters.GetOneFloat("smsrestircap", 20f));
            smsRestirRadius = Math.Max(1, parameters.GetOneInt("smsrestirradius", 30));
            ParseSmsRestirSpmis(parameters, loc);
            if (!smsRestir)
            {
                return;
            }
            if (manifold == null || manifold.sms == null)
            {
                ErrorExit(loc, "\"smsrestir\" resamples the paths of specular manifold sampling: it needs \"sms\".");
            }
            if (manifold.sms.batch > 1)
            {
                ErrorExit(loc, "\"smsrestir\" does not go with \"smsbatch\" > 1.");
            }
        }

        // (the connections and the hits of the first surface that the module takes over)
        protected bool SmsRestirTakes(Interaction x0, int pathDepth)
        {
            return smsRestir && pathDepth == 1 && x0 is SurfaceInteraction;
        }

        protected override SampledSpectrum ExtraRadiance(Point2i pPixel)
        {
            if (!smsRestir || smsRadiance == null)
            {
                return new SampledSpectrum(0f);
            }
            int index = (pPixel.y - smsRestirBounds.pMin.y) * smsRestirWidth + (pPixel.x - smsRestirBounds.pMin.x);
            return smsRadianceValid[index] ? smsRadiance[index] : new SampledSpectrum(0f);
        }

        protected override void PreparePass(int pass)
        {
            base.PreparePass(pass);
            if (!smsRestir)
            {
                return;
            }
            Bounds2i bounds = camera.GetFilm().PixelBounds();
            int count = (bounds.pMax.x - bounds.pMin.x) * (bounds.pMax.y - bounds.pMin.y);
            if (smsPixels == null)
            {
                smsRestirBounds = bounds;
                smsRestirWidth = bounds.pMax.x - bounds.pMin.x;
                smsRestirHeight = bounds.pMax.y - bounds.pMin.y;
                smsPixels = new SmsRestirPixel[count];
                smsPixelsPrevious = new SmsRestirPixel[count];
                smsFinal = new SmsReservoir[count];
                smsFinalPrevious = new SmsReservoir[count];
                smsTemporal = new SmsReservoir[count];
                smsRadiance = new SampledSpectrum[count];
                smsRadianceValid = new bool[count];
            }
            // (the reservoirs and the shading points of the pass before are the temporal neighbours)
            SmsRestirPixel[] pixelsSwap = smsPixelsPrevious;
            smsPixelsPrevious = smsPixels;
            smsPixels = pixelsSwap;
            SmsReservoir[] finalSwap = smsFinalPrevious;
            smsFinalPrevious = smsFinal;
            smsFinal = finalSwap;
            SmsReservoir[] candidates = smsFinal;

            // The candidates: the shading point of each pixel (of the sample that the pixel takes in this pass) and a path of the sampler
            ParallelFor2D(bounds, (Bounds2i tileBounds) =>
            {
                Sampler sampler = samplerPrototype.Clone();
                foreach (Point2i pPixel in tileBounds)
                {
                    int index = PixelIndex(pPixel);
                    SetCurrentPixel(pPixel);
                    smsPixels[index] = null;
                    candidates[index] = default;
                    sampler.StartPixelSample(pPixel, pass);
                    SmsRestirPixel shading = FirstVisibleSurface(pPixel, sampler);
                    smsPixels[index] = shading;
                    if (shading == null)
                    {
                        continue;
                    }
                    RNG rng = new RNG((ulong)(index + 1) * 2654435761UL ^ (ulong)pass * 97531UL, (ulong)Options.seed + 7UL);
                    candidates[index] = DrawCandidate(shading, rng);
                }
            });

            // The temporal resampling: the reservoir of the pixel in the pass before is the neighbour
            ParallelFor2D(bounds, (Bounds2i tileBounds) =>
            {
                foreach (Point2i pPixel in tileBounds)
                {
                    int index = PixelIndex(pPixel);
                    SetCurrentPixel(pPixel);
                    SmsRestirPixel shading = smsPixels[index];
                    if (shading == null)
                    {
                        smsTemporal[index] = default;
                        continue;
                    }
                    RNG rng = new RNG((ulong)(index + 1) * 40503UL ^ (ulong)pass * 69069UL, (ulong)Options.seed + 11UL);
                    smsTemporal[index] = smsRestirStages >= 1 && pass > 0 && smsPixelsPrevious[index] != null
                        ? Resample(shading, candidates[index], smsPixelsPrevious[index], smsFinalPrevious[index], rng)
                        : candidates[index];
                }
            });

            // The spatial resampling: one random neighbour of the pass, with its reservoir of the temporal stage; the result is what shades and what the next
            // pass takes as its temporal neighbour
            SmsReservoir[] spatial = new SmsReservoir[count];
            if (smsRestirSpmis && smsRestirStages >= 2)
            {
                SpmisSpatialPass(bounds, count, pass, spatial);
            }
            else
            ParallelFor2D(bounds, (Bounds2i tileBounds) =>
            {
                foreach (Point2i pPixel in tileBounds)
                {
                    int index = PixelIndex(pPixel);
                    SetCurrentPixel(pPixel);
                    SmsRestirPixel shading = smsPixels[index];
                    if (shading == null)
                    {
                        spatial[index] = default;
                        continue;
                    }
                    RNG rng = new RNG((ulong)(index + 1) * 362437UL ^ (ulong)pass * 1664525UL, (ulong)Options.seed + 13UL);
                    Float angle = 2 * Pi * rng.Uniform<Float>();
                    Float radius = smsRestirRadius * std.sqrt(rng.Uniform<Float>());
                    int nx = pPixel.x + (int)Math.Round(radius * std.cos(angle));
                    int ny = pPixel.y + (int)Math.Round(radius * std.sin(angle));
                    if (smsRestirStages < 2 || (nx == pPixel.x && ny == pPixel.y) || nx < bounds.pMin.x || ny < bounds.pMin.y || nx >= bounds.pMax.x || ny >= bounds.pMax.y)
                    {
                        spatial[index] = smsTemporal[index];
                        continue;
                    }
                    int neighbour = PixelIndex(new Point2i(nx, ny));
                    spatial[index] = smsPixels[neighbour] != null
                        ? Resample(shading, smsTemporal[index], smsPixels[neighbour], smsTemporal[neighbour], rng)
                        : smsTemporal[index];
                }
            });
            for (int i = 0; i < count; ++i)
            {
                smsFinal[i] = spatial[i];
                smsRadianceValid[i] = spatial[i].valid && spatial[i].W > 0;
                if (smsRadianceValid[i])
                {
                    smsRadiance[i] = spatial[i].value * spatial[i].W;
                }
            }
        }

        int PixelIndex(Point2i p)
        {
            return (p.y - smsRestirBounds.pMin.y) * smsRestirWidth + (p.x - smsRestirBounds.pMin.x);
        }

        // The first surface that the camera ray of the sample meets and that does not bend the light, with the wavelengths of the sample (the same numbers that
        // the pixel sample takes: the independent sampler gives them again)
        SmsRestirPixel FirstVisibleSurface(Point2i pPixel, Sampler sampler)
        {
            Float lu = sampler.Get1D();
            if (Options.disableWavelengthJitter)
            {
                lu = 0.5f;
            }
            SampledWavelengths lambda = camera.GetFilm().SampleWavelengths(lu);
            CameraSample cameraSample;
            if (camera.HasDiffraction())
            {
                return null;
            }
            cameraSample = GetCameraSample(sampler, pPixel, camera.GetFilm().GetFilter());
            pstd.optional<CameraRayDifferential> cameraRay = camera.GenerateRayDifferential(cameraSample, ref lambda);
            if (!cameraRay)
            {
                return null;
            }
            IntegratorManifoldTracer tracer = new IntegratorManifoldTracer(this, lambda);
            if (!tracer.Trace(new Ray(cameraRay.value().ray), Infinity, out SurfaceInteraction intr, out BSDF bsdf) || !IsNonSpecular(bsdf.Flags()))
            {
                return null;
            }
            SmsRestirPixel pixel = new SmsRestirPixel();
            pixel.x1 = intr;
            pixel.lambda = tracer.PathWavelengths();
            pixel.time = intr.time;
            return pixel;
        }

        // The scattering function of the shading point of the pixel
        BSDF PixelBsdf(SmsRestirPixel pixel, ref SampledWavelengths lambda)
        {
            return pixel.x1.GetBSDF(pixel.x1.wo, ref lambda, new ScratchBuffer());
        }

        // The contribution f(x^) of a path to the pixel (the connection of AssembleThroughSpecular for the density 1 of the light, no MIS)
        SampledSpectrum EvaluateCaustic(SmsRestirPixel pixel, in SmsRestirSample path, ManifoldVertex vertex, SurfaceInteraction intr, BSDF bsdf, ManifoldSurface caster,
                                        Float g, Light light)
        {
            VolumeContext ctx = new VolumeContext();
            ctx.lambda = pixel.lambda;
            ctx.time = pixel.time;
            ctx.r = new SampledSpectrum(1f);
            ctx.manifoldBalance = true;
            ctx.smsActive = false;
            SampledWavelengths lambdaWork = pixel.lambda;
            BSDF bsdfAtPixel = PixelBsdf(pixel, ref lambdaWork);
            ManifoldChainVertex[] chain = new ManifoldChainVertex[1];
            chain[0].v = vertex;
            chain[0].etaVertex = caster.etaVertex;
            chain[0].dispersive = caster.dispersive;
            chain[0].surface = caster.At(intr, bsdf);
            Services rs = NewServices(null, default, new RNG(Hash(pixel.x1.p()), Hash(vertex.p)));
            return AssembleThroughSpecular(rs, ctx, pixel.x1, bsdfAtPixel, null, light, 1, path.lightSample, path.endpoint, chain, 1, g, true);
        }

        // The area density of the sample of the light that SampleLdSpecular takes
        Float LightSampleDensity(Light light, Float pmf, LightLiSample ls, Point3f x0p)
        {
            if (light.Type() == LightType.Area)
            {
                return pmf * ls.pdf * AbsDot(ls.wi, ls.pLight.n) / DistanceSquared(x0p, ls.pLight.p());
            }
            return pmf * ls.pdf;
        }

        // A candidate path of the pixel: the walk of the sampler from a seed of its density, with the unbiased contribution weight of the series of trials
        SmsReservoir DrawCandidate(SmsRestirPixel pixel, RNG rng)
        {
            // (a draw that found no path is still one draw: the reservoir is empty with the confidence 1)
            SmsReservoir none = default;
            none.confidence = 1;
            SpecularManifoldSampler sampler = manifold.sms;
            if (sampler.casterCount == 0)
            {
                return none;
            }
            SurfaceInteraction x0 = pixel.x1;
            SampledWavelengths lambda = pixel.lambda;
            pstd.optional<SampledLight> chosen = specularLightSampler.Sample(rng.Uniform<Float>());
            if (!chosen || !ManifoldNee.TakesLight(chosen.value().light))
            {
                return none;
            }
            Light light = chosen.value().light;
            LightSampleContext lightContext = new LightSampleContext(x0);
            Point2f u = new Point2f(rng.Uniform<Float>(), rng.Uniform<Float>());
            LightLiSample ls;
            if (light.Type() == LightType.Area)
            {
                if (!SampleSpecularLightPoint(light, x0, u, lambda, out ls))
                {
                    return none;
                }
            }
            else
            {
                pstd.optional<LightLiSample> sampled = light.SampleLi(lightContext, u, lambda, false);
                if (sampled)
                {
                    ls = sampled.value();
                }
                else if (!SpecularPositionSample(light, x0, out ls))
                {
                    return none;
                }
            }
            if (!(ls.pdf > 0))
            {
                return none;
            }
            ManifoldEndpoint ep = new ManifoldEndpoint();
            ep.light = light;
            bool toInfinity = light.Type() == LightType.DeltaDirection || light.Type() == LightType.Infinite;
            ep.isDir = toInfinity;
            if (toInfinity)
            {
                ep.dir = Normalize(ls.wi);
                ep.pos = new Point3f(0, 0, 0);
            }
            else
            {
                ep.pos = ls.pLight.p();
                ep.dir = new Vector3f(0, 0, 0);
            }
            Float pLight = LightSampleDensity(light, chosen.value().p, ls, x0.p());
            if (!(pLight > 0))
            {
                return none;
            }
            bool reflect = rng.Uniform<Float>() < 0.5f;
            // (the generator is copied into the services where the draws of the candidate that its own uses are done: the two streams must not repeat each other)
            Services rs = NewServices(null, default, rng);
            int index = sampler.ChooseObject(rs, light);
            Float chooser = sampler.ObjectProbability(index, light);
            IntegratorManifoldTracer tracer = new IntegratorManifoldTracer(this, lambda);
            if (!sampler.WalkObject(tracer, x0, ep, index, reflect, lambda, manifold.maxIterations, rs, out ManifoldSurface caster, out ManifoldVertex vertex,
                                    out SurfaceInteraction finalIntr, out BSDF finalBsdf, out Float g, out Float det1, out Float det2))
            {
                return none;
            }
            Float mass = SpecularManifoldSampler.LastMass;
            Float trials = sampler.CountTrials(tracer, x0, ep, caster, new Point3f[] { vertex.p }, 1, manifold.maxIterations, rs, 1, true);
            SmsRestirSample path = new SmsRestirSample();
            path.objectIndex = index;
            path.reflect = reflect;
            path.lightIndex = lights.IndexOf(light);
            path.lightSample = ls;
            path.endpoint = ep;
            path.vertex = vertex.p;
            SampledSpectrum value = EvaluateCaustic(pixel, path, vertex, finalIntr, finalBsdf, caster, g, light);
            SmsReservoir reservoir = default;
            reservoir.valid = true;
            reservoir.sample = path;
            reservoir.value = value;
            reservoir.target = value.Average();
            // (the probability of the object, of the mode, of the solution's conditional sample space and of the point of the light)
            reservoir.W = trials / (chooser * 0.5f * mass * pLight);
            reservoir.confidence = 1;
            if (!(reservoir.target > 0) || std.isnan(reservoir.W) || std.isinf(reservoir.W))
            {
                reservoir.valid = false;
            }
            return reservoir;
        }

        // The shift mapping T of a path of one domain into the domain of the pixel: the walk from its vertex at the shading point of the pixel, at most
        // "smsrestirshift" iterations, to a solution that keeps the object, the mode and the point of the light. False where it does not end on one.
        bool Shift(in SmsRestirSample path, SmsRestirPixel pixel, out SmsRestirSample shifted, out SampledSpectrum value)
        {
            shifted = path;
            value = new SampledSpectrum(0f);
            SpecularManifoldSampler sampler = manifold.sms;
            SurfaceInteraction x0 = pixel.x1;
            SampledWavelengths lambda = pixel.lambda;
            IntegratorManifoldTracer tracer = new IntegratorManifoldTracer(this, lambda);
            Vector3f toVertex = path.vertex - x0.p();
            Float distance = Length(toVertex);
            if (!(distance > 0))
            {
                return false;
            }
            Vector3f direction = toVertex / distance;
            CasterKey key = sampler.KeyAt(path.objectIndex);
            Ray seedRay = new Ray(ManifoldSolver.RayOrigin(x0, direction), direction, x0.time);
            if (!tracer.Trace(seedRay, Infinity, out SurfaceInteraction seedIntr, out BSDF seedBsdf) || !key.Matches(seedIntr))
            {
                return false;
            }
            ManifoldSurface caster = ManifoldSurface.Create(seedIntr, seedBsdf, lambda, lambda);
            if (caster == null || (path.reflect && caster.dielectric == null))
            {
                return false;
            }
            if (path.reflect)
            {
                caster = caster.Reflecting();
            }
            ManifoldVertex seed = ManifoldSolver.InitVertex(seedIntr, caster.etaVertex);
            ManifoldSolver.trustRegion = null;
            Interlocked.Increment(ref smsWalks);
            if (!ManifoldSolver.SolveSingleVertex(tracer, x0, x0.time, path.endpoint, caster, caster.etaVertex, smsRestirShift, true, seed, out ManifoldVertex vertex,
                                                  out SurfaceInteraction finalIntr, out BSDF finalBsdf, out Float g, out Float det1, out Float det2))
            {
                return false;
            }
            shifted.vertex = vertex.p;
            value = EvaluateCaustic(pixel, shifted, vertex, finalIntr, finalBsdf, caster, g, lights[path.lightIndex]);
            return true;
        }

        // The shift into the domain of `pixel` and back: the shifted path and its contribution there, where the walk back ends on the original solution
        bool ShiftChecked(in SmsRestirSample path, SmsRestirPixel from, SmsRestirPixel pixel, out SmsRestirSample shifted, out SampledSpectrum value)
        {
            if (!Shift(path, pixel, out shifted, out value))
            {
                return false;
            }
            if (!Shift(shifted, from, out SmsRestirSample back, out SampledSpectrum backValue))
            {
                return false;
            }
            Float slack = Math.Max(ManifoldSolver.LastSolveSlack, 0);
            return manifold.sms.SameSolution(from.x1, path.vertex, slack, back.vertex);
        }

        // GRIS with the generalized pairwise MIS of the canonical reservoir (domain `pixel`) and one neighbour (domain `neighbourPixel`)
        SmsReservoir Resample(SmsRestirPixel pixel, in SmsReservoir canonical, SmsRestirPixel neighbourPixel, in SmsReservoir neighbour, RNG rng)
        {
            Float weightNeighbour = 0;
            SmsReservoir shiftedNeighbour = default;
            if (neighbour.valid && neighbour.W > 0 && ShiftChecked(neighbour.sample, neighbourPixel, pixel, out SmsRestirSample neighbourSample, out SampledSpectrum neighbourValue))
            {
                Float targetHere = neighbourValue.Average();
                if (targetHere > 0)
                {
                    // m_i(Y_i) = c_i p_i(X_i) / (c_i p_i(X_i) + c_c p_c(Y_i)), the one neighbour
                    Float own = neighbour.confidence * neighbour.target;
                    Float canonicalSide = canonical.confidence * targetHere;
                    Float m = own / (own + canonicalSide);
                    weightNeighbour = m * targetHere * neighbour.W;
                    shiftedNeighbour.valid = true;
                    shiftedNeighbour.sample = neighbourSample;
                    shiftedNeighbour.value = neighbourValue;
                    shiftedNeighbour.target = targetHere;
                }
            }
            Float weightCanonical = 0;
            if (canonical.valid && canonical.W > 0)
            {
                // m_c(Y_c) = 1 - c_i p_i(T^-1(Y_c)) / (c_i p_i(T^-1(Y_c)) + c_c p_c(Y_c))
                Float neighbourTarget = 0;
                // (the technique of the neighbour makes the path with its target whether or not its reservoir of the pass is empty: the weights of the two
                // techniques of a path must add to 1 over the outcomes of the neighbour's reservoir)
                if (ShiftChecked(canonical.sample, pixel, neighbourPixel, out SmsRestirSample inNeighbour, out SampledSpectrum inNeighbourValue))
                {
                    neighbourTarget = inNeighbourValue.Average();
                }
                Float otherSide = neighbour.confidence * neighbourTarget;
                Float ownSide = canonical.confidence * canonical.target;
                Float m = 1 - otherSide / (otherSide + ownSide);
                weightCanonical = m * canonical.target * canonical.W;
            }
            Float total = weightNeighbour + weightCanonical;
            SmsReservoir result = default;
            result.confidence = Math.Min(canonical.confidence + neighbour.confidence, smsRestirCap);
            if (!(total > 0))
            {
                return result;
            }
            if (weightCanonical <= 0 || (weightNeighbour > 0 && rng.Uniform<Float>() * total < weightNeighbour))
            {
                result = shiftedNeighbour;
            }
            else
            {
                result = canonical;
            }
            result.W = total / result.target;
            result.confidence = Math.Min(canonical.confidence + neighbour.confidence, smsRestirCap);
            result.valid = true;
            return result;
        }
    }
}
