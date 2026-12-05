// (not in pbrt-v4) texture_tile_derivative.cs
//
// The derivative of the Tile map of texture_tile.cs by the point, written as a function of its own that follows the steps of
// TileLibrary.Draw() (the row and column of the tile, the edges that the grout moves, the corner and the softened edge, the uv of the
// point in the tile) and gives the gradient of what a point is, and not the point:
//
//     d      the weight of the tile against the grout: the slope of the way the edge is softened (EdgeBlur()) by the distance to the edge
//     uvw    the place in the tile: inside a tile it is a linear function of the point (a scale, a flip, a turn), whose matrix is the same
//            all over the tile; the tile that lies up and down in a herringbone is the one turned a quarter first
//     center the centre of the tile is the same all over the tile, but for its z, which is the z of the point
//
// The tile that a point is in does not move with the point, so the derivative is that of the tile the point is in; at the edge of a tile
// the value jumps to the grout (and the derivative is that of the side the point is on). A texture of a tile gives the derivative of the
// weight times what the textures of the tile are, and the derivatives of those along the directions of the surface that the tile's uv
// moves (see TileSettings.ChildDirections()).
//
//     TileSlope               the gradient of the weight, and of the place in the tile, by the point
//     TileMotion              the same along the two directions of the surface
//     TileLibrary.Derivative  the gradient at a point

using System;
using System.Collections.Generic;

namespace pbrt
{
    // TileSlope Definition
    public struct TileSlope
    {
        public bool grout;
        public bool centered;     // the centre of the tile is given (its z is the z of the point)
        public NoisePoint d;      // the gradient of the weight of the tile
        public NoisePoint u;      // the gradient of the first coordinate of the place in the tile
        public NoisePoint v;      // the gradient of the second
        public NoisePoint w;      // the gradient of the third
    }

    // TileMotion Definition: the change of what a point is along the two directions of the surface (0 in the grout)
    public struct TileMotion
    {
        public Float dU, dV;
        public Vector3f uvwU, uvwV;
        public Float centerU, centerV;
    }

    // TileLibrary Definition
    public static partial class TileLibrary
    {
        // TileLibrary Public Methods
        public static TileSlope Derivative(NoisePoint p, TileParameters t)
        {
            if (t.bond == TileBond.Herringbone)
            {
                return HerringboneDerivative(p, t);
            }
            return BondDerivative(p, t);
        }

        // The slope of EdgeBlur() by the distance to the edge
        public static float EdgeBlurDerivative(float d, float r, TileSoften type)
        {
            switch (type)
            {
                case TileSoften.Linear:
                    return 1f / r;
                case TileSoften.Round:
                {
                    float x = 1f - d / r;
                    float root = MathF.Sqrt(1f - x * x);
                    return root > 0f ? x / (r * root) : 0f;
                }
                case TileSoften.Smooth:
                {
                    float ratio = d / r;
                    return ratio <= 0f || ratio >= 1f ? 0f : 6f * ratio * (1f - ratio) / r;
                }
                default:
                    return 0f;
            }
        }

        // TileLibrary Private Methods
        private static TileSlope BondDerivative(NoisePoint p, TileParameters t)
        {
            TilePattern pattern = t.pattern;
            if (pattern == null)
            {
                return GroutSlope();
            }

            Span<float> edges = stackalloc float[4];

            int row = RowColumn(out edges[3], out edges[1], out int id, p.y, pattern.totalHeight, pattern.heights, t.tileHeight, t.tileHeightVariation, 3.14f);
            if (row == -1)
            {
                return GroutSlope();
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
                return GroutSlope();
            }

            edges[0] -= offset;
            edges[2] -= offset;

            return DrawTileDerivative(p, edges, t, GenerateId(columnId, id), false);
        }

        private static TileSlope HerringboneDerivative(NoisePoint p, TileParameters t)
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
                return GroutSlope();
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
            return DrawTileDerivative(p, edges, t, id, vertical);
        }

        private static TileSlope GroutSlope()
        {
            TileSlope slope = default;
            slope.grout = true;
            return slope;
        }

        // The tile with these edges: the same steps as DrawTile(), with the gradient of what a point is in place of it
        private static TileSlope DrawTileDerivative(NoisePoint p, Span<float> edges, TileParameters t, int id, bool vertical)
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
                return GroutSlope();
            }

            float width = edges[2] - edges[0];
            float height = edges[1] - edges[3];
            if (width < 0f || height < 0f)
            {
                return GroutSlope();
            }

            float rX = p.x - edges[0];
            float rY = p.y - edges[3];
            if (CornerDerivative(rX, rY, width, height, t, out NoisePoint weight))
            {
                return GroutSlope();
            }

            // Without a uv mapping the place in the tile is the fraction of it in each direction
            TileSlope slope = default;
            slope.d = weight;
            slope.u = new NoisePoint(1f / width, 0f, 0f);
            slope.v = new NoisePoint(0f, 1f / height, 0f);

            bool centered = t.center || (t.mapUv && vertical);
            slope.centered = centered;

            if (t.mapUv)
            {
                float centerX = edges[0] + (edges[2] - edges[0]) * 0.5f;
                float centerY = edges[3] + (edges[1] - edges[3]) * 0.5f;
                if (vertical)
                {
                    // The tile laid up and down is turned a quarter to be one laid across (see DrawTile())
                    OffsetEdges(edges, -centerX, -centerY);
                    float temp = edges[3];
                    edges[3] = edges[0];
                    edges[0] = -temp;
                    temp = edges[1];
                    edges[1] = edges[2];
                    edges[2] = -temp;
                    OffsetEdges(edges, centerX, centerY);
                }
                UvMappingDerivative(edges, t, id, out float dxdx, out float dxdy, out float dydx, out float dydy);
                if (vertical)
                {
                    slope.u = new NoisePoint(dxdy, -dxdx, 0f);
                    slope.v = new NoisePoint(dydy, -dydx, 0f);
                }
                else
                {
                    slope.u = new NoisePoint(dxdx, dxdy, 0f);
                    slope.v = new NoisePoint(dydx, dydy, 0f);
                }
                slope.w = new NoisePoint(0f, 0f, 1f);
            }
            return slope;
        }

        // The weight of the tile by the point in the tile: the same steps as Corner(), and true where it is the grout. The distance to the edge
        // (or to the rounded corner) is a function of the point in the tile whose slope along each axis is 1 or -1 (the corner: the unit
        // vector away from the centre of its circle).
        private static bool CornerDerivative(float rX, float rY, float w, float h, TileParameters t, out NoisePoint weight)
        {
            weight = default;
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
                        return true;
                    }
                    float root = MathF.Sqrt(d);
                    float distance = t.cornerRadius - root;
                    if (t.soften != TileSoften.None && distance < t.softenRadius)
                    {
                        float slope = EdgeBlurDerivative(distance, t.softenRadius, t.soften);
                        if (root > 0f)
                        {
                            // Both coordinates of the corner fall as the point goes out, so the distance goes up with them
                            weight = new NoisePoint(slope * cornerX / root, slope * cornerY / root, 0f);
                        }
                        return false;
                    }
                }
            }

            if (t.soften != TileSoften.None)
            {
                bool nearEdge = false;
                float dX = rX;
                float dY = rY;
                float signX = 1f;
                float signY = 1f;
                if (rX < t.softenRadius)
                {
                    nearEdge = true;
                }
                else if (rX > w - t.softenRadius)
                {
                    dX = w - rX;
                    signX = -1f;
                    nearEdge = true;
                }
                if (rY < t.softenRadius)
                {
                    nearEdge = true;
                }
                else if (rY > h - t.softenRadius)
                {
                    dY = h - rY;
                    signY = -1f;
                    nearEdge = true;
                }
                if (nearEdge)
                {
                    if (dX < dY)
                    {
                        weight = new NoisePoint(signX * EdgeBlurDerivative(dX, t.softenRadius, t.soften), 0f, 0f);
                    }
                    else
                    {
                        weight = new NoisePoint(0f, signY * EdgeBlurDerivative(dY, t.softenRadius, t.soften), 0f);
                    }
                }
            }
            return false;
        }

        // The matrix of the uv of a point in a tile by the point (before the turn of the herringbone): the same steps as UvMapping(), of
        // which the offsets of the uv and the point itself are not a part. The random of the tile is drawn in the same order.
        private static void UvMappingDerivative(Span<float> edges, TileParameters t, int id, out float dxdx, out float dxdy, out float dydx, out float dydy)
        {
            const float halfPi = 1.57079633f;
            const float quarterPi = 0.785398163f;
            const float sqrtHalf = 0.707106781f;

            float w = edges[2] - edges[0];
            float h = edges[1] - edges[3];

            TileRandom random = new TileRandom(id);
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

            if ((t.autoScale == TileAutoScale.UvFit || t.autoScale == TileAutoScale.UvFitAspect) && t.rotation != TileRotation.None)
            {
                float scale = 2f * sqrtHalf * MathF.Cos(((angle > 0f ? -angle : angle) % halfPi) + quarterPi);
                scaleX *= scale;
                scaleY *= scale;
            }

            float slopeX = 1f;
            float slopeY = 1f;
            if (t.autoScale != TileAutoScale.None)
            {
                slopeX = 1f / scaleX;
                slopeY = 1f / scaleY;
            }

            if (t.flipX && random.Bits(2) != 0)
            {
                slopeX = -slopeX;
            }
            if (t.flipY && random.Bits(2) != 0)
            {
                slopeY = -slopeY;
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
                slopeX /= scaleX;
                slopeY /= scaleY;
            }

            if (t.rotation != TileRotation.None)
            {
                float cosine = MathF.Cos(angle);
                float sine = MathF.Sin(angle);
                dxdx = cosine * slopeX;
                dxdy = -sine * slopeY;
                dydx = sine * slopeX;
                dydy = cosine * slopeY;
            }
            else
            {
                dxdx = slopeX;
                dxdy = 0f;
                dydx = 0f;
                dydy = slopeY;
            }
        }
    }

    // TileSettings Definition
    public sealed unsafe partial class TileSettings
    {
        // The change of the tile at a context along the two directions of the surface: the gradient by the point of the tile (before the
        // division by the size of the tile), taken along the change of that point with the surface
        public TileMotion Motion(TextureEvalContext ctx, TextureDirections directions, bool wantU, bool wantV)
        {
            TexCoord3D c = mapping.Map(ctx);
            NoisePoint p = new NoisePoint((float)c.p.x / tileSize, (float)c.p.y / tileSize, (float)c.p.z / tileSize);
            TileSlope slope = TileLibrary.Derivative(p, parameters);

            TileMotion motion = default;
            if (slope.grout)
            {
                return motion;
            }
            Vector3f dpdu = default;
            Vector3f dpdv = default;
            mapping.MapDerivatives(ctx, directions, wantU ? &dpdu : null, wantV ? &dpdv : null);
            if (wantU)
            {
                Vector3f step = dpdu * (1f / tileSize);
                motion.dU = slope.d.x * step.x + slope.d.y * step.y + slope.d.z * step.z;
                motion.uvwU = new Vector3f(slope.u.x * step.x + slope.u.y * step.y + slope.u.z * step.z,
                                           slope.v.x * step.x + slope.v.y * step.y + slope.v.z * step.z,
                                           slope.w.x * step.x + slope.w.y * step.y + slope.w.z * step.z);
                motion.centerU = slope.centered ? step.z : 0f;
            }
            if (wantV)
            {
                Vector3f step = dpdv * (1f / tileSize);
                motion.dV = slope.d.x * step.x + slope.d.y * step.y + slope.d.z * step.z;
                motion.uvwV = new Vector3f(slope.u.x * step.x + slope.u.y * step.y + slope.u.z * step.z,
                                           slope.v.x * step.x + slope.v.y * step.y + slope.v.z * step.z,
                                           slope.w.x * step.x + slope.w.y * step.y + slope.w.z * step.z);
                motion.centerV = slope.centered ? step.z : 0f;
            }
            return motion;
        }

        // The directions that the textures of a tile are differentiated along: what the context the textures see (ChildContext()) does along them
        public TextureDirections ChildDirections(TextureDirections directions, TileMotion motion)
        {
            TextureDirections child = directions;
            if (childCoordinates == ChildCoordinates.TileUv)
            {
                child.dpdu = motion.uvwU;
                child.dpdv = motion.uvwV;
                child.duvdu = new Vector2f(motion.uvwU.x, motion.uvwU.y);
                child.duvdv = new Vector2f(motion.uvwV.x, motion.uvwV.y);
            }
            else if (childCoordinates == ChildCoordinates.TileCenter)
            {
                child.dpdu = new Vector3f(0f, 0f, motion.centerU);
                child.dpdv = new Vector3f(0f, 0f, motion.centerV);
                child.duvdu = new Vector2f(0f, 0f);
                child.duvdv = new Vector2f(0f, 0f);
            }
            return child;
        }
    }

    public sealed unsafe partial class FloatBerconTileTexture
    {
        public override bool HasAnalyticDerivatives() { return true; }

        // What the tile is: the weight of the tile times the texture of the tile, and the rest of it by the texture toward the edge
        protected override Float ValueAndDerivatives(TextureEvalContext ctx, TextureDirections directions, Float* dfdu, Float* dfdv)
        {
            TilePoint tp = settings.Point(ctx);
            TileMotion motion = settings.Motion(ctx, directions, dfdu != null, dfdv != null);
            switch (settings.OutputKind)
            {
                case TileSettings.Output.Id:
                case TileSettings.Output.CenterX:
                case TileSettings.Output.CenterY:
                    if (dfdu != null)
                    {
                        *dfdu = 0;
                    }
                    if (dfdv != null)
                    {
                        *dfdv = 0;
                    }
                    return Evaluate(ctx);
                case TileSettings.Output.U:
                    if (dfdu != null)
                    {
                        *dfdu = motion.uvwU.x;
                    }
                    if (dfdv != null)
                    {
                        *dfdv = motion.uvwV.x;
                    }
                    return tp.d < -0.5f ? 0 : tp.uvw.x;
                case TileSettings.Output.V:
                    if (dfdu != null)
                    {
                        *dfdu = motion.uvwU.y;
                    }
                    if (dfdv != null)
                    {
                        *dfdv = motion.uvwV.y;
                    }
                    return tp.d < -0.5f ? 0 : tp.uvw.y;
            }

            if (tp.d < -0.5f)
            {
                return grout.Evaluate(ctx, directions, dfdu, dfdv);
            }
            TextureEvalContext child = settings.ChildContext(ctx, tp);
            TextureDirections childDirections = settings.ChildDirections(directions, motion);
            Slope insideSlope = default;
            Slope towardSlope = default;
            Float inside = tile.Evaluate(child, childDirections, dfdu != null ? &insideSlope.u : null, dfdv != null ? &insideSlope.v : null);
            Float toward;
            if (settings.LockEdge)
            {
                toward = grout.Evaluate(child, childDirections, dfdu != null ? &towardSlope.u : null, dfdv != null ? &towardSlope.v : null);
            }
            else
            {
                toward = edge.Evaluate(child, childDirections, dfdu != null ? &towardSlope.u : null, dfdv != null ? &towardSlope.v : null);
            }
            if (dfdu != null)
            {
                *dfdu = (1 - tp.d) * towardSlope.u + tp.d * insideSlope.u + motion.dU * (inside - toward);
            }
            if (dfdv != null)
            {
                *dfdv = (1 - tp.d) * towardSlope.v + tp.d * insideSlope.v + motion.dV * (inside - toward);
            }
            return (1 - tp.d) * toward + tp.d * inside;
        }
    }

    public sealed unsafe partial class SpectrumBerconTileTexture
    {
        public override bool HasAnalyticDerivatives() { return true; }

        protected override SampledSpectrum ValueAndDerivatives(TextureEvalContext ctx, SampledWavelengths lambda, TextureDirections directions,
                                                               SampledSpectrum* dfdu, SampledSpectrum* dfdv)
        {
            TilePoint tp = settings.Point(ctx);
            if (tp.d < -0.5f)
            {
                return grout.Evaluate(ctx, lambda, directions, dfdu, dfdv);
            }
            TileMotion motion = settings.Motion(ctx, directions, dfdu != null, dfdv != null);
            TextureEvalContext child = settings.ChildContext(ctx, tp);
            TextureDirections childDirections = settings.ChildDirections(directions, motion);
            SampledSpectrum insideU = new SampledSpectrum(0f);
            SampledSpectrum insideV = new SampledSpectrum(0f);
            SampledSpectrum towardU = new SampledSpectrum(0f);
            SampledSpectrum towardV = new SampledSpectrum(0f);
            SampledSpectrum inside = tile.Evaluate(child, lambda, childDirections, dfdu != null ? &insideU : null, dfdv != null ? &insideV : null);
            SampledSpectrum toward;
            if (settings.LockEdge)
            {
                toward = grout.Evaluate(child, lambda, childDirections, dfdu != null ? &towardU : null, dfdv != null ? &towardV : null);
            }
            else
            {
                toward = edge.Evaluate(child, lambda, childDirections, dfdu != null ? &towardU : null, dfdv != null ? &towardV : null);
            }
            if (dfdu != null)
            {
                *dfdu = (1 - tp.d) * towardU + tp.d * insideU + motion.dU * (inside - toward);
            }
            if (dfdv != null)
            {
                *dfdv = (1 - tp.d) * towardV + tp.d * insideV + motion.dV * (inside - toward);
            }
            return (1 - tp.d) * toward + tp.d * inside;
        }
    }
}
