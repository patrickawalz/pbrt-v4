// (not in pbrt-v4) The airglow: the faint light of the night sky that comes from shells of the upper atmosphere, as a medium that emits.
//
//   MakeNamedMedium "airglow" "string type" "airglow" "point3 p0" [...] "point3 p1" [...] "float metersperunit" 1000
//
// Each feature is a Gaussian shell around the planet, at an altitude and of a thickness, with the brightness that the shell has seen
// from below, straight up, in rayleighs (1 R is 1e10 photons m^-2 s^-1 over four pi sr: eps(h) = R 1e10 / (sigma sqrt(2 pi)) exp(...)
// photons m^-3 s^-1). The brightness of the sky towards the horizon (the van Rhijn effect: a longer path through a curved shell) and the
// horizon darkening or brightening of a shell at any altitude are not put in: they are what the renderer finds from the geometry.
// Waves (gravity waves: a plane wave across the sky) and patches (smooth noise) modulate the shells by a factor of mean one.
//
// The features: oi5577 (green line, 96 km, 8 km thick, 250 R), oi6300 (red lines, 250 km, 60 km, 100 R), na5890 (the sodium D lines, 92 km,
// 10 km, 40 R) and continuum (the broad nightglow of the visible, 90 km, 12 km, 1100 R in the 420 to 700 nm range); others by
// "float lines_<name>". Everything is a parameter: "float rayleighs_<name>", "float altitude_<name>" (km), "float width_<name>" (km,
// the full width at half maximum). The emission goes through the Medium interface, as the glow discharge and the aurora do.

using System;
using System.Collections.Generic;

namespace pbrt
{
    public sealed unsafe class AirglowMedium : Medium, IMajorantMedium<DDAMajorantIterator>
    {
        public sealed class Layer
        {
            public string name;
            public LineSpectrum spectrum;
            // the energy of a visible photon of the layer (J)
            public double photonEnergy;
            public double altitude, sigma, rayleighs;
        }

        public override string ToString()
        {
            return StringPrintf("[ AirglowMedium bounds: %s layers: %d ]", bounds, layers.Length);
        }

        public AirglowMedium(Layer[] layers, Bounds3f bounds, Transform renderFromMedium, double metersPerUnit, Point3f center, double planetRadius,
                             Float controlSamples, double voxelSize, Allocator alloc)
        {
            this.layers = layers;
            this.bounds = bounds;
            this.renderFromMedium = renderFromMedium;
            mpu = metersPerUnit;
            centre = center;
            this.planetRadius = planetRadius;
            phase = new HGPhaseFunction(0f);
            // (the collisions that gather the emission: `controlSamples` across a voxel)
            majorant = (Float)(controlSamples * mpu / voxelSize);
            absorption = 1e-6f * majorant;
            Vector3f extent = bounds.Diagonal();
            double cell = Math.Max(voxelSize / mpu, Math.Max(extent.x, Math.Max(extent.y, extent.z)) / 96);
            Point3i res = new Point3i(Math.Clamp((int)Math.Ceiling(extent.x / cell), 1, 96), Math.Clamp((int)Math.Ceiling(extent.y / cell), 1, 96),
                                      Math.Clamp((int)Math.Ceiling(extent.z / cell), 1, 96));
            majorantGrid = new MajorantGrid(bounds, res, alloc);
            for (int z = 0; z < res.z; ++z)
            {
                for (int y = 0; y < res.y; ++y)
                {
                    for (int x = 0; x < res.x; ++x)
                    {
                        Bounds3f unit = majorantGrid.VoxelBounds(x, y, z);
                        double low, high;
                        AltitudeRange(bounds.Lerp(unit.pMin), bounds.Lerp(unit.pMax), out low, out high);
                        bool on = false;
                        foreach (Layer layer in layers)
                        {
                            on |= layer.rayleighs > 0 && high >= layer.altitude - 6 * layer.sigma && low <= layer.altitude + 6 * layer.sigma;
                        }
                        majorantGrid.Set(x, y, z, on ? 1 : 0);
                    }
                }
            }
        }

        // The least and the greatest altitude (m) over a box of the space of the medium: the distances from the centre of the planet to the
        // nearest point and to the farthest corner
        private void AltitudeRange(Point3f low, Point3f high, out double least, out double greatest)
        {
            double dx = Math.Max(Math.Max(low.x - centre.x, centre.x - high.x), 0);
            double dy = Math.Max(Math.Max(low.y - centre.y, centre.y - high.y), 0);
            double dz = Math.Max(Math.Max(low.z - centre.z, centre.z - high.z), 0);
            least = Math.Sqrt(dx * dx + dy * dy + dz * dz) * mpu - planetRadius;
            double fx = Math.Max(Math.Abs(low.x - centre.x), Math.Abs(high.x - centre.x));
            double fy = Math.Max(Math.Abs(low.y - centre.y), Math.Abs(high.y - centre.y));
            double fz = Math.Max(Math.Abs(low.z - centre.z), Math.Abs(high.z - centre.z));
            greatest = Math.Sqrt(fx * fx + fy * fy + fz * fz) * mpu - planetRadius;
        }

        // The waves and the patches: a plane wave across the sky (wavelength in metres, depth 0 to 1, phase, direction in x and z) and smooth
        // noise (size in metres, depth 0 to 1)
        public void SetModulation(double waveLengthMetres, double depth, double phaseRadians, double dx, double dz, double patchSizeMetres, double patchDepthValue, int seed)
        {
            waveLength = waveLengthMetres;
            waveDepth = depth;
            wavePhase = phaseRadians;
            double l = Math.Sqrt(dx * dx + dz * dz);
            waveX = l > 0 ? dx / l : 1;
            waveZ = l > 0 ? dz / l : 0;
            patchSize = patchSizeMetres;
            patchDepth = patchDepthValue;
            patchSeed = seed;
        }

        private static double Hash(int x, int y, int seed)
        {
            uint h = (uint)(x * 374761393 + y * 668265263 + seed * 1274126177);
            h = (h ^ (h >> 13)) * 1274126177u;
            h ^= h >> 16;
            return (h & 0xFFFFFF) / (double)0x1000000;
        }

        // The factor of the waves and the patches at a point (its largest is (1 + waveDepth)(1 + patchDepth))
        private double Modulation(Point3f p)
        {
            double factor = 1;
            double x = p.x * mpu, z = p.z * mpu;
            if (waveDepth > 0 && waveLength > 0)
            {
                factor += waveDepth * Math.Sin(2 * Math.PI * (x * waveX + z * waveZ) / waveLength + wavePhase);
            }
            if (patchDepth > 0 && patchSize > 0)
            {
                double u = x / patchSize, v = z / patchSize;
                int iu = (int)Math.Floor(u), iv = (int)Math.Floor(v);
                double fu = u - iu, fv = v - iv;
                fu = fu * fu * (3 - 2 * fu);
                fv = fv * fv * (3 - 2 * fv);
                double a = Hash(iu, iv, patchSeed), b = Hash(iu + 1, iv, patchSeed), c = Hash(iu, iv + 1, patchSeed), d = Hash(iu + 1, iv + 1, patchSeed);
                double noise = (a * (1 - fu) + b * fu) * (1 - fv) + (c * (1 - fu) + d * fu) * fv;
                factor *= 1 + patchDepth * (2 * noise - 1);
            }
            return Math.Max(factor, 0);
        }

        public double Altitude(Point3f p)
        {
            double dx = p.x - centre.x, dy = p.y - centre.y, dz = p.z - centre.z;
            return Math.Sqrt(dx * dx + dy * dy + dz * dz) * mpu - planetRadius;
        }

        // The emission rate (photons m^-3 s^-1) of a layer at a point of the space of the medium
        public double Emissivity(int k, Point3f p)
        {
            Layer layer = layers[k];
            double z = (Altitude(p) - layer.altitude) / layer.sigma;
            if (Math.Abs(z) >= 6)
            {
                return 0;
            }
            return layer.rayleighs * 1e10 / (layer.sigma * 2.5066282746310002) * Math.Exp(-0.5 * z * z) * Modulation(p);
        }

        // Medium Interface
        public override bool IsEmissive() { return true; }

        public override MediumProperties SamplePoint(Point3f p, SampledWavelengths lambda)
        {
            SampledSpectrum Le = new SampledSpectrum(0f);
            Point3f local = renderFromMedium.ApplyInverse(p);
            if (pbrt.Inside(local, bounds))
            {
                for (int k = 0; k < layers.Length; ++k)
                {
                    double rate = Emissivity(k, local);
                    if (rate > 0)
                    {
                        // (sigma_a Le is the emission coefficient: radiance per scene unit of path)
                        double scale = 683.002 / (4 * Math.PI) * mpu * rate * layers[k].photonEnergy / absorption;
                        Le += layers[k].spectrum.Sample(lambda) * (Float)scale;
                    }
                }
            }
            return new MediumProperties { sigma_a = new SampledSpectrum(absorption), sigma_s = new SampledSpectrum(0f), phase = phase, Le = Le };
        }

        public DDAMajorantIterator SampleRay(Ray ray, Float raytMax, SampledWavelengths lambda)
        {
            ray = renderFromMedium.ApplyInverse(ray, &raytMax);
            Float tMin, tMax;
            if (!bounds.IntersectP(ray.o, ray.d, raytMax, &tMin, &tMax))
                return new DDAMajorantIterator();
            return new DDAMajorantIterator(ray, tMin, tMax, majorantGrid, new SampledSpectrum(majorant));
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
            return new SampledSpectrum(majorant);
        }

        // The constant spectrum of the luminance of a rate of emission (what the light samplers weigh the light by)
        private double EquivalentOf(int k, double rate)
        {
            return rate * layers[k].photonEnergy * layers[k].spectrum.LuminousEfficacy() * mpu / (4 * Math.PI * CIE_Y_integral);
        }

        public override SampledSpectrum EmissionForPower(Point3f p, SampledWavelengths lambda, Float time)
        {
            Point3f local = renderFromMedium.ApplyInverse(p);
            double sum = 0;
            for (int k = 0; k < layers.Length; ++k)
            {
                sum += EquivalentOf(k, Emissivity(k, local));
            }
            return new SampledSpectrum((Float)sum);
        }

        // A bound of the emission over a box of the unit cube of the bounds: the greatest rate of each shell over the altitudes of the box, with
        // the greatest factor of the waves and the patches
        public override Float EmissionBoundUnit(Bounds3f unitBox)
        {
            double low, high;
            AltitudeRange(bounds.Lerp(unitBox.pMin), bounds.Lerp(unitBox.pMax), out low, out high);
            double most = 1 + waveDepth, patches = 1 + patchDepth;
            double sum = 0;
            for (int k = 0; k < layers.Length; ++k)
            {
                Layer layer = layers[k];
                double nearest = layer.altitude < low ? low : layer.altitude > high ? high : layer.altitude;
                double z = (nearest - layer.altitude) / layer.sigma;
                if (Math.Abs(z) >= 6)
                {
                    continue;
                }
                double rate = layer.rayleighs * 1e10 / (layer.sigma * 2.5066282746310002) * Math.Exp(-0.5 * z * z) * most * patches;
                sum += EquivalentOf(k, rate);
            }
            return (Float)sum;
        }

        public int LayerCount { get { return layers.Length; } }

        public Layer GetLayer(int k) { return layers[k]; }

        // Whether the grid of majorants is on at a point of the space of the medium
        public bool MajorantOn(Point3f local)
        {
            Vector3f o = bounds.Offset(local);
            Point3i res = majorantGrid.res;
            int x = Math.Min(Math.Max((int)(o.x * res.x), 0), res.x - 1);
            int y = Math.Min(Math.Max((int)(o.y * res.y), 0), res.y - 1);
            int z = Math.Min(Math.Max((int)(o.z * res.z), 0), res.z - 1);
            return majorantGrid.Lookup(x, y, z) > 0;
        }

        // The medium of a scene description
        public static AirglowMedium Create(ParameterDictionary parameters, Transform renderFromMedium, FileLoc loc, Allocator alloc)
        {
            Point3f p0 = parameters.GetOnePoint3f("p0", new Point3f(0, 0, 0));
            Point3f p1 = parameters.GetOnePoint3f("p1", new Point3f(0, 0, 0));
            if (!(p1.x > p0.x) || !(p1.y > p0.y) || !(p1.z > p0.z))
            {
                ErrorExit(loc, "\"airglow\": \"point3 p0\" and \"point3 p1\" are the box of the medium, p1 above p0 in every coordinate.");
            }
            Float metersPerUnit = parameters.GetOneFloat("metersperunit", 1f);
            Float planetRadius = parameters.GetOneFloat("planetradius", 6371000f);
            Float controlSamples = parameters.GetOneFloat("controlsamples", 8f);
            Float voxelSize = parameters.GetOneFloat("voxelsize", 25f);
            Float fraction = parameters.GetOneFloat("wavelengthfraction", 0.5f);
            Float temperature = parameters.GetOneFloat("temperature", 200f);
            if (!(metersPerUnit > 0) || !(planetRadius > 0) || !(controlSamples > 0) || !(voxelSize > 0) || !(fraction >= 0) || !(fraction < 1) || !(temperature > 0))
            {
                ErrorExit(loc, "\"airglow\": \"metersperunit\", \"planetradius\", \"controlsamples\", \"voxelsize\" and \"temperature\" must be positive and \"wavelengthfraction\" 0 to 1.");
            }
            Point3f center = parameters.GetOnePoint3f("center", new Point3f(0, (Float)(-planetRadius / metersPerUnit), 0));

            List<string> names = parameters.GetStringArray("features");
            if (names.Count == 0)
            {
                names = new List<string> { "oi5577", "oi6300", "na5890", "continuum" };
            }
            Layer[] layers = new Layer[names.Count];
            for (int k = 0; k < names.Count; ++k)
            {
                layers[k] = MakeLayer(parameters, loc, names[k], temperature);
            }
            AirglowMedium medium = new AirglowMedium(layers, new Bounds3f(p0, p1), renderFromMedium, metersPerUnit, center, planetRadius, controlSamples, voxelSize * 1000.0, alloc);

            List<Float> waveDirection = parameters.GetFloatArray("wavedirection");
            medium.SetModulation(parameters.GetOneFloat("wavelength", 0f) * 1000.0, parameters.GetOneFloat("wavedepth", 0f), parameters.GetOneFloat("wavephase", 0f),
                                 waveDirection.Count >= 2 ? waveDirection[0] : 1, waveDirection.Count >= 2 ? waveDirection[1] : 0,
                                 parameters.GetOneFloat("patchsize", 0f) * 1000.0, parameters.GetOneFloat("patchdepth", 0f), parameters.GetOneInt("seed", 1));
            double wd = parameters.GetOneFloat("wavedepth", 0f), pd = parameters.GetOneFloat("patchdepth", 0f);
            if (!(wd >= 0) || !(wd < 1) || !(pd >= 0) || !(pd < 1))
            {
                ErrorExit(loc, "\"airglow\": \"wavedepth\" and \"patchdepth\" are 0 to below 1.");
            }

            double total = 0;
            for (int k = 0; k < layers.Length; ++k)
            {
                total += layers[k].rayleighs;
                if (layers[k].rayleighs > 0)
                {
                    SpectralLineSampling.Add(layers[k].spectrum.centre, layers[k].spectrum.width, layers[k].spectrum.share, fraction);
                }
            }
            if (parameters.GetOneBool("emission_nee", true) && total > 0)
            {
                medium.EnableEmissionSampling(parameters.GetOneInt("emission_nee_res", 32), parameters.GetOneBool("emission_fnee", false));
            }
            return medium;
        }

        private static Layer MakeLayer(ParameterDictionary parameters, FileLoc loc, string name, double temperature)
        {
            Layer layer = new Layer();
            layer.name = name;
            double altitude, width, rayleighs;
            if (name == "oi5577")
            {
                layer.spectrum = new LineSpectrum(new List<double> { 557.73 }, new List<double> { 1 }, 15.999, temperature);
                altitude = 96; width = 8; rayleighs = 250;
            }
            else if (name == "oi6300")
            {
                layer.spectrum = new LineSpectrum(new List<double> { 630.03, 636.38, 639.17 }, new List<double> { 0.7487, 0.2480, 0.0033 }, 15.999, temperature);
                altitude = 250; width = 60; rayleighs = 100;
            }
            else if (name == "na5890")
            {
                // (the D lines, in the ratio of their statistical weights in an optically thin gas)
                layer.spectrum = new LineSpectrum(new List<double> { 588.995, 589.592 }, new List<double> { 2.0 / 3.0, 1.0 / 3.0 }, 22.990, temperature);
                altitude = 92; width = 10; rayleighs = 40;
            }
            else if (name == "continuum")
            {
                // (the pseudo-continuum of the nightglow, flat in photons per nanometre from 420 to 700 nm, as Gaussians of 10 nm)
                List<double> centres = new List<double>(), strengths = new List<double>(), widths = new List<double>();
                for (double c = 420; c <= 700; c += 14)
                {
                    centres.Add(c);
                    strengths.Add(1 / c);
                    widths.Add(10);
                }
                layer.spectrum = new LineSpectrum(centres, strengths, widths);
                altitude = 90; width = 12; rayleighs = 1100;
            }
            else
            {
                List<Float> lines = parameters.GetFloatArray("lines_" + name);
                if (lines.Count == 0 || lines.Count % 2 != 0)
                {
                    ErrorExit(loc, $"{name}: airglow feature unknown (oi5577, oi6300, na5890, continuum) and no \"float lines_{name}\" (pairs of a wavelength in nm and a share of the photons) was given.");
                }
                List<double> centres = new List<double>(), strengths = new List<double>();
                for (int i = 0; i < lines.Count; i += 2)
                {
                    centres.Add(lines[i]);
                    strengths.Add(lines[i + 1] / lines[i]);
                }
                layer.spectrum = new LineSpectrum(centres, strengths, parameters.GetOneFloat("mass_" + name, 15.999f), temperature);
                altitude = 90; width = 10; rayleighs = 100;
            }
            rayleighs = parameters.GetOneFloat("rayleighs_" + name, (Float)rayleighs);
            altitude = parameters.GetOneFloat("altitude_" + name, (Float)altitude);
            width = parameters.GetOneFloat("width_" + name, (Float)width);
            if (!(rayleighs >= 0) || !(altitude > 0) || !(width > 0))
            {
                ErrorExit(loc, $"{name}: \"rayleighs_\" must not be negative, \"altitude_\" and \"width_\" must be positive.");
            }
            layer.rayleighs = rayleighs;
            layer.altitude = altitude * 1000.0;
            layer.sigma = width * 1000.0 / 2.3548200450309493;
            // The energy of a visible photon of the layer: the harmonic mean of the energies of its lines, by their radiant shares
            double perJoule = 0;
            for (int i = 0; i < layer.spectrum.centre.Length; ++i)
            {
                perJoule += layer.spectrum.share[i] * layer.spectrum.centre[i] * 1e-9 / 1.98644586e-25;
            }
            layer.photonEnergy = 1 / perJoule;
            return layer;
        }

        private Layer[] layers;
        private Bounds3f bounds;
        private Transform renderFromMedium;
        private double mpu, planetRadius;
        private Point3f centre;
        private Float majorant, absorption;
        private HGPhaseFunction phase;
        private MajorantGrid majorantGrid;
        // the waves and the patches
        private double waveLength, waveDepth, wavePhase, waveX = 1, waveZ, patchSize, patchDepth;
        private int patchSeed;
    }
}
