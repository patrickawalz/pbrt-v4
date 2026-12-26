// (not in pbrt-v4) The flame as a medium: soot that glows as a blackbody and absorbs, and the blue light of the reaction zone.
//
//   MakeNamedMedium "flame" "string type" "flame" "string shape" "candle" "float height" 0.04 "float radius" 0.005 "float temperature" 1500
//
// Two sources, each by its own physics:
//   * the soot: a volume fraction f_v(x) of particles that absorb with a coefficient sigma_a(lambda) = K f_v 550 nm / lambda (the soot of
//     a flame absorbs as the inverse of the wavelength, to a good approximation) and, by Kirchhoff, emit sigma_a B(lambda, T) with the
//     Planck radiance at the temperature of the gas there. The yellow of a candle is not painted: it is the blackbody curve at 1300 to
//     1500 K, seen through the absorption of its own soot, so it turns orange and dark where the flame is thick or cold.
//   * the reaction zone: the chemiluminescence of CH (431 nm) and of C2 (the Swan bands, 474, 516 and 564 nm) in a thin shell at the base
//     of the flame, the blue of a candle and of a gas burner. It is an emission without a temperature: j (W m^-3 sr^-1) times the
//     spectrum of the bands.
// The shape is a teardrop ("candle") or a tapering torch ("torch"), with turbulence that bends the axis and the surface. The soot volume
// fraction (sootscale) is the single knob that turns a yellow candle into a blue burner: with little soot there is almost no blackbody.
// Units: the radiance convention of the other emitters (683 times the radiance in W m^-2 sr^-1 nm^-1).

using System;
using System.Collections.Generic;

namespace pbrt
{
    public sealed unsafe class FlameMedium : Medium, IMajorantMedium<DDAMajorantIterator>
    {
        public override string ToString()
        {
            return StringPrintf("[ FlameMedium bounds: %s height: %f radius: %f ]", bounds, height, radius);
        }

        // `height`, `radius`: the flame in scene units, its base at the origin of the medium and its axis along y
        public FlameMedium(Bounds3f bounds, Transform renderFromMedium, double metersPerUnit, string shape, double height, double radius, double temperature, double sootAbsorption,
                           double sootScale, double blueEmission, double turbulence, double turbulenceFrequency, int seed, LineSpectrum blueSpectrum, Float controlSamples, Allocator alloc)
        {
            this.bounds = bounds;
            this.renderFromMedium = renderFromMedium;
            mpu = metersPerUnit;
            torch = shape == "torch";
            this.height = height;
            this.radius = radius;
            this.temperature = temperature;
            // (per scene unit: sigma_a at 550 nm, for a soot volume fraction of one)
            sootK = sootAbsorption * mpu * sootScale;
            blueJ = blueEmission * mpu;
            this.turbulence = turbulence;
            frequency = turbulenceFrequency;
            this.seed = seed;
            this.blueSpectrum = blueSpectrum;
            blueEfficacy = blueSpectrum.LuminousEfficacy();
            phase = new HGPhaseFunction(0f);
            BuildTable();

            // The grid of majorants: the largest absorption in a voxel, from dense samples of it and of the voxels around it. The soot is smooth;
            // the blue shell has a compact support of 0.08 of the radius, which the voxels (a tenth of the radius) and the dilation cover.
            Vector3f extent = bounds.Diagonal();
            double cell = radius / 10;
            Point3i res = new Point3i(Math.Clamp((int)Math.Ceiling(extent.x / cell), 1, 96), Math.Clamp((int)Math.Ceiling(extent.y / cell), 1, 96),
                                      Math.Clamp((int)Math.Ceiling(extent.z / cell), 1, 96));
            majorantGrid = new MajorantGrid(bounds, res, alloc);
            float[] raw = new float[res.x * res.y * res.z];
            double blueFloor = controlSamples / (0.12 * radius);
            blueMajorant = blueFloor;
            double largest = 0;
            for (int z = 0; z < res.z; ++z)
            {
                for (int y = 0; y < res.y; ++y)
                {
                    for (int x = 0; x < res.x; ++x)
                    {
                        Bounds3f unit = majorantGrid.VoxelBounds(x, y, z);
                        Point3f low = bounds.Lerp(unit.pMin), high = bounds.Lerp(unit.pMax);
                        double most = 0;
                        const int N = 7;
                        for (int k = 0; k < N; ++k)
                        {
                            for (int j = 0; j < N; ++j)
                            {
                                for (int i = 0; i < N; ++i)
                                {
                                    Point3f p = new Point3f(low.x + (high.x - low.x) * i / (N - 1), low.y + (high.y - low.y) * j / (N - 1), low.z + (high.z - low.z) * k / (N - 1));
                                    double fv, t, blue;
                                    Field(p, out fv, out t, out blue);
                                    double m = Math.Max(1.6 * fv * sootK, blue > 0 ? blueFloor : 0);
                                    most = Math.Max(most, m);
                                }
                            }
                        }
                        raw[x + res.x * (y + res.y * z)] = (float)most;
                        largest = Math.Max(largest, most);
                    }
                }
            }
            // (dilated by a voxel in every direction)
            for (int z = 0; z < res.z; ++z)
            {
                for (int y = 0; y < res.y; ++y)
                {
                    for (int x = 0; x < res.x; ++x)
                    {
                        float most = 0;
                        for (int dz = -1; dz <= 1; ++dz)
                        {
                            for (int dy = -1; dy <= 1; ++dy)
                            {
                                for (int dx = -1; dx <= 1; ++dx)
                                {
                                    int ix = x + dx, iy = y + dy, iz = z + dz;
                                    if (ix >= 0 && iy >= 0 && iz >= 0 && ix < res.x && iy < res.y && iz < res.z)
                                    {
                                        most = Math.Max(most, raw[ix + res.x * (iy + res.y * iz)]);
                                    }
                                }
                            }
                        }
                        majorantGrid.Set(x, y, z, most);
                    }
                }
            }
            majorantLargest = (Float)(largest * 1.0000001);
            // (the equivalent luminance at the hottest soot: what the floor of the light density is a fraction of)
            peakEquivalent = Math.Max(sootK * Table(temperature) * 0.5, blueJ * blueEfficacy / CIE_Y_integral * 0.5);
        }

        // G(T) = 683.002 integral of (550 nm / lambda) B(lambda, T) y(lambda) dlambda / CIE_Y_integral, B per nanometre
        private void BuildTable()
        {
            table = new double[TableCount];
            for (int i = 0; i < TableCount; ++i)
            {
                double t = TableLow + (TableHigh - TableLow) * i / (TableCount - 1);
                double sum = 0;
                for (double lambda = 360; lambda <= 830; lambda += 5)
                {
                    sum += 550.0 / lambda * pbrt.Blackbody((Float)lambda, (Float)t) * 1e-9 * Spectra.Y().Evaluate((Float)lambda) * 5;
                }
                table[i] = 683.002 * sum / CIE_Y_integral;
            }
        }

        private const int TableCount = 256;
        private const double TableLow = 300, TableHigh = 4000;

        private double Table(double t)
        {
            double x = (Math.Min(Math.Max(t, TableLow), TableHigh) - TableLow) / (TableHigh - TableLow) * (TableCount - 1);
            int i = Math.Min((int)x, TableCount - 2);
            return table[i] * (1 - (x - i)) + table[i + 1] * (x - i);
        }

        private static double Hash(int x, int y, int z, int seed)
        {
            uint h = (uint)(x * 374761393 + y * 668265263 + z * 1013904223 + seed * 1274126177);
            h = (h ^ (h >> 13)) * 1274126177u;
            h ^= h >> 16;
            return (h & 0xFFFFFF) / (double)0x1000000;
        }

        // Smooth noise of 0 to 1
        private double Noise(double x, double y, double z, int offset)
        {
            int ix = (int)Math.Floor(x), iy = (int)Math.Floor(y), iz = (int)Math.Floor(z);
            double fx = x - ix, fy = y - iy, fz = z - iz;
            fx = fx * fx * (3 - 2 * fx);
            fy = fy * fy * (3 - 2 * fy);
            fz = fz * fz * (3 - 2 * fz);
            double sum = 0;
            for (int c = 0; c < 8; ++c)
            {
                int dx = c & 1, dy = (c >> 1) & 1, dz = (c >> 2) & 1;
                sum += Hash(ix + dx, iy + dy, iz + dz, seed + offset) * (dx == 1 ? fx : 1 - fx) * (dy == 1 ? fy : 1 - fy) * (dz == 1 ? fz : 1 - fz);
            }
            return sum;
        }

        private static double Smooth(double a, double b, double x)
        {
            double t = Math.Min(Math.Max((x - a) / (b - a), 0), 1);
            return t * t * (3 - 2 * t);
        }

        // The soot volume fraction (0 to 1, of the largest), the temperature (K) and the blue weight (0 to 1) at a point of the space of the medium
        public void Field(Point3f p, out double fv, out double t, out double blue)
        {
            fv = t = blue = 0;
            double s = p.y / height;
            if (s <= 0 || s >= 1)
            {
                return;
            }
            // (the axis bends with the height and the surface is rough: turbulence)
            double ox = turbulence * radius * 2.0 * s * (Noise(s * frequency, 3.1, 0.5, 1) - 0.5) * 2;
            double oz = turbulence * radius * 2.0 * s * (Noise(s * frequency, 7.7, 1.5, 2) - 0.5) * 2;
            double dx = p.x - ox, dz = p.z - oz;
            double rho = Math.Sqrt(dx * dx + dz * dz);
            double r;
            if (torch)
            {
                r = radius * Math.Pow(1 - Math.Pow(s, 1.3), 0.9);
            }
            else
            {
                r = radius * Math.Pow(Math.Sin(Math.PI * Math.Pow(s, 0.7)), 0.8) * (1 - 0.15 * s);
            }
            double rough = 1 + turbulence * 0.5 * (Noise(p.x / radius * frequency, p.y / radius * frequency * 0.5, p.z / radius * frequency, 3) - 0.5);
            r *= rough;
            if (!(r > 0))
            {
                return;
            }
            double q = rho / r;
            if (q >= 1)
            {
                return;
            }
            // (soot forms in the middle of the flame and burns out at the tip)
            double vertical = Smooth(0.08, 0.35, s) * (1 - Smooth(0.65, 1.0, s));
            double radial = Math.Exp(-((q - 0.55) / 0.3) * ((q - 0.55) / 0.3)) * (1 - Math.Pow(q, 8));
            fv = vertical * radial;
            t = temperature * (0.88 + 0.12 * (1 - q * q)) * (1 - 0.3 * s * s);
            // (the reaction zone: a shell at the edge of the base with a compact support)
            double w = (q - 0.93) / 0.08;
            if (Math.Abs(w) < 1)
            {
                blue = (1 - w * w) * (1 - w * w) * (1 - Smooth(0.1, 0.6, s)) * Smooth(0.0, 0.08, s);
            }
        }

        // Medium Interface
        public override bool IsEmissive() { return true; }

        public override MediumProperties SamplePoint(Point3f p, SampledWavelengths lambda)
        {
            SampledSpectrum sigmaA = new SampledSpectrum(0f), Le = new SampledSpectrum(0f);
            Point3f local = renderFromMedium.ApplyInverse(p);
            if (pbrt.Inside(local, bounds))
            {
                double fv, t, blue;
                Field(local, out fv, out t, out blue);
                SampledSpectrum emission = new SampledSpectrum(0f);
                if (fv > 0)
                {
                    for (int i = 0; i < NSpectrumSamples; ++i)
                    {
                        Float l = lambda[i];
                        Float sigma = (Float)(fv * sootK * 550.0 / l);
                        sigmaA[i] = sigma;
                        emission[i] = sigma * (Float)(683.002e-9 * pbrt.Blackbody(l, (Float)t));
                    }
                }
                if (blue > 0 && blueJ > 0)
                {
                    // (a small absorption that carries the emission: the same constant in every wavelength; a hundred-thousandth of the floor)
                    Float carry = (Float)(1e-5 * blueMajorant);
                    SampledSpectrum bands = blueSpectrum.Sample(lambda);
                    for (int i = 0; i < NSpectrumSamples; ++i)
                    {
                        sigmaA[i] += carry;
                        emission[i] += carry * bands[i] * (Float)(683.002 * blueJ * blue / carry);
                    }
                }
                for (int i = 0; i < NSpectrumSamples; ++i)
                {
                    Le[i] = sigmaA[i] > 0 ? emission[i] / sigmaA[i] : 0;
                }
            }
            return new MediumProperties { sigma_a = sigmaA, sigma_s = new SampledSpectrum(0f), phase = phase, Le = Le };
        }

        public DDAMajorantIterator SampleRay(Ray ray, Float raytMax, SampledWavelengths lambda)
        {
            ray = renderFromMedium.ApplyInverse(ray, &raytMax);
            Float tMin, tMax;
            if (!bounds.IntersectP(ray.o, ray.d, raytMax, &tMin, &tMax))
                return new DDAMajorantIterator();
            return new DDAMajorantIterator(ray, tMin, tMax, majorantGrid, new SampledSpectrum(1f));
        }

        public override RayMajorantIterator SampleRay(Ray ray, Float tMax, SampledWavelengths lambda, ScratchBuffer buf)
        {
            return buf.Alloc(SampleRay(ray, tMax, lambda));
        }

        public override bool AggregateRegion(out Bounds3f mediumBounds, out Transform renderFromMedium, out MajorantGrid grid)
        {
            mediumBounds = bounds;
            renderFromMedium = this.renderFromMedium;
            grid = majorantGrid;
            return true;
        }

        public override SampledSpectrum AggregateExtinction(SampledWavelengths lambda)
        {
            return new SampledSpectrum(majorantLargest);
        }

        // The constant spectrum of the luminance that the medium emits at a point
        private double Equivalent(Point3f local)
        {
            double fv, t, blue;
            Field(local, out fv, out t, out blue);
            double sum = 0;
            if (fv > 0)
            {
                sum += fv * sootK * Table(t);
            }
            if (blue > 0)
            {
                sum += blueJ * blue * blueEfficacy / CIE_Y_integral;
            }
            return sum;
        }

        public override SampledSpectrum EmissionForPower(Point3f p, SampledWavelengths lambda, Float time)
        {
            return new SampledSpectrum((Float)Equivalent(renderFromMedium.ApplyInverse(p)));
        }

        // The density of the light: the greatest equivalent at 27 points of the box, never below a thousandth of the peak where the grid of
        // majorants says that there may be emission
        public override Float EmissionBoundUnit(Bounds3f unitBox)
        {
            Point3f low = bounds.Lerp(unitBox.pMin), high = bounds.Lerp(unitBox.pMax);
            Point3i res = majorantGrid.res;
            int x0 = Math.Max((int)Math.Floor(unitBox.pMin.x * res.x), 0), x1 = Math.Min((int)Math.Ceiling(unitBox.pMax.x * res.x) - 1, res.x - 1);
            int y0 = Math.Max((int)Math.Floor(unitBox.pMin.y * res.y), 0), y1 = Math.Min((int)Math.Ceiling(unitBox.pMax.y * res.y) - 1, res.y - 1);
            int z0 = Math.Max((int)Math.Floor(unitBox.pMin.z * res.z), 0), z1 = Math.Min((int)Math.Ceiling(unitBox.pMax.z * res.z) - 1, res.z - 1);
            bool any = false;
            for (int z = z0; z <= z1 && !any; ++z)
            {
                for (int y = y0; y <= y1 && !any; ++y)
                {
                    for (int x = x0; x <= x1; ++x)
                    {
                        if (majorantGrid.Lookup(x, y, z) > 0)
                        {
                            any = true;
                            break;
                        }
                    }
                }
            }
            if (!any)
            {
                return 0;
            }
            double most = 0;
            for (int k = 0; k < 3; ++k)
            {
                for (int j = 0; j < 3; ++j)
                {
                    for (int i = 0; i < 3; ++i)
                    {
                        Point3f p = new Point3f(low.x + (high.x - low.x) * i / 2, low.y + (high.y - low.y) * j / 2, low.z + (high.z - low.z) * k / 2);
                        most = Math.Max(most, Equivalent(p));
                    }
                }
            }
            return (Float)Math.Max(most, 1e-3 * peakEquivalent);
        }

        public Float Majorant(Point3f local)
        {
            Vector3f o = bounds.Offset(local);
            Point3i res = majorantGrid.res;
            int x = Math.Min(Math.Max((int)(o.x * res.x), 0), res.x - 1);
            int y = Math.Min(Math.Max((int)(o.y * res.y), 0), res.y - 1);
            int z = Math.Min(Math.Max((int)(o.z * res.z), 0), res.z - 1);
            return majorantGrid.Lookup(x, y, z);
        }

        // The absorption at 380 nm (the largest wavelength factor) and the carrier of the blue, as a bound would see them
        public double AbsorptionBound(Point3f local)
        {
            double fv, t, blue;
            Field(local, out fv, out t, out blue);
            return Math.Max(fv * sootK * 550.0 / 380.0, 0) + (blue > 0 ? 1e-5 * blueMajorant : 0);
        }

        public double SootK { get { return sootK; } }

        // The medium of a scene description
        public static FlameMedium Create(ParameterDictionary parameters, Transform renderFromMedium, FileLoc loc, Allocator alloc)
        {
            string shape = parameters.GetOneString("shape", "candle");
            if (shape != "candle" && shape != "torch")
            {
                ErrorExit(loc, $"{shape}: flame shape unknown (candle, torch).");
            }
            Float metersPerUnit = parameters.GetOneFloat("metersperunit", 1f);
            Float height = parameters.GetOneFloat("height", 0.04f);
            Float radius = parameters.GetOneFloat("radius", 0.005f);
            Float temperature = parameters.GetOneFloat("temperature", 1500f);
            Float sootAbsorption = parameters.GetOneFloat("sootabsorption", 400f);
            Float sootScale = parameters.GetOneFloat("sootscale", 1f);
            Float blueEmission = parameters.GetOneFloat("blueemission", 600f);
            Float turbulence = parameters.GetOneFloat("turbulence", 0.3f);
            Float frequency = parameters.GetOneFloat("turbulencefrequency", 3f);
            Float controlSamples = parameters.GetOneFloat("controlsamples", 4f);
            Float fraction = parameters.GetOneFloat("wavelengthfraction", 0.3f);
            if (!(metersPerUnit > 0) || !(height > 0) || !(radius > 0) || !(temperature > 300) || !(sootAbsorption >= 0) || !(sootScale >= 0) || !(blueEmission >= 0) ||
                !(turbulence >= 0) || !(frequency > 0) || !(controlSamples > 0) || !(fraction >= 0) || !(fraction < 1))
            {
                ErrorExit(loc, "\"flame\": \"metersperunit\", \"height\", \"radius\" and \"controlsamples\" must be positive, \"temperature\" above 300 K, the absorption, the scales and the turbulence not negative.");
            }
            // (the bands of the reaction zone: CH at 431 nm, the Swan bands of C2 at 474, 516 and 564 nm; the shares of the radiant power)
            LineSpectrum bands = new LineSpectrum(new List<double> { 431.5, 473.7, 516.5, 563.5 }, new List<double> { 0.55, 0.10, 0.30, 0.05 }, new List<double> { 3, 3, 3, 3 });
            Float box = 1.6f * radius;
            Bounds3f bounds = new Bounds3f(parameters.GetOnePoint3f("p0", new Point3f(-box, -0.05f * height, -box)), parameters.GetOnePoint3f("p1", new Point3f(box, 1.1f * height, box)));
            FlameMedium medium = new FlameMedium(bounds, renderFromMedium, metersPerUnit, shape, height, radius, temperature, sootAbsorption, sootScale, blueEmission, turbulence, frequency,
                                                 parameters.GetOneInt("seed", 1), bands, controlSamples, alloc);
            if (blueEmission > 0)
            {
                SpectralLineSampling.Add(bands.centre, bands.width, bands.share, fraction);
            }
            if (parameters.GetOneBool("emission_nee", true))
            {
                medium.EnableEmissionSampling(parameters.GetOneInt("emission_nee_res", 32), parameters.GetOneBool("emission_fnee", false));
            }
            return medium;
        }

        private Bounds3f bounds;
        private Transform renderFromMedium;
        private double mpu, height, radius, temperature, sootK, blueJ, blueEfficacy, turbulence, frequency, peakEquivalent, blueMajorant;
        private bool torch;
        private int seed;
        private LineSpectrum blueSpectrum;
        private double[] table;
        private Float majorantLargest;
        private HGPhaseFunction phase;
        private MajorantGrid majorantGrid;
    }
}
