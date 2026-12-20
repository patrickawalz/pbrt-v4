// (not in pbrt-v4) cpu/volumepathsupport_smspartition.cs
//
// The prior of the seeds of specular manifold sampling (Hong et al., SIGGRAPH Asia 2025, section 4.1; smspartition.cs): for each block of B x B pixels and
// each pair of an object and a light, the tiles of the sample space of the object where the manifold walks from the shading points of the block to points of the
// light found a solution. The walks are unrestricted, from the seeds of the uniform density, with a random number generator of their own seeded by the block, so
// the prior does not depend on the samples that use it (the estimate is unbiased for any prior: the density of the seeds mixes it with the uniform one).
//   "integer smstiles"       N, the tiles of the sample space on each side (1: no partition; the paper uses 16)
//   "float smsprior"         alpha of equation 7, the weight of the prior in the density of the seeds (0.8)
//   "integer smspriorblock"  B, the side of the block of pixels (16)
//   "integer smspriorwalks"  the walks of a block for each pair of an object and a light (128)

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;

namespace pbrt
{
    using static pbrt;

    public abstract unsafe partial class VolumePathSupport
    {
        int smsPriorBlock = 16;
        int smsPriorWalks = 128;
        readonly ConcurrentDictionary<(int, int, CasterKey, Light), Lazy<SmsTileSet>> smsPriors = new ConcurrentDictionary<(int, int, CasterKey, Light), Lazy<SmsTileSet>>();

        protected void ParseSmsPartition(ParameterDictionary parameters, FileLoc loc)
        {
            int tiles = Math.Max(1, parameters.GetOneInt("smstiles", 1));
            Float alpha = parameters.GetOneFloat("smsprior", 0.8f);
            smsPriorBlock = Math.Max(1, parameters.GetOneInt("smspriorblock", 16));
            smsPriorWalks = Math.Max(1, parameters.GetOneInt("smspriorwalks", 128));
            if (tiles <= 1 || manifold == null || manifold.sms == null)
            {
                return;
            }
            if (manifold.sms.batch > 1)
            {
                ErrorExit(loc, "\"smstiles\" partitions the sample space of the series of Bernoulli trials: it does not go with \"smsbatch\" > 1.");
            }
            if (!(alpha >= 0 && alpha < 1))
            {
                ErrorExit(loc, "\"smsprior\" must be in [0, 1).");
            }
            manifold.sms.tiles = tiles;
            manifold.sms.priorAlpha = alpha;
            manifold.sms.priorProvider = SmsPriorOf;
        }

        // The tiles of the prior of the object and the light for the block of the pixel that the thread renders
        SmsTileSet SmsPriorOf(CasterKey key, Light light)
        {
            Point2i pixel = ImageTileIntegrator.CurrentPixel;
            int bx = (int)Math.Floor((double)pixel.x / smsPriorBlock);
            int by = (int)Math.Floor((double)pixel.y / smsPriorBlock);
            return smsPriors.GetOrAdd((bx, by, key, light), (k) => new Lazy<SmsTileSet>(() => BuildSmsPrior(bx, by, key, light))).Value;
        }

        SmsTileSet BuildSmsPrior(int bx, int by, CasterKey key, Light light)
        {
            SpecularManifoldSampler sampler = manifold.sms;
            SmsTileSet prior = new SmsTileSet(sampler.tiles);
            int keyIndex = sampler.IndexOf(key);
            int lightIndex = lights.IndexOf(light);
            RNG rng = new RNG((ulong)(uint)bx * 73856093UL ^ (ulong)(uint)by * 19349663UL ^ (ulong)(keyIndex + 1) * 83492791UL, (ulong)(lightIndex + 1));
            SampledWavelengths lambda = SampledWavelengths.SampleVisible(0.5f);
            IntegratorManifoldTracer tracer = new IntegratorManifoldTracer(this, lambda);
            Bounds2i pixelBounds = camera.GetFilm().PixelBounds();
            ManifoldSolver.trustRegion = null;
            for (int walk = 0; walk < smsPriorWalks; ++walk)
            {
                // A shading point: the first surface of a camera ray through a pixel of the block that does not bend the light
                int px = bx * smsPriorBlock + Math.Min((int)(rng.Uniform<Float>() * smsPriorBlock), smsPriorBlock - 1);
                int py = by * smsPriorBlock + Math.Min((int)(rng.Uniform<Float>() * smsPriorBlock), smsPriorBlock - 1);
                if (px < pixelBounds.pMin.x || py < pixelBounds.pMin.y || px >= pixelBounds.pMax.x || py >= pixelBounds.pMax.y)
                {
                    continue;
                }
                CameraSample cameraSample = new CameraSample();
                cameraSample.pFilm = new Point2f(px + rng.Uniform<Float>(), py + rng.Uniform<Float>());
                cameraSample.time = rng.Uniform<Float>();
                cameraSample.pLens = new Point2f(rng.Uniform<Float>(), rng.Uniform<Float>());
                cameraSample.filterWeight = 1;
                pstd.optional<CameraRay> cameraRay = camera.GenerateRay(cameraSample, ref lambda);
                if (!cameraRay || !tracer.Trace(cameraRay.value().ray, Infinity, out SurfaceInteraction shading, out BSDF shadingBsdf) ||
                    !IsNonSpecular(shadingBsdf.Flags()))
                {
                    continue;
                }
                // A point of the light
                LightSampleContext lightContext = new LightSampleContext(shading);
                pstd.optional<LightLiSample> ls = light.SampleLi(lightContext, new Point2f(rng.Uniform<Float>(), rng.Uniform<Float>()), lambda, false);
                if (!ls || ls.value().pdf == 0)
                {
                    continue;
                }
                ManifoldEndpoint ep = new ManifoldEndpoint();
                ep.light = light;
                if (light.Type() == LightType.DeltaDirection || light.Type() == LightType.Infinite)
                {
                    ep.isDir = true;
                    ep.dir = Normalize(ls.value().wi);
                    ep.pos = new Point3f(0, 0, 0);
                }
                else
                {
                    ep.pos = ls.value().pLight.p();
                    ep.dir = new Vector3f(0, 0, 0);
                }
                // An unrestricted walk from a seed of the uniform density, from the shading point to the point of the light
                SmsSeedFrame frame = sampler.FrameOf(shading.p(), key);
                Vector3f direction = frame.Direction(rng.Uniform<Float>(), rng.Uniform<Float>());
                Ray seedRay = new Ray(ManifoldSolver.RayOrigin(shading, direction), direction, shading.time);
                if (!tracer.Trace(seedRay, Infinity, out SurfaceInteraction seedIntr, out BSDF seedBsdf) || !key.Matches(seedIntr))
                {
                    continue;
                }
                ManifoldSurface caster = ManifoldSurface.Create(seedIntr, seedBsdf, lambda, lambda);
                if (caster == null)
                {
                    continue;
                }
                ManifoldVertex seed = ManifoldSolver.InitVertex(seedIntr, caster.etaVertex);
                if (ManifoldSolver.SolveSingleVertex(tracer, shading, shading.time, ep, caster, caster.etaVertex, manifold.maxIterations, true, seed,
                                                     out ManifoldVertex vtx, out SurfaceInteraction finalIntr, out BSDF finalBsdf, out Float g, out Float det1,
                                                     out Float det2) &&
                    sampler.TileOf(shading.p(), key, vtx.p, out int tx, out int ty))
                {
                    prior.Add(tx, ty);
                }
            }
            ManifoldStats.Count("sms-prior-blocks");
            return prior;
        }
    }
}
