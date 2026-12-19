// (not in pbrt-v4) sparseconvnoise.cs: the field f = mean + amplitude * noise of one realization of a sparse convolution process (see sparseconv.cs).

using System;

namespace pbrt
{
    // ScProcess Definition: a mean and a sparse convolution covariance, evaluated for a seed (a realization)
    public sealed class ScProcess
    {
        public ScProcess(GpMean mean, ScCovariance covariance, int impulses, ScWeights weights)
        {
            if (impulses < 1)
            {
                throw new ArgumentException("There is at least one impulse per cell.");
            }
            this.mean = mean;
            this.covariance = covariance;
            this.impulses = impulses;
            this.weights = weights;
            radius = covariance.SupportRadius;
            edge = covariance.kernel.Edge(radius);
            // (the variance of the sum of the weighted kernels, per impulse density: lambda int h^2, with the unit variance of the weights)
            density = impulses / (radius * radius * radius);
            normalisation = 1 / Math.Sqrt(density * covariance.kernel.IntegralSquared());
            kernelMaximum = KernelMaximum(covariance.kernel, radius, edge);
            kernelGradientMaximum = covariance.kernel.MaximumGradient();
            logBase = Math.Log(covariance.multiResolutionBase);
        }

        public readonly GpMean mean;
        public readonly ScCovariance covariance;
        public readonly int impulses;
        public readonly ScWeights weights;

        // The weights of Bernoulli noise have the absolute value 1; of normal noise, the bound that a weight is below is taken from the weights that are there
        private readonly double radius, edge, density, normalisation, kernelMaximum, kernelGradientMaximum, logBase;

        private static double KernelMaximum(ScKernel kernel, double radius, double edge)
        {
            double best = Math.Abs(kernel.Value(new SdfVector(1e-9, 0, 0))) + Math.Abs(edge);
            if (double.IsInfinity(best) || double.IsNaN(best))
            {
                return double.PositiveInfinity;
            }
            int steps = 2000;
            for (int i = 1; i <= steps; ++i)
            {
                best = Math.Max(best, Math.Abs(kernel.Value(new SdfVector(radius * i / steps, 0, 0))) + Math.Abs(edge));
            }
            return best * 1.0001;
        }

        public bool HasRigorousBound
        {
            get { return !double.IsInfinity(kernelGradientMaximum) && !double.IsInfinity(kernelMaximum); }
        }

        // The unit noise (variance 1) of one level at the position q of the isotropic space of that level, with its gradient there
        private double Level(SdfVector q, uint seed, out SdfVector gradient)
        {
            double sum = 0;
            double gx = 0, gy = 0, gz = 0;
            double cx = Math.Floor(q.x / radius), cy = Math.Floor(q.y / radius), cz = Math.Floor(q.z / radius);
            ScKernel kernel = covariance.kernel;
            double radiusSquared = radius * radius;
            for (int dz = -1; dz <= 1; ++dz)
            {
                for (int dy = -1; dy <= 1; ++dy)
                {
                    for (int dx = -1; dx <= 1; ++dx)
                    {
                        int ix = (int)cx + dx, iy = (int)cy + dy, iz = (int)cz + dz;
                        // (a cell that the sphere of the support around q does not touch has no impulse that counts)
                        double ex = Math.Max(0, Math.Max(ix * radius - q.x, q.x - (ix + 1) * radius));
                        double ey = Math.Max(0, Math.Max(iy * radius - q.y, q.y - (iy + 1) * radius));
                        double ez = Math.Max(0, Math.Max(iz * radius - q.z, q.z - (iz + 1) * radius));
                        if (ex * ex + ey * ey + ez * ez >= radiusSquared)
                        {
                            continue;
                        }
                        ScRandom random = new ScRandom(ScRandom.Hash((uint)ix, (uint)iy, (uint)iz, seed));
                        for (int k = 0; k < impulses; ++k)
                        {
                            double sx = (ix + random.Next()) * radius, sy = (iy + random.Next()) * radius, sz = (iz + random.Next()) * radius;
                            double w = weights == ScWeights.Bernoulli ? ((random.NextUInt() & 1) != 0 ? 1.0 : -1.0) : random.NextNormal();
                            SdfVector d = new SdfVector(q.x - sx, q.y - sy, q.z - sz);
                            if (d.LengthSquared() >= radiusSquared)
                            {
                                continue;
                            }
                            sum += w * (kernel.Value(d) - edge);
                            SdfVector g = kernel.Gradient(d);
                            gx += w * g.x;
                            gy += w * g.y;
                            gz += w * g.z;
                        }
                    }
                }
            }
            gradient = new SdfVector(gx * normalisation, gy * normalisation, gz * normalisation);
            return sum * normalisation;
        }

        private static uint LevelSeed(uint seed, int level)
        {
            return level == 0 ? seed : (uint)(((ulong)seed * 0x9E3779B1UL) ^ ((ulong)(uint)level * 0x85EBCA6BUL)) + (uint)level;
        }

        // The weights of the two levels of the multi-resolution noise (Lagae et al. 2011) that hold the scale: the variance of their sum is 1
        private void Levels(double scale, out int low, out double lowWeight, out double highWeight)
        {
            double level = Math.Log(scale) / logBase;
            low = (int)Math.Floor(level);
            double f = level - low;
            double norm = Math.Sqrt(1 - 2 * f + 2 * f * f);
            lowWeight = (1 - f) / norm;
            highWeight = f / norm;
        }

        // The unit noise at the world position p (the noise of the isotropic space of the kernel, whose gradient is mapped back by the transpose of the map)
        public double Noise(SdfVector p, uint seed, out SdfVector gradient)
        {
            if (covariance.IsStationary || covariance.lengthScaleField is ScConstantField)
            {
                double scale = covariance.lengthScaleField.At(p);
                double value = LevelAt(p, seed, scale, out gradient);
                return value;
            }
            // (the scale varies: the two levels that hold it, and the gradient of that value by central differences, the weights of the levels vary with the position)
            double local = covariance.lengthScaleField.At(p);
            double value2 = LevelAt(p, seed, local, out _);
            double h = 1e-3 * local / covariance.normBound;
            double gx = (LevelAt(p + new SdfVector(h, 0, 0), seed, covariance.lengthScaleField.At(p + new SdfVector(h, 0, 0)), out _) -
                         LevelAt(p - new SdfVector(h, 0, 0), seed, covariance.lengthScaleField.At(p - new SdfVector(h, 0, 0)), out _)) / (2 * h);
            double gy = (LevelAt(p + new SdfVector(0, h, 0), seed, covariance.lengthScaleField.At(p + new SdfVector(0, h, 0)), out _) -
                         LevelAt(p - new SdfVector(0, h, 0), seed, covariance.lengthScaleField.At(p - new SdfVector(0, h, 0)), out _)) / (2 * h);
            double gz = (LevelAt(p + new SdfVector(0, 0, h), seed, covariance.lengthScaleField.At(p + new SdfVector(0, 0, h)), out _) -
                         LevelAt(p - new SdfVector(0, 0, h), seed, covariance.lengthScaleField.At(p - new SdfVector(0, 0, h)), out _)) / (2 * h);
            gradient = new SdfVector(gx, gy, gz);
            return value2;
        }

        // The noise for a scale factor of the length: one level (the scale 1: the level 0 only), or the blend of two levels
        private double LevelAt(SdfVector p, uint seed, double scale, out SdfVector gradient)
        {
            if (covariance.lengthScaleField is ScConstantField)
            {
                // (a length scale that is constant: a factor of the map, one level)
                SdfVector q = covariance.worldToKernel.Multiply(p) / scale;
                SdfVector gi;
                double v = Level(q, seed, out gi);
                gradient = covariance.worldToKernel.MultiplyTranspose(gi) / scale;
                return v;
            }
            int low;
            double lowWeight, highWeight;
            Levels(scale, out low, out lowWeight, out highWeight);
            double baseScale = covariance.multiResolutionBase;
            double scaleLow = Math.Pow(baseScale, low), scaleHigh = scaleLow * baseScale;
            SdfVector gl, gh;
            double vl = Level(covariance.worldToKernel.Multiply(p) / scaleLow, LevelSeed(seed, low), out gl);
            double vh = Level(covariance.worldToKernel.Multiply(p) / scaleHigh, LevelSeed(seed, low + 1), out gh);
            gradient = lowWeight * covariance.worldToKernel.MultiplyTranspose(gl) / scaleLow + highWeight * covariance.worldToKernel.MultiplyTranspose(gh) / scaleHigh;
            return lowWeight * vl + highWeight * vh;
        }

        // The field f = mean + amplitude * noise and its gradient (the gradient of the whole product where the amplitude varies)
        public double Evaluate(SdfVector p, uint seed, out SdfVector gradient)
        {
            SdfVector noiseGradient;
            double noise = Noise(p, seed, out noiseGradient);
            double amplitude = covariance.AmplitudeAt(p);
            SdfVector meanGradient = mean.Gradient(p);
            gradient = meanGradient + amplitude * noiseGradient;
            if (!(covariance.amplitudeField is ScConstantField))
            {
                double h = 1e-3 / covariance.normBound;
                SdfVector amplitudeGradient = new SdfVector(
                    (covariance.AmplitudeAt(p + new SdfVector(h, 0, 0)) - covariance.AmplitudeAt(p - new SdfVector(h, 0, 0))) / (2 * h),
                    (covariance.AmplitudeAt(p + new SdfVector(0, h, 0)) - covariance.AmplitudeAt(p - new SdfVector(0, h, 0))) / (2 * h),
                    (covariance.AmplitudeAt(p + new SdfVector(0, 0, h)) - covariance.AmplitudeAt(p - new SdfVector(0, 0, h))) / (2 * h));
                gradient = gradient + noise * amplitudeGradient;
            }
            return mean.Value(p) + amplitude * noise;
        }

        public double Value(SdfVector p, uint seed)
        {
            SdfVector gradient;
            return Evaluate(p, seed, out gradient);
        }

        // The sums over the impulses that touch the box [lower, upper] of the isotropic space of a level: of the absolute weights (times the bound of the
        // kernel and of its gradient)
        private void Sums(SdfVector lowerWorld, SdfVector upperWorld, uint seed, double levelScale, out double valueSum, out double gradientSum, out double hessianSum)
        {
            // (the box of the world in the isotropic space: the bounds of its corners)
            double lx = double.MaxValue, ly = double.MaxValue, lz = double.MaxValue, ux = double.MinValue, uy = double.MinValue, uz = double.MinValue;
            for (int c = 0; c < 8; ++c)
            {
                SdfVector q = covariance.worldToKernel.Multiply(new SdfVector((c & 1) != 0 ? upperWorld.x : lowerWorld.x,
                                                                              (c & 2) != 0 ? upperWorld.y : lowerWorld.y,
                                                                              (c & 4) != 0 ? upperWorld.z : lowerWorld.z)) / levelScale;
                lx = Math.Min(lx, q.x);
                ly = Math.Min(ly, q.y);
                lz = Math.Min(lz, q.z);
                ux = Math.Max(ux, q.x);
                uy = Math.Max(uy, q.y);
                uz = Math.Max(uz, q.z);
            }
            int x0 = (int)Math.Floor((lx - radius) / radius), x1 = (int)Math.Floor((ux + radius) / radius);
            int y0 = (int)Math.Floor((ly - radius) / radius), y1 = (int)Math.Floor((uy + radius) / radius);
            int z0 = (int)Math.Floor((lz - radius) / radius), z1 = (int)Math.Floor((uz + radius) / radius);
            valueSum = 0;
            gradientSum = 0;
            hessianSum = 0;
            for (int iz = z0; iz <= z1; ++iz)
            {
                for (int iy = y0; iy <= y1; ++iy)
                {
                    for (int ix = x0; ix <= x1; ++ix)
                    {
                        double cx0 = Math.Max(0, Math.Max(ix * radius - ux, lx - (ix + 1) * radius));
                        double cy0 = Math.Max(0, Math.Max(iy * radius - uy, ly - (iy + 1) * radius));
                        double cz0 = Math.Max(0, Math.Max(iz * radius - uz, lz - (iz + 1) * radius));
                        if (cx0 * cx0 + cy0 * cy0 + cz0 * cz0 >= radius * radius)
                        {
                            continue;
                        }
                        ScRandom random = new ScRandom(ScRandom.Hash((uint)ix, (uint)iy, (uint)iz, seed));
                        for (int k = 0; k < impulses; ++k)
                        {
                            double sx = (ix + random.Next()) * radius, sy = (iy + random.Next()) * radius, sz = (iz + random.Next()) * radius;
                            double w = weights == ScWeights.Bernoulli ? ((random.NextUInt() & 1) != 0 ? 1.0 : -1.0) : random.NextNormal();
                            double dx = Math.Max(0, Math.Max(lx - sx, sx - ux)), dy = Math.Max(0, Math.Max(ly - sy, sy - uy)), dz = Math.Max(0, Math.Max(lz - sz, sz - uz));
                            if (dx * dx + dy * dy + dz * dz >= radius * radius)
                            {
                                continue;
                            }
                            double a = Math.Abs(w);
                            valueSum += a;
                            double beyond = Math.Sqrt(dx * dx + dy * dy + dz * dz);
                            gradientSum += a * covariance.kernel.MaximumGradientBeyond(beyond);
                            hessianSum += a * covariance.kernel.MaximumHessianBeyond(beyond);
                        }
                    }
                }
            }
            valueSum *= kernelMaximum * normalisation;
            gradientSum *= normalisation / levelScale * covariance.normBound;
            hessianSum *= normalisation / (levelScale * levelScale) * covariance.normBound * covariance.normBound;
        }

        // A bound of the Hessian of the field over the segment [a, b] (stationary fields: the mean and the impulses that touch its box; infinite for the others)
        public double SegmentHessian(SdfVector a, SdfVector b, uint seed)
        {
            if (!covariance.IsStationary || !HasRigorousBound)
            {
                return double.PositiveInfinity;
            }
            SdfVector lower = new SdfVector(Math.Min(a.x, b.x), Math.Min(a.y, b.y), Math.Min(a.z, b.z));
            SdfVector upper = new SdfVector(Math.Max(a.x, b.x), Math.Max(a.y, b.y), Math.Max(a.z, b.z));
            double meanHessian = mean.HessianBound(lower, upper);
            if (double.IsInfinity(meanHessian))
            {
                return meanHessian;
            }
            double v, g, hessian;
            Sums(lower, upper, seed, covariance.lengthScaleField.At(a), out v, out g, out hessian);
            return meanHessian + covariance.sigma * hessian;
        }

        // A bound of the length of the gradient of the field over the segment [a, b] of the world, from the impulses that touch its box: the
        // gradient of the mean and the gradient of the noise (the gradient of an amplitude and of the levels that vary included)
        public double SegmentLipschitz(SdfVector a, SdfVector b, uint seed)
        {
            SdfVector lower = new SdfVector(Math.Min(a.x, b.x), Math.Min(a.y, b.y), Math.Min(a.z, b.z));
            SdfVector upper = new SdfVector(Math.Max(a.x, b.x), Math.Max(a.y, b.y), Math.Max(a.z, b.z));
            double meanLipschitz = mean.Lipschitz();
            if (covariance.IsStationary)
            {
                double v, g, hs;
                Sums(lower, upper, seed, covariance.lengthScaleField.At(a), out v, out g, out hs);
                return meanLipschitz + covariance.sigma * g;
            }
            double length = (b - a).Length();
            double scaleMin = covariance.lengthScaleField.Minimum(), scaleMax = covariance.lengthScaleField.Maximum();
            if (!(covariance.lengthScaleField is ScConstantField))
            {
                // (the scales that the segment holds: those at its ends, and the rate of change over its length)
                double sa = covariance.lengthScaleField.At(a), sb = covariance.lengthScaleField.At(b);
                double slack = covariance.lengthScaleField.Lipschitz() * length;
                scaleMin = Math.Max(scaleMin, Math.Min(sa, sb) - slack);
                scaleMax = Math.Min(scaleMax, Math.Max(sa, sb) + slack);
            }
            double amplitudeMax = covariance.sigma * covariance.amplitudeField.Maximum();
            double amplitudeLipschitz = covariance.sigma * covariance.amplitudeField.Lipschitz();
            double noiseValue = 0, noiseGradient = 0;
            if (covariance.lengthScaleField is ScConstantField)
            {
                double s = covariance.lengthScaleField.At(a);
                double v, g, hs;
                Sums(lower, upper, seed, s, out v, out g, out hs);
                noiseValue = v;
                noiseGradient = g;
                double levelRate = 0;
                return meanLipschitz + amplitudeMax * (noiseGradient + levelRate * noiseValue) + amplitudeLipschitz * noiseValue;
            }
            int lowLevel = (int)Math.Floor(Math.Log(scaleMin) / logBase), highLevel = (int)Math.Floor(Math.Log(scaleMax) / logBase) + 1;
            for (int level = lowLevel; level <= highLevel; ++level)
            {
                double v, g, hs;
                Sums(lower, upper, LevelSeed(seed, level), Math.Pow(covariance.multiResolutionBase, level), out v, out g, out hs);
                noiseValue += v;
                noiseGradient += g;
            }
            // (the weights of the levels vary at the rate of the level index, which is the log of the scale over the log of the base; the derivative of a weight
            // over the blend parameter is at most 1.7)
            double rate = 1.7 * covariance.lengthScaleField.Lipschitz() / (scaleMin * logBase);
            return meanLipschitz + amplitudeMax * (noiseGradient + rate * noiseValue) + amplitudeLipschitz * noiseValue;
        }
    }
}
