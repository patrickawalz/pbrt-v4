// (not in pbrt-v4) LEAN mapping: Olano and Baker, "LEAN Mapping", I3D 2010.
//
// A normal map holds the normals of a surface that the texel is too large to show. Filtering the normals (a mip map)
// averages them to a normal that is too smooth: the roughness that the map had at the finer level is lost, so a distant
// bumpy surface turns to a smooth shiny one. LEAN keeps, for each texel, the slope of the normal b = (nx / nz, ny / nz)
// and the second moments of the slope M = (bx^2, bx by, by^2). Both are linear in the normal distribution of a footprint,
// so they filter linearly (the mip map, the trilinear and the anisotropic lookups). The covariance of the slopes in a
// footprint is then  Sigma = M - b b^T : the roughness that the footprint has and the mean slope does not show.
//
// A conductor adds that covariance to its own: for the Beckmann and the Trowbridge-Reitz distributions of the roughness
// alpha, the variance of the slope along an axis is alpha^2 / 2, and the convolution of two distributions adds the
// variances, so   alpha'^2 = alpha^2 + 2 Sigma .
//
// The BSDF is axis aligned in the frame of the shading tangent (dpdu), so only the diagonal of Sigma is used; the
// covariance between the two axes (a map of grooves that run across the tangent) is left out.
//
// Parameters of a material: "bool lean" true, with its "string normalmap". The filtered mean normal replaces the
// normal of the map, and the roughness of the material is widened. It is not combined with "normalmapframework"
// "surfgrad" or with a bump texture.

using System;
using System.Collections.Generic;

namespace pbrt
{
    // The result of a lookup in a LeanMap
    public struct LeanSample
    {
        // The mean slope (nx / nz, ny / nz) of the footprint
        public Float bx, by;
        // The covariance of the slopes in the footprint, M - b b^T
        public Float sxx, sxy, syy;
    }

    // LeanMap Definition
    public sealed unsafe class LeanMap
    {
        // LeanMap Public Methods
        // The pyramid of a tangent space normal map (the channels R, G and B hold (n + 1) / 2)
        public LeanMap(Image normalMap)
        {
            Point2i resolution = normalMap.Resolution();
            int width = resolution.x;
            int height = resolution.y;
            Float[] finest = new Float[width * height * ChannelCount];
            for (int y = 0; y < height; ++y)
            {
                for (int x = 0; x < width; ++x)
                {
                    Float nx = 2 * normalMap.GetChannel(new Point2i(x, y), 0) - 1;
                    Float ny = 2 * normalMap.GetChannel(new Point2i(x, y), 1) - 1;
                    Float nz = 2 * normalMap.GetChannel(new Point2i(x, y), 2) - 1;
                    // A normal at the horizon has no finite slope
                    nz = Math.Max(nz, MinimumNormalZ);
                    Float bx = nx / nz;
                    Float by = ny / nz;
                    int offset = (y * width + x) * ChannelCount;
                    finest[offset + 0] = bx;
                    finest[offset + 1] = by;
                    finest[offset + 2] = bx * bx;
                    finest[offset + 3] = bx * by;
                    finest[offset + 4] = by * by;
                }
            }
            BuildPyramid(finest, width, height);
        }

        // The pyramid of the gradients of a height map (leadr.cs): the slopes are the change of the height, in the units of the
        // scale, over the texture coordinate
        private LeanMap(Image heightMap, Float scale)
        {
            Point2i resolution = heightMap.Resolution();
            int width = resolution.x;
            int height = resolution.y;
            Float[] finest = new Float[width * height * ChannelCount];
            WrapMode2D repeat = new WrapMode2D(WrapMode.Repeat);
            for (int y = 0; y < height; ++y)
            {
                for (int x = 0; x < width; ++x)
                {
                    // The central differences; the image row grows as the texture coordinate v falls
                    Float du = 0.5f * (heightMap.GetChannel(new Point2i(x + 1, y), 0, repeat) - heightMap.GetChannel(new Point2i(x - 1, y), 0, repeat));
                    Float dv = -0.5f * (heightMap.GetChannel(new Point2i(x, y + 1), 0, repeat) - heightMap.GetChannel(new Point2i(x, y - 1), 0, repeat));
                    Float gu = du * width * scale;
                    Float gv = dv * height * scale;
                    int offset = (y * width + x) * ChannelCount;
                    finest[offset + 0] = gu;
                    finest[offset + 1] = gv;
                    finest[offset + 2] = gu * gu;
                    finest[offset + 3] = gu * gv;
                    finest[offset + 4] = gv * gv;
                }
            }
            BuildPyramid(finest, width, height);
        }

        public static LeanMap FromHeights(Image heightMap, Float scale)
        {
            return new LeanMap(heightMap, scale);
        }

        private void BuildPyramid(Float[] finest, int width, int height)
        {
            levels.Add(finest);
            levelWidths.Add(width);
            levelHeights.Add(height);
            while (width > 1 || height > 1)
            {
                int nextWidth = Math.Max(1, (width + 1) / 2);
                int nextHeight = Math.Max(1, (height + 1) / 2);
                Float[] source = levels[levels.Count - 1];
                Float[] next = new Float[nextWidth * nextHeight * ChannelCount];
                for (int y = 0; y < nextHeight; ++y)
                {
                    for (int x = 0; x < nextWidth; ++x)
                    {
                        // The 2 x 2 block, with the last row and column repeated when the size is odd
                        int x0 = Math.Min(2 * x, width - 1);
                        int x1 = Math.Min(2 * x + 1, width - 1);
                        int y0 = Math.Min(2 * y, height - 1);
                        int y1 = Math.Min(2 * y + 1, height - 1);
                        for (int c = 0; c < ChannelCount; ++c)
                        {
                            Float sum = source[(y0 * width + x0) * ChannelCount + c] + source[(y0 * width + x1) * ChannelCount + c] +
                                        source[(y1 * width + x0) * ChannelCount + c] + source[(y1 * width + x1) * ChannelCount + c];
                            next[(y * nextWidth + x) * ChannelCount + c] = 0.25f * sum;
                        }
                    }
                }
                levels.Add(next);
                levelWidths.Add(nextWidth);
                levelHeights.Add(nextHeight);
                width = nextWidth;
                height = nextHeight;
            }
        }

        // The map of the image, made once for the image
        public static LeanMap ForImage(Image normalMap)
        {
            lock (cache)
            {
                LeanMap map;
                if (!cache.TryGetValue(normalMap, out map))
                {
                    map = new LeanMap(normalMap);
                    cache[normalMap] = map;
                }
                return map;
            }
        }

        // "bool lean": the material takes the LEAN map of its normal map
        public static void Attach(Material material, ParameterDictionary parameters, Image normalMap, bool surfgrad, FileLoc loc)
        {
            if (!parameters.GetOneBool("lean", false))
            {
                return;
            }
            if (normalMap == null)
            {
                pbrt.ErrorExit(loc, "\"bool lean\" needs a \"string normalmap\"");
            }
            if (surfgrad)
            {
                pbrt.ErrorExit(loc, "\"bool lean\" does not combine with the surface-gradient framework (\"normalmapframework\" \"surfgrad\")");
            }
            material.lean = ForImage(normalMap);
        }

        public int LevelCount()
        {
            return levels.Count;
        }

        // The filtered moments over the footprint of the pixel. uv are the texture coordinates of the point as the normal map
        // reads them (u, 1 - v is done here); the derivatives are those of the surface interaction.
        public LeanSample Lookup(Point2f uv, Float dudx, Float dudy, Float dvdx, Float dvdy)
        {
            Float widthU = Math.Max(Math.Abs(dudx), Math.Abs(dudy)) * levelWidths[0];
            Float widthV = Math.Max(Math.Abs(dvdx), Math.Abs(dvdy)) * levelHeights[0];
            Float width = Math.Max(widthU, widthV);
            Float level = width > 1 ? (Float)Math.Log2(width) : 0;
            level = Math.Min(level, levels.Count - 1);
            int low = (int)Math.Floor(level);
            int high = Math.Min(low + 1, levels.Count - 1);
            Float t = level - low;

            Point2f flipped = new Point2f(uv[0], 1 - uv[1]);
            Float[] a = Bilerp(low, flipped);
            Float[] b = a;
            if (high != low && t > 0)
            {
                b = Bilerp(high, flipped);
            }
            Float[] m = new Float[ChannelCount];
            for (int c = 0; c < ChannelCount; ++c)
            {
                m[c] = (1 - t) * a[c] + t * b[c];
            }
            LeanSample sample = new LeanSample();
            sample.bx = m[0];
            sample.by = m[1];
            // The covariance of a mean cannot be negative; the rounding of the filter can make it so
            sample.sxx = Math.Max(0, m[2] - m[0] * m[0]);
            sample.syy = Math.Max(0, m[4] - m[1] * m[1]);
            sample.sxy = m[3] - m[0] * m[1];
            return sample;
        }

        // The roughness alpha with the variance of the slopes added: alpha' = sqrt(alpha^2 + addedAlpha2), where addedAlpha2 is
        // twice the covariance of the slopes (SurfaceInteraction.leanAlphaX2)
        public static Float Widen(Float alpha, Float addedAlpha2)
        {
            return (Float)Math.Sqrt(alpha * alpha + addedAlpha2);
        }

        // LeanMap Private Methods
        // The bilinear lookup of one level; the map repeats
        private Float[] Bilerp(int level, Point2f p)
        {
            int width = levelWidths[level];
            int height = levelHeights[level];
            Float[] data = levels[level];
            Float x = p[0] * width - 0.5f;
            Float y = p[1] * height - 0.5f;
            int xi = (int)Math.Floor(x);
            int yi = (int)Math.Floor(y);
            Float dx = x - xi;
            Float dy = y - yi;
            int x0 = Wrap(xi, width);
            int x1 = Wrap(xi + 1, width);
            int y0 = Wrap(yi, height);
            int y1 = Wrap(yi + 1, height);
            Float[] result = new Float[ChannelCount];
            for (int c = 0; c < ChannelCount; ++c)
            {
                result[c] = (1 - dx) * (1 - dy) * data[(y0 * width + x0) * ChannelCount + c] +
                            dx * (1 - dy) * data[(y0 * width + x1) * ChannelCount + c] +
                            (1 - dx) * dy * data[(y1 * width + x0) * ChannelCount + c] +
                            dx * dy * data[(y1 * width + x1) * ChannelCount + c];
            }
            return result;
        }

        private static int Wrap(int i, int size)
        {
            int r = i % size;
            return r < 0 ? r + size : r;
        }

        // LeanMap Private Members
        // bx, by, bx^2, bx by, by^2
        private const int ChannelCount = 5;
        private const Float MinimumNormalZ = 1e-3f;
        private readonly List<Float[]> levels = new List<Float[]>();
        private readonly List<int> levelWidths = new List<int>();
        private readonly List<int> levelHeights = new List<int>();
        private static readonly Dictionary<Image, LeanMap> cache = new Dictionary<Image, LeanMap>();
    }

    public abstract unsafe partial class Material
    {
        // (not in pbrt-v4) The LEAN map of the normal map ("bool lean"), null without
        public LeanMap lean = null;
    }
}
