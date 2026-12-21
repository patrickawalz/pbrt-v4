// (not in pbrt-v4) cpu/volumepathsupport_smsrestirspmis.cs
//
// The spatial stage of the resampling of cpu/volumepathsupport_smsrestir.cs with the stochastic pairwise MIS: Hedstrom, Kettunen, Lin, Wyman and Li,
// "Stochastic Pairwise MIS for Unbiased Large-Kernel Reuse in Real-Time" (Eurographics 2026), ported from the released MiniSPMIS (SPMIS.cs.slang).
//
//   "string smsrestirspatial"            "pairwise" (the neighbour of one random pixel, the default) or "spmis"
//   "integer smsrestirspmiscandidates"   the number of the spatial candidates N~ of a pixel (3, as MiniSPMIS)
//   "integer smsrestirspmiscell"         the side in pixels of the tiles that the reuse cells are cut from (16, as MiniSPMIS)
//   "integer smsrestirspmissearch"       the number of the searches for a neighbour cell (8, as the shader; the paper has 12), each in a radius 1.25 times
//                                        the one before, from "smsrestirradius" (30)
//   "bool smsrestirspmisdefensive"       the defensive variant of the pairwise weights (true, as MiniSPMIS)
//
// The pixels are sorted into cells by their tile, their object and the quantized normal of the shading point (the cells of one tile). A pixel takes a
// cell at random with the probability of its confidence sum (a weighted reservoir sampling over the cells around it); the canonical weight (equation 18) is
// estimated with the shift of its canonical sample to one pixel of the cell, and N~ candidates are drawn from the reservoirs of the cell with the
// probability of equation 17 (the confidence times the target times the contribution weight; as the shader, a resampling over 8 stratified draws of the cell
// gives the reciprocal of that probability), each with the stochastic non-canonical weight (equation 16). The confidences of the non-canonical pixels are
// scaled by N~ over the number of pixels of the cell (section 4.3). The shift mapping and its checks are those of the pairwise stage; its Jacobian is 1.

using System;
using System.Collections.Generic;

namespace pbrt
{
    using static pbrt;

    public abstract unsafe partial class VolumePathSupport
    {
        bool smsRestirSpmis;
        int spmisCandidates = 3;
        int spmisCellSize = 16;
        int spmisSearch = 8;
        bool spmisDefensive = true;
        const int SpmisSelectionDraws = 8;

        struct SpmisCellKey : IEquatable<SpmisCellKey>
        {
            public int tileX, tileY, objectHash, normalX, normalY, normalZ;

            public bool Equals(SpmisCellKey other)
            {
                return tileX == other.tileX && tileY == other.tileY && objectHash == other.objectHash && normalX == other.normalX && normalY == other.normalY &&
                       normalZ == other.normalZ;
            }

            public override bool Equals(object obj)
            {
                return obj is SpmisCellKey other && Equals(other);
            }

            public override int GetHashCode()
            {
                return HashCode.Combine(tileX, tileY, objectHash, normalX, normalY, normalZ);
            }
        }

        sealed class SpmisCell
        {
            public long confidenceSum;
            public List<int> pixels = new List<int>();
            public List<int> reservoirs = new List<int>();
            public Float[] importances;
        }

        protected void ParseSmsRestirSpmis(ParameterDictionary parameters, FileLoc loc)
        {
            string spatial = parameters.GetOneString("smsrestirspatial", "pairwise");
            if (spatial != "pairwise" && spatial != "spmis")
            {
                ErrorExit(loc, "\"smsrestirspatial\" is \"pairwise\" or \"spmis\".");
            }
            smsRestirSpmis = spatial == "spmis";
            spmisCandidates = Math.Max(1, parameters.GetOneInt("smsrestirspmiscandidates", 3));
            spmisCellSize = Math.Max(1, parameters.GetOneInt("smsrestirspmiscell", 16));
            spmisSearch = Math.Max(1, parameters.GetOneInt("smsrestirspmissearch", 8));
            spmisDefensive = parameters.GetOneBool("smsrestirspmisdefensive", true);
        }

        // quantizeConfidence and dequantizeConfidence of the shader (the sums of the cells are integers)
        static long SpmisQuantize(Float confidence)
        {
            return (long)(confidence * 1000);
        }

        static Float SpmisDequantize(long quantized)
        {
            return (Float)quantized / 1000;
        }

        static Float SafeDivide(Float a, Float b)
        {
            return Math.Abs(b) > 0 ? a / b : 0;
        }

        // the canonical weight of one candidate (equation 19, with the defensive term of the canonical sample added by the caller)
        Float SpmisCanonicalBeta(Float ci, Float cc, Float cSum, Float targetFromI, Float targetC)
        {
            if (spmisDefensive)
            {
                return ci / (cSum + cc) * SafeDivide(cc * targetC, cc * targetC + cSum * targetFromI);
            }
            return ci / cSum * SafeDivide(cc * targetC, cc * targetC + cSum * targetFromI);
        }

        // equation 16 without the factors of the stochastic selection
        Float SpmisNonCanonical(Float ci, Float cc, Float cSum, Float targetFromI, Float targetC)
        {
            if (spmisDefensive)
            {
                return cSum / (cSum + cc) * SafeDivide(ci * targetFromI, cSum * targetFromI + cc * targetC);
            }
            return SafeDivide(ci * targetFromI, cSum * targetFromI + cc * targetC);
        }

        SpmisCellKey SpmisKey(int tileX, int tileY, int objectHash, int[] attributes, int index)
        {
            SpmisCellKey key;
            key.tileX = tileX;
            key.tileY = tileY;
            key.objectHash = objectHash;
            key.normalX = attributes[index * 3];
            key.normalY = attributes[index * 3 + 1];
            key.normalZ = attributes[index * 3 + 2];
            return key;
        }

        // The spatial resampling of the pass with the stochastic pairwise MIS; `spatial` receives the reservoir of each pixel
        void SpmisSpatialPass(Bounds2i bounds, int count, int pass, SmsReservoir[] spatial)
        {
            // The quantized normal and the object of every shading point, and the cells
            int[] attributes = new int[count * 3];
            int[] objectHashes = new int[count];
            Dictionary<SpmisCellKey, SpmisCell> cells = new Dictionary<SpmisCellKey, SpmisCell>();
            for (int y = bounds.pMin.y; y < bounds.pMax.y; ++y)
            {
                for (int x = bounds.pMin.x; x < bounds.pMax.x; ++x)
                {
                    int index = PixelIndex(new Point2i(x, y));
                    SmsRestirPixel shading = smsPixels[index];
                    if (shading == null)
                    {
                        continue;
                    }
                    Normal3f n = shading.x1.n;
                    attributes[index * 3] = (int)Math.Floor(n.x * 2);
                    attributes[index * 3 + 1] = (int)Math.Floor(n.y * 2);
                    attributes[index * 3 + 2] = (int)Math.Floor(n.z * 2);
                    objectHashes[index] = System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(shading.x1.material) * 31 +
                                          System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(shading.x1.areaLight);
                    SpmisCellKey key = SpmisKey(x / spmisCellSize, y / spmisCellSize, objectHashes[index], attributes, index);
                    if (!cells.TryGetValue(key, out SpmisCell cell))
                    {
                        cell = new SpmisCell();
                        cells.Add(key, cell);
                    }
                    SmsReservoir reservoir = smsTemporal[index];
                    cell.confidenceSum += SpmisQuantize(reservoir.confidence);
                    cell.pixels.Add(index);
                    if (reservoir.valid && reservoir.W > 0 && reservoir.target > 0)
                    {
                        cell.reservoirs.Add(index);
                    }
                }
            }
            foreach (SpmisCell cell in cells.Values)
            {
                cell.importances = new Float[cell.reservoirs.Count];
                for (int i = 0; i < cell.importances.Length; ++i)
                {
                    SmsReservoir reservoir = smsTemporal[cell.reservoirs[i]];
                    cell.importances[i] = reservoir.confidence * reservoir.target * reservoir.W;
                }
            }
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
                    spatial[index] = SpmisPixel(pPixel, index, bounds, attributes, objectHashes, cells, rng);
                }
            });
        }

        // findSimilarCell of the shader: a cell around the pixel, chosen with the probability of its confidence sum among those with a similar normal
        SpmisCell SpmisFindCell(Point2i pPixel, int index, Bounds2i bounds, int[] attributes, int[] objectHashes, Dictionary<SpmisCellKey, SpmisCell> cells, RNG rng)
        {
            cells.TryGetValue(SpmisKey(pPixel.x / spmisCellSize, pPixel.y / spmisCellSize, objectHashes[index], attributes, index), out SpmisCell centerCell);
            Float radius = smsRestirRadius;
            Float totalWeight = centerCell != null ? SpmisDequantize(centerCell.confidenceSum) : 0;
            SpmisCell selected = centerCell;
            for (int i = 0; i < spmisSearch; ++i)
            {
                Float r = std.sqrt(rng.Uniform<Float>());
                Float phi = 2 * Pi * rng.Uniform<Float>();
                int x = Math.Max(bounds.pMin.x, Math.Min(bounds.pMax.x - 1, (int)(pPixel.x + r * std.cos(phi) * radius)));
                int y = Math.Max(bounds.pMin.y, Math.Min(bounds.pMax.y - 1, (int)(pPixel.y + r * std.sin(phi) * radius)));
                radius *= 1.25f;
                int other = PixelIndex(new Point2i(x, y));
                if (smsPixels[other] == null)
                {
                    continue;
                }
                // the attributes of the pixel, within one step of those of the center
                int[] clamped = new int[3];
                for (int k = 0; k < 3; ++k)
                {
                    clamped[k] = Math.Max(attributes[index * 3 + k] - 1, Math.Min(attributes[index * 3 + k] + 1, attributes[other * 3 + k]));
                }
                SpmisCellKey key = SpmisKey(x / spmisCellSize, y / spmisCellSize, objectHashes[other], clamped, 0);
                if (!cells.TryGetValue(key, out SpmisCell cell) || ReferenceEquals(cell, centerCell))
                {
                    continue;
                }
                Float weight = SpmisDequantize(cell.confidenceSum);
                totalWeight += weight;
                if (rng.Uniform<Float>() * totalWeight < weight)
                {
                    selected = cell;
                }
            }
            return selected;
        }

        // sampleFromCell of the shader: a reservoir of the cell with the probability of equation 17, and the estimate of its reciprocal
        int SpmisSampleFromCell(SpmisCell cell, RNG rng, out Float selectionWeight)
        {
            int n = cell.reservoirs.Count;
            Float weightSum = 0;
            int selected = 0;
            Float selectedP = 0;
            for (int k = 0; k < SpmisSelectionDraws; ++k)
            {
                Float u = (k + rng.Uniform<Float>()) / SpmisSelectionDraws;
                int j = Math.Min((int)(u * n), n - 1);
                Float p = cell.importances[j];
                Float w = p * n;
                weightSum += w;
                if (weightSum * rng.Uniform<Float>() < w)
                {
                    selected = j;
                    selectedP = p;
                }
            }
            selectionWeight = selectedP > 0 ? weightSum / (SpmisSelectionDraws * selectedP) : 0;
            return selected;
        }

        SmsReservoir SpmisPixel(Point2i pPixel, int index, Bounds2i bounds, int[] attributes, int[] objectHashes, Dictionary<SpmisCellKey, SpmisCell> cells, RNG rng)
        {
            SmsRestirPixel pixel = smsPixels[index];
            SmsReservoir canonical = smsTemporal[index];
            SpmisCell cell = SpmisFindCell(pPixel, index, bounds, attributes, objectHashes, cells, rng);
            if (cell == null || cell.pixels.Count == 0)
            {
                return canonical;
            }
            Float cc = SpmisDequantize(SpmisQuantize(canonical.confidence));
            int pixelN = cell.pixels.Count;
            Float cSum = SpmisDequantize(cell.confidenceSum) * ((Float)spmisCandidates / pixelN);
            Float weightSum = 0;
            SmsReservoir result = canonical;
            bool canonicalValid = canonical.valid && canonical.W > 0 && canonical.target > 0;
            // the canonical weight, estimated with a single pixel of the cell
            if (canonicalValid)
            {
                int j = Math.Min((int)(rng.Uniform<Float>() * pixelN), pixelN - 1);
                int other = cell.pixels[j];
                Float ci = SpmisDequantize(SpmisQuantize(smsTemporal[other].confidence)) * ((Float)spmisCandidates / pixelN);
                Float shiftedTarget = 0;
                if (other == index)
                {
                    shiftedTarget = canonical.target;
                }
                else if (ShiftChecked(canonical.sample, pixel, smsPixels[other], out SmsRestirSample inOther, out SampledSpectrum inOtherValue))
                {
                    shiftedTarget = inOtherValue.Average();
                }
                Float mc = spmisDefensive ? cc / (cc + cSum) : 0;
                mc += pixelN * SpmisCanonicalBeta(ci, cc, cSum, shiftedTarget, canonical.target);
                weightSum = mc * canonical.target * canonical.W;
            }
            if (cell.reservoirs.Count > 0)
            {
                for (int i = 0; i < spmisCandidates; ++i)
                {
                    int j = SpmisSampleFromCell(cell, rng, out Float selectionWeight);
                    if (!(selectionWeight > 0))
                    {
                        continue;
                    }
                    int source = cell.reservoirs[j];
                    SmsReservoir candidate = smsTemporal[source];
                    Float ci = SpmisDequantize(SpmisQuantize(candidate.confidence)) * ((Float)spmisCandidates / pixelN);
                    SmsRestirSample shifted = candidate.sample;
                    SampledSpectrum shiftedValue = candidate.value;
                    if (source != index)
                    {
                        if (!ShiftChecked(candidate.sample, smsPixels[source], pixel, out shifted, out shiftedValue))
                        {
                            continue;
                        }
                    }
                    Float shiftedTarget = shiftedValue.Average();
                    if (!(shiftedTarget > 0))
                    {
                        continue;
                    }
                    Float m = selectionWeight / spmisCandidates * SpmisNonCanonical(ci, cc, cSum, candidate.target, shiftedTarget);
                    Float w = m * shiftedTarget * candidate.W;
                    weightSum += w;
                    if (rng.Uniform<Float>() * weightSum < w)
                    {
                        result = candidate;
                        result.sample = shifted;
                        result.value = shiftedValue;
                        result.target = shiftedTarget;
                        result.valid = true;
                    }
                }
            }
            result.W = result.valid && result.target > 0 ? weightSum / result.target : 0;
            result.confidence = (cSum + cc) / (1 + spmisCandidates);
            return result;
        }
    }
}
