// (not in pbrt-v4) cpu/specularmanifoldsampling_partition.cs
//
// The sample space partitioning of specular manifold sampling (smspartition.cs) in the sampler: the seeds of the walks, the trust region of each, the
// conditional seeds of the Bernoulli trials and the probability mass P(C(u*)) of the conditional sample space that the estimate carries.

using System;
using System.Collections.Generic;

namespace pbrt
{
    using static pbrt;

    public sealed partial class SpecularManifoldSampler
    {
        // N, the tiles of the sample space on each side (1: the method without a partition)
        public int tiles = 1;
        // alpha of equation 7: the weight of the density of the prior tiles in the density of the seeds
        public Float priorAlpha = 0.8f;
        // The tiles of the prior of an object for a light (null where there is none), for the block of pixels of the thread
        public Func<CasterKey, Light, SmsTileSet> priorProvider;
        // The probability mass of the conditional sample space of the solution that the last walk of the thread found (1 without a partition)
        [ThreadStatic] public static Float LastMass;

        public bool Partitioned
        {
            get
            {
                return tiles > 1;
            }
        }

        public SmsTileSet CurrentPrior(CasterKey key, Light light)
        {
            if (tiles <= 1 || priorProvider == null || priorAlpha <= 0 || light == null)
            {
                return null;
            }
            SmsTileSet set = priorProvider(key, light);
            return set != null && set.Count > 0 ? set : null;
        }

        public SmsSeedFrame FrameOf(Point3f origin, CasterKey key)
        {
            KeyValuePair<Point3f, Float> sphere = spheres[key];
            return SmsSeedFrame.Create(origin, sphere.Key, sphere.Value);
        }

        // The tile of the seed of a solution (false where its direction from x0 is outside the cone of the object)
        public bool TileOf(Point3f origin, CasterKey key, Point3f vertex, out int cx, out int cy)
        {
            cx = 0;
            cy = 0;
            SmsSeedFrame frame = FrameOf(origin, key);
            Vector3f d = vertex - origin;
            Float length = Length(d);
            if (!(length > 0) || !frame.Coordinates(d / length, out Float u0, out Float u1))
            {
                return false;
            }
            cx = SmsTrustRegion.TileCoordinate(u0, tiles);
            cy = SmsTrustRegion.TileCoordinate(u1, tiles);
            return true;
        }

        // P(C) of equation 8: the mass of the density of the seeds (equation 7) on the 3 x 3 tiles around (cx, cy)
        Float MassOf(SmsTileSet prior, int cx, int cy)
        {
            int span = Math.Min(3, tiles);
            Float uniform = (Float)(span * span) / ((Float)tiles * tiles);
            if (prior == null)
            {
                return uniform;
            }
            int[] xs = new int[9];
            int[] ys = new int[9];
            int n = SmsConditionalSpace.Tiles(tiles, cx, cy, xs, ys);
            int inside = 0;
            for (int i = 0; i < n; ++i)
            {
                if (prior.Has(xs[i], ys[i]))
                {
                    ++inside;
                }
            }
            return priorAlpha * inside / prior.Count + (1 - priorAlpha) * uniform;
        }

        // P(C(u*)) of the solution at `vertex` that a walk from x0 found; 1 without a partition (and for the seeds outside the cone, which no walk reaches:
        // the mass is of the uniform density then, and the trials find none, as the walks of the method without a partition)
        public Float MassOfSolution(Interaction x0, CasterKey key, Point3f vertex, Light light)
        {
            if (tiles <= 1)
            {
                return 1;
            }
            if (!TileOf(x0.p(), key, vertex, out int cx, out int cy))
            {
                return 1;
            }
            return MassOf(CurrentPrior(key, light), cx, cy);
        }

        // A tile from the density of the seeds (equation 7)
        void DrawTile(SmsTileSet prior, VolumePathSupport.Services rs, out int tx, out int ty)
        {
            if (prior != null && rs.GenerateRandomNumber() < priorAlpha)
            {
                Float pick = rs.GenerateRandomNumber();
                prior.Nth(Math.Min((int)(pick * prior.Count), prior.Count - 1), out tx, out ty);
                return;
            }
            tx = Math.Min((int)(rs.GenerateRandomNumber() * tiles), tiles - 1);
            ty = Math.Min((int)(rs.GenerateRandomNumber() * tiles), tiles - 1);
        }

        // A tile of the seeds of the trials (equation 9): from the tiles of the prior inside C with the probability alpha', from all the tiles of C otherwise
        void DrawConditionalTile(SmsTileSet prior, int cx, int cy, Float mass, VolumePathSupport.Services rs, out int tx, out int ty)
        {
            int[] xs = new int[9];
            int[] ys = new int[9];
            int n = SmsConditionalSpace.Tiles(tiles, cx, cy, xs, ys);
            if (prior != null)
            {
                int[] insideX = new int[9];
                int[] insideY = new int[9];
                int inside = 0;
                for (int i = 0; i < n; ++i)
                {
                    if (prior.Has(xs[i], ys[i]))
                    {
                        insideX[inside] = xs[i];
                        insideY[inside] = ys[i];
                        ++inside;
                    }
                }
                Float alphaPrime = priorAlpha * inside / prior.Count / mass;
                if (inside > 0 && rs.GenerateRandomNumber() < alphaPrime)
                {
                    int pick = Math.Min((int)(rs.GenerateRandomNumber() * inside), inside - 1);
                    tx = insideX[pick];
                    ty = insideY[pick];
                    return;
                }
            }
            int which = Math.Min((int)(rs.GenerateRandomNumber() * n), n - 1);
            tx = xs[which];
            ty = ys[which];
        }

        // The seed in the tile (a uniform point of it), traced from x0
        bool SampleSeedInTile(ManifoldTracer tracer, Interaction x0, CasterKey key, VolumePathSupport.Services rs, int tx, int ty, out SurfaceInteraction seedIntr,
                              out BSDF seedBsdf, out SmsTrustRegion region)
        {
            Float u0 = (tx + rs.GenerateRandomNumber()) / tiles;
            Float u1 = (ty + rs.GenerateRandomNumber()) / tiles;
            SmsSeedFrame frame = FrameOf(x0.p(), key);
            region = new SmsTrustRegion(frame, tiles, tx, ty);
            Vector3f direction = frame.Direction(u0, u1);
            Ray ray = new Ray(ManifoldSolver.RayOrigin(x0, direction), direction, x0.time);
            return tracer.Trace(ray, Infinity, out seedIntr, out seedBsdf);
        }

        // The seed of a walk with a partition: from the density p(u) (the main walk), or from the conditional density of a solution (a trial: `trialMass` > 0)
        bool PartitionedSeed(ManifoldTracer tracer, Interaction x0, ManifoldEndpoint ep, CasterKey key, VolumePathSupport.Services rs, int trialX, int trialY, Float trialMass,
                             out SurfaceInteraction seedIntr, out BSDF seedBsdf, out SmsTrustRegion region)
        {
            SmsTileSet prior = CurrentPrior(key, ep.light);
            int tx;
            int ty;
            if (trialMass > 0)
            {
                DrawConditionalTile(prior, trialX, trialY, trialMass, rs, out tx, out ty);
            }
            else
            {
                DrawTile(prior, rs, out tx, out ty);
            }
            return SampleSeedInTile(tracer, x0, key, rs, tx, ty, out seedIntr, out seedBsdf, out region);
        }

        // The walk of Walk() with the partition: the seed of the density p(u) (or of the conditional density of a trial) and the trust region of its tile
        bool WalkPartitioned(ManifoldTracer tracer, Interaction x0, ManifoldEndpoint ep, ManifoldSurface caster, int maxIterations, VolumePathSupport.Services rs,
                             int trialX, int trialY, Float trialMass, out ManifoldVertex vtx, out SurfaceInteraction finalIntr, out BSDF finalBsdf, out Float g,
                             out Float det1, out Float det2)
        {
            vtx = default;
            finalIntr = null;
            finalBsdf = default;
            g = 0;
            det1 = 0;
            det2 = 0;
            CasterKey key = new CasterKey(caster.intr.material, caster.intr.areaLight);
            if (!PartitionedSeed(tracer, x0, ep, key, rs, trialX, trialY, trialMass, out SurfaceInteraction seedIntr, out BSDF seedBsdf, out SmsTrustRegion region) ||
                !ManifoldSolver.SameObject(seedIntr, caster.intr))
            {
                ManifoldStats.Count("sms-seed-missed");
                return false;
            }
            ManifoldSurface seedSurface = caster.At(seedIntr, seedBsdf);
            ManifoldVertex seed = ManifoldSolver.InitVertex(seedIntr, caster.etaVertex);
            bool solved = SolveInRegion(tracer, x0, ep, seedSurface, caster.etaVertex, maxIterations, seed, region, out vtx, out finalIntr, out finalBsdf, out g,
                                        out det1, out det2);
            ManifoldStats.Count(solved ? "sms-walk-solved" : "sms-walk-failed");
            if (solved && trialMass <= 0)
            {
                LastMass = MassOfSolution(x0, key, vtx.p, ep.light);
            }
            return solved;
        }

        bool SolveInRegion(ManifoldTracer tracer, Interaction x0, ManifoldEndpoint ep, ManifoldSurface surface, Float etaVertex, int maxIterations,
                           ManifoldVertex seed, SmsTrustRegion region, out ManifoldVertex vtx, out SurfaceInteraction finalIntr, out BSDF finalBsdf, out Float g,
                           out Float det1, out Float det2)
        {
            ManifoldSolver.trustRegion = region;
            try
            {
                return ManifoldSolver.SolveSingleVertex(tracer, x0, x0.time, ep, surface, etaVertex, maxIterations, true, seed, out vtx, out finalIntr, out finalBsdf,
                                                        out g, out det1, out det2);
            }
            finally
            {
                ManifoldSolver.trustRegion = null;
            }
        }

        // The walk of WalkObject() with the partition
        bool WalkObjectPartitioned(ManifoldTracer tracer, Interaction x0, ManifoldEndpoint ep, int index, bool reflect, SampledWavelengths lambda, int maxIterations,
                                   VolumePathSupport.Services rs, out ManifoldSurface caster, out ManifoldVertex vtx, out SurfaceInteraction finalIntr,
                                   out BSDF finalBsdf, out Float g, out Float det1, out Float det2)
        {
            caster = null;
            vtx = default;
            finalIntr = null;
            finalBsdf = default;
            g = 0;
            det1 = 0;
            det2 = 0;
            CasterKey key = keys[index];
            if (!PartitionedSeed(tracer, x0, ep, key, rs, 0, 0, 0, out SurfaceInteraction seedIntr, out BSDF seedBsdf, out SmsTrustRegion region) || !key.Matches(seedIntr))
            {
                ManifoldStats.Count("sms-seed-missed");
                return false;
            }
            caster = ManifoldSurface.Create(seedIntr, seedBsdf, lambda, lambda);
            if (caster == null || (reflect && caster.dielectric == null))
            {
                ManifoldStats.Count("sms-seed-missed");
                return false;
            }
            if (reflect)
            {
                caster = caster.Reflecting();
            }
            ManifoldVertex seed = ManifoldSolver.InitVertex(seedIntr, caster.etaVertex);
            bool solved = SolveInRegion(tracer, x0, ep, caster, caster.etaVertex, maxIterations, seed, region, out vtx, out finalIntr, out finalBsdf, out g, out det1,
                                        out det2);
            ManifoldStats.Count(solved ? "sms-walk-solved" : "sms-walk-failed");
            if (solved)
            {
                LastMass = MassOfSolution(x0, key, vtx.p, ep.light);
            }
            return solved;
        }

        // The objects whose prior (for the light and the block of the thread) has tiles
        List<int> ImportantObjects(Light light)
        {
            List<int> important = new List<int>();
            if (tiles > 1 && priorAlpha > 0)
            {
                for (int i = 0; i < keys.Count; ++i)
                {
                    if (CurrentPrior(keys[i], light) != null)
                    {
                        important.Add(i);
                    }
                }
            }
            return important;
        }

        // The probability that a connection to the light chooses the object (section 4.2): with the probability alpha one of the objects whose prior has
        // tiles, else any object, uniformly
        public Float ObjectProbability(int index, Light light)
        {
            List<int> important = ImportantObjects(light);
            Float uniform = 1f / keys.Count;
            if (important.Count == 0)
            {
                return uniform;
            }
            return (1 - priorAlpha) * uniform + (important.Contains(index) ? priorAlpha / important.Count : 0);
        }

        public int IndexOf(CasterKey key)
        {
            return keys.IndexOf(key);
        }

        // The density factor of a connection through one vertex of the object with the line unblocked (the choice of the object, section 4.2) or blocked (the
        // object of the line), times the mass P(C) of the conditional sample space of the solution `vertex`
        public Float ConnectionChooser(Interaction x0, CasterKey key, Point3f vertex, Light light, bool unblocked)
        {
            Float chooser = 1;
            if (unblocked)
            {
                chooser = tiles > 1 ? ObjectProbability(IndexOf(key), light) : 1f / keys.Count;
            }
            return chooser * MassOfSolution(x0, key, vertex, light);
        }

        public int ChooseObject(VolumePathSupport.Services rs, Light light)
        {
            List<int> important = ImportantObjects(light);
            if (important.Count > 0 && rs.GenerateRandomNumber() < priorAlpha)
            {
                return important[Math.Min((int)(rs.GenerateRandomNumber() * important.Count), important.Count - 1)];
            }
            return Math.Min((int)(rs.GenerateRandomNumber() * keys.Count), keys.Count - 1);
        }
    }
}
