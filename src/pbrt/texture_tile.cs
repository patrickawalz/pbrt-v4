// (not in pbrt-v4) texture_tile.cs
//
// The Tile map of BerconMaps (Jerry Ylilammi, Apache 2.0): tiles, bricks and paving of any bond, with a grout between, tiles that
// vary in size, edges that are softened and corners that are rounded, and what each tile is to the textures it is made of.
//
//     Texture "wall" "spectrum" "bercon_tile" "string bond" "flemish" "spectrum tex1" [ .55 .2 .15 ] "spectrum tex2" [ .7 .7 .68 ] "float tilewidth" 0.3 "float tileheight" 0.1
//     Texture "shade" "float" "bercon_tile" "string output" "id"
//
// A pattern is rows of tiles, one after another up the wall: for each row, "offset, height, width, width, ..." where the offset
// is how far the row is shifted (in tile widths; a negative one is the shift of each row more than the one before it, so a pattern
// is not the same each row), the height is of the row (in tile heights) and a width is of a tile in it (in tile widths):
//
//     "0, 1, 1 / 0.5, 1, 1"       the stretcher bond: bricks, each row half a brick from the one before
//
// The bonds that are named are patterns of this kind (Herringbone is not, and is made of its own geometry):
//
//     stack, stretcher (the default), flemishstretcher, common, flemish, monk, flemishgardenwall, english, englishcross,
//     doubleenglishcross, herringbone, custom (the text of "pattern")
//
//     tilewidth, tileheight    4 and 2 by default, in texture space divided by "tilesize" (1)
//     edgewidth, edgeheight    the grout, 0.1 and 0.1; "edgewidthvariation" and "edgeheightvariation" are how much of it varies by tile, 0 to 100 (%)
//     tilewidthvariation, tileheightvariation    how much the sizes of tiles vary, 0 to 100 (%); a herringbone does not vary
//     soften                   none, linear, round (the default) or smooth: the tile goes to the grout over "softenradius" (0.1) by that curve
//     roundcorners             true by default: the corners of tiles are arcs of "cornerradius" (0.1)
//     tex1, tex2, tex3         what a tile is (white), what the grout is (black), and what the softened edge goes to when it is not
//                              "lockedge" (true, the default, which makes it tex2); a float for the float texture (1, 0, 0.5)
//     childcoordinates         unchanged (the default), tileuv or tilecenter: what the textures of the tile (tex1 to tex3) see
//                              of the point: the same, the place in the tile (the point and the uv are replaced by it), or the centre of the tile (a
//                              constant over the tile, so a noise of it is a colour of the tile)
//     autoscale                of the tile uv, none, uv, uvfit (the default), uvfitaspect, uvnorm or uvnormaspect: how it is scaled to the size of the tile
//     randomoffsetx, randomoffsety, randomscalex, randomscaley, lockscale (true)   random per tile, in tile uv, 0 by default
//     rotation                 none (the default), 180, 90 or amount: the tile uv turned at random by 0 or 180 degrees, a quarter turn, or
//                              up to "rotationamount" (180) degrees either way
//     flipx, flipy             true by default: the tile uv is flipped at random (it is only if "childcoordinates" is "tileuv")
//     output                   (float only) tile (the default), id (a number from 0 to 1 that is the tile's own, 0 in the grout), u, v (the
//                              place in the tile), centerx, centery (the centre of the tile)
//
// The "random" of a tile is a hash of the number of the tile (BerconMaps's is the C library's, seeded the same way, which is not
// the same everywhere), so a tile is always the same, and the random of this is not BerconMaps's.
//
// What BerconMaps's tile has that this has not: maps for the softening radius and the corner radius per point (give the whole of the texture
// a "distort" instead), and the tile number as a channel for Max's multi/sub-object maps (the "id" output is that number).
//
//     TilePattern           rows of tiles
//     TileParameters        the numbers of the tile
//     TilePoint             what a point is: tile or grout, how much, the number of the tile, its uv and centre
//     TileLibrary           the functions
//     TileSettings          the parameters that both textures read
//     FloatBerconTileTexture, SpectrumBerconTileTexture

using System;
using System.Collections.Generic;
using System.Globalization;

namespace pbrt
{
    using static pbrt;

    // TileRow Definition
    public sealed class TileRow
    {
        public TileRow(float offset)
        {
            this.offset = offset;
        }

        public void Update()
        {
            totalWidth = 0f;
            for (int i = 0; i < tiles.Count; ++i)
            {
                totalWidth += tiles[i];
            }
        }

        public float offset;
        public float totalWidth;
        public List<float> tiles = new List<float>();
    }

    // TilePattern Definition
    public sealed class TilePattern
    {
        // TilePattern Public Methods
        public TilePattern()
        {
        }

        // The pattern of text "offset, height, width, ... / offset, height, width, ..."; false if a row has no tile
        public bool SetPattern(string text)
        {
            rows.Clear();
            heights.Clear();
            string[] rowTexts = text.Split(new char[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < rowTexts.Length; ++i)
            {
                string[] numbers = rowTexts[i].Split(new char[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
                if (numbers.Length < 3)
                {
                    return false;
                }

                TileRow row = new TileRow(float.Parse(numbers[0], CultureInfo.InvariantCulture));
                float height = float.Parse(numbers[1], CultureInfo.InvariantCulture);
                for (int j = 2; j < numbers.Length; ++j)
                {
                    row.tiles.Add(float.Parse(numbers[j], CultureInfo.InvariantCulture));
                }
                rows.Add(row);
                heights.Add(height);
            }
            Update();
            return rows.Count > 0;
        }

        // The patterns of the bonds that are named
        public void SetPreset(TileBond bond)
        {
            switch (bond)
            {
                case TileBond.Stack:
                    SetPattern("0, 1, 1");
                    break;
                case TileBond.Stretcher:
                    SetPattern("0, 1, 1 / 0.5, 1, 1");
                    break;
                case TileBond.FlemishStretcher:
                    SetPattern(".25, 1, 1, .5 / -.5, 1, 1 / -.5, 1, 1 / -.5, 1, 1 / -.5, 1, 1");
                    break;
                case TileBond.Common:
                    SetPattern(".25, 1, .5 / -.5, 1, 1 / -.5, 1, 1 / -.5, 1, 1 / -.5, 1, 1");
                    break;
                case TileBond.Flemish:
                    SetPattern("0, 1, 1, .5 / .75, 1, 1, .5");
                    break;
                case TileBond.Monk:
                    SetPattern("0, 1, 1, 1, .5 / 1.25, 1, 1, 1, .5");
                    break;
                case TileBond.FlemishGardenWall:
                    SetPattern("0, 1, 1, 1, 1, .5 / 1.75, 1, 1, 1, 1, .5");
                    break;
                case TileBond.English:
                    SetPattern(".25, 1, .5 / 0, 1, 1");
                    break;
                case TileBond.EnglishCross:
                    SetPattern("0,1,1 / -.25,1,.5 / -.25,1,1 / -.25,1,.5");
                    break;
                case TileBond.DoubleEnglishCross:
                    SetPattern("0,1,.5 / -.25,1,.5 / -.25,1,1 / -.25,1,1");
                    break;
            }
        }

        private void Update()
        {
            totalHeight = 0f;
            for (int i = 0; i < rows.Count; ++i)
            {
                rows[i].Update();
                totalHeight += heights[i];
            }
        }

        public float totalHeight;
        public List<float> heights = new List<float>();
        public List<TileRow> rows = new List<TileRow>();
    }

    // The bonds
    public enum TileBond
    {
        Stack,
        Stretcher,
        FlemishStretcher,
        Common,
        Flemish,
        Monk,
        FlemishGardenWall,
        English,
        EnglishCross,
        DoubleEnglishCross,
        Herringbone,
        Custom
    }

    // How the edge of a tile goes to the grout
    public enum TileSoften
    {
        None,
        Linear,
        Round,
        Smooth
    }

    // How the tile uv is scaled
    public enum TileAutoScale
    {
        None,
        Uv,
        UvFit,
        UvFitAspect,
        UvNormalised,
        UvNormalisedAspect
    }

    // How the tile uv is turned
    public enum TileRotation
    {
        None,
        Half,
        Quarter,
        Amount
    }

    // TileParameters Definition
    public sealed class TileParameters
    {
        // TileParameters Public Methods
        public void CheckValues()
        {
            if (tileHeightVariation > 0.5f)
            {
                tileHeightVariation = 0.5f;
            }
            if (tileWidthVariation > 0.5f)
            {
                tileWidthVariation = 0.5f;
            }
            if (edgeHeightVariation > 1f)
            {
                edgeHeightVariation = 1f;
            }
            if (edgeWidthVariation > 1f)
            {
                edgeWidthVariation = 1f;
            }

            if (bond == TileBond.Herringbone)
            {
                tileMaximumHeight = tileWidth * 0.5f;
                tileMaximumWidth = tileWidth;
            }
            else
            {
                tileMaximumHeight = tileHeight * (1f + tileHeightVariation * 2f);
                tileMaximumWidth = tileWidth * (1f + tileWidthVariation * 2f);
            }
            edgeWidthVaries = edgeWidthVariation > 0.0001f;
            edgeHeightVaries = edgeHeightVariation > 0.0001f;
            randomScale = randomScaleX > 0.0001f || randomScaleY > 0.0001f;
            randomOffset = randomOffsetX > 0.0001f || randomOffsetY > 0.0001f;
        }

        // TileParameters Public Members
        public TileBond bond = TileBond.Stretcher;
        public float tileHeight = 2f;
        public float tileWidth = 4f;
        public float edgeHeight = 0.1f;
        public float edgeWidth = 0.1f;
        public float tileHeightVariation = 0f;   // 0.5 is 100%
        public float tileWidthVariation = 0f;
        public float edgeHeightVariation = 0f;   // 1 is 100%
        public float edgeWidthVariation = 0f;
        public bool edgeWidthVaries, edgeHeightVaries;
        public bool round = true;
        public TileSoften soften = TileSoften.Round;
        public float softenRadius = 0.1f;
        public float cornerRadius = 0.1f;
        public TileAutoScale autoScale = TileAutoScale.UvFit;
        public bool mapUv = false;
        public float randomOffsetX = 0f, randomOffsetY = 0f;
        public float randomScaleX = 0f, randomScaleY = 0f;
        public bool lockScale = true;
        public TileRotation rotation = TileRotation.None;
        public float rotationAmount = MathF.PI;
        public bool flipX = true, flipY = true;
        public bool center = false;
        public TilePattern pattern;
        public float tileMaximumHeight, tileMaximumWidth;
        public bool randomScale, randomOffset;
    }

    // TilePoint Definition
    public struct TilePoint
    {
        // TilePoint Public Methods
        public TilePoint(float d)
        {
            this.d = d;
            uvw = new NoisePoint();
            center = new NoisePoint();
            id = 0;
        }

        public TilePoint(NoisePoint uvw, float d)
        {
            this.d = d;
            this.uvw = uvw;
            center = new NoisePoint();
            id = 0;
        }

        public static TilePoint Grout()
        {
            return new TilePoint(-1f);
        }

        // TilePoint Public Members
        public NoisePoint center;   // the centre of the tile
        public NoisePoint uvw;      // the place in the tile
        public float d;             // -1 is the grout, 0 to 1 is the tile, less where it goes to the grout
        public int id;              // the number of the tile
    }

    // The random of a tile: a function of its number, in place of the C library's that BerconMaps seeds with it
    public struct TileRandom
    {
        public TileRandom(int id)
        {
            unchecked
            {
                state = (uint)(id * (id * id * 15731 + 789221));
            }
            Next();
        }

        // 0 to 1
        public float Unit()
        {
            return (Next() >> 8) * (1f / 16777216f);
        }

        // -1 to 1
        public float Signed()
        {
            return Unit() * 2f - 1f;
        }

        public uint Bits(int count)
        {
            return (Next() >> 16) % (uint)count;
        }

        private uint Next()
        {
            unchecked
            {
                state += 0x9e3779b9u;
                uint z = state;
                z = (z ^ (z >> 16)) * 0x85ebca6bu;
                z = (z ^ (z >> 13)) * 0xc2b2ae35u;
                return z ^ (z >> 16);
            }
        }

        private uint state;
    }

    // TileLibrary Definition
    public static partial class TileLibrary
    {
        // TileLibrary Public Methods: the tile or grout at a point
        public static TilePoint Draw(NoisePoint p, TileParameters t)
        {
            if (t.bond == TileBond.Herringbone)
            {
                return Herringbone(p, t);
            }
            return Bond(p, t);
        }

        public static float EdgeBlur(float d, float r, TileSoften type)
        {
            switch (type)
            {
                case TileSoften.Linear:
                    return d / r;
                case TileSoften.Round:
                    d = 1f - (d / r);
                    return MathF.Sqrt(1f - d * d);
                case TileSoften.Smooth:
                    return BerconNoiseLibrary.SmoothRange(d, 0f, r);
                default:
                    return 1f;
            }
        }

        // The tile number of an integer and a number as hash, 0 to 1 (0 is for the grout)
        public static float IdValue(int id)
        {
            unchecked
            {
                uint h = (uint)id * 2654435761u;
                h ^= h >> 15;
                h *= 2246822519u;
                h ^= h >> 13;
                return 0.001f + 0.999f * ((h >> 8) * (1f / 16777216f));
            }
        }

        // TileLibrary Private Methods
        private static int GenerateId(int x, int y)
        {
            return (y - 101) * 1000 + x;
        }

        private static float TileNoise(float x, float random)
        {
            return BerconNoiseLibrary.Simplex(x * 31.4f + random);
        }

        private static int StepUp(int n, int m)
        {
            return (n + 1) % m;
        }

        private static int StepDown(int n, int m)
        {
            if (n - 1 < 0)
            {
                return m - 1;
            }
            return n - 1;
        }

        // The corner of a tile: where in it is a point of (rX, rY) from the bottom left of a tile of w by h
        private static TilePoint Corner(float rX, float rY, float w, float h, TileParameters t)
        {
            if (t.round)
            {
                bool inCorner = false;
                float cornerX = 0f, cornerY = 0f;
                if (rX < t.cornerRadius)
                {
                    if (rY < t.cornerRadius)
                    {
                        cornerX = t.cornerRadius - rX;
                        cornerY = t.cornerRadius - rY;
                        inCorner = true;
                    }
                    else if (rY > h - t.cornerRadius)
                    {
                        cornerX = t.cornerRadius - rX;
                        cornerY = h - rY - t.cornerRadius;
                        inCorner = true;
                    }
                }
                else if (rX > w - t.cornerRadius)
                {
                    if (rY < t.cornerRadius)
                    {
                        cornerX = w - rX - t.cornerRadius;
                        cornerY = t.cornerRadius - rY;
                        inCorner = true;
                    }
                    else if (rY > h - t.cornerRadius)
                    {
                        cornerX = w - rX - t.cornerRadius;
                        cornerY = h - rY - t.cornerRadius;
                        inCorner = true;
                    }
                }

                float d = cornerY * cornerY + cornerX * cornerX;
                if (inCorner)
                {
                    if (d > t.cornerRadius * t.cornerRadius)
                    {
                        return TilePoint.Grout();
                    }
                    d = t.cornerRadius - MathF.Sqrt(d);
                    if (t.soften != TileSoften.None && d < t.softenRadius)
                    {
                        return new TilePoint(new NoisePoint(rX / w, rY / h, 0f), EdgeBlur(d, t.softenRadius, t.soften));
                    }
                }
            }

            if (t.soften != TileSoften.None)
            {
                bool nearEdge = false;
                float dX = rX;
                float dY = rY;
                if (rX < t.softenRadius)
                {
                    nearEdge = true;
                }
                else if (rX > w - t.softenRadius)
                {
                    dX = w - rX;
                    nearEdge = true;
                }
                if (rY < t.softenRadius)
                {
                    nearEdge = true;
                }
                else if (rY > h - t.softenRadius)
                {
                    dY = h - rY;
                    nearEdge = true;
                }
                if (nearEdge)
                {
                    return dX < dY ? new TilePoint(new NoisePoint(rX / w, rY / h, 0f), EdgeBlur(dX, t.softenRadius, t.soften))
                                   : new TilePoint(new NoisePoint(rX / w, rY / h, 0f), EdgeBlur(dY, t.softenRadius, t.soften));
                }
            }
            return new TilePoint(new NoisePoint(rX / w, rY / h, 0f), 1f);
        }

        private static float GetAngle(TileRotation type, float amount, ref TileRandom random)
        {
            switch (type)
            {
                case TileRotation.None:
                    return 0f;
                case TileRotation.Half:
                    return random.Bits(2) != 0 ? MathF.PI : 0f;
                case TileRotation.Quarter:
                    return random.Bits(4) * MathF.PI * 0.5f;
                default:
                    return random.Signed() * amount;
            }
        }

        // The uv of a point in a tile (edges are left, top, right, bottom of the tile)
        private static void UvMapping(ref TilePoint tp, NoisePoint p, Span<float> edges, TileParameters t)
        {
            const float halfPi = 1.57079633f;
            const float quarterPi = 0.785398163f;
            const float sqrtHalf = 0.707106781f;

            float w = edges[2] - edges[0];
            float h = edges[1] - edges[3];

            NoisePoint uvw = new NoisePoint(p.x - edges[0] - w * 0.5f, p.y - edges[3] - h * 0.5f, p.z);

            TileRandom random = new TileRandom(tp.id);
            float angle = GetAngle(t.rotation, t.rotationAmount, ref random);

            float scaleX = 1f, scaleY = 1f;
            switch (t.autoScale)
            {
                case TileAutoScale.Uv:
                case TileAutoScale.UvFit:
                    scaleX = w;
                    scaleY = h;
                    break;
                case TileAutoScale.UvFitAspect:
                    scaleX = Math.Max(w, h);
                    scaleY = scaleX;
                    break;
                case TileAutoScale.UvNormalised:
                    scaleX = t.tileMaximumWidth;
                    scaleY = t.tileMaximumHeight;
                    break;
                case TileAutoScale.UvNormalisedAspect:
                    scaleX = Math.Max(t.tileMaximumWidth, t.tileMaximumHeight);
                    scaleY = scaleX;
                    break;
            }

            // The scale that keeps the whole tile in 0 to 1 when it is turned
            if ((t.autoScale == TileAutoScale.UvFit || t.autoScale == TileAutoScale.UvFitAspect) && t.rotation != TileRotation.None)
            {
                float scale = 2f * sqrtHalf * MathF.Cos(((angle > 0f ? -angle : angle) % halfPi) + quarterPi);
                scaleX *= scale;
                scaleY *= scale;
            }

            if (t.autoScale != TileAutoScale.None)
            {
                uvw.x /= scaleX;
                uvw.y /= scaleY;
            }

            if (t.flipX && random.Bits(2) != 0)
            {
                uvw.x = -uvw.x;
            }
            if (t.flipY && random.Bits(2) != 0)
            {
                uvw.y = -uvw.y;
            }

            if (t.randomScale)
            {
                if (t.lockScale)
                {
                    float s = 1f + random.Unit() * t.randomScaleX;
                    scaleX = s;
                    scaleY = s;
                }
                else
                {
                    scaleX = 1f + random.Unit() * t.randomScaleX;
                    scaleY = 1f + random.Unit() * t.randomScaleY;
                }
                if (scaleX < 0f)
                {
                    scaleX = 0f;
                }
                if (scaleY < 0f)
                {
                    scaleY = 0f;
                }
                uvw.x /= scaleX;
                uvw.y /= scaleY;
            }

            if (t.randomOffset)
            {
                uvw.x += random.Signed() * t.randomOffsetX;
                uvw.y += random.Signed() * t.randomOffsetY;
            }

            if (t.rotation != TileRotation.None)
            {
                float rotatedX = MathF.Cos(angle) * uvw.x - MathF.Sin(angle) * uvw.y;
                float rotatedY = MathF.Sin(angle) * uvw.x + MathF.Cos(angle) * uvw.y;
                uvw.x = rotatedX;
                uvw.y = rotatedY;
            }

            if (t.autoScale != TileAutoScale.None)
            {
                uvw.x += 0.5f;
                uvw.y += 0.5f;
            }
            tp.uvw = uvw;
        }

        private static void OffsetEdges(Span<float> edges, float x, float y)
        {
            edges[0] += x;
            edges[2] += x;
            edges[3] += y;
            edges[1] += y;
        }

        // The tile with these edges (left, top, right, bottom; "vertical" is the tile laid up and down, for a herringbone)
        private static TilePoint DrawTile(NoisePoint p, Span<float> edges, TileParameters t, int id, bool vertical)
        {
            float halfEdgeWidth = t.edgeWidth * 0.5f;
            float halfEdgeHeight = t.edgeHeight * 0.5f;

            float randomSeed = id * 1.23f + 0.1234f;
            if (vertical)
            {
                edges[0] += t.edgeHeightVaries ? halfEdgeHeight * (1f + TileNoise(edges[0], randomSeed) * t.edgeHeightVariation) : halfEdgeHeight;
                edges[2] -= t.edgeHeightVaries ? halfEdgeHeight * (1f + TileNoise(edges[2], randomSeed) * t.edgeHeightVariation) : halfEdgeHeight;
                edges[3] += t.edgeWidthVaries ? halfEdgeWidth * (1f + TileNoise(edges[3], randomSeed) * t.edgeWidthVariation) : halfEdgeWidth;
                edges[1] -= t.edgeWidthVaries ? halfEdgeWidth * (1f + TileNoise(edges[1], randomSeed) * t.edgeWidthVariation) : halfEdgeWidth;
            }
            else
            {
                edges[0] += t.edgeWidthVaries ? halfEdgeWidth * (1f + TileNoise(edges[0], randomSeed) * t.edgeWidthVariation) : halfEdgeWidth;
                edges[2] -= t.edgeWidthVaries ? halfEdgeWidth * (1f + TileNoise(edges[2], randomSeed) * t.edgeWidthVariation) : halfEdgeWidth;
                edges[3] += t.edgeHeightVaries ? halfEdgeHeight * (1f + TileNoise(edges[3], randomSeed) * t.edgeHeightVariation) : halfEdgeHeight;
                edges[1] -= t.edgeHeightVaries ? halfEdgeHeight * (1f + TileNoise(edges[1], randomSeed) * t.edgeHeightVariation) : halfEdgeHeight;
            }

            if (p.x < edges[0] || p.x > edges[2] || p.y < edges[3] || p.y > edges[1])
            {
                return TilePoint.Grout();
            }

            float width = edges[2] - edges[0];
            float height = edges[1] - edges[3];
            if (width < 0f || height < 0f)
            {
                return TilePoint.Grout();
            }

            TilePoint tp = Corner(p.x - edges[0], p.y - edges[3], width, height, t);
            if (tp.d < 0f)
            {
                return tp;
            }

            tp.id = id;

            if (t.center || (t.mapUv && vertical))
            {
                tp.center = new NoisePoint(edges[0] + (edges[2] - edges[0]) * 0.5f, edges[3] + (edges[1] - edges[3]) * 0.5f, p.z);
            }

            if (t.mapUv)
            {
                if (vertical)
                {
                    // The tile laid up and down is turned a quarter to be one laid across, for its uv to be that of the tile
                    OffsetEdges(edges, -tp.center.x, -tp.center.y);
                    float temp = edges[3];
                    edges[3] = edges[0];
                    edges[0] = -temp;
                    temp = edges[1];
                    edges[1] = edges[2];
                    edges[2] = -temp;
                    OffsetEdges(edges, tp.center.x, tp.center.y);
                    float px = p.x - tp.center.x;
                    float py = p.y - tp.center.y;
                    p = new NoisePoint(-py + tp.center.x, px + tp.center.y, p.z);
                }
                UvMapping(ref tp, p, edges, t);
            }
            return tp;
        }

        // The row or column of a position: the low and high of the tile there, its number and which of the pattern it is; -1 if none
        private static int RowColumn(out float low, out float high, out int id, float pos, float total, List<float> array, float size, float variation, float random)
        {
            low = 0f;
            high = 0f;
            id = 0;
            int num = array.Count;
            float h = total * size;
            float y = pos / h;
            float yi = BerconNoiseLibrary.FastFloor(y);
            y = pos - yi * h;

            float sum = 0f;
            float tileHeight = 0f;
            int cur = 0;
            while (cur < num)
            {
                tileHeight = array[cur] * size;
                if (y < sum + tileHeight)
                {
                    break;
                }
                sum += tileHeight;
                ++cur;
            }
            if (cur < 0 || cur >= num)
            {
                return -1;
            }

            id = (int)(yi * num + cur);

            float bottomEdge = yi * h + sum;
            float topEdge = bottomEdge + tileHeight;

            if (variation > 0.0001f)
            {
                float belowHeight = array[StepDown(cur, num)] * size;
                float aboveHeight = array[StepUp(cur, num)] * size;

                float n = TileNoise(bottomEdge, random);
                float newBottom = bottomEdge + (n > 0f ? tileHeight : belowHeight) * n * variation;
                n = TileNoise(topEdge, random);
                float newTop = topEdge + (n < 0f ? tileHeight : aboveHeight) * n * variation;

                if (pos < newBottom)
                {
                    // We dropped one tile down
                    --id;
                    cur = StepDown(cur, num);
                    low = bottomEdge - belowHeight;
                    n = TileNoise(low, random);
                    low += (n > 0f ? belowHeight : array[StepDown(cur, num)] * size) * n * variation;
                    high = newBottom;
                }
                else if (pos > newTop)
                {
                    // We rose one tile up
                    ++id;
                    cur = StepUp(cur, num);
                    high = topEdge + aboveHeight;
                    n = TileNoise(high, random);
                    high += (n < 0f ? aboveHeight : array[StepUp(cur, num)] * size) * n * variation;
                    low = newTop;
                }
                else
                {
                    low = newBottom;
                    high = newTop;
                }
            }
            else
            {
                low = bottomEdge;
                high = topEdge;
            }
            return cur;
        }

        private static TilePoint Bond(NoisePoint p, TileParameters t)
        {
            TilePattern pattern = t.pattern;
            if (pattern == null)
            {
                return TilePoint.Grout();
            }

            Span<float> edges = stackalloc float[4];

            int row = RowColumn(out edges[3], out edges[1], out int id, p.y, pattern.totalHeight, pattern.heights, t.tileHeight, t.tileHeightVariation, 3.14f);
            if (row == -1)
            {
                return TilePoint.Grout();
            }

            float random = edges[3] * 1.325f + 31.41213f;
            float offset = pattern.rows[row].offset * t.tileWidth;
            if (offset < 0f)
            {
                offset *= -id;
            }

            row = RowColumn(out edges[0], out edges[2], out int columnId, p.x + offset, pattern.rows[row].totalWidth, pattern.rows[row].tiles, t.tileWidth,
                            t.tileWidthVariation, random);
            if (row == -1)
            {
                return TilePoint.Grout();
            }

            edges[0] -= offset;
            edges[2] -= offset;

            return DrawTile(p, edges, t, GenerateId(columnId, id), false);
        }

        // The herringbone is a square of four tiles repeated, each a length (the width) and half of it
        private static readonly byte[] herringboneVertical = new byte[16]
        {
            0, 0, 1, 1,
            0, 1, 1, 0,
            1, 1, 0, 0,
            1, 0, 0, 1
        };

        private static readonly float[] herringboneX = new float[16]
        {
            1.0f, 1.0f, 2.5f, 3.5f,
            0.0f, 1.5f, 2.5f, 4.0f,
            0.5f, 1.5f, 3.0f, 3.0f,
            0.5f, 2.0f, 2.0f, 3.5f
        };

        private static readonly float[] herringboneY = new float[16]
        {
            0.5f, 0.5f, 1.0f, 0.0f,
            1.5f, 2.0f, 1.0f, 1.5f,
            3.0f, 2.0f, 2.5f, 2.5f,
            3.0f, 3.5f, 3.5f, 4.0f
        };

        private static readonly byte[] herringboneId = new byte[16]
        {
            1, 1, 1, 0,
            0, 2, 1, 4,
            3, 2, 3, 3,
            3, 2, 2, 4
        };

        private static TilePoint Herringbone(NoisePoint p, TileParameters t)
        {
            float s = t.tileWidth * 2f;
            float h = t.tileWidth * 0.5f;
            float x = p.x / s;
            float y = p.y / s;
            int xi = BerconNoiseLibrary.FastFloor(x);
            int yi = BerconNoiseLibrary.FastFloor(y);
            x = xi * s;
            y = yi * s;
            int xId = (int)((p.x - x) / h) % 4;
            int yId = (int)((p.y - y) / h) % 4;
            if (xId < 0 || yId < 0)
            {
                return TilePoint.Grout();
            }
            int cell = xId + 4 * yId;

            Span<float> edges = stackalloc float[4];
            bool vertical = herringboneVertical[cell] != 0;
            if (!vertical)
            {
                edges[0] = (herringboneX[cell] - 1f) * h + x;
                edges[2] = edges[0] + t.tileWidth;
                edges[3] = (herringboneY[cell] - 0.5f) * h + y;
                edges[1] = edges[3] + h;
            }
            else
            {
                edges[0] = (herringboneX[cell] - 0.5f) * h + x;
                edges[2] = edges[0] + h;
                edges[3] = (herringboneY[cell] - 1f) * h + y;
                edges[1] = edges[3] + t.tileWidth;
            }

            int id = GenerateId(xi * 4 + (vertical ? 0 : herringboneId[cell]), yi * 4 + (vertical ? herringboneId[cell] : 0));
            return DrawTile(p, edges, t, id, vertical);
        }
    }

    // TileSettings Definition
    public sealed unsafe partial class TileSettings
    {
        // What the textures of a tile see
        public enum ChildCoordinates
        {
            Unchanged,
            TileUv,
            TileCenter
        }

        // What a float tile is
        public enum Output
        {
            Tile,
            Id,
            U,
            V,
            CenterX,
            CenterY
        }

        // TileSettings Public Methods
        public TileSettings(TextureMapping3D mapping, TileParameters parameters, float tileSize, bool lockEdge, ChildCoordinates childCoordinates, Output output)
        {
            this.mapping = mapping;
            this.parameters = parameters;
            this.tileSize = tileSize;
            LockEdge = lockEdge;
            this.childCoordinates = childCoordinates;
            this.output = output;
        }

        public bool LockEdge { get; private set; }

        public Output OutputKind
        {
            get
            {
                return output;
            }
        }

        // The tile or grout at a context
        public TilePoint Point(TextureEvalContext ctx)
        {
            TexCoord3D c = mapping.Map(ctx);
            NoisePoint p = new NoisePoint((float)c.p.x / tileSize, (float)c.p.y / tileSize, (float)c.p.z / tileSize);
            return TileLibrary.Draw(p, parameters);
        }

        // The context the textures of a tile are evaluated in
        public TextureEvalContext ChildContext(TextureEvalContext ctx, TilePoint tp)
        {
            TextureEvalContext child = ctx;
            if (childCoordinates == ChildCoordinates.TileUv)
            {
                child.p = new Point3f(tp.uvw.x, tp.uvw.y, tp.uvw.z);
                child.uv = new Point2f(tp.uvw.x, tp.uvw.y);
            }
            else if (childCoordinates == ChildCoordinates.TileCenter)
            {
                child.p = new Point3f(tp.center.x, tp.center.y, tp.center.z);
                child.uv = new Point2f(tp.center.x, tp.center.y);
            }
            return child;
        }

        public override string ToString()
        {
            return StringPrintf("[ TileSettings tileSize: %f ]", tileSize);
        }

        public static TileSettings Read(TextureParameterDictionary parameters, Transform renderFromTexture, bool isFloat, FileLoc loc, Allocator alloc)
        {
            TileParameters tile = new TileParameters();
            TilePattern pattern = new TilePattern();

            string bondName = parameters.GetOneString("bond", "stretcher");
            switch (bondName)
            {
                case "stack":
                    tile.bond = TileBond.Stack;
                    break;
                case "stretcher":
                    tile.bond = TileBond.Stretcher;
                    break;
                case "flemishstretcher":
                    tile.bond = TileBond.FlemishStretcher;
                    break;
                case "common":
                    tile.bond = TileBond.Common;
                    break;
                case "flemish":
                    tile.bond = TileBond.Flemish;
                    break;
                case "monk":
                    tile.bond = TileBond.Monk;
                    break;
                case "flemishgardenwall":
                    tile.bond = TileBond.FlemishGardenWall;
                    break;
                case "english":
                    tile.bond = TileBond.English;
                    break;
                case "englishcross":
                    tile.bond = TileBond.EnglishCross;
                    break;
                case "doubleenglishcross":
                    tile.bond = TileBond.DoubleEnglishCross;
                    break;
                case "herringbone":
                    tile.bond = TileBond.Herringbone;
                    break;
                case "custom":
                    tile.bond = TileBond.Custom;
                    break;
                default:
                    ErrorExit(loc, StringPrintf("bercon_tile: unknown \"bond\" \"%s\"; it is stack, stretcher, flemishstretcher, common, flemish, monk, flemishgardenwall, english, englishcross, doubleenglishcross, herringbone or custom.", bondName));
                    break;
            }
            if (tile.bond == TileBond.Custom)
            {
                if (!pattern.SetPattern(parameters.GetOneString("pattern", "0,1,1/.5,1,1")))
                {
                    ErrorExit(loc, "bercon_tile: \"pattern\" is rows of \"offset, height, width, ...\" with at least one width, divided by \"/\".");
                }
            }
            else if (tile.bond != TileBond.Herringbone)
            {
                pattern.SetPreset(tile.bond);
            }
            tile.pattern = pattern;

            tile.tileWidth = (float)parameters.GetOneFloat("tilewidth", 4f);
            tile.tileHeight = (float)parameters.GetOneFloat("tileheight", 2f);
            tile.edgeWidth = (float)parameters.GetOneFloat("edgewidth", 0.1f);
            tile.edgeHeight = (float)parameters.GetOneFloat("edgeheight", 0.1f);
            if (tile.tileWidth <= 0f || tile.tileHeight <= 0f)
            {
                ErrorExit(loc, "bercon_tile: \"tilewidth\" and \"tileheight\" must be above 0.");
            }
            tile.tileWidthVariation = (float)parameters.GetOneFloat("tilewidthvariation", 0f) / 200f;
            tile.tileHeightVariation = (float)parameters.GetOneFloat("tileheightvariation", 0f) / 200f;
            tile.edgeWidthVariation = (float)parameters.GetOneFloat("edgewidthvariation", 0f) / 100f;
            tile.edgeHeightVariation = (float)parameters.GetOneFloat("edgeheightvariation", 0f) / 100f;

            string softenName = parameters.GetOneString("soften", "round");
            switch (softenName)
            {
                case "none":
                    tile.soften = TileSoften.None;
                    break;
                case "linear":
                    tile.soften = TileSoften.Linear;
                    break;
                case "round":
                    tile.soften = TileSoften.Round;
                    break;
                case "smooth":
                    tile.soften = TileSoften.Smooth;
                    break;
                default:
                    ErrorExit(loc, StringPrintf("bercon_tile: unknown \"soften\" \"%s\"; it is none, linear, round or smooth.", softenName));
                    break;
            }
            tile.softenRadius = (float)parameters.GetOneFloat("softenradius", 0.1f);
            tile.round = parameters.GetOneBool("roundcorners", true);
            tile.cornerRadius = (float)parameters.GetOneFloat("cornerradius", 0.1f);

            string coordinatesName = parameters.GetOneString("childcoordinates", "unchanged");
            TileSettings.ChildCoordinates childCoordinates = ChildCoordinates.Unchanged;
            if (coordinatesName == "tileuv")
            {
                childCoordinates = ChildCoordinates.TileUv;
            }
            else if (coordinatesName == "tilecenter")
            {
                childCoordinates = ChildCoordinates.TileCenter;
            }
            else if (coordinatesName != "unchanged")
            {
                ErrorExit(loc, StringPrintf("bercon_tile: unknown \"childcoordinates\" \"%s\"; it is unchanged, tileuv or tilecenter.", coordinatesName));
            }

            Output output = Output.Tile;
            string outputName = parameters.GetOneString("output", "tile");
            switch (outputName)
            {
                case "tile":
                    output = Output.Tile;
                    break;
                case "id":
                    output = Output.Id;
                    break;
                case "u":
                    output = Output.U;
                    break;
                case "v":
                    output = Output.V;
                    break;
                case "centerx":
                    output = Output.CenterX;
                    break;
                case "centery":
                    output = Output.CenterY;
                    break;
                default:
                    ErrorExit(loc, StringPrintf("bercon_tile: unknown \"output\" \"%s\"; it is tile, id, u, v, centerx or centery.", outputName));
                    break;
            }
            if (!isFloat && output != Output.Tile)
            {
                ErrorExit(loc, "bercon_tile: \"output\" is for the float texture; the spectrum texture is the tile.");
            }

            tile.mapUv = childCoordinates == ChildCoordinates.TileUv || output == Output.U || output == Output.V;
            tile.center = childCoordinates == ChildCoordinates.TileCenter || output == Output.CenterX || output == Output.CenterY;

            string autoName = parameters.GetOneString("autoscale", "uvfit");
            switch (autoName)
            {
                case "none":
                    tile.autoScale = TileAutoScale.None;
                    break;
                case "uv":
                    tile.autoScale = TileAutoScale.Uv;
                    break;
                case "uvfit":
                    tile.autoScale = TileAutoScale.UvFit;
                    break;
                case "uvfitaspect":
                    tile.autoScale = TileAutoScale.UvFitAspect;
                    break;
                case "uvnorm":
                    tile.autoScale = TileAutoScale.UvNormalised;
                    break;
                case "uvnormaspect":
                    tile.autoScale = TileAutoScale.UvNormalisedAspect;
                    break;
                default:
                    ErrorExit(loc, StringPrintf("bercon_tile: unknown \"autoscale\" \"%s\"; it is none, uv, uvfit, uvfitaspect, uvnorm or uvnormaspect.", autoName));
                    break;
            }

            tile.randomOffsetX = (float)parameters.GetOneFloat("randomoffsetx", 0f);
            tile.randomOffsetY = (float)parameters.GetOneFloat("randomoffsety", 0f);
            tile.randomScaleX = (float)parameters.GetOneFloat("randomscalex", 0f);
            tile.randomScaleY = (float)parameters.GetOneFloat("randomscaley", 0f);
            tile.lockScale = parameters.GetOneBool("lockscale", true);

            string rotationName = parameters.GetOneString("rotation", "none");
            switch (rotationName)
            {
                case "none":
                    tile.rotation = TileRotation.None;
                    break;
                case "180":
                    tile.rotation = TileRotation.Half;
                    break;
                case "90":
                    tile.rotation = TileRotation.Quarter;
                    break;
                case "amount":
                    tile.rotation = TileRotation.Amount;
                    break;
                default:
                    ErrorExit(loc, StringPrintf("bercon_tile: unknown \"rotation\" \"%s\"; it is none, 180, 90 or amount.", rotationName));
                    break;
            }
            tile.rotationAmount = (float)parameters.GetOneFloat("rotationamount", 180f) * (MathF.PI / 180f);
            tile.flipX = parameters.GetOneBool("flipx", true);
            tile.flipY = parameters.GetOneBool("flipy", true);

            tile.CheckValues();

            return new TileSettings(TextureMapping3D.Create(parameters, renderFromTexture, loc, alloc), tile, (float)parameters.GetOneFloat("tilesize", 1f),
                                    parameters.GetOneBool("lockedge", true), childCoordinates, output);
        }

        private TextureMapping3D mapping;
        private TileParameters parameters;
        private float tileSize;
        private ChildCoordinates childCoordinates;
        private Output output;
    }

    // FloatBerconTileTexture Definition
    public sealed unsafe partial class FloatBerconTileTexture : FloatTexture
    {
        // FloatBerconTileTexture Public Methods
        public FloatBerconTileTexture(TileSettings settings, FloatTexture tile, FloatTexture grout, FloatTexture edge)
        {
            this.settings = settings;
            this.tile = tile;
            this.grout = grout;
            this.edge = edge;
        }

        public override Float MinValue()
        {
            return std.min((Float)0, std.min(tile.MinValue(), std.min(grout.MinValue(), edge.MinValue())));
        }

        public override Float MaxValue()
        {
            return std.max((Float)1, std.max(tile.MaxValue(), std.max(grout.MaxValue(), edge.MaxValue())));
        }

        public override void RegionBounds(Bounds3f region, out Float lo, out Float hi)
        {
            lo = MinValue();
            hi = MaxValue();
        }

        public override Float Evaluate(TextureEvalContext ctx)
        {
            TilePoint tp = settings.Point(ctx);
            switch (settings.OutputKind)
            {
                case TileSettings.Output.Id:
                    return tp.d < -0.5f ? 0 : TileLibrary.IdValue(tp.id);
                case TileSettings.Output.U:
                    return tp.d < -0.5f ? 0 : tp.uvw.x;
                case TileSettings.Output.V:
                    return tp.d < -0.5f ? 0 : tp.uvw.y;
                case TileSettings.Output.CenterX:
                    return tp.d < -0.5f ? 0 : tp.center.x;
                case TileSettings.Output.CenterY:
                    return tp.d < -0.5f ? 0 : tp.center.y;
            }

            if (tp.d < -0.5f)
            {
                return grout.Evaluate(ctx);
            }
            TextureEvalContext child = settings.ChildContext(ctx, tp);
            Float inside = tile.Evaluate(child);
            Float toward = settings.LockEdge ? grout.Evaluate(child) : edge.Evaluate(child);
            return (1 - tp.d) * toward + tp.d * inside;
        }

        public override string ToString()
        {
            return StringPrintf("[ FloatBerconTileTexture settings: %s ]", settings);
        }

        public static FloatBerconTileTexture Create(Transform renderFromTexture, TextureParameterDictionary parameters, FileLoc loc, Allocator alloc)
        {
            return new FloatBerconTileTexture(TileSettings.Read(parameters, renderFromTexture, true, loc, alloc), parameters.GetFloatTexture("tex1", 1f, alloc),
                                              parameters.GetFloatTexture("tex2", 0f, alloc), parameters.GetFloatTexture("tex3", 0.5f, alloc));
        }

        private TileSettings settings;
        private FloatTexture tile, grout, edge;
    }

    // SpectrumBerconTileTexture Definition
    public sealed unsafe partial class SpectrumBerconTileTexture : SpectrumTexture
    {
        // SpectrumBerconTileTexture Public Methods
        public SpectrumBerconTileTexture(TileSettings settings, SpectrumTexture tile, SpectrumTexture grout, SpectrumTexture edge)
        {
            this.settings = settings;
            this.tile = tile;
            this.grout = grout;
            this.edge = edge;
        }

        public override Float MaxValue()
        {
            return std.max(tile.MaxValue(), std.max(grout.MaxValue(), settings.LockEdge ? 0 : edge.MaxValue()));
        }

        public override Float MinValue()
        {
            return std.min(tile.MinValue(), std.min(grout.MinValue(), settings.LockEdge ? Float.PositiveInfinity : edge.MinValue()));
        }

        public override Float RegionMax(Bounds3f region)
        {
            return std.max(tile.RegionMax(region), std.max(grout.RegionMax(region), settings.LockEdge ? 0 : edge.RegionMax(region)));
        }

        public override SampledSpectrum Evaluate(TextureEvalContext ctx, SampledWavelengths lambda)
        {
            TilePoint tp = settings.Point(ctx);
            if (tp.d < -0.5f)
            {
                return grout.Evaluate(ctx, lambda);
            }
            TextureEvalContext child = settings.ChildContext(ctx, tp);
            SampledSpectrum inside = tile.Evaluate(child, lambda);
            SampledSpectrum toward = settings.LockEdge ? grout.Evaluate(child, lambda) : edge.Evaluate(child, lambda);
            return (1 - tp.d) * toward + tp.d * inside;
        }

        public override string ToString()
        {
            return StringPrintf("[ SpectrumBerconTileTexture settings: %s ]", settings);
        }

        public static SpectrumBerconTileTexture Create(Transform renderFromTexture, TextureParameterDictionary parameters, SpectrumType spectrumType,
                                                       FileLoc loc, Allocator alloc)
        {
            Spectrum white = new ConstantSpectrum(1f);
            Spectrum black = new ConstantSpectrum(0f);
            Spectrum grey = new ConstantSpectrum(0.5f);
            return new SpectrumBerconTileTexture(TileSettings.Read(parameters, renderFromTexture, false, loc, alloc),
                                                 parameters.GetSpectrumTexture("tex1", white, spectrumType, alloc),
                                                 parameters.GetSpectrumTexture("tex2", black, spectrumType, alloc),
                                                 parameters.GetSpectrumTexture("tex3", grey, spectrumType, alloc));
        }

        private TileSettings settings;
        private SpectrumTexture tile, grout, edge;
    }
}
