// (not in pbrt-v4) texturemedium.cs
//
// A medium whose density is a FloatTexture (procedural, image through a planar mapping, grid, or any combination of them).
// The texture only has to say how big and how small its values can be (MinValue() and MaxValue(), and RegionBounds() when it
// can do better over a box); the medium builds the majorant grid from those bounds, so no density grid is stored. The
// gradient of the density (FloatTexture.Gradient(), a finite difference unless the texture has an analytic one) is what bump
// and normal mapping from a volume take.

using System;
using System.Collections.Generic;

namespace pbrt
{

    // TextureMedium Definition
    public sealed unsafe class TextureMedium : Medium, IMajorantMedium<RayMajorantIterator>
    {
        // TextureMedium Public Methods
        public TextureMedium(Bounds3f bounds, Transform renderFromMedium, Spectrum sigma_a, Spectrum sigma_s, Float sigmaScale,
                             Float g, string densityTextureName, Float densityOffset, Float densityScale, int majorantRes,
                             int hierarchyRes, int hierarchyDepth, Float refineThreshold, string emissionTextureName,
                             Float emissionScale, Allocator alloc)
        {
            this.emissionTextureName = emissionTextureName;
            this.emissionScale = emissionScale;
            this.hierarchyRes = hierarchyRes;
            this.hierarchyDepth = hierarchyDepth;
            this.refineThreshold = refineThreshold;
            this.bounds = bounds;
            this.renderFromMedium = renderFromMedium;
            sigma_a_spec = new DenselySampledSpectrum(sigma_a, alloc);
            sigma_s_spec = new DenselySampledSpectrum(sigma_s, alloc);
            sigma_a_spec.Scale(sigmaScale);
            sigma_s_spec.Scale(sigmaScale);
            phase = new HGPhaseFunction(g, HGPhaseFunction.creationRayleigh);
            this.densityTextureName = densityTextureName;
            this.densityOffset = densityOffset;
            this.densityScale = densityScale;
            this.majorantRes = majorantRes;
        }

        public TextureMedium(Bounds3f bounds, Transform renderFromMedium, Spectrum sigma_a, Spectrum sigma_s, Float sigmaScale,
                             Float g, FloatTexture density, Float densityOffset, Float densityScale, int majorantRes,
                             int hierarchyRes, int hierarchyDepth, Float refineThreshold, SpectrumTexture emission,
                             Float emissionScale, Allocator alloc)
            : this(bounds, renderFromMedium, sigma_a, sigma_s, sigmaScale, g, "", densityOffset, densityScale, majorantRes,
                   hierarchyRes, hierarchyDepth, refineThreshold, "", emissionScale, alloc)
        {
            emissionTexture = emission;
            SetTexture(density);
        }

        // The named density texture exists only after the textures are created
        public void ResolveTextures(NamedTextures textures, FileLoc loc)
        {
            if (densityTextureName.Length == 0)
                return;
            if (emissionTextureName.Length != 0 &&
                !textures.illuminantSpectrumTextures.TryGetValue(emissionTextureName, out emissionTexture))
                pbrt.ErrorExit(loc, pbrt.StringPrintf("%s: spectrum texture not defined (emission of a \"texture\" medium)",
                                                      emissionTextureName));
            if (!textures.floatTextures.TryGetValue(densityTextureName, out FloatTexture density))
                pbrt.ErrorExit(loc, pbrt.StringPrintf("%s: float texture not defined (density of a \"texture\" medium)",
                                                      densityTextureName));
            SetTexture(density);
        }

        public void SetColourGrid(pstd.optional<SampledGrid<RGBUnboundedVoxel>> sigma_aGrid, pstd.optional<SampledGrid<RGBUnboundedVoxel>> sigma_sGrid, Float sigmaScale,
                                  Allocator alloc)
        {
            colourA = sigma_aGrid;
            colourS = sigma_sGrid;
            colourScale = sigmaScale;
            colourMode = true;
            // the majorant grid holds sigma_t already: the tracking multiplies by one
            sigma_a_spec = new DenselySampledSpectrum(new ConstantSpectrum(1f), alloc);
            sigma_s_spec = new DenselySampledSpectrum(new ConstantSpectrum(0f), alloc);
            hierarchyDepth = 0;
            if (texture != null)
            {
                SetTexture(texture);
            }
        }

        // The largest sigma_t of the colour grid in a voxel of the majorant grid (unit cube coordinates); one without a colour grid
        private Float CellFactor(Bounds3f unitBox)
        {
            if (!colourMode)
            {
                return 1;
            }
            return colourScale * ((colourA ? colourA.value().MaxValue(unitBox) : 1) + (colourS ? colourS.value().MaxValue(unitBox) : 1));
        }

        private void BuildCellFactors()
        {
            cellFactors = new Float[majorantRes * majorantRes * majorantRes];
            MajorantGrid layout = new MajorantGrid(bounds, new Point3i(majorantRes, majorantRes, majorantRes), null);
            for (int z = 0; z < majorantRes; ++z)
            {
                for (int y = 0; y < majorantRes; ++y)
                {
                    for (int x = 0; x < majorantRes; ++x)
                    {
                        cellFactors[x + majorantRes * (y + majorantRes * z)] = CellFactor(layout.VoxelBounds(x, y, z));
                    }
                }
            }
        }

        private void SetTexture(FloatTexture density)
        {
            texture = density;
            BuildCellFactors();
            if (progressive)
            {
                BuildProgressiveGrid();
                return;
            }
            majorantGrid = new MajorantGrid(bounds, new Point3i(majorantRes, majorantRes, majorantRes), null);
            for (int z = 0; z < majorantRes; ++z)
            {
                for (int y = 0; y < majorantRes; ++y)
                {
                    for (int x = 0; x < majorantRes; ++x)
                        majorantGrid.Set(x, y, z, MaxDensity(majorantGrid.VoxelBounds(x, y, z)) * cellFactors[x + majorantRes * (y + majorantRes * z)]);
                }
            }
            // The smallest density of each voxel, for decomposition tracking (the voxels that the hierarchy refines keep that of
            // the whole voxel: a finer grid's segments have none)
            majorantGrid.minima = new Float[majorantGrid.voxels.Length];
            if (colourMode)
            {
                // (no control component under a colour grid)
                majorantGrid.averages = new Float[majorantGrid.voxels.Length];
                topNodes = null;
                return;
            }
            for (int z = 0; z < majorantRes; ++z)
            {
                for (int y = 0; y < majorantRes; ++y)
                {
                    for (int x = 0; x < majorantRes; ++x)
                    {
                        Bounds3f unitBox = majorantGrid.VoxelBounds(x, y, z);
                        Bounds3f renderBox = renderFromMedium.Apply(new Bounds3f(bounds.Lerp(unitBox.pMin), bounds.Lerp(unitBox.pMax)));
                        texture.RegionBounds(renderBox, out Float lo, out Float hi);
                        majorantGrid.minima[x + majorantRes * (y + majorantRes * z)] =
                            std.max<Float>(0, std.min(densityOffset + densityScale * lo, densityOffset + densityScale * hi));
                    }
                }
            }
            // and the mean of each voxel, for the control of residual ratio tracking: the mean that the texture gives over the
            // voxel (FloatTexture.RegionMean), as a density, kept between the smallest and the largest of the voxel
            majorantGrid.averages = new Float[majorantGrid.voxels.Length];
            for (int z = 0; z < majorantRes; ++z)
            {
                for (int y = 0; y < majorantRes; ++y)
                {
                    for (int x = 0; x < majorantRes; ++x)
                    {
                        int index = x + majorantRes * (y + majorantRes * z);
                        Bounds3f unitBox = majorantGrid.VoxelBounds(x, y, z);
                        Bounds3f renderBox = renderFromMedium.Apply(new Bounds3f(bounds.Lerp(unitBox.pMin), bounds.Lerp(unitBox.pMax)));
                        majorantGrid.averages[index] = Clamp(densityOffset + densityScale * texture.RegionMean(renderBox), majorantGrid.minima[index],
                                                             majorantGrid.voxels[index]);
                    }
                }
            }
            topNodes = hierarchyDepth > 0 ? RefineMajorantGrid(majorantGrid, 1) : null;
        }

        // (not in pbrt-v4) Progressive null-tracking (Misso, Li, Burley, Teece and Jarosz 2023) without clamping, made unbiased: the
        // majorant of a voxel is not a bound that the texture gives but what the density lookups of the earlier passes found
        // (the largest density seen times _growth_, at least _initialMajorant_), and a lookup over it makes a null coefficient that is
        // negative, which the integrators weigh by its sign (signed ratio tracking, weighted delta tracking). Every pass is
        // unbiased given the majorants it started from (they are functions of the passes before it only; the random walk of the
        // pass sees them fixed), so the average of all passes is. The floor keeps the majorant positive wherever the density
        // is, which the estimator needs (where it is zero the walk could not find the density at all). The majorants start
        // from _scout_ lookups at random points of each voxel, which are not part of any pass.
        public void SetProgressive(Float initialMajorant, int scout, Float growth, Float decay = 1, Float fraction = 1, bool learnControl = false)
        {
            progressive = true;
            this.learnControl = learnControl;
            majorantDecay = std.min(std.max(decay, 0f), 1f);
            majorantFraction = std.min(std.max(fraction, 0f), 1f);
            this.initialMajorant = initialMajorant;
            this.scout = scout;
            this.growth = growth;
            if (texture != null)
            {
                BuildProgressiveGrid();
            }
        }

        public bool IsProgressive() { return progressive; }

        public bool LearnsControl() { return learnControl; }

        // (EscalatedWalk) The factor of the escalation of the majorant of a transmittance walk, 0: none
        public Float MajorantBump = 0;

        // (Volume.Track) The weight window of the Russian roulette of a transmittance walk, 0: none
        public Float RouletteWeight = 0;

        private void BuildProgressiveGrid()
        {
            majorantGrid = new MajorantGrid(bounds, new Point3i(majorantRes, majorantRes, majorantRes), null);
            if (learnControl)
            {
                int cells = majorantRes * majorantRes * majorantRes;
                controlSums = new double[cells];
                controlCounts = new long[cells];
                controlMinima = new Float[cells];
                pendingMinima = new Float[cells];
                for (int i = 0; i < cells; ++i)
                {
                    pendingMinima[i] = Float.MaxValue;
                }
            }
            RNG rng = new RNG(0x5bd1e995);
            for (int z = 0; z < majorantRes; ++z)
            {
                for (int y = 0; y < majorantRes; ++y)
                {
                    for (int x = 0; x < majorantRes; ++x)
                    {
                        Bounds3f unitBox = majorantGrid.VoxelBounds(x, y, z);
                        Float largest = 0, smallest = Float.MaxValue;
                        double scoutSum = 0;
                        for (int i = 0; i < scout; ++i)
                        {
                            Point3f unit = new Point3f(pbrt.Lerp(rng.Uniform<Float>(), unitBox.pMin.x, unitBox.pMax.x),
                                                       pbrt.Lerp(rng.Uniform<Float>(), unitBox.pMin.y, unitBox.pMax.y),
                                                       pbrt.Lerp(rng.Uniform<Float>(), unitBox.pMin.z, unitBox.pMax.z));
                            Float found = DensityInFirstPose(renderFromMedium.Apply(bounds.Lerp(unit)));
                            largest = std.max(largest, found);
                            smallest = std.min(smallest, found);
                            scoutSum += found;
                        }
                        if (learnControl && !colourMode)
                        {
                            int cell = x + majorantRes * (y + majorantRes * z);
                            controlSums[cell] = scoutSum;
                            controlCounts[cell] = scout;
                            controlMinima[cell] = scout > 0 ? smallest : 0;
                        }
                        majorantGrid.Set(x, y, z, std.max(initialMajorant, growth * largest) * cellFactors[x + majorantRes * (y + majorantRes * z)]);
                    }
                }
            }
            // (no control component: the decomposition and residual estimators see a density that can be zero anywhere)
            majorantGrid.minima = new Float[majorantGrid.voxels.Length];
            majorantGrid.averages = new Float[majorantGrid.voxels.Length];
            if (learnControl)
            {
                LearnControl();
            }
            topNodes = null;
            pendingMajorants = new Float[majorantGrid.voxels.Length];
            pendingSums = new double[majorantGrid.voxels.Length];
            pendingCounts = new int[majorantGrid.voxels.Length];
            lock (progressiveMedia)
            {
                if (!progressiveMedia.Contains(this))
                {
                    progressiveMedia.Add(this);
                }
            }
        }

        // The densities found by the lookups of a pass take effect when it ends
        public static bool AnyProgressive()
        {
            lock (progressiveMedia)
            {
                return progressiveMedia.Count > 0;
            }
        }

        public static void EndProgressivePass()
        {
            lock (progressiveMedia)
            {
                foreach (TextureMedium medium in progressiveMedia)
                {
                    medium.EndPass();
                }
            }
        }

        // (UPNT2) The majorants after a pass. The lookups of the pass gave every voxel its largest density m and its mean density a (both
        // times the growth and the cell factor); the voxel then has the majorant growth (a + fraction (m - a)): fraction 1 is the largest
        // density (UPNT), below it the majorant follows the mean more. A majorant that falls does so by at most the factor _decay_ a pass
        // (decay 1: it never falls, which is UPNT), and not below the floor. A voxel that no lookup of the pass reached keeps its
        // majorant, and so the majorants are functions of the passes before the next one only: every pass is unbiased given them, the
        // mean of all of them is, whatever the rule. A smaller majorant makes cheaper passes, a larger variance where the density is above it.
        private void EndPass()
        {
            Float[] voxels = majorantGrid.voxels;
            int cellCount = voxels.Length;
            for (int i = 0; i < cellCount; ++i)
            {
                if (majorantDecay >= 1 && majorantFraction >= 1)
                {
                    voxels[i] = std.max(voxels[i], pendingMajorants[i]);
                    pendingMajorants[i] = 0;
                    if (!learnControl)
                    {
                        continue;
                    }
                }
                else if (pendingCounts[i] > 0)
                {
                    Float mean = (Float)(pendingSums[i] / pendingCounts[i]) * growth * cellFactors[i];
                    Float largest = pendingMajorants[i];
                    Float target = mean + majorantFraction * std.max(largest - mean, 0f);
                    Float floor = initialMajorant * cellFactors[i];
                    voxels[i] = std.max(floor, std.max(target, majorantDecay * voxels[i]));
                }
                pendingMajorants[i] = 0;
                if (!learnControl)
                {
                    pendingSums[i] = 0;
                    pendingCounts[i] = 0;
                    continue;
                }
                controlSums[i] += pendingSums[i];
                controlCounts[i] += pendingCounts[i];
                controlMinima[i] = controlCounts[i] > pendingCounts[i] ? std.min(controlMinima[i], pendingMinima[i]) : pendingMinima[i];
                pendingSums[i] = 0;
                pendingCounts[i] = 0;
                pendingMinima[i] = Float.MaxValue;
            }
            if (learnControl)
            {
                totalAbsorption += pendingAbsorption;
                totalExtinction += pendingExtinction;
                pendingAbsorption = 0;
                pendingExtinction = 0;
                if (totalExtinction > 0)
                {
                    controlAlbedoShare = (Float)(totalAbsorption / totalExtinction);
                }
                LearnControl();
            }
        }

        // (UPNT3) The control of the voxels: the smallest and the mean density that the lookups found so far (the scouting included), kept
        // between zero and the majorant. They are not bounds of the density (a point of the voxel that no lookup found may be below the
        // smallest, and the density above the majorant), and need not be: the residual is signed, and the control is fixed for a pass.
        private void LearnControl()
        {
            int cellCount = majorantGrid.voxels.Length;
            for (int i = 0; i < cellCount; ++i)
            {
                Float mean = controlCounts[i] > 0 ? (Float)(controlSums[i] / controlCounts[i]) : 0;
                Float majorant = majorantGrid.voxels[i];
                // (not above 0.9 of the majorant, so that the residual keeps a majorant above zero: it must, wherever the density differs from the control)
                mean = std.min(mean, 0.9f * majorant);
                majorantGrid.averages[i] = std.max(mean, 0f);
                majorantGrid.minima[i] = std.max(std.min(controlMinima[i], majorantGrid.averages[i]), 0f);
            }
        }

        // Forgets the progressive media, for the tests that build several in one process
        public static void ClearProgressive()
        {
            lock (progressiveMedia)
            {
                progressiveMedia.Clear();
            }
        }

        // The majorant of every voxel now, for the tests
        public Float[] ProgressiveMajorants() { return (Float[])majorantGrid.voxels.Clone(); }

        // The lookup of a pass goes to the voxels that hold the point (all that touch it within a tolerance, since the majorant
        // iterator may give a point on a boundary to either neighbor)
        private void RecordLookup(Point3f pFirstPose, Float density, Float controlMean, Float controlSmallest, Float absorption)
        {
            Float found = growth * density;
            Vector3f o = bounds.Offset(renderFromMedium.ApplyInverse(pFirstPose));
            Float fx = o.x * majorantGrid.res.x, fy = o.y * majorantGrid.res.y, fz = o.z * majorantGrid.res.z;
            int x0 = std.min(std.max((int)System.Math.Floor(fx - 1e-3f), 0), majorantGrid.res.x - 1);
            int x1 = std.min(std.max((int)System.Math.Floor(fx + 1e-3f), 0), majorantGrid.res.x - 1);
            int y0 = std.min(std.max((int)System.Math.Floor(fy - 1e-3f), 0), majorantGrid.res.y - 1);
            int y1 = std.min(std.max((int)System.Math.Floor(fy + 1e-3f), 0), majorantGrid.res.y - 1);
            int z0 = std.min(std.max((int)System.Math.Floor(fz - 1e-3f), 0), majorantGrid.res.z - 1);
            int z1 = std.min(std.max((int)System.Math.Floor(fz + 1e-3f), 0), majorantGrid.res.z - 1);
            for (int vz = z0; vz <= z1; ++vz)
            {
                for (int vy = y0; vy <= y1; ++vy)
                {
                    for (int vx = x0; vx <= x1; ++vx)
                    {
                        int voxel = vx + majorantGrid.res.x * (vy + majorantGrid.res.y * vz);
                        // (a lost update of this unsynchronized maximum only delays a majorant by a pass)
                        Float foundHere = found * cellFactors[voxel];
                        if (foundHere > pendingMajorants[voxel])
                        {
                            pendingMajorants[voxel] = foundHere;
                        }
                        if (majorantDecay < 1 || majorantFraction < 1 || learnControl)
                        {
                            pendingSums[voxel] += controlMean;
                            ++pendingCounts[voxel];
                            if (colourMode)
                            {
                                pendingAbsorption += absorption;
                                pendingExtinction += controlMean;
                            }
                            if (learnControl && controlSmallest < pendingMinima[voxel])
                            {
                                pendingMinima[voxel] = controlSmallest;
                            }
                        }
                    }
                }
            }
        }

        // The control of residual ratio tracking as the middle of the bounds of each voxel, in the place of the mean that the
        // texture gives ("string control" "middle"): the residual then has the smallest majorant that the bounds allow, half
        // their width, and the fewest lookups, at the price of weights further from one where the densities are not about
        // the middle
        public void UseMiddleControl()
        {
            for (int i = 0; i < majorantGrid.voxels.Length; ++i)
            {
                majorantGrid.averages[i] = 0.5f * (majorantGrid.minima[i] + majorantGrid.voxels[i]);
            }
        }

        // The density is the only thing that varies when nothing is emitted
        public override bool ControlProperties(SampledWavelengths lambda, out MediumProperties unit)
        {
            unit = new MediumProperties { sigma_a = sigma_a_spec.Sample(lambda), sigma_s = sigma_s_spec.Sample(lambda), phase = phase, Le = new SampledSpectrum(0f) };
            if (colourMode && learnControl)
            {
                // (the extinction of the unit density is 1; the control is split by the share of absorption that the lookups found)
                unit.sigma_a = new SampledSpectrum(controlAlbedoShare);
                unit.sigma_s = new SampledSpectrum(1 - controlAlbedoShare);
            }
            return !IsEmissive();
        }

        // The volume aggregate: a voxel of a majorant grid whose densities are on average well below its majorant is replaced
        // by a finer grid (hierarchyRes^3) over the voxel, down to hierarchyDepth levels, with the bounds that the texture gives
        // for each sub-voxel. Voxels of zero density are skipped by the traversal and never refined.
        private MajorantNode[] RefineMajorantGrid(MajorantGrid grid, int depth)
        {
            MajorantNode[] nodes = new MajorantNode[grid.voxels.Length];
            if (depth > hierarchyDepth)
                return nodes;
            int n = hierarchyRes;
            for (int z = 0; z < grid.res.z; ++z)
            {
                for (int y = 0; y < grid.res.y; ++y)
                {
                    for (int x = 0; x < grid.res.x; ++x)
                    {
                        Float parent = grid.Lookup(x, y, z);
                        if (parent <= 0)
                            continue;
                        Bounds3f vb = grid.VoxelBounds(x, y, z);
                        Bounds3f region = new Bounds3f(grid.bounds.Lerp(vb.pMin), grid.bounds.Lerp(vb.pMax));
                        MajorantGrid child = new MajorantGrid(region, new Point3i(n, n, n), null);
                        Float sum = 0;
                        for (int cz = 0; cz < n; ++cz)
                        {
                            for (int cy = 0; cy < n; ++cy)
                            {
                                for (int cx = 0; cx < n; ++cx)
                                {
                                    Float childMax = std.min(parent, MaxDensity(region, child.VoxelBounds(cx, cy, cz)));
                                    child.Set(cx, cy, cz, childMax);
                                    sum += childMax;
                                }
                            }
                        }
                        if (sum / (n * n * n) < refineThreshold * parent)
                        {
                            nodes[x + grid.res.x * (y + grid.res.y * z)] =
                                new MajorantNode { sub = child, children = RefineMajorantGrid(child, depth + 1) };
                        }
                    }
                }
            }
            return nodes;
        }

        // The largest density in a box given in the coordinates of the bounds (0 to 1 over the bounds), from the bounds that the
        // texture gives for the box in render space
        public Float MaxDensity(Bounds3f unitBox)
        {
            return MaxDensity(bounds, unitBox);
        }

        // The same for a box given in the coordinates (0 to 1) of a region of the medium
        private Float MaxDensity(Bounds3f region, Bounds3f unitBox)
        {
            Point3f p0 = region.Lerp(unitBox.pMin), p1 = region.Lerp(unitBox.pMax);
            Bounds3f renderBox = renderFromMedium.Apply(new Bounds3f(p0, p1));
            texture.RegionBounds(renderBox, out Float lo, out Float hi);
            return std.max<Float>(0, std.max(densityOffset + densityScale * lo, densityOffset + densityScale * hi));
        }

        // (not in pbrt-v4) A medium that moves. renderFromMedium is the pose of the first key and the bounds, the textures and the majorant
        // grid are defined in that pose; at a time t the whole medium (bounds, density, emission) is that of the first pose moved rigidly
        // by renderFromMedium(t) * inverse(renderFromMedium(first key)). A point p of render space at the time t is therefore looked up at
        // the point of the first pose that the motion takes to p. The tracking of a ray works in the space of the medium at the time of the
        // ray, in which the majorant grid does not move.
        public void SetMotion(AnimatedTransform renderFromMediumAnimated)
        {
            if (renderFromMediumAnimated != null && renderFromMediumAnimated.IsAnimated())
                animated = renderFromMediumAnimated;
        }

        public bool IsAnimated()
        {
            return animated != null;
        }

        // The first time of the motion (the pose before it is the first pose)
        public Float StartTime()
        {
            return animated != null ? animated.startTime : 0;
        }

        // The transformation of the medium at the time
        public Transform RenderFromMedium(Float time)
        {
            return animated != null ? animated.Interpolate(time) : renderFromMedium;
        }

        // The bounds, in render space, of the box of the medium over the whole motion
        public Bounds3f MotionBounds(Bounds3f boxInMediumSpace)
        {
            return animated != null ? animated.MotionBounds(boxInMediumSpace) : renderFromMedium.Apply(boxInMediumSpace);
        }

        // The point of the first pose that is at p, a point of render space, at the time
        private Point3f FirstPose(Point3f p, Float time)
        {
            return renderFromMedium.Apply(animated.Interpolate(time).ApplyInverse(p));
        }

        // The density at a point in render space; the medium is empty outside its bounds
        public Float Density(Point3f p, Float time = 0)
        {
            return DensityInFirstPose(animated != null ? FirstPose(p, time) : p);
        }

        // The density at a point given in the first pose
        private Float DensityInFirstPose(Point3f p)
        {
            if (!pbrt.Inside(renderFromMedium.ApplyInverse(p), bounds))
                return 0;
            TextureEvalContext ctx = new TextureEvalContext(p, default, default, default, default, 0, 0, 0, 0, 0);
            return std.max<Float>(0, densityOffset + densityScale * texture.Evaluate(ctx));
        }

        public override bool IsEmissive() { return emissionTextureName.Length != 0 || emissionTexture != null; }

        public Bounds3f MediumBounds() { return bounds; }
        public Transform RenderFromMedium() { return renderFromMedium; }

        // Emitted radiance per length at the render-space point p (the emission texture times sigma_a, as in pbrt-v4's media)
        public SampledSpectrum EmissionAt(Point3f p, SampledWavelengths lambda, Float time = 0)
        {
            MediumProperties mp = SamplePoint(p, lambda, time);
            return mp.sigma_a * mp.Le;
        }

        // An upper bound of EmissionAt() over a box of render space, over all wavelengths
        public Float EmissionBound(Bounds3f renderBox)
        {
            if (emissionTexture == null)
                return 0;
            texture.RegionBounds(renderBox, out Float lo, out Float hi);
            Float density = std.max<Float>(0, std.max(densityOffset + densityScale * lo, densityOffset + densityScale * hi));
            return emissionScale * emissionTexture.RegionMax(renderBox) * density * sigma_a_spec.MaxValue();
        }

        // The majorant that the tracking of a ray uses at the render-space point p (the finest grid cell that holds it)
        public override SampledSpectrum MajorantAt(Point3f p, SampledWavelengths lambda, Float time)
        {
            Point3f pMedium = animated != null ? animated.Interpolate(time).ApplyInverse(p) : renderFromMedium.ApplyInverse(p);
            if (!pbrt.Inside(pMedium, bounds))
                return new SampledSpectrum(0f);
            SampledSpectrum sigma_t = sigma_a_spec.Sample(lambda) + sigma_s_spec.Sample(lambda);
            MajorantGrid grid = majorantGrid;
            MajorantNode[] nodes = topNodes;
            while (true)
            {
                Vector3f o = grid.bounds.Offset(pMedium);
                int x = std.min(std.max((int)(o.x * grid.res.x), 0), grid.res.x - 1);
                int y = std.min(std.max((int)(o.y * grid.res.y), 0), grid.res.y - 1);
                int z = std.min(std.max((int)(o.z * grid.res.z), 0), grid.res.z - 1);
                MajorantNode node = nodes != null ? nodes[x + grid.res.x * (y + grid.res.y * z)] : null;
                if (node == null)
                    return sigma_t * grid.Lookup(x, y, z);
                grid = node.sub;
                nodes = node.children;
            }
        }

        // (the light of the emission is Medium.EnableEmissionSampling) What the light asks: the bound over a box of the unit
        // cube of the medium
        public override Float EmissionBoundUnit(Bounds3f unitBox)
        {
            return EmissionBound(renderFromMedium.Apply(new Bounds3f(bounds.Lerp(unitBox.pMin), bounds.Lerp(unitBox.pMax))));
        }

        public override bool EmissionRegion(out Bounds3f mediumBounds, out Transform renderFromMedium)
        {
            mediumBounds = bounds;
            renderFromMedium = this.renderFromMedium;
            return true;
        }

        public bool HasHierarchy() { return topNodes != null; }

        // The smallest density inside the bounds, from the bounds that the texture gives for the whole region
        private Float minDensity = -1;

        public override SampledSpectrum ControlExtinction(SampledWavelengths lambda)
        {
            if (minDensity < 0)
            {
                texture.RegionBounds(renderFromMedium.Apply(bounds), out Float lo, out Float hi);
                minDensity = std.max<Float>(0, std.min(densityOffset + densityScale * lo, densityOffset + densityScale * hi));
            }
            return minDensity * (sigma_a_spec.Sample(lambda) + sigma_s_spec.Sample(lambda));
        }

        public override MediumProperties SamplePoint(Point3f p, SampledWavelengths lambda)
        {
            return SamplePoint(p, lambda, 0);
        }

        public override MediumProperties SamplePoint(Point3f p, SampledWavelengths lambda, Float time)
        {
            if (animated != null)
                p = FirstPose(p, time);
            SampledSpectrum sigma_a = sigma_a_spec.Sample(lambda);
            SampledSpectrum sigma_s = sigma_s_spec.Sample(lambda);
            Float d = DensityInFirstPose(p);
            if (colourMode)
            {
                Point3f unit = (Point3f)bounds.Offset(renderFromMedium.ApplyInverse(p));
                sigma_a = colourScale * d * (colourA ? colourA.value().Lookup(unit, lambda) : new SampledSpectrum(1f));
                sigma_s = colourScale * d * (colourS ? colourS.value().Lookup(unit, lambda) : new SampledSpectrum(1f));
            }
            else
            {
                sigma_a *= d;
                sigma_s *= d;
            }
            if (progressive && (d > 0 || learnControl))
            {
                if (learnControl && colourMode)
                {
                    // (under a colour grid the control is learned from the extinction itself, which has the colour of the grid: its smallest and
                    // mean over the wavelengths of the lookup, in the units of the majorant)
                    SampledSpectrum extinction = sigma_a + sigma_s;
                    Float smallestExtinction = extinction.MinComponentValue();
                    Float meanExtinction = extinction.Average();
                    RecordLookup(p, d, meanExtinction, smallestExtinction, sigma_a.Average());
                }
                else
                {
                    RecordLookup(p, d, d, d, 0);
                }
            }
            SampledSpectrum Le = new SampledSpectrum(0f);
            if (emissionTexture != null && d > 0)
            {
                TextureEvalContext ectx = new TextureEvalContext();
                ectx.p = p;
                Le = emissionScale * ClampZero(emissionTexture.Evaluate(ectx, lambda));
            }
            return new MediumProperties { sigma_a = sigma_a, sigma_s = sigma_s, phase = phase, Le = Le, signedNull = progressive };
        }

        public RayMajorantIterator SampleRay(Ray ray, Float raytMax, SampledWavelengths lambda)
        {
            // Transform ray to medium's space and compute bounds overlap
            ray = (animated != null ? animated.Interpolate(ray.time) : renderFromMedium).ApplyInverse(ray, &raytMax);
            Float tMin, tMax;
            if (!bounds.IntersectP(ray.o, ray.d, raytMax, &tMin, &tMax))
                return new DDAMajorantIterator();
            SampledSpectrum sigma_t = sigma_a_spec.Sample(lambda) + sigma_s_spec.Sample(lambda);
            if (topNodes != null)
                return new HierarchicalMajorantIterator(ray, tMin, tMax, majorantGrid, topNodes, sigma_t);
            return new DDAMajorantIterator(ray, tMin, tMax, majorantGrid, sigma_t);
        }

        public override RayMajorantIterator SampleRay(Ray ray, Float tMax, SampledWavelengths lambda, ScratchBuffer buf)
        {
            return SampleRay(ray, tMax, lambda);
        }

        public override string ToString()
        {
            return pbrt.StringPrintf("[ TextureMedium bounds: %s renderFromMedium: %s phase: %s texture: %s ]", bounds,
                                     renderFromMedium, phase, texture != null ? texture.ToString() : densityTextureName);
        }

        public static TextureMedium Create(ParameterDictionary parameters, Transform renderFromMedium, FileLoc loc,
                                           Allocator alloc, AnimatedTransform renderFromMediumAnimated = null)
        {
            string densityTextureName = parameters.GetOneString("density", "");
            if (densityTextureName.Length == 0)
                pbrt.ErrorExit(loc, "No \"string density\" (the name of a float texture) provided for texture medium.");
            Point3f p0 = parameters.GetOnePoint3f("p0", new Point3f(0f, 0f, 0f));
            Point3f p1 = parameters.GetOnePoint3f("p1", new Point3f(1f, 1f, 1f));
            Float g = parameters.GetOneFloat("g", 0f);
            // (not in pbrt-v4) "rgb sigma_a" and "rgb sigma_s" with nx*ny*nz values: the colour grid of an "rgbgrid" medium
            List<RGB> gridA = parameters.GetRGBArray("sigma_a");
            List<RGB> gridS = parameters.GetRGBArray("sigma_s");
            int gridNx = parameters.GetOneInt("nx", 1), gridNy = parameters.GetOneInt("ny", 1), gridNz = parameters.GetOneInt("nz", 1);
            bool colourGrid = gridA.Count > 1 || gridS.Count > 1;
            Spectrum sigma_a = null;
            Spectrum sigma_s = null;
            if (!colourGrid)
            {
                sigma_a = parameters.GetOneSpectrum("sigma_a", null, SpectrumType.Unbounded, alloc);
                sigma_s = parameters.GetOneSpectrum("sigma_s", null, SpectrumType.Unbounded, alloc);
            }
            if (sigma_a == null)
                sigma_a = new ConstantSpectrum(1f);
            if (sigma_s == null)
                sigma_s = new ConstantSpectrum(1f);
            Float sigmaScale = parameters.GetOneFloat("scale", 1f);
            Float densityOffset = parameters.GetOneFloat("densityoffset", 0f);
            Float densityScale = parameters.GetOneFloat("densityscale", 1f);
            int majorantRes = parameters.GetOneInt("majorantres", 16);
            // A named illuminant spectrum texture gives the emitted radiance, scaled by "Lescale" and normalized photometrically
            // as pbrt does for the "Le" of its other media
            string emissionTextureName = parameters.GetOneString("emission_texture", "");
            Float emissionScale = parameters.GetOneFloat("Lescale", 1f);
            if (emissionTextureName.Length != 0)
                emissionScale /= SpectrumToPhotometric(RGBColorSpace.sRGB.illuminant);
            bool emissionNee = parameters.GetOneBool("emission_nee", false);
            bool emissionFnee = parameters.GetOneBool("emission_fnee", false);
            int emissionNeeRes = parameters.GetOneInt("emission_nee_res", 16);
            if (emissionNee && emissionTextureName.Length == 0)
                pbrt.ErrorExit(loc, "\"emission_nee\" needs an emission_texture.");
            if (emissionFnee && !emissionNee)
                pbrt.ErrorExit(loc, "\"emission_fnee\" needs \"emission_nee\" (it chooses how the emission is sampled).");
            int hierarchyRes = parameters.GetOneInt("hierarchyres", 4);
            int hierarchyDepth = parameters.GetOneInt("hierarchydepth", 0);
            Float refineThreshold = parameters.GetOneFloat("refinethreshold", 0.5f);
            TextureMedium created = new TextureMedium(new Bounds3f(p0, p1), renderFromMedium, sigma_a, sigma_s, sigmaScale, g,
                                                      densityTextureName, densityOffset, densityScale, majorantRes,
                                                      hierarchyRes, hierarchyDepth, refineThreshold, emissionTextureName,
                                                      emissionScale, alloc);
            created.SetMotion(renderFromMediumAnimated);
            if (colourGrid)
            {
                if ((gridA.Count != 0 && gridA.Count != gridNx * gridNy * gridNz) || (gridS.Count != 0 && gridS.Count != gridNx * gridNy * gridNz))
                {
                    pbrt.ErrorExit(loc, "texture medium: \"sigma_a\" and \"sigma_s\" must have nx*ny*nz RGB values.");
                }
                pstd.optional<SampledGrid<RGBUnboundedVoxel>> gridAData = default, gridSData = default;
                RGBColorSpace gridSpace = parameters.ColorSpace();
                if (gridA.Count != 0)
                {
                    List<RGBUnboundedVoxel> voxels = new List<RGBUnboundedVoxel>();
                    foreach (RGB rgb in gridA)
                    {
                        voxels.Add(RGBUnboundedVoxel.FromRGB(gridSpace, rgb));
                    }
                    gridAData = new SampledGrid<RGBUnboundedVoxel>(voxels.ToArray(), gridNx, gridNy, gridNz, alloc);
                }
                if (gridS.Count != 0)
                {
                    List<RGBUnboundedVoxel> voxels = new List<RGBUnboundedVoxel>();
                    foreach (RGB rgb in gridS)
                    {
                        voxels.Add(RGBUnboundedVoxel.FromRGB(gridSpace, rgb));
                    }
                    gridSData = new SampledGrid<RGBUnboundedVoxel>(voxels.ToArray(), gridNx, gridNy, gridNz, alloc);
                }
                created.SetColourGrid(gridAData, gridSData, sigmaScale, alloc);
            }
            string control = parameters.GetOneString("control", "mean");
            if (control == "middle")
                created.UseMiddleControl();
            else if (control != "mean")
                pbrt.ErrorExit(loc, pbrt.StringPrintf("%s: \"control\" must be \"mean\" or \"middle\".", control));
            // (the settings that the benchmark of media settings found best, used when none is given) A procedural texture whose majorants
            // the scene does not set ("majorantres" not given) tracks progressively: its bounds are loose, and the learned majorants of
            // progressive null-tracking cost 1.5 to 1.9 times less for the same noise. "progressive" false turns it off. It is not chosen with an
            // emission that is sampled, with a tracker other than "majorant", or with a transmittance estimator that clamps the null coefficient.
            string requestedTracker = parameters.GetOneString("tracker", "majorant");
            string requestedEstimator = parameters.GetOneString("transmittance", "residuallocal");
            bool progressiveByDefault = parameters.GetOneInt("majorantres", -1) < 0 && !emissionNee && requestedTracker == "majorant" &&
                                        requestedEstimator != "nextflight" && requestedEstimator != "residualtracking";
            if (parameters.GetOneBool("progressive", progressiveByDefault))
            {
                if (emissionNee)
                    pbrt.ErrorExit(loc, "\"emission_nee\" can't be combined with \"progressive\" tracking.");
                created.SetProgressive(parameters.GetOneFloat("initialmajorant", 0.01f), parameters.GetOneInt("scout", 8),
                                       parameters.GetOneFloat("majorantgrowth", 1.25f), parameters.GetOneFloat("majorantdecay", 1),
                                       parameters.GetOneFloat("majorantfraction", 1), parameters.GetOneBool("learncontrol", false));
                created.MajorantBump = parameters.GetOneFloat("majorantbump", 0);
                created.RouletteWeight = parameters.GetOneFloat("rouletteweight", 0);
            }
            if (emissionNee)
                created.EnableEmissionSampling(emissionNeeRes, emissionFnee);
            return created;
        }

        // TextureMedium Private Members
        // (not in pbrt-v4) What a volume aggregate asks (Medium.AggregateRegion, Medium.AggregateExtinction)
        public override bool AggregateRegion(out Bounds3f mediumBounds, out Transform renderFromMedium, out MajorantGrid grid)
        {
            mediumBounds = bounds;
            renderFromMedium = this.renderFromMedium;
            grid = majorantGrid;
            // (the majorants of a progressive medium change during the render and its density is not bounded by them)
            return !progressive;
        }

        public override SampledSpectrum AggregateExtinction(SampledWavelengths lambda)
        {
            return sigma_a_spec.Sample(lambda) + sigma_s_spec.Sample(lambda);
        }

        // (not in pbrt-v4) The colour grid of an "rgbgrid" medium under the density texture: sigma_a and sigma_s as RGB per voxel (trilinear, as
        // RGBGridMedium), times the density of the texture. The majorant of a voxel is the density bound times the largest sigma_t of the grid in it,
        // and the tracking uses a unit sigma_t.
        private pstd.optional<SampledGrid<RGBUnboundedVoxel>> colourA, colourS;
        private bool colourMode;
        private Float colourScale = 1;
        private Float[] cellFactors;
        private bool progressive;
        private Float initialMajorant = 0.01f, growth = 1.25f;
        private int scout = 8;
        private Float[] pendingMajorants;
        private double[] pendingSums;
        private bool learnControl;
        // (UPNT3, colour grids) The share of absorption in the extinction of the lookups so far, which splits the control of decomposition
        // tracking into its absorption and its scattering (any split is unbiased, the residual is less the control of each)
        private double pendingAbsorption, pendingExtinction, totalAbsorption, totalExtinction;
        private Float controlAlbedoShare = 0.5f;
        private double[] controlSums;
        private long[] controlCounts;
        private Float[] controlMinima, pendingMinima;
        private int[] pendingCounts;
        private Float majorantDecay = 1, majorantFraction = 1;
        private static readonly List<TextureMedium> progressiveMedia = new List<TextureMedium>();
        private Bounds3f bounds;
        private Transform renderFromMedium;
        private AnimatedTransform animated;
        private DenselySampledSpectrum sigma_a_spec, sigma_s_spec;
        private HGPhaseFunction phase;
        private string densityTextureName;
        private FloatTexture texture;
        private Float densityOffset, densityScale;
        private int majorantRes;
        private MajorantGrid majorantGrid;
        private int hierarchyRes, hierarchyDepth;
        private Float refineThreshold;
        private MajorantNode[] topNodes;
        private string emissionTextureName;
        private Float emissionScale;
        private SpectrumTexture emissionTexture;
    }

}  // namespace pbrt
