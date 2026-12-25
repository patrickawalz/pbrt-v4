// (not in pbrt-v4) rayfilelight.cs
//
// A light source of a TM-25 ray file (tm25file.cs): the near field of a luminaire or an LED, the light that leaves a flat patch of the light in each
// direction, from the rays of a measurement or a simulation.
//
//   LightSource "rayfile" "string filename" "led.TM25RAY"
//       "float power" 3 "float efficacy" 100        the flux of the source (without them the flux of the file)
//       "point from" [x y z] "point to" [x y z]     the axis of emission (+z of the file) points from "from" to "to" (default: down, -z)
//       "bool flipz" false                          turns the axis around
//       "float unitscale" 0.001                     the scene units of a millimeter of the file (0.001: the scene is in meters)
//       "integer positionresolution" 32             the cells of the patch of the source in each direction
//       "integer directionresolution" 64            the cells of the sphere of the directions in each direction (equal area, 6 x 6 degrees at 64)
//
// The rays are brought to one plane (the flux weighted mean of their start points along the axis) along their own lines, and the flux of the rays is
// summed in a grid of the position on that plane times the direction of the ray. The light emits exactly that grid: the radiance at a point of a cell
// toward a direction of a cell is the flux of the cell divided by its area, its solid angle and the cosine of the direction with the axis (so that the
// flux through the cell is what the rays carried). Light is sampled by the flux of the cells, and every density that the integrators ask for is that
// of the same grid, so the estimates are unbiased with respect to the emission that the grid describes. The grid is the one approximation of the
// source: finer cells follow the rays more closely but have fewer rays each, and the load reports the mean number of rays of the cells that have
// any (the noise of a cell goes with the inverse of the square root of it). Without enough rays the resolution should be lowered.
//
// The source emits both ways (rays with a negative kz leave the back of the plane), and the light is of the type of a point light for the
// integrators (a camera ray cannot hit it).

using System;
using System.Collections.Generic;
using System.Globalization;

namespace pbrt
{
    // The emission that the rays of a file make up: what the loader computes (cells, spectrum, flux)
    public sealed class Tm25Emission
    {
        public string sourceName = "";
        // The patch on the plane, in the millimeters of the file: x and y of the corners, and z of the plane
        public double minX, maxX, minY, maxY, planeZ;
        public int positionCountX, positionCountY, directionCount;
        // The share of the flux of each cell of the position, and for each of them the share of each cell of the direction
        public float[] positionShare;
        public float[] directionShare;
        public float[] directionCumulative;
        // The flux of the file in lumens, -1 if it has none that can be told (a radiometric file without spectral data)
        public double luminousFlux = -1;
        // The flux of the file in watts, -1 if it has none
        public double radiantFlux = -1;
        // The spectrum of the file, null if it has none
        public Spectrum spectrum;
        public string spectrumDescription = "none";
        public long raysRead;
        public long raysUsed;
        public double fluxDropped;
        public double meanRaysPerCell;
        public long occupiedCells;
    }

    public static class Tm25Loader
    {
        private static readonly Dictionary<string, Tm25Emission> cache = new Dictionary<string, Tm25Emission>();

        // The efficacy of a spectrum in lumens per watt (683 times the mean of the sensitivity of the eye over the spectrum)
        private static double Efficacy(Spectrum spectrum)
        {
            double weighted = 0;
            double total = 0;
            for (int lambda = 300; lambda <= 830; ++lambda)
            {
                double s = spectrum.Evaluate(lambda);
                total += s;
                weighted += s * Spectra.Y().Evaluate(lambda);
            }
            return total > 0 ? 683.0 * weighted / total : 0;
        }

        private static PiecewiseLinearSpectrum FromTable(float[] wavelengths, float[] values)
        {
            List<float> l = new List<float>(wavelengths.Length + 2);
            List<float> v = new List<float>(wavelengths.Length + 2);
            // (the table is zero outside of its range)
            l.Add(wavelengths[0] - 0.01f);
            v.Add(0);
            for (int i = 0; i < wavelengths.Length; ++i)
            {
                l.Add(wavelengths[i]);
                v.Add(values[i]);
            }
            l.Add(wavelengths[wavelengths.Length - 1] + 0.01f);
            v.Add(0);
            return new PiecewiseLinearSpectrum(l, v);
        }

        public static Tm25Emission Load(string filename, int positionResolution, int directionResolution, FileLoc loc)
        {
            string key = filename + "|" + positionResolution + "|" + directionResolution + "|" + System.IO.File.GetLastWriteTimeUtc(filename).Ticks;
            lock (cache)
            {
                if (cache.TryGetValue(key, out Tm25Emission cached))
                    return cached;
            }
            Tm25Emission emission;
            try
            {
                emission = Build(filename, positionResolution, directionResolution);
            }
            catch (Tm25FormatException e)
            {
                pbrt.ErrorExit(loc, filename + ": " + e.Message);
                return null;
            }
            lock (cache)
            {
                cache[key] = emission;
            }
            return emission;
        }

        private static Tm25Emission Build(string filename, int nx, int nd)
        {
            if (nx < 1 || nx > 1024)
                throw new Tm25FormatException("\"positionresolution\" is " + nx + ", it is 1 to 1024.");
            if (nd < 2 || nd > 1024)
                throw new Tm25FormatException("\"directionresolution\" is " + nd + ", it is 2 to 1024.");
            long cellCount = (long)nx * nx * nd * nd;
            if (cellCount > (1L << 26))
                throw new Tm25FormatException("The grid of " + nx + " x " + nx + " positions times " + nd + " x " + nd + " directions has " + cellCount +
                                              " cells, more than 67 million: lower the resolutions.");
            Tm25Header header = Tm25File.ReadHeader(filename);
            if (header.rayCount == 0)
                throw new Tm25FormatException("The file has no rays.");
            bool photometric = header.hasLuminousFlux;

            // Pass 1: the flux, the mean of the height of the start points, their extent, the wavelengths
            double fluxSum = 0;
            double heightSum = 0;
            double minX = double.MaxValue, maxX = double.MinValue, minY = double.MaxValue, maxY = double.MinValue;
            double minZ = double.MaxValue, maxZ = double.MinValue;
            long raysRead = 0;
            double radiantSum = 0;
            double luminousSum = 0;
            double lumensOfWavelengths = 0;
            double[] wavelengthHistogram = header.spectralKind == Tm25SpectralKind.WavelengthPerRay ? new double[1001] : null;
            double[] tableWeights = header.spectralKind == Tm25SpectralKind.TablePerRay ? new double[header.tables.Count + 1] : null;
            int smallestIndex = int.MaxValue;
            using (Tm25RayReader reader = new Tm25RayReader(filename, header))
            {
                Tm25Ray ray;
                while (reader.Next(out ray))
                {
                    ++raysRead;
                    double flux = photometric ? ray.luminousFlux : ray.radiantFlux;
                    if (double.IsNaN(flux) || flux == 0)
                        continue;
                    if (flux < 0 || double.IsInfinity(flux))
                        throw new Tm25FormatException("Ray " + raysRead + " has the flux " + flux + ".");
                    if (!float.IsFinite(ray.x) || !float.IsFinite(ray.y) || !float.IsFinite(ray.z) || !float.IsFinite(ray.kx) ||
                        !float.IsFinite(ray.ky) || !float.IsFinite(ray.kz))
                        throw new Tm25FormatException("Ray " + raysRead + " has a position or a direction that is not a number.");
                    double length = Math.Sqrt((double)ray.kx * ray.kx + (double)ray.ky * ray.ky + (double)ray.kz * ray.kz);
                    if (!(length > 0.5 && length < 2))
                        throw new Tm25FormatException("The direction of ray " + raysRead + " has the length " + length + ", it is a unit vector.");
                    fluxSum += flux;
                    heightSum += flux * ray.z;
                    minX = Math.Min(minX, ray.x);
                    maxX = Math.Max(maxX, ray.x);
                    minY = Math.Min(minY, ray.y);
                    maxY = Math.Max(maxY, ray.y);
                    minZ = Math.Min(minZ, ray.z);
                    maxZ = Math.Max(maxZ, ray.z);
                    if (header.hasRadiantFlux && !float.IsNaN(ray.radiantFlux))
                        radiantSum += ray.radiantFlux;
                    if (header.hasLuminousFlux && !float.IsNaN(ray.luminousFlux))
                        luminousSum += ray.luminousFlux;
                    if (wavelengthHistogram != null)
                    {
                        double w = ray.radiantFlux;
                        int bin = (int)Math.Round(ray.wavelength - header.minimumWavelength);
                        if (!(ray.wavelength > 0))
                            throw new Tm25FormatException("Ray " + raysRead + " has the wavelength " + ray.wavelength + ".");
                        if (bin < 0 || bin > 1000)
                            throw new Tm25FormatException("Ray " + raysRead + " has the wavelength " + ray.wavelength + " nm, outside of " +
                                                          header.minimumWavelength + " to " + header.maximumWavelength + " nm of the header.");
                        wavelengthHistogram[bin] += w;
                        lumensOfWavelengths += w * 683.0 * Spectra.Y().Evaluate(ray.wavelength);
                    }
                    if (tableWeights != null)
                    {
                        if (ray.spectrumIndex < 0 || ray.spectrumIndex > header.tables.Count)
                            throw new Tm25FormatException("Ray " + raysRead + " has the spectrum index " + ray.spectrumIndex + ", the file has " +
                                                          header.tables.Count + " tables.");
                        smallestIndex = Math.Min(smallestIndex, ray.spectrumIndex);
                        tableWeights[ray.spectrumIndex] += ray.radiantFlux;
                    }
                }
            }
            if (!(fluxSum > 0))
                throw new Tm25FormatException("The rays of the file carry no flux.");
            double planeZ = heightSum / fluxSum;
            // The rays are moved along their own lines to the plane. A ray that is nearly parallel to it, or that would have to move very far,
            // is left out and counted (a source that is a dome has rays like that at its edge)
            double extent = Math.Sqrt((maxX - minX) * (maxX - minX) + (maxY - minY) * (maxY - minY) + (maxZ - minZ) * (maxZ - minZ));
            double maximumMove = 20 * (extent + 1e-3);

            // Pass 2: the extent of the rays on the plane
            double px0 = double.MaxValue, px1 = double.MinValue, py0 = double.MaxValue, py1 = double.MinValue;
            double dropped = 0;
            long used = 0;
            using (Tm25RayReader reader = new Tm25RayReader(filename, header))
            {
                Tm25Ray ray;
                while (reader.Next(out ray))
                {
                    double flux = photometric ? ray.luminousFlux : ray.radiantFlux;
                    if (double.IsNaN(flux) || flux == 0)
                        continue;
                    double length = Math.Sqrt((double)ray.kx * ray.kx + (double)ray.ky * ray.ky + (double)ray.kz * ray.kz);
                    double kz = ray.kz / length;
                    double move = Math.Abs(kz) > 1e-6 ? (planeZ - ray.z) / kz : double.MaxValue;
                    if (Math.Abs(move) > maximumMove)
                    {
                        dropped += flux;
                        continue;
                    }
                    double x = ray.x + move * ray.kx / length;
                    double y = ray.y + move * ray.ky / length;
                    px0 = Math.Min(px0, x);
                    px1 = Math.Max(px1, x);
                    py0 = Math.Min(py0, y);
                    py1 = Math.Max(py1, y);
                    ++used;
                }
            }
            if (used == 0)
                throw new Tm25FormatException("No ray of the file reaches the plane of the source.");
            if (dropped > 0.01 * fluxSum)
                throw new Tm25FormatException("Rays with " + (100 * dropped / fluxSum).ToString("F1", CultureInfo.InvariantCulture) +
                                              "% of the flux are nearly parallel to the plane of the source or start too far from it to be moved to it " +
                                              "(more than 20 times the size of the source), which is too much to leave out.");
            // (a source that is a point, or a line, has a patch of some width all the same)
            double minimumWidth = 1e-4 * Math.Max(1e-3, extent);
            if (px1 - px0 < minimumWidth)
            {
                double c = 0.5 * (px0 + px1);
                px0 = c - 0.5 * minimumWidth;
                px1 = c + 0.5 * minimumWidth;
            }
            if (py1 - py0 < minimumWidth)
            {
                double c = 0.5 * (py0 + py1);
                py0 = c - 0.5 * minimumWidth;
                py1 = c + 0.5 * minimumWidth;
            }
            // (a hair of room, so that the rays on the far edge are inside the last cell)
            double padX = (px1 - px0) * 1e-6;
            double padY = (py1 - py0) * 1e-6;
            px0 -= padX;
            px1 += padX;
            py0 -= padY;
            py1 += padY;

            // Pass 3: the flux of the cells
            int positionCells = nx * nx;
            int directionCells = nd * nd;
            double[] cells = new double[(long)positionCells * directionCells];
            long[] counts = new long[(long)positionCells * directionCells];
            double binned = 0;
            using (Tm25RayReader reader = new Tm25RayReader(filename, header))
            {
                Tm25Ray ray;
                while (reader.Next(out ray))
                {
                    double flux = photometric ? ray.luminousFlux : ray.radiantFlux;
                    if (double.IsNaN(flux) || flux == 0)
                        continue;
                    double length = Math.Sqrt((double)ray.kx * ray.kx + (double)ray.ky * ray.ky + (double)ray.kz * ray.kz);
                    double kx = ray.kx / length;
                    double ky = ray.ky / length;
                    double kz = ray.kz / length;
                    double move = Math.Abs(kz) > 1e-6 ? (planeZ - ray.z) / kz : double.MaxValue;
                    if (Math.Abs(move) > maximumMove)
                        continue;
                    double x = ray.x + move * kx;
                    double y = ray.y + move * ky;
                    int ix = Math.Min(nx - 1, Math.Max(0, (int)Math.Floor((x - px0) / (px1 - px0) * nx)));
                    int iy = Math.Min(nx - 1, Math.Max(0, (int)Math.Floor((y - py0) / (py1 - py0) * nx)));
                    Point2f uv = pbrt.EqualAreaSphereToSquare(new Vector3f((Float)kx, (Float)ky, (Float)kz));
                    int jx = Math.Min(nd - 1, Math.Max(0, (int)Math.Floor(uv.x * nd)));
                    int jy = Math.Min(nd - 1, Math.Max(0, (int)Math.Floor(uv.y * nd)));
                    long cell = (long)(ix + nx * iy) * directionCells + (jx + nd * jy);
                    cells[cell] += flux;
                    ++counts[cell];
                    binned += flux;
                }
            }

            Tm25Emission e = new Tm25Emission();
            e.sourceName = header.SourceName;
            e.minX = px0;
            e.maxX = px1;
            e.minY = py0;
            e.maxY = py1;
            e.planeZ = planeZ;
            e.positionCountX = nx;
            e.positionCountY = nx;
            e.directionCount = nd;
            e.raysRead = raysRead;
            e.raysUsed = used;
            e.fluxDropped = dropped / fluxSum;
            e.positionShare = new float[positionCells];
            e.directionShare = new float[cells.Length];
            e.directionCumulative = new float[cells.Length];
            long occupied = 0;
            for (int p = 0; p < positionCells; ++p)
            {
                double total = 0;
                long start = (long)p * directionCells;
                for (int d = 0; d < directionCells; ++d)
                    total += cells[start + d];
                e.positionShare[p] = (float)(total / binned);
                if (total <= 0)
                    continue;
                double running = 0;
                for (int d = 0; d < directionCells; ++d)
                {
                    double share = cells[start + d] / total;
                    running += share;
                    e.directionShare[start + d] = (float)share;
                    e.directionCumulative[start + d] = (float)Math.Min(1.0, running);
                    if (counts[start + d] > 0)
                        ++occupied;
                }
                // (the last cell that has flux closes the sum at exactly 1, so that a sample never falls past it)
                for (int d = directionCells - 1; d >= 0; --d)
                {
                    if (cells[start + d] > 0)
                    {
                        for (int k = d; k < directionCells; ++k)
                            e.directionCumulative[start + k] = 1;
                        break;
                    }
                }
            }
            e.occupiedCells = occupied;
            e.meanRaysPerCell = occupied > 0 ? (double)used / occupied : 0;

            // The spectrum and the flux
            double efficacy = -1;
            switch (header.spectralKind)
            {
                case Tm25SpectralKind.SingleWavelength:
                {
                    if (!(header.singleWavelength > 0) || float.IsInfinity(header.singleWavelength))
                        throw new Tm25FormatException("The file has one wavelength, and it is " + header.singleWavelength + " nm.");
                    // (a line is not a spectrum that can be sampled: the source is a narrow triangle, 4 nm wide, around the wavelength)
                    float w = header.singleWavelength;
                    e.spectrum = FromTable(new float[] { w - 2, w, w + 2 }, new float[] { 0, 1, 0 });
                    e.spectrumDescription = "one wavelength, " + w.ToString("G6", CultureInfo.InvariantCulture) + " nm (as a triangle 4 nm wide)";
                    efficacy = Efficacy(e.spectrum);
                    break;
                }
                case Tm25SpectralKind.WavelengthPerRay:
                {
                    List<float> l = new List<float>();
                    List<float> v = new List<float>();
                    for (int i = 0; i < wavelengthHistogram.Length; ++i)
                    {
                        if (wavelengthHistogram[i] > 0 || (l.Count > 0 && i > 0 && wavelengthHistogram[i - 1] > 0) ||
                            (i + 1 < wavelengthHistogram.Length && wavelengthHistogram[i + 1] > 0))
                        {
                            l.Add(header.minimumWavelength + i);
                            v.Add((float)wavelengthHistogram[i]);
                        }
                    }
                    e.spectrum = FromTable(l.ToArray(), v.ToArray());
                    e.spectrumDescription = "the wavelengths of the rays, summed over the source (" + l.Count + " bins of 1 nm)";
                    if (radiantSum > 0)
                        efficacy = lumensOfWavelengths / radiantSum;
                    break;
                }
                case Tm25SpectralKind.SharedTable:
                {
                    Tm25SpectralTable table = header.tables[0];
                    e.spectrum = FromTable(table.wavelengths, table.values);
                    e.spectrumDescription = "a table of " + table.wavelengths.Length + " points, " + table.wavelengths[0].ToString("G6", CultureInfo.InvariantCulture) +
                                            " to " + table.wavelengths[table.wavelengths.Length - 1].ToString("G6", CultureInfo.InvariantCulture) + " nm";
                    efficacy = Efficacy(e.spectrum);
                    break;
                }
                case Tm25SpectralKind.TablePerRay:
                {
                    // The tables, each with unit area and the flux of the rays that name it, summed (the index counts from 1, or from 0)
                    int firstIndex = smallestIndex == 0 ? 0 : 1;
                    double[] sum = new double[1 + 1000];
                    List<float> grid = new List<float>();
                    float lo = float.MaxValue;
                    float hi = float.MinValue;
                    foreach (Tm25SpectralTable table in header.tables)
                    {
                        lo = Math.Min(lo, table.wavelengths[0]);
                        hi = Math.Max(hi, table.wavelengths[table.wavelengths.Length - 1]);
                    }
                    int points = (int)Math.Ceiling(hi - lo) + 1;
                    if (points < 2 || points > 100000)
                        throw new Tm25FormatException("The spectral tables cover " + lo + " to " + hi + " nm.");
                    double[] mixture = new double[points];
                    for (int t = 0; t < header.tables.Count; ++t)
                    {
                        double weight = tableWeights[t + firstIndex];
                        if (!(weight > 0))
                            continue;
                        PiecewiseLinearSpectrum one = FromTable(header.tables[t].wavelengths, header.tables[t].values);
                        double area = 0;
                        for (int i = 0; i < points; ++i)
                            area += one.Evaluate(lo + i);
                        if (!(area > 0))
                            continue;
                        for (int i = 0; i < points; ++i)
                            mixture[i] += weight * one.Evaluate(lo + i) / area;
                    }
                    float[] lambdas = new float[points];
                    float[] values = new float[points];
                    for (int i = 0; i < points; ++i)
                    {
                        lambdas[i] = lo + i;
                        values[i] = (float)mixture[i];
                    }
                    e.spectrum = FromTable(lambdas, values);
                    e.spectrumDescription = "the " + header.tables.Count + " tables, summed over the source by the flux of the rays";
                    efficacy = Efficacy(e.spectrum);
                    break;
                }
            }

            // The flux of the source: the rays carry the luminous flux (lumens) or the radiant flux (watts) of the file
            if (photometric)
            {
                e.luminousFlux = luminousSum;
                if (header.luminousFluxLumens > 0 && Math.Abs(header.luminousFluxLumens - luminousSum) > 0.02 * header.luminousFluxLumens)
                    pbrt.Warning("TM-25 file " + filename + ": the header has " + header.luminousFluxLumens + " lm and the rays carry " + luminousSum + " lm.");
                if (header.hasRadiantFlux && radiantSum > 0)
                    e.radiantFlux = radiantSum;
            }
            else
            {
                e.radiantFlux = radiantSum;
                if (efficacy > 0)
                    e.luminousFlux = radiantSum * efficacy;
            }
            return e;
        }
    }

    public sealed unsafe class RayFileLight : LightBase
    {
        private readonly DenselySampledSpectrum Iemit;
        private readonly Float scale;
        // The flux of the source in the units of the scene (lumens, with the spectrum of one nit)
        private readonly Float flux;
        private readonly Tm25Emission data;
        private readonly Float unitScale;
        // The patch in the frame of the light, in scene units
        private readonly Float x0, y0, width, height, planeZ;
        private readonly Float cellArea;
        private readonly Float cellSolidAngle;
        private readonly PiecewiseConstant2D positionDistribution;

        public RayFileLight(Transform renderFromLight, MediumInterface mediumInterface, Spectrum I, Float scale, Float flux, Tm25Emission data,
                            Float unitScale, Allocator alloc)
            : base(LightType.DeltaPosition, renderFromLight, mediumInterface)
        {
            Iemit = LookupSpectrum(I);
            this.scale = scale;
            this.flux = flux;
            this.data = data;
            this.unitScale = unitScale;
            x0 = (Float)(data.minX * unitScale);
            y0 = (Float)(data.minY * unitScale);
            width = (Float)((data.maxX - data.minX) * unitScale);
            height = (Float)((data.maxY - data.minY) * unitScale);
            planeZ = (Float)(data.planeZ * unitScale);
            cellArea = width * height / (data.positionCountX * data.positionCountY);
            cellSolidAngle = 4 * Pi / (data.directionCount * data.directionCount);
            Array2D<Float> shares = new Array2D<Float>(data.positionCountX, data.positionCountY);
            for (int y = 0; y < data.positionCountY; ++y)
                for (int x = 0; x < data.positionCountX; ++x)
                    shares[x, y] = data.positionShare[x + data.positionCountX * y];
            positionDistribution = new PiecewiseConstant2D(shares);
            imageBytes += (long)(data.positionShare.Length + data.directionShare.Length + data.directionCumulative.Length) * sizeof(float);
        }

        private int PositionCell(Float x, Float y, out bool inside)
        {
            Float u = (x - x0) / width;
            Float v = (y - y0) / height;
            inside = u >= 0 && u < 1 && v >= 0 && v < 1;
            if (!inside)
                return 0;
            int ix = Math.Min(data.positionCountX - 1, (int)(u * data.positionCountX));
            int iy = Math.Min(data.positionCountY - 1, (int)(v * data.positionCountY));
            return ix + data.positionCountX * iy;
        }

        private int DirectionCell(Vector3f wLocal)
        {
            Point2f uv = pbrt.EqualAreaSphereToSquare(wLocal);
            int nd = data.directionCount;
            int jx = Math.Min(nd - 1, Math.Max(0, (int)(uv.x * nd)));
            int jy = Math.Min(nd - 1, Math.Max(0, (int)(uv.y * nd)));
            return jx + nd * jy;
        }

        // The radiance at a cell of the position toward a cell of the direction, with the cosine of the direction with the axis
        private SampledSpectrum Radiance(int positionCell, int directionCell, Float cosine, SampledWavelengths lambda)
        {
            Float share = data.positionShare[positionCell] * data.directionShare[(long)positionCell * data.directionCount * data.directionCount + directionCell];
            if (!(share > 0) || !(cosine > 0))
                return new SampledSpectrum(0.0f);
            return scale * Iemit.Sample(lambda) * (flux * share / (cellArea * cellSolidAngle * cosine));
        }

        public override pstd.optional<LightLiSample> SampleLi(LightSampleContext ctx, Point2f u, SampledWavelengths lambda,
                                                              bool allowIncompletePDF = false)
        {
            Float pdfUnit;
            Point2f uv = positionDistribution.Sample(u, &pdfUnit);
            if (!(pdfUnit > 0))
                return default;
            Float pdfArea = pdfUnit / (width * height);
            Point3f pLocal = new Point3f(x0 + uv.x * width, y0 + uv.y * height, planeZ);
            Point3f p = renderFromLight.Apply(pLocal);
            Vector3f wi = p - ctx.p();
            Float distance2 = pbrt.LengthSquared(wi);
            if (!(distance2 > 0))
                return default;
            wi = pbrt.Normalize(wi);
            Vector3f wLocal = pbrt.Normalize(renderFromLight.ApplyInverse(-wi));
            Float cosine = Math.Abs(wLocal.z);
            if (!(cosine > 1e-7f))
                return default;
            bool inside;
            int positionCell = PositionCell(pLocal.x, pLocal.y, out inside);
            if (!inside)
                positionCell = Math.Min(data.positionCountX * data.positionCountY - 1, Math.Max(0, positionCell));
            SampledSpectrum L = Radiance(positionCell, DirectionCell(wLocal), cosine, lambda);
            if (!(bool)L)
                return default;
            Float pdf = pdfArea * distance2 / cosine;
            return new LightLiSample(L, wi, pdf, new Interaction(p, mediumInterface));
        }

        public override Float PDF_Li(LightSampleContext ctx, Vector3f wi, bool allowIncompletePDF = false)
        {
            return 0;
        }

        public override SampledSpectrum Phi(SampledWavelengths lambda)
        {
            return scale * Iemit.Sample(lambda) * flux;
        }

        public override pstd.optional<LightBounds> Bounds()
        {
            Point3f a = renderFromLight.Apply(new Point3f(x0, y0, planeZ));
            Point3f b = renderFromLight.Apply(new Point3f(x0 + width, y0, planeZ));
            Point3f c = renderFromLight.Apply(new Point3f(x0, y0 + height, planeZ));
            Point3f d = renderFromLight.Apply(new Point3f(x0 + width, y0 + height, planeZ));
            Bounds3f bounds = new Bounds3f(new Point3f(Math.Min(Math.Min(a.x, b.x), Math.Min(c.x, d.x)), Math.Min(Math.Min(a.y, b.y), Math.Min(c.y, d.y)),
                                                       Math.Min(Math.Min(a.z, b.z), Math.Min(c.z, d.z))),
                                           new Point3f(Math.Max(Math.Max(a.x, b.x), Math.Max(c.x, d.x)), Math.Max(Math.Max(a.y, b.y), Math.Max(c.y, d.y)),
                                                       Math.Max(Math.Max(a.z, b.z), Math.Max(c.z, d.z))));
            Float phi = flux * scale * Iemit.MaxValue();
            return new LightBounds(bounds, new Vector3f(0, 0, 1), phi, std.cos(Pi), std.cos(Pi / 2), false);
        }

        public override pstd.optional<LightLeSample> SampleLe(Point2f u1, Point2f u2, ref SampledWavelengths lambda, Float time)
        {
            Float pdfUnit;
            Point2f uv = positionDistribution.Sample(u1, &pdfUnit);
            if (!(pdfUnit > 0))
                return default;
            int nx = data.positionCountX;
            int ny = data.positionCountY;
            int ix = Math.Min(nx - 1, Math.Max(0, (int)(uv.x * nx)));
            int iy = Math.Min(ny - 1, Math.Max(0, (int)(uv.y * ny)));
            int positionCell = ix + nx * iy;
            int directionCells = data.directionCount * data.directionCount;
            long start = (long)positionCell * directionCells;

            // The cell of the direction: the first whose cumulative share is above u2.x (the cells without flux have the share of the one before)
            Float uc = u2.x;
            int lo = 0;
            int hi = directionCells - 1;
            while (lo < hi)
            {
                int mid = (lo + hi) / 2;
                if (data.directionCumulative[start + mid] > uc)
                    hi = mid;
                else
                    lo = mid + 1;
            }
            int cell = lo;
            Float share = data.directionShare[start + cell];
            if (!(share > 0))
                return default;
            Float before = cell > 0 ? data.directionCumulative[start + cell - 1] : 0;
            Float remapped = Math.Min((Float)OneMinusEpsilon, Math.Max(0, (uc - before) / share));
            int jx = cell % data.directionCount;
            int jy = cell / data.directionCount;
            Point2f uvDirection = new Point2f((jx + remapped) / data.directionCount, (jy + u2.y) / data.directionCount);
            Vector3f wLocal = pbrt.EqualAreaSquareToSphere(uvDirection);
            Float cosine = Math.Abs(wLocal.z);
            if (!(cosine > 1e-7f))
                return default;

            Point3f pLocal = new Point3f(x0 + uv.x * width, y0 + uv.y * height, planeZ);
            Float pdfPos = pdfUnit / (width * height);
            Float pdfDir = share / cellSolidAngle;
            Point3f p = renderFromLight.Apply(pLocal);
            Vector3f w = pbrt.Normalize(renderFromLight.Apply(wLocal));
            Normal3f n = pbrt.Normalize(renderFromLight.Apply(new Normal3f(0, 0, wLocal.z >= 0 ? 1 : -1)));
            Interaction intr = new Interaction(p, n, time, mediumInterface.outside);
            SampledSpectrum L = Radiance(positionCell, cell, cosine, lambda);
            return new LightLeSample(L, new Ray(p, w, time), intr, pdfPos, pdfDir);
        }

        public override void PDF_Le(Interaction intr, Vector3f w, Float* pdfPos, Float* pdfDir)
        {
            Point(renderFromLight.ApplyInverse(intr.p()), renderFromLight.ApplyInverse(w), pdfPos, pdfDir);
        }

        public override void PDF_Le(Ray ray, Float* pdfPos, Float* pdfDir)
        {
            Point(renderFromLight.ApplyInverse(ray.o), renderFromLight.ApplyInverse(ray.d), pdfPos, pdfDir);
        }

        // The densities of a point and a direction in the frame of the light: the patch cell of the point and the direction cell of the direction
        private void Point(Point3f pLocal, Vector3f wLocal, Float* pdfPos, Float* pdfDir)
        {
            *pdfPos = 0;
            *pdfDir = 0;
            bool inside;
            int positionCell = PositionCell(pLocal.x, pLocal.y, out inside);
            if (!inside)
                return;
            wLocal = pbrt.Normalize(wLocal);
            int cell = DirectionCell(wLocal);
            Float share = data.directionShare[(long)positionCell * data.directionCount * data.directionCount + cell];
            Float positionShare = data.positionShare[positionCell];
            if (!(positionShare > 0))
                return;
            // (the density of the position: the share of the cell over its area)
            *pdfPos = positionShare * data.positionCountX * data.positionCountY / (width * height);
            *pdfDir = share / cellSolidAngle;
        }

        public override string ToString()
        {
            return pbrt.StringPrintf("[ RayFileLight %s source: %s flux: %f scale: %f ]", BaseToString(), data.sourceName, flux, scale);
        }

        public static RayFileLight Create(Transform renderFromLight, Medium medium, ParameterDictionary parameters, RGBColorSpace colorSpace,
                                          FileLoc loc, Allocator alloc)
        {
            string filename = pbrt.ResolveFilename(parameters.GetOneString("filename", parameters.GetOneString("rayfile", "")));
            if (filename.Length == 0)
                pbrt.ErrorExit(loc, "\"rayfile\" light: no \"filename\" (a TM-25 ray file) is given.");
            int positionResolution = parameters.GetOneInt("positionresolution", 32);
            int directionResolution = parameters.GetOneInt("directionresolution", 64);
            Float unitScale = parameters.GetOneFloat("unitscale", 0.001f);
            if (!(unitScale > 0))
                pbrt.ErrorExit(loc, "\"unitscale\" is " + unitScale + ", it is the size of a millimeter in scene units.");
            Tm25Emission data = Tm25Loader.Load(filename, positionResolution, directionResolution, loc);
            pbrt.Warning(loc, "TM-25 file " + System.IO.Path.GetFileName(filename) + " (" + data.sourceName + "): " + data.raysUsed + " of " + data.raysRead +
                              " rays, spectrum: " + data.spectrumDescription + ", " + data.occupiedCells + " cells with rays, " +
                              data.meanRaysPerCell.ToString("F1", CultureInfo.InvariantCulture) + " rays on average per cell" +
                              (data.meanRaysPerCell < 4 ? " (few: lower \"positionresolution\" or \"directionresolution\")" : "") + ".");

            // The emission: the spectrum of the file unless the scene gives one
            Spectrum defaultSpectrum = data.spectrum != null ? data.spectrum : colorSpace.illuminant;
            LightEmission emission = LightUnits.Read(parameters, "I", defaultSpectrum, colorSpace, alloc);

            // The flux: the power of the scene if it has one, otherwise the flux of the file (lumens; for a file in watts the efficacy of its spectrum, or the
            // "efficacy" of the scene)
            Float flux = emission.luminousFlux;
            if (!(flux > 0))
            {
                if (data.luminousFlux > 0)
                {
                    flux = (Float)data.luminousFlux;
                }
                else if (data.radiantFlux > 0 && LightUnits.Efficacy(parameters) > 0)
                {
                    flux = (Float)(data.radiantFlux * LightUnits.Efficacy(parameters));
                }
                else
                {
                    pbrt.ErrorExit(loc, filename + ": the file has its flux in watts and no spectral data to tell the lumens, give a \"power\" (or an \"efficacy\" " +
                                        "to turn the watts of the file into lumens).");
                }
            }

            Point3f from = parameters.GetOnePoint3f("from", new Point3f(0, 0, 0));
            Point3f to = parameters.GetOnePoint3f("to", new Point3f(from.x, from.y, from.z - 1));
            bool flipZ = parameters.GetOneBool("flipz", false);
            Vector3f axis = to - from;
            if (flipZ)
                axis = -axis;
            if (pbrt.Length(axis) == 0)
                pbrt.ErrorExit(loc, "\"from\" and \"to\" of a ray file light are the same point.");
            Transform dirToZ = new Transform(Frame.FromZ(pbrt.Normalize(axis)));
            Transform t = pbrt.Translate(new Vector3f(from.x, from.y, from.z)) * pbrt.Inverse(dirToZ);
            return new RayFileLight(renderFromLight * t, new MediumInterface(medium), emission.spectrum, emission.scale, flux, data, unitScale, alloc);
        }
    }
}
