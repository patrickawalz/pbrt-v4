// (not in pbrt-v4) The aurora as a medium that emits: a general emission volume of a planet's thermosphere, in which any
// aurora that is given can be rendered, and a reference model that makes one from a map of the precipitating electrons.
//
//   MakeNamedMedium "aurora" "string type" "aurora" "point3 p0" [...] "point3 p1" [...] ...
//
// What the medium holds, in the order of the physics (see docs/aurora.md):
//
//   1. the emission rates of the features of the aurora, in photons per cubic metre and second (isotropic), as
//        eps_k(x) = Q(footpoint(x)) P_k(h(x), E0(footpoint(x)))  +  G_k(x),
//      where the footpoint is where the magnetic field line through x meets a reference altitude, Q and E0 are the energy
//      flux (mW/m^2) and the characteristic energy (keV) of the electrons there, given as a map or made of arcs, P_k is the
//      altitude profile of a feature per unit flux (from the reference model, or given) and G_k is a grid of rates of any
//      source (a simulation)
//   2. the spectrum of each feature: the lines of the oxygen atom, the bands of molecular nitrogen, or any lines that are given
//   3. the emission of the whole through the interface of the media of the renderer: sigma_a Le, with the absorption at a
//      millionth of the majorant, which is the way of the glow discharge (glowdischarge.cs): every integrator, the exact
//      sampling of the lines and next event estimation work as they do there
//
// The reference model of P_k (AuroraKinetics) is a thermosphere in diffusive equilibrium (N2, O2 and O), the deposition of the
// energy of the electrons as a fraction of their range (Rees) and the states that emit, with their lifetimes and the quenching of
// the air: the green line of oxygen (O 1S, 0.7 s) is lost below 100 km, the red lines (O 1D, 110 s) below 200 km, and the bands of
// nitrogen are prompt. Units are those of the thermal emitters of the renderer: W m^-2 sr^-1 nm^-1 times 683. "metersperunit" is the
// size of a scene unit.

using System;
using System.Collections.Generic;
using System.Linq;

namespace pbrt
{
    // The air of the thermosphere, 60 to 860 km: temperature (Bates profile), and the number densities of N2, O2 and O in
    // diffusive equilibrium above 120 km, mixed below 100 km, with the column mass above each altitude
    public sealed class AuroraAtmosphere
    {
        public const int Species = 3;
        public static readonly double[] Mass = { 4.6518e-26, 5.3135e-26, 2.6568e-26 };
        public const double FirstAltitude = 60e3, Step = 1e3;
        public const int Count = 801;
        public const double Boltzmann = 1.380649e-23;

        // `reference`: the densities at 120 km (m^-3) of N2, O2 and O
        public AuroraAtmosphere(double exosphericTemperature, double planetRadius, double[] reference)
        {
            this.exosphericTemperature = exosphericTemperature;
            this.planetRadius = planetRadius;
            density = new double[Species][];
            for (int s = 0; s < Species; ++s)
            {
                density[s] = new double[Count];
            }
            int start = (int)((120e3 - FirstAltitude) / Step);
            for (int s = 0; s < Species; ++s)
            {
                density[s][start] = reference[s];
                // (up, then down: the slope of the logarithm of the density is -m g / (k T) - d ln T / d z)
                for (int i = start; i + 1 < Count; ++i)
                {
                    double z = FirstAltitude + i * Step;
                    density[s][i + 1] = density[s][i] * Math.Exp(Slope(s, z + 0.5 * Step) * Step);
                }
                for (int i = start; i > 0; --i)
                {
                    double z = FirstAltitude + i * Step;
                    density[s][i - 1] = density[s][i] * Math.Exp(-Slope(s, z - 0.5 * Step) * Step);
                }
            }
            // (the atomic oxygen falls below 97 km: it recombines)
            for (int i = 0; i < Count; ++i)
            {
                double z = FirstAltitude + i * Step;
                if (z < 97e3)
                {
                    density[2][i] *= Math.Exp(-(97e3 - z) / 3e3);
                }
            }
            massDensity = new double[Count];
            for (int i = 0; i < Count; ++i)
            {
                for (int s = 0; s < Species; ++s)
                {
                    massDensity[i] += density[s][i] * Mass[s];
                }
            }
            // (the mass of the column above: the integral to the top and a tail of one scale height)
            columnMass = new double[Count];
            double top = FirstAltitude + (Count - 1) * Step;
            double scale = Boltzmann * Temperature(top) / (Mass[2] * Gravity(top));
            columnMass[Count - 1] = massDensity[Count - 1] * scale;
            for (int i = Count - 2; i >= 0; --i)
            {
                columnMass[i] = columnMass[i + 1] + 0.5 * (massDensity[i] + massDensity[i + 1]) * Step;
            }
        }

        public double Gravity(double z)
        {
            double r = planetRadius / (planetRadius + z);
            return 9.80665 * r * r;
        }

        // The temperature (K): the mesopause, a quadratic rise to 355 K at 120 km (about 250 K at 110 km) and the Bates profile above
        public double Temperature(double z)
        {
            if (z <= 100e3)
            {
                return 190;
            }
            if (z < 120e3)
            {
                double x = (z - 100e3) / 20e3;
                return 190 + 65 * x + 100 * x * x;
            }
            double xi = (z - 120e3) * (planetRadius + 120e3) / (planetRadius + z);
            return exosphericTemperature - (exosphericTemperature - 355) * Math.Exp(-0.02e-3 * xi);
        }

        private double Slope(int species, double z)
        {
            double w = Math.Min(Math.Max((z - 100e3) / 10e3, 0), 1);
            double mass = w * Mass[species] + (1 - w) * 4.80e-26;
            double t = Temperature(z);
            double dlnT = (Temperature(z + 50) - Temperature(z - 50)) / (100 * t);
            return -mass * Gravity(z) / (Boltzmann * t) - dlnT;
        }

        private double Position(double z)
        {
            return Math.Min(Math.Max((z - FirstAltitude) / Step, 0), Count - 1 - 1e-9);
        }

        private double LogLookup(double[] values, double z)
        {
            double x = Position(z);
            int i = (int)x;
            double f = x - i;
            double a = values[i], b = values[i + 1];
            if (a > 0 && b > 0)
            {
                return Math.Exp(Math.Log(a) * (1 - f) + Math.Log(b) * f);
            }
            return a * (1 - f) + b * f;
        }

        // The number density (m^-3) of N2 (0), O2 (1) or O (2) at an altitude (m)
        public double Density(int species, double z) { return LogLookup(density[species], z); }

        public double MassDensity(double z) { return LogLookup(massDensity, z); }

        public double ColumnMass(double z) { return LogLookup(columnMass, z); }

        private double exosphericTemperature, planetRadius;
        private double[][] density;
        private double[] massDensity, columnMass;
    }

    // One feature of the aurora: its spectrum and the model of its altitude profile
    public sealed class AuroraFeature
    {
        public string name;
        // the lines or bands, with the radiant shares of the visible ones; the photon energy (J) of the visible lines per
        // photon of the feature (the photons of the feature outside the visible range are not in the spectrum)
        public LineSpectrum spectrum;
        public double photonEnergy;
        // the model: photons per ion pair, the rate of decay of the emitting state (1/s; 0 is prompt), the share of its decays
        // that are the feature, the rate coefficients (cm^3/s) of the quenching by N2, O2 and O
        public double yield, decay, branch = 1;
        public double[] quench = new double[3];
        // the altitude profile of the feature per mW/m^2 of electrons: photons m^-3 s^-1 against the energy (keV) and the altitude
        public float[] profile;
        public bool profileGiven;
        // the rates of a 3D grid of any source, photons m^-3 s^-1, added to the map model
        public AuroraGrid grid;
    }

    public sealed class AuroraGrid
    {
        public int nx, ny, nz;
        public float[] values;
        public Point3f p0, p1;
        public double Trilinear(Point3f p)
        {
            double x = (p.x - p0.x) / (p1.x - p0.x) * nx - 0.5;
            double y = (p.y - p0.y) / (p1.y - p0.y) * ny - 0.5;
            double z = (p.z - p0.z) / (p1.z - p0.z) * nz - 0.5;
            if (x < -0.5 || y < -0.5 || z < -0.5 || x > nx - 0.5 || y > ny - 0.5 || z > nz - 0.5)
            {
                return 0;
            }
            int ix = (int)Math.Floor(x), iy = (int)Math.Floor(y), iz = (int)Math.Floor(z);
            double fx = x - ix, fy = y - iy, fz = z - iz;
            double sum = 0;
            for (int c = 0; c < 8; ++c)
            {
                int dx = c & 1, dy = (c >> 1) & 1, dz = (c >> 2) & 1;
                int jx = Math.Min(Math.Max(ix + dx, 0), nx - 1), jy = Math.Min(Math.Max(iy + dy, 0), ny - 1), jz = Math.Min(Math.Max(iz + dz, 0), nz - 1);
                double w = (dx == 1 ? fx : 1 - fx) * (dy == 1 ? fy : 1 - fy) * (dz == 1 ? fz : 1 - fz);
                sum += w * values[jx + nx * (jy + ny * jz)];
            }
            return sum;
        }
    }

    // The reference model: the rates of the emission of a feature per unit flux of mono-energetic electrons, by altitude
    public static class AuroraKinetics
    {
        public const int EnergyNodes = 41;
        public const double LowestEnergy = 0.1, HighestEnergy = 100;
        public const double JoulesPerIonPair = 35 * 1.602176634e-19;

        private static double betaNormalisation = Double.NaN;
        private const double Alpha = 1.3, Beta = 2.2;

        // The share of the energy of the electrons that is deposited at a fraction s of their range, per unit of s: a beta
        // function that peaks at a third of the range (a stand-in for the function of Rees)
        public static double Dissipation(double s)
        {
            if (s <= 0 || s >= 1)
            {
                return 0;
            }
            if (double.IsNaN(betaNormalisation))
            {
                double sum = 0;
                const int Steps = 100000;
                for (int i = 0; i < Steps; ++i)
                {
                    double t = (i + 0.5) / Steps;
                    sum += Math.Pow(t, Alpha) * Math.Pow(1 - t, Beta) / Steps;
                }
                betaNormalisation = sum;
            }
            return Math.Pow(s, Alpha) * Math.Pow(1 - s, Beta) / betaNormalisation;
        }

        // The range (kg/m^2) of electrons of an energy (keV): Rees, 4.3e-6 + 5.36e-6 E^1.67 g/cm^2
        public static double Range(double energyKeV)
        {
            return 10 * (4.3e-6 + 5.36e-6 * Math.Pow(energyKeV, 1.67));
        }

        // Ion pairs per cubic metre and second per W/m^2 of mono-energetic electrons, at an altitude (m)
        public static double Ionisation(AuroraAtmosphere air, double energyKeV, double altitude)
        {
            double range = Range(energyKeV);
            double s = air.ColumnMass(altitude) / range;
            if (s >= 1)
            {
                return 0;
            }
            return air.MassDensity(altitude) * Dissipation(s) / range / JoulesPerIonPair;
        }

        public static double Energy(int node)
        {
            return LowestEnergy * Math.Pow(HighestEnergy / LowestEnergy, node / (double)(EnergyNodes - 1));
        }

        // The profile of a feature, EnergyNodes by AuroraAtmosphere.Count, photons m^-3 s^-1 per mW/m^2
        public static float[] Profile(AuroraAtmosphere air, AuroraFeature feature)
        {
            float[] table = new float[EnergyNodes * AuroraAtmosphere.Count];
            for (int e = 0; e < EnergyNodes; ++e)
            {
                double energy = Energy(e);
                for (int i = 0; i < AuroraAtmosphere.Count; ++i)
                {
                    double z = AuroraAtmosphere.FirstAltitude + i * AuroraAtmosphere.Step;
                    double production = feature.yield * Ionisation(air, energy, z) * 1e-3;
                    if (feature.decay > 0)
                    {
                        // (the state that emits decays or is quenched: the rate that is left is the share of its decays)
                        double loss = feature.decay;
                        for (int s = 0; s < AuroraAtmosphere.Species; ++s)
                        {
                            loss += feature.quench[s] * air.Density(s, z) * 1e-6;
                        }
                        production *= feature.decay * feature.branch / loss;
                    }
                    table[e * AuroraAtmosphere.Count + i] = (float)production;
                }
            }
            return table;
        }
    }

    // The medium: the emission of the aurora
    public sealed unsafe class AuroraMedium : Medium, IMajorantMedium<DDAMajorantIterator>
    {
        public const double PlanckLight = 1.98644586e-25;

        private enum FieldKind { Dipole, Radial, Uniform }

        private struct V
        {
            public double x, y, z;
            public V(double x, double y, double z) { this.x = x; this.y = y; this.z = z; }
            public static V operator +(V a, V b) { return new V(a.x + b.x, a.y + b.y, a.z + b.z); }
            public static V operator -(V a, V b) { return new V(a.x - b.x, a.y - b.y, a.z - b.z); }
            public static V operator *(double s, V a) { return new V(s * a.x, s * a.y, s * a.z); }
            public double Dot(V b) { return x * b.x + y * b.y + z * b.z; }
            public V Cross(V b) { return new V(y * b.z - z * b.y, z * b.x - x * b.z, x * b.y - y * b.x); }
            public double Length() { return Math.Sqrt(x * x + y * y + z * z); }
            public V Unit() { double l = Length(); return new V(x / l, y / l, z / l); }
        }

        public override string ToString()
        {
            return StringPrintf("[ AuroraMedium bounds: %s features: %d ]", bounds, features.Length);
        }

        public AuroraMedium(AuroraFeature[] features, AuroraAtmosphere air, Bounds3f bounds, Transform renderFromMedium, double metersPerUnit,
                            string field, Point3f center, double planetRadius, Vector3f axis, Vector3f north, Vector3f up, Vector3f fieldDirection,
                            double magneticLatitude, Point3f location, Point3f mapCentre, double referenceAltitude, double mapWidth, double mapHeight,
                            int mapNx, int mapNy, float[] flux, float[] energy, Float controlSamples, double voxelSize, Allocator alloc)
        {
            this.features = features;
            this.air = air;
            this.bounds = bounds;
            this.renderFromMedium = renderFromMedium;
            mpu = metersPerUnit;
            this.planetRadius = planetRadius;
            referenceRadius = planetRadius + referenceAltitude;
            referenceAltitudeMetres = referenceAltitude;
            this.mapWidth = mapWidth;
            this.mapHeight = mapHeight;
            this.mapNx = mapNx;
            this.mapNy = mapNy;
            this.flux = flux;
            this.energy = energy;
            phase = new HGPhaseFunction(0f);
            kind = field == "radial" ? FieldKind.Radial : field == "uniform" ? FieldKind.Uniform : FieldKind.Dipole;
            centre = new V(center.x * mpu, center.y * mpu, center.z * mpu);

            V locationV = new V(location.x * mpu, location.y * mpu, location.z * mpu);
            if (kind == FieldKind.Uniform)
            {
                upDirection = new V(up.x, up.y, up.z).Unit();
                V d = fieldDirection.x == 0 && fieldDirection.y == 0 && fieldDirection.z == 0 ? upDirection : new V(fieldDirection.x, fieldDirection.y, fieldDirection.z).Unit();
                direction = d;
                if (!(d.Dot(upDirection) > 0.05))
                {
                    ErrorExit("\"aurora\": the field lines of a \"uniform\" field must point up (their direction and \"up\" within 87 degrees).");
                }
                V n = new V(north.x, north.y, north.z);
                n = (n - n.Dot(upDirection) * upDirection).Unit();
                northDirection = n;
                eastDirection = upDirection.Cross(n).Unit();
            }
            else
            {
                V upHere = (locationV - centre).Unit();
                if (axis.x != 0 || axis.y != 0 || axis.z != 0)
                {
                    poleAxis = new V(axis.x, axis.y, axis.z).Unit();
                }
                else
                {
                    V n = new V(north.x, north.y, north.z);
                    n = (n - n.Dot(upHere) * upHere).Unit();
                    double lambda = magneticLatitude * Math.PI / 180;
                    poleAxis = (Math.Sin(lambda) * upHere + Math.Cos(lambda) * n).Unit();
                }
                // (the frame of the magnetic longitude: the meridian of the centre of the map)
                V centreFoot = Footpoint(new V(mapCentre.x * mpu, mapCentre.y * mpu, mapCentre.z * mpu));
                V xm = centreFoot - centreFoot.Dot(poleAxis) * poleAxis;
                if (!(xm.Length() > 1e-9))
                {
                    ErrorExit("\"aurora\": the centre of the map is on the magnetic pole.");
                }
                meridianX = xm.Unit();
                meridianY = meridianX.Cross(poleAxis);
                centreLatitude = Math.Asin(Math.Min(Math.Max(centreFoot.Dot(poleAxis), -1), 1));
            }
            if (kind == FieldKind.Uniform)
            {
                V centreHere = new V(mapCentre.x * mpu, mapCentre.y * mpu, mapCentre.z * mpu);
                V foot;
                double t0;
                FootUniform(centreHere, out foot, out t0);
                mapOrigin = foot;
            }

            // The mask of the map: where it is not zero, as a table of sums for a test of a rectangle
            sums = new int[(mapNx + 1) * (mapNy + 1)];
            for (int j = 0; j < mapNy; ++j)
            {
                for (int i = 0; i < mapNx; ++i)
                {
                    int on = flux[i + mapNx * j] > 0 ? 1 : 0;
                    sums[(i + 1) + (mapNx + 1) * (j + 1)] = on + sums[i + (mapNx + 1) * (j + 1)] + sums[(i + 1) + (mapNx + 1) * j] - sums[i + (mapNx + 1) * j];
                }
            }

            // The altitudes where a feature may emit (its profile or its grid is not zero somewhere)
            double lowest = double.MaxValue, highest = -double.MaxValue;
            foreach (AuroraFeature feature in features)
            {
                for (int i = 0; i < AuroraAtmosphere.Count; ++i)
                {
                    for (int e = 0; e < AuroraKinetics.EnergyNodes; ++e)
                    {
                        if (feature.profile[e * AuroraAtmosphere.Count + i] > 0)
                        {
                            double z = AuroraAtmosphere.FirstAltitude + i * AuroraAtmosphere.Step;
                            lowest = Math.Min(lowest, z);
                            highest = Math.Max(highest, z);
                            break;
                        }
                    }
                }
            }
            profileLow = lowest;
            profileHigh = highest;
            if (!(profileHigh > profileLow))
            {
                profileLow = 0;
                profileHigh = 1;
            }
            // (the collisions that gather the emission: `controlSamples` of them across a voxel, which is much thinner than the layer of the
            // aurora; a coarser density gathers a few strong collisions and is very noisy)
            majorant = (Float)(controlSamples * mpu / voxelSize);
            absorption = 1e-6f * majorant;

            // The grid of majorants, one where anything may emit, zero elsewhere
            Vector3f extent = bounds.Diagonal();
            double cellScene = voxelSize / mpu;
            Point3i res = new Point3i(Math.Clamp((int)Math.Ceiling(extent.x / cellScene), 4, 96), Math.Clamp((int)Math.Ceiling(extent.y / cellScene), 4, 96),
                                      Math.Clamp((int)Math.Ceiling(extent.z / cellScene), 4, 96));
            majorantGrid = new MajorantGrid(bounds, res, alloc);
            double[] power = new double[features.Length];
            for (int z = 0; z < res.z; ++z)
            {
                for (int y = 0; y < res.y; ++y)
                {
                    for (int x = 0; x < res.x; ++x)
                    {
                        Bounds3f unit = majorantGrid.VoxelBounds(x, y, z);
                        Point3f low = bounds.Lerp(unit.pMin), high = bounds.Lerp(unit.pMax);
                        majorantGrid.Set(x, y, z, VoxelMayEmit(low, high) ? 1 : 0);
                        // (the radiant power of each feature in the voxel, from the middle of it: what the lines are sampled by)
                        Point3f middle = low + 0.5f * (high - low);
                        double volume = (high.x - low.x) * (high.y - low.y) * (high.z - low.z) * mpu * mpu * mpu;
                        for (int k = 0; k < features.Length; ++k)
                        {
                            power[k] += Emissivity(k, middle) * features[k].photonEnergy * volume;
                        }
                    }
                }
            }
            featurePower = power;
            bounds3 = bounds;
        }

        // The point of the field line through `p` at the reference altitude, as a unit vector from the centre of the planet
        private V Footpoint(V p)
        {
            V r = p - centre;
            double radius = r.Length();
            V u = (1 / radius) * r;
            if (kind == FieldKind.Radial)
            {
                return u;
            }
            // (a dipole: r = L cos^2(latitude) on a field line, at the same longitude)
            double sinLat = u.Dot(poleAxis);
            double cos2 = 1 - sinLat * sinLat;
            double cos2Foot = Math.Min(referenceRadius / radius * cos2, 1);
            double sinFoot = Math.Sqrt(1 - cos2Foot) * (sinLat < 0 ? -1 : 1);
            V horizontal = u - sinLat * poleAxis;
            double horizontalLength = horizontal.Length();
            V h = horizontalLength > 1e-12 ? (1 / horizontalLength) * horizontal : new V(0, 0, 0);
            return Math.Sqrt(cos2Foot) * h + sinFoot * poleAxis;
        }

        private void FootUniform(V p, out V foot, out double t)
        {
            double altitude = (p - centre).Dot(upDirection) - planetRadius;
            t = (referenceAltitudeMetres - altitude) / direction.Dot(upDirection);
            foot = p + t * direction;
        }

        // The map coordinates (0 to 1) and the altitude (m) of a point of the medium; false if the field line has no footpoint
        private bool MapPosition(V p, out double u, out double v, out double altitude)
        {
            u = v = 0;
            if (kind == FieldKind.Uniform)
            {
                altitude = (p - centre).Dot(upDirection) - planetRadius;
                V foot;
                double t;
                FootUniform(p, out foot, out t);
                V d = foot - mapOrigin;
                u = 0.5 + d.Dot(eastDirection) / mapWidth;
                v = 0.5 + d.Dot(northDirection) / mapHeight;
                return true;
            }
            altitude = (p - centre).Length() - planetRadius;
            V f = Footpoint(p);
            double longitude = Math.Atan2(f.Dot(meridianY), f.Dot(meridianX));
            double latitude = Math.Asin(Math.Min(Math.Max(f.Dot(poleAxis), -1), 1));
            double east = referenceRadius * Math.Cos(centreLatitude) * longitude;
            double north = referenceRadius * (latitude - centreLatitude);
            u = 0.5 + east / mapWidth;
            v = 0.5 + north / mapHeight;
            return true;
        }

        private bool MapAny(double u0, double v0, double u1, double v1)
        {
            int i0 = (int)Math.Floor(u0 * mapNx), i1 = (int)Math.Floor(u1 * mapNx);
            int j0 = (int)Math.Floor(v0 * mapNy), j1 = (int)Math.Floor(v1 * mapNy);
            if (i1 < 0 || j1 < 0 || i0 >= mapNx || j0 >= mapNy)
            {
                return false;
            }
            i0 = Math.Max(i0, 0);
            j0 = Math.Max(j0, 0);
            i1 = Math.Min(i1, mapNx - 1);
            j1 = Math.Min(j1, mapNy - 1);
            int stride = mapNx + 1;
            return sums[(i1 + 1) + stride * (j1 + 1)] - sums[i0 + stride * (j1 + 1)] - sums[(i1 + 1) + stride * j0] + sums[i0 + stride * j0] > 0;
        }

        // Whether a box (in the space of the medium) can hold emission: a bound that is never wrong, by samples of the box with a
        // margin of its size
        private bool VoxelMayEmit(Point3f low, Point3f high)
        {
            double diagonal = Math.Sqrt((double)((high.x - low.x) * (high.x - low.x) + (high.y - low.y) * (high.y - low.y) + (high.z - low.z) * (high.z - low.z))) * mpu;
            double uLow = double.MaxValue, vLow = double.MaxValue, uHigh = -double.MaxValue, vHigh = -double.MaxValue;
            double zLow = double.MaxValue, zHigh = -double.MaxValue;
            const int N = 5;
            for (int k = 0; k < N; ++k)
            {
                for (int j = 0; j < N; ++j)
                {
                    for (int i = 0; i < N; ++i)
                    {
                        Point3f p = new Point3f(low.x + (high.x - low.x) * i / (N - 1), low.y + (high.y - low.y) * j / (N - 1), low.z + (high.z - low.z) * k / (N - 1));
                        double u, v, altitude;
                        MapPosition(new V(p.x * mpu, p.y * mpu, p.z * mpu), out u, out v, out altitude);
                        uLow = Math.Min(uLow, u);
                        uHigh = Math.Max(uHigh, u);
                        vLow = Math.Min(vLow, v);
                        vHigh = Math.Max(vHigh, v);
                        zLow = Math.Min(zLow, altitude);
                        zHigh = Math.Max(zHigh, altitude);
                    }
                }
            }
            bool any = false;
            foreach (AuroraFeature feature in features)
            {
                if (feature.grid != null && GridOverlaps(feature.grid, low, high))
                {
                    return true;
                }
            }
            // (the altitude: the range of the samples and a margin of the diagonal)
            if (zHigh + 2 * diagonal < profileLow || zLow - 2 * diagonal > profileHigh)
            {
                return any;
            }
            // (the map: the box of the samples and a margin of twice the diagonal, and a pixel)
            double padU = 2 * diagonal / mapWidth + 1.5 / mapNx, padV = 2 * diagonal / mapHeight + 1.5 / mapNy;
            return MapAny(uLow - padU, vLow - padV, uHigh + padU, vHigh + padV);
        }

        private bool GridOverlaps(AuroraGrid grid, Point3f low, Point3f high)
        {
            if (high.x < grid.p0.x || low.x > grid.p1.x || high.y < grid.p0.y || low.y > grid.p1.y || high.z < grid.p0.z || low.z > grid.p1.z)
            {
                return false;
            }
            int x0 = Math.Max((int)Math.Floor((low.x - grid.p0.x) / (grid.p1.x - grid.p0.x) * grid.nx) - 1, 0);
            int x1 = Math.Min((int)Math.Ceiling((high.x - grid.p0.x) / (grid.p1.x - grid.p0.x) * grid.nx) + 1, grid.nx - 1);
            int y0 = Math.Max((int)Math.Floor((low.y - grid.p0.y) / (grid.p1.y - grid.p0.y) * grid.ny) - 1, 0);
            int y1 = Math.Min((int)Math.Ceiling((high.y - grid.p0.y) / (grid.p1.y - grid.p0.y) * grid.ny) + 1, grid.ny - 1);
            int z0 = Math.Max((int)Math.Floor((low.z - grid.p0.z) / (grid.p1.z - grid.p0.z) * grid.nz) - 1, 0);
            int z1 = Math.Min((int)Math.Ceiling((high.z - grid.p0.z) / (grid.p1.z - grid.p0.z) * grid.nz) + 1, grid.nz - 1);
            for (int z = z0; z <= z1; ++z)
            {
                for (int y = y0; y <= y1; ++y)
                {
                    for (int x = x0; x <= x1; ++x)
                    {
                        if (grid.values[x + grid.nx * (y + grid.ny * z)] > 0)
                        {
                            return true;
                        }
                    }
                }
            }
            return false;
        }

        // The map: the flux (mW/m^2) and the characteristic energy (keV) at coordinates (0 to 1), bilinear; the energy is weighted
        // by the flux
        private void Map(double u, double v, out double q, out double e0)
        {
            q = e0 = 0;
            double x = u * mapNx - 0.5, y = v * mapNy - 0.5;
            if (x < -0.5 || y < -0.5 || x > mapNx - 0.5 || y > mapNy - 0.5)
            {
                return;
            }
            int ix = (int)Math.Floor(x), iy = (int)Math.Floor(y);
            double fx = x - ix, fy = y - iy;
            double weighted = 0;
            for (int c = 0; c < 4; ++c)
            {
                int dx = c & 1, dy = c >> 1;
                int jx = Math.Min(Math.Max(ix + dx, 0), mapNx - 1), jy = Math.Min(Math.Max(iy + dy, 0), mapNy - 1);
                double w = (dx == 1 ? fx : 1 - fx) * (dy == 1 ? fy : 1 - fy);
                double f = flux[jx + mapNx * jy];
                q += w * f;
                weighted += w * f * energy[jx + mapNx * jy];
            }
            e0 = q > 0 ? weighted / q : 1;
        }

        // The emission rate (photons m^-3 s^-1) of a feature at a point of the space of the medium
        public double Emissivity(int k, Point3f pMedium)
        {
            AuroraFeature feature = features[k];
            double rate = 0;
            double u, v, altitude;
            MapPosition(new V(pMedium.x * mpu, pMedium.y * mpu, pMedium.z * mpu), out u, out v, out altitude);
            if (altitude >= AuroraAtmosphere.FirstAltitude && altitude < AuroraAtmosphere.FirstAltitude + (AuroraAtmosphere.Count - 1) * AuroraAtmosphere.Step)
            {
                double q, e0;
                Map(u, v, out q, out e0);
                if (q > 0)
                {
                    double node = Math.Log(Math.Min(Math.Max(e0, AuroraKinetics.LowestEnergy), AuroraKinetics.HighestEnergy) / AuroraKinetics.LowestEnergy) /
                                  Math.Log(AuroraKinetics.HighestEnergy / AuroraKinetics.LowestEnergy) * (AuroraKinetics.EnergyNodes - 1);
                    int e = Math.Min((int)node, AuroraKinetics.EnergyNodes - 2);
                    double fe = node - e;
                    double position = (altitude - AuroraAtmosphere.FirstAltitude) / AuroraAtmosphere.Step;
                    int i = Math.Min((int)position, AuroraAtmosphere.Count - 2);
                    double fi = position - i;
                    double p00 = feature.profile[e * AuroraAtmosphere.Count + i], p01 = feature.profile[e * AuroraAtmosphere.Count + i + 1];
                    double p10 = feature.profile[(e + 1) * AuroraAtmosphere.Count + i], p11 = feature.profile[(e + 1) * AuroraAtmosphere.Count + i + 1];
                    rate += q * ((p00 * (1 - fi) + p01 * fi) * (1 - fe) + (p10 * (1 - fi) + p11 * fi) * fe);
                }
            }
            if (feature.grid != null)
            {
                rate += feature.grid.Trilinear(pMedium);
            }
            return rate;
        }

        // Medium Interface
        public override bool IsEmissive() { return true; }

        public override MediumProperties SamplePoint(Point3f p, SampledWavelengths lambda)
        {
            SampledSpectrum Le = new SampledSpectrum(0f);
            Point3f local = renderFromMedium.ApplyInverse(p);
            if (pbrt.Inside(local, bounds))
            {
                for (int k = 0; k < features.Length; ++k)
                {
                    double rate = Emissivity(k, local);
                    if (rate > 0)
                    {
                        // (sigma_a Le is the emission coefficient: radiance per scene unit of path)
                        double scale = 683.002 / (4 * Math.PI) * mpu * rate * features[k].photonEnergy / absorption;
                        Le += features[k].spectrum.Sample(lambda) * (Float)scale;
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

        // The constant spectrum that has the luminance of the emission at a point (what the light samplers weigh the light by)
        private double Equivalent(Point3f local)
        {
            double sum = 0;
            for (int k = 0; k < features.Length; ++k)
            {
                sum += Emissivity(k, local) * features[k].photonEnergy * features[k].spectrum.LuminousEfficacy();
            }
            return sum * mpu / (4 * Math.PI * CIE_Y_integral);
        }

        public override SampledSpectrum EmissionForPower(Point3f p, SampledWavelengths lambda, Float time)
        {
            return new SampledSpectrum((Float)Equivalent(renderFromMedium.ApplyInverse(p)));
        }

        public override Float EmissionBoundUnit(Bounds3f unitBox)
        {
            Point3f low = bounds.Lerp(unitBox.pMin), high = bounds.Lerp(unitBox.pMax);
            if (!VoxelMayEmit(low, high))
            {
                return 0;
            }
            // (the largest at 27 points of the box, and a floor: positive wherever the box may emit)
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
            double floor = 1e-6 * LargestEquivalent();
            return (Float)Math.Max(most, floor);
        }

        private double LargestEquivalent()
        {
            if (largestEquivalent < 0)
            {
                // (from the radiant power: what the whole medium emits, over the volume of its box)
                double total = 0;
                for (int k = 0; k < features.Length; ++k)
                {
                    total += featurePower[k];
                }
                Vector3f d = bounds.Diagonal();
                double volume = (double)d.x * d.y * d.z * mpu * mpu * mpu;
                largestEquivalent = Math.Max(total / volume * mpu / (4 * Math.PI * CIE_Y_integral) * 100, 1e-30);
            }
            return largestEquivalent;
        }

        // The medium of a scene description (see docs/aurora.md for the parameters)
        public static AuroraMedium Create(ParameterDictionary parameters, Transform renderFromMedium, FileLoc loc, Allocator alloc)
        {
            Point3f p0 = parameters.GetOnePoint3f("p0", new Point3f(0, 0, 0));
            Point3f p1 = parameters.GetOnePoint3f("p1", new Point3f(0, 0, 0));
            if (!(p1.x > p0.x) || !(p1.y > p0.y) || !(p1.z > p0.z))
            {
                ErrorExit(loc, "\"aurora\": \"point3 p0\" and \"point3 p1\" are the box of the medium, p1 above p0 in every coordinate.");
            }
            Float metersPerUnit = parameters.GetOneFloat("metersperunit", 1f);
            Float planetRadius = parameters.GetOneFloat("planetradius", 6371000f);
            Float controlSamples = parameters.GetOneFloat("controlsamples", 8f);
            Float fraction = parameters.GetOneFloat("wavelengthfraction", 0.5f);
            Float temperature = parameters.GetOneFloat("temperature", 1000f);
            Float exospheric = parameters.GetOneFloat("exospherictemperature", 1000f);
            Float referenceAltitude = parameters.GetOneFloat("referencealtitude", 110000f);
            if (!(metersPerUnit > 0) || !(planetRadius > 0) || !(controlSamples > 0) || !(fraction >= 0) || !(fraction < 1) || !(temperature > 0) ||
                !(exospheric > 200) || !(referenceAltitude > 0))
            {
                ErrorExit(loc, "\"aurora\": \"metersperunit\", \"planetradius\", \"controlsamples\", \"temperature\" and \"referencealtitude\" must be positive, " +
                               "\"exospherictemperature\" above 200 and \"wavelengthfraction\" 0 to 1.");
            }
            string field = parameters.GetOneString("field", "dipole");
            if (field != "dipole" && field != "radial" && field != "uniform")
            {
                ErrorExit(loc, $"{field}: aurora field unknown (dipole, radial, uniform).");
            }
            Point3f center = parameters.GetOnePoint3f("center", new Point3f(0, (Float)(-planetRadius / metersPerUnit), 0));
            Vector3f axis = parameters.GetOneVector3f("axis", new Vector3f(0, 0, 0));
            Vector3f north = parameters.GetOneVector3f("north", new Vector3f(0, 0, 1));
            Vector3f up = parameters.GetOneVector3f("up", new Vector3f(0, 1, 0));
            Vector3f fieldDirection = parameters.GetOneVector3f("fielddirection", new Vector3f(0, 0, 0));
            Float magneticLatitude = parameters.GetOneFloat("magneticlatitude", 67f);
            Point3f location = parameters.GetOnePoint3f("location", new Point3f(0, 0, 0));
            Point3f mapCentre = parameters.GetOnePoint3f("mapcentrepoint", location);
            List<Float> size = parameters.GetFloatArray("mapsize");
            double mapWidth = size.Count >= 2 ? size[0] * 1000.0 : 1000e3, mapHeight = size.Count >= 2 ? size[1] * 1000.0 : 1000e3;
            if (!(mapWidth > 0) || !(mapHeight > 0))
            {
                ErrorExit(loc, "\"aurora\": \"float mapsize\" is the width and height of the map in km.");
            }

            // The reference atmosphere: the densities at 120 km
            List<Float> reference = parameters.GetFloatArray("density120");
            double[] density120 = reference.Count >= 3 ? new double[] { reference[0], reference[1], reference[2] } : new double[] { 3.4e17, 4.7e16, 7.5e16 };
            AuroraAtmosphere air = new AuroraAtmosphere(exospheric, planetRadius, density120);

            // The map of the electrons: given, or made of arcs
            int mapNx, mapNy;
            float[] flux, energy;
            List<Float> arcs = parameters.GetFloatArray("arcs");
            List<Float> fluxMap = parameters.GetFloatArray("fluxmap");
            if (arcs.Count > 0)
            {
                if (arcs.Count % 9 != 0)
                {
                    ErrorExit(loc, "\"float arcs\" is groups of nine: x0 y0 x1 y1 x2 y2 (a quadratic curve, km from the centre of the map, x east, y north), " +
                                   "width (km, full width at half maximum), flux (mW/m^2), energy (keV).");
                }
                mapNx = parameters.GetOneInt("mapnx", 256);
                mapNy = parameters.GetOneInt("mapny", 256);
                if (mapNx < 2 || mapNy < 2)
                {
                    ErrorExit(loc, "\"aurora\": \"mapnx\" and \"mapny\" are the size of the map of the arcs, 2 or more.");
                }
                RasterizeArcs(arcs, mapNx, mapNy, mapWidth, mapHeight, parameters.GetOneFloat("raydepth", 0f), parameters.GetOneFloat("rayperiod", 10f) * 1000.0,
                              parameters.GetOneInt("seed", 1), out flux, out energy);
            }
            else if (fluxMap.Count > 0)
            {
                mapNx = parameters.GetOneInt("mapnx", 0);
                mapNy = parameters.GetOneInt("mapny", 0);
                if (mapNx < 1 || mapNy < 1 || fluxMap.Count != mapNx * mapNy)
                {
                    ErrorExit(loc, "\"float fluxmap\" has \"integer mapnx\" times \"integer mapny\" values (mW/m^2, rows from the south).");
                }
                List<Float> energyMap = parameters.GetFloatArray("energymap");
                flux = new float[mapNx * mapNy];
                energy = new float[mapNx * mapNy];
                Float constantEnergy = parameters.GetOneFloat("energy", 5f);
                for (int i = 0; i < flux.Length; ++i)
                {
                    flux[i] = Math.Max(fluxMap[i], 0f);
                    energy[i] = energyMap.Count == flux.Length ? Math.Max(energyMap[i], 0.1f) : constantEnergy;
                }
            }
            else
            {
                // (no electrons: the emission is the grids alone)
                mapNx = mapNy = 1;
                flux = new float[1];
                energy = new float[] { 1f };
            }

            // The features, each with its spectrum and its model; the grids and profiles that are given replace or add
            List<string> names = parameters.GetStringArray("features");
            if (names.Count == 0)
            {
                names = new List<string> { "oi5577", "oi6300", "n2p1ng", "n2p1p", "n2p2p" };
            }
            AuroraFeature[] features = new AuroraFeature[names.Count];
            for (int k = 0; k < names.Count; ++k)
            {
                features[k] = MakeFeature(parameters, loc, names[k], temperature, air, p0, p1);
            }

            // The majorant grid and the emission follow from the features
            AuroraMedium medium = new AuroraMedium(features, air, new Bounds3f(p0, p1), renderFromMedium, metersPerUnit, field, center, planetRadius, axis, north, up,
                                                   fieldDirection, magneticLatitude, location, mapCentre, referenceAltitude, mapWidth, mapHeight, mapNx, mapNy,
                                                   flux, energy, controlSamples, parameters.GetOneFloat("voxelsize", 25f) * 1000.0, alloc);
            // (the lines, found by what each feature adds to the picture)
            double[] power = medium.FeaturePower();
            double total = 0;
            for (int k = 0; k < power.Length; ++k)
            {
                total += power[k];
            }
            for (int k = 0; k < features.Length; ++k)
            {
                if (power[k] > 0)
                {
                    SpectralLineSampling.Add(features[k].spectrum.centre, features[k].spectrum.width, features[k].spectrum.share, fraction);
                }
            }
            if (parameters.GetOneBool("emission_nee", true) && total > 0)
            {
                medium.EnableEmissionSampling(parameters.GetOneInt("emission_nee_res", 32), parameters.GetOneBool("emission_fnee", false));
            }
            return medium;
        }

        // The map of quadratic arcs: a Gaussian across each (full width at half maximum), the rays along the field lines as a modulation
        // of the flux along the arc, the energy weighted by the flux
        public static void RasterizeArcs(List<Float> arcs, int nx, int ny, double width, double height, double rayDepth, double rayPeriod, int seed,
                                         out float[] flux, out float[] energy)
        {
            flux = new float[nx * ny];
            energy = new float[nx * ny];
            const int Pieces = 96;
            Random random = new Random(seed);
            for (int a = 0; a + 8 < arcs.Count; a += 9)
            {
                double[] px = new double[Pieces + 1], py = new double[Pieces + 1], along = new double[Pieces + 1];
                for (int i = 0; i <= Pieces; ++i)
                {
                    double t = i / (double)Pieces, m = 1 - t;
                    px[i] = (m * m * arcs[a] + 2 * m * t * arcs[a + 2] + t * t * arcs[a + 4]) * 1000.0;
                    py[i] = (m * m * arcs[a + 1] + 2 * m * t * arcs[a + 3] + t * t * arcs[a + 5]) * 1000.0;
                    along[i] = i == 0 ? 0 : along[i - 1] + Math.Sqrt((px[i] - px[i - 1]) * (px[i] - px[i - 1]) + (py[i] - py[i - 1]) * (py[i] - py[i - 1]));
                }
                double fwhm = arcs[a + 6] * 1000.0, q = arcs[a + 7], e0 = arcs[a + 8];
                double sigma2 = fwhm * fwhm / (8 * Math.Log(2));
                // (the rays: smooth random noise along the length of the arc at three scales, of a table made for this arc: no period, so no bands)
                double[] ray = new double[4096];
                for (int i = 0; i < ray.Length; ++i)
                {
                    ray[i] = random.NextDouble();
                }
                for (int j = 0; j < ny; ++j)
                {
                    for (int i = 0; i < nx; ++i)
                    {
                        double x = ((i + 0.5) / nx - 0.5) * width, y = ((j + 0.5) / ny - 0.5) * height;
                        double best = double.MaxValue, bestAlong = 0;
                        for (int s = 0; s < Pieces; ++s)
                        {
                            double dx = px[s + 1] - px[s], dy = py[s + 1] - py[s];
                            double length2 = dx * dx + dy * dy;
                            double t = length2 > 0 ? Math.Min(Math.Max(((x - px[s]) * dx + (y - py[s]) * dy) / length2, 0), 1) : 0;
                            double ex = px[s] + t * dx - x, ey = py[s] + t * dy - y;
                            double d2 = ex * ex + ey * ey;
                            if (d2 < best)
                            {
                                best = d2;
                                bestAlong = along[s] + t * Math.Sqrt(length2);
                            }
                        }
                        double profile = Math.Exp(-0.5 * best / sigma2);
                        if (profile < 1e-6)
                        {
                            continue;
                        }
                        double modulation = 1;
                        if (rayDepth > 0)
                        {
                            double sum = 0, weight = 0;
                            double[] scales = { 1.0, 0.41, 0.17 }, weights = { 1.0, 0.6, 0.35 };
                            for (int o = 0; o < 3; ++o)
                            {
                                double u = bestAlong / (rayPeriod * scales[o]) + 37.0 * o;
                                int i0 = (int)Math.Floor(u);
                                double fu = u - i0;
                                fu = fu * fu * (3 - 2 * fu);
                                double value = ray[((i0 % ray.Length) + ray.Length) % ray.Length] * (1 - fu) + ray[(((i0 + 1) % ray.Length) + ray.Length) % ray.Length] * fu;
                                sum += weights[o] * (2 * value - 1);
                                weight += weights[o];
                            }
                            // (from 1 - depth to 1 + depth at the extremes, of mean one)
                            modulation = Math.Max(1 + rayDepth * sum / weight * 1.6, 0);
                        }
                        double f = q * profile * modulation;
                        flux[i + nx * j] += (float)f;
                        energy[i + nx * j] += (float)(f * e0);
                    }
                }
            }
            for (int i = 0; i < flux.Length; ++i)
            {
                energy[i] = flux[i] > 0 ? energy[i] / flux[i] : 1f;
            }
        }

        // The spectrum and the model of a feature: a preset, or lines given as "lines_<name>"
        private static AuroraFeature MakeFeature(ParameterDictionary parameters, FileLoc loc, string name, double temperature, AuroraAtmosphere air,
                                                 Point3f p0, Point3f p1)
        {
            AuroraFeature feature = new AuroraFeature();
            feature.name = name;
            const double OxygenMass = 15.999;
            // (a band system: the visible bands only; the yield is of the whole system, as the shares are)
            double visibleShare = 1;
            if (name == "oi5577")
            {
                feature.spectrum = new LineSpectrum(new List<double> { 557.73 }, new List<double> { 1 }, OxygenMass, temperature);
                feature.yield = 0.25;
                feature.decay = 1.2;
                feature.quench = new double[] { 0, 4e-12, 0 };
            }
            else if (name == "oi6300")
            {
                feature.spectrum = new LineSpectrum(new List<double> { 630.03, 636.38, 639.17 }, new List<double> { 0.7487, 0.2480, 0.0033 }, OxygenMass, temperature);
                feature.yield = 0.9;
                feature.decay = 0.0085;
                feature.quench = new double[] { 2.3e-11, 2.9e-11, 8e-12 };
            }
            else if (name == "ni5200")
            {
                // (the doublet of atomic nitrogen, N 2D to 4S: orange-yellow, a long-lived state lost to the air below about 250 km)
                feature.spectrum = new LineSpectrum(new List<double> { 519.79, 520.04 }, new List<double> { 0.4, 0.6 }, 14.007, temperature);
                feature.yield = 0.05;
                feature.decay = 1.1e-5;
                feature.quench = new double[] { 1e-12, 4e-12, 1e-12 };
            }
            else if (name == "halpha" || name == "hbeta")
            {
                // (the lines of protons that capture an electron: red H-alpha and blue-green H-beta, Doppler broadened by the speed of the atoms)
                double wavelength = name == "halpha" ? 656.28 : 486.13;
                feature.spectrum = new LineSpectrum(new List<double> { wavelength }, new List<double> { 1 }, 1.008, parameters.GetOneFloat("protontemperature", 3e6f));
                feature.yield = name == "halpha" ? 0.02 : 0.005;
                feature.decay = 0;
            }
            else if (name == "n2p1ng" || name == "n2p1p" || name == "n2p2p")
            {
                SpectralBand[] bands = name == "n2p1ng" ? SpectralLineData.NitrogenFirstNegative : name == "n2p1p" ? SpectralLineData.NitrogenFirstPositive :
                                                                                                            SpectralLineData.NitrogenSecondPositive;
                List<double> centres = new List<double>(), strengths = new List<double>(), widths = new List<double>();
                visibleShare = 0;
                foreach (SpectralBand band in bands)
                {
                    if (band.wavelength > LineSpectrum.FirstWavelength && band.wavelength < LineSpectrum.LastWavelength)
                    {
                        centres.Add(band.wavelength);
                        strengths.Add(band.photonShare / band.wavelength);
                        widths.Add(band.width);
                        visibleShare += band.photonShare;
                    }
                }
                feature.spectrum = new LineSpectrum(centres, strengths, widths);
                feature.yield = name == "n2p1ng" ? 0.10 : name == "n2p1p" ? 0.8 : 0.25;
                feature.decay = 0;
            }
            else
            {
                List<Float> lines = parameters.GetFloatArray("lines_" + name);
                if (lines.Count == 0 || lines.Count % 2 != 0)
                {
                    ErrorExit(loc, $"{name}: aurora feature unknown (oi5577, oi6300, n2p1ng, n2p1p, n2p2p) and no \"float lines_{name}\" (pairs of a wavelength in nm and a share of the photons) was given.");
                }
                List<double> centres = new List<double>(), strengths = new List<double>();
                for (int i = 0; i < lines.Count; i += 2)
                {
                    centres.Add(lines[i]);
                    strengths.Add(lines[i + 1] / lines[i]);
                }
                Float mass = parameters.GetOneFloat("mass_" + name, 15.999f);
                feature.spectrum = new LineSpectrum(centres, strengths, mass, temperature);
                feature.yield = 0.1;
            }
            // (what the model of this feature is, by the parameters)
            feature.yield = parameters.GetOneFloat("yield_" + name, (Float)feature.yield);
            feature.decay = parameters.GetOneFloat("decay_" + name, (Float)feature.decay);
            feature.branch = parameters.GetOneFloat("branch_" + name, (Float)feature.branch);
            List<Float> quench = parameters.GetFloatArray("quench_" + name);
            if (quench.Count >= 3)
            {
                feature.quench = new double[] { quench[0], quench[1], quench[2] };
            }
            if (!(feature.yield >= 0) || !(feature.decay >= 0) || !(feature.branch >= 0))
            {
                ErrorExit(loc, $"{name}: \"yield_\", \"decay_\" and \"branch_\" must not be negative.");
            }
            // (the yield of the presets is of the photons of the whole system; the spectrum holds the visible ones)
            if (!parameters.GetFloatArray("yield_" + name).Any())
            {
                feature.yield *= visibleShare;
            }
            // The energy of a visible photon of the feature: the harmonic mean of the energies of its lines, weighted by the radiant shares
            double perJoule = 0;
            for (int i = 0; i < feature.spectrum.centre.Length; ++i)
            {
                perJoule += feature.spectrum.share[i] * feature.spectrum.centre[i] * 1e-9 / PlanckLight;
            }
            feature.photonEnergy = 1 / perJoule;

            // The brightness of the feature against the others, whatever the model: the rates of the feature times this
            double scale = parameters.GetOneFloat("scale_" + name, 1f);
            if (!(scale >= 0))
            {
                ErrorExit(loc, $"{name}: \"scale_\" must not be negative.");
            }
            List<Float> profile = parameters.GetFloatArray("profile_" + name);
            if (profile.Count > 0)
            {
                if (profile.Count != AuroraKinetics.EnergyNodes * AuroraAtmosphere.Count)
                {
                    ErrorExit(loc, $"\"float profile_{name}\" has {AuroraKinetics.EnergyNodes} (energies, log from 0.1 to 100 keV) times {AuroraAtmosphere.Count} (altitudes, 60 to 860 km at 1 km) values: photons per m^3 and second per mW/m^2.");
                }
                feature.profile = new float[profile.Count];
                for (int i = 0; i < profile.Count; ++i)
                {
                    feature.profile[i] = Math.Max(profile[i], 0f);
                }
                feature.profileGiven = true;
            }
            else
            {
                feature.profile = AuroraKinetics.Profile(air, feature);
            }
            for (int i = 0; i < feature.profile.Length; ++i)
            {
                feature.profile[i] *= (float)scale;
            }

            List<Float> gridValues = parameters.GetFloatArray("grid_" + name);
            if (gridValues.Count > 0)
            {
                AuroraGrid grid = new AuroraGrid();
                grid.nx = parameters.GetOneInt("gridnx", 0);
                grid.ny = parameters.GetOneInt("gridny", 0);
                grid.nz = parameters.GetOneInt("gridnz", 0);
                if (grid.nx < 1 || grid.ny < 1 || grid.nz < 1 || gridValues.Count != grid.nx * grid.ny * grid.nz)
                {
                    ErrorExit(loc, $"\"float grid_{name}\" has \"integer gridnx\" times \"gridny\" times \"gridnz\" values (photons per m^3 and second, x fastest).");
                }
                grid.p0 = parameters.GetOnePoint3f("gridp0", p0);
                grid.p1 = parameters.GetOnePoint3f("gridp1", p1);
                grid.values = new float[gridValues.Count];
                for (int i = 0; i < gridValues.Count; ++i)
                {
                    grid.values[i] = Math.Max(gridValues[i], 0f) * (float)scale;
                }
                feature.grid = grid;
            }
            return feature;
        }


        public int FeatureCount { get { return features.Length; } }

        public AuroraFeature Feature(int k) { return features[k]; }

        // The radiant power (W) of each feature, estimated from the middles of the voxels of the grid of majorants
        public double[] FeaturePower() { return featurePower; }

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

        private AuroraFeature[] features;
        private AuroraAtmosphere air;
        private Bounds3f bounds, bounds3;
        private Transform renderFromMedium;
        private double mpu, planetRadius, referenceRadius, referenceAltitudeMetres, mapWidth, mapHeight, centreLatitude;
        private double profileLow, profileHigh, largestEquivalent = -1;
        private double[] featurePower;
        private int mapNx, mapNy;
        private int[] sums;
        private float[] flux, energy;
        private FieldKind kind;
        private V centre, poleAxis, meridianX, meridianY, upDirection, direction, northDirection, eastDirection, mapOrigin;
        private Float majorant, absorption;
        private HGPhaseFunction phase;
        private MajorantGrid majorantGrid;
    }
}
